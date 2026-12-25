using LogiEdge.BaseService.Dto;
using LogiEdge.BaseService.MemoryCache;
using LogiEdge.BaseService.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Zugferd;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Issues a draft invoice: validates it, renders the hybrid ZUGFeRD PDF (HTML template +
/// embedded CII XML via Gotenberg's Factur-X remediate stage) and persists everything.
/// The rendering itself lives in <see cref="InvoicePdfRenderer"/>, shared with the draft preview.
///
/// Ordering matters for correctness: nothing about the issued state is written until the PDF
/// has been produced successfully. The document number is computed from the settings sequence
/// up front (needed inside the XML/PDF), but the invoice status/totals/number AND the sequence
/// increment are persisted in one final transaction after the attachments exist. If Gotenberg
/// fails, the invoice stays a draft and the sequence is untouched (a clear error is surfaced);
/// in that case no artifacts are persisted either.
///
/// Known edge: two concurrent issues of different drafts could compute the same number; the
/// unique index on Invoice.Number then rejects the second save with an error — retrying the
/// issue resolves it (the sequence has moved on).
/// </summary>
public class InvoiceIssuingService(
    IDbContextFactory<InvoicingDbContext> dbContextFactory,
    InvoiceService invoiceService,
    InvoicePdfRenderer pdfRenderer,
    FileAttachmentService fileAttachmentService,
    MemoryCacheService memoryCacheService)
{
    public async Task<InvoiceIssueResult> IssueAsync(Guid invoiceId, Guid? templateId = null)
    {
        // 1. Load the draft and validate it (nothing is persisted yet).
        Invoice invoice;
        await using (InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync())
        {
            invoice = await db.Invoices.AsTracking()
                .Include(i => i.Lines)
                .ThenInclude(l => l.Adjustments)
                .Include(i => i.Adjustments)
                .Include(i => i.ExemptionReasons)
                .FirstOrDefaultAsync(i => i.Id == invoiceId)
                ?? throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");

            if (invoice.Status != InvoiceStatus.Draft)
                throw new InvalidOperationException("Only draft invoices can be issued.");
        }

        invoiceService.ValidateForIssue(invoice);

        // 2. Compute the document number from the settings pattern (persisted in step 7).
        DateTime issueDateUtc = DateTime.UtcNow;
        string number;
        int issueYear = issueDateUtc.Year;
        long nextSequence;
        bool resetsYearly;
        await using (InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync())
        {
            InvoiceSettings? settings = await db.InvoiceSettings.FindAsync(1)
                ?? throw new InvalidOperationException("Invoice settings are missing.");
            // Two number ranges: credit notes (381) and correction invoices (384) share the second
            // (credit) range; regular invoices (380) keep the original one. Each range has its own
            // pattern, sequence and issue-year reset.
            bool creditRange = invoice.Kind is InvoiceKind.CreditNote or InvoiceKind.Correction;
            string pattern = creditRange ? settings.CreditNumberingPattern : settings.NumberingPattern;
            // The yearly reset is only legitimate when the pattern carries a year placeholder:
            // the year inside the number is what disambiguates the replayed sequence suffix
            // (audit M1 — a year-less pattern like "RE-####" would otherwise collide with last
            // year's first number and lock the range out permanently via the unique index).
            resetsYearly = InvoiceNumberFormatter.HasYearPlaceholder(pattern);
            nextSequence = ResolveNextSequence(
                creditRange ? settings.CreditSequence : settings.Sequence,
                creditRange ? settings.CreditSequenceYear : settings.SequenceYear,
                issueYear, resetsYearly);
            number = InvoiceNumberFormatter.Format(pattern, nextSequence, issueDateUtc);
        }

        // Assign both on the working entity BEFORE rendering: the XML writer and the print
        // model require them, while the DB row is only updated in step 7 (after success).
        invoice.Number = number;
        invoice.IssuedAtUtc = issueDateUtc;

        // Due date (BT-9): local issue date + payment target days. Credit notes and correction
        // invoices never carry a due date; no days set = nothing computed, nothing emitted.
        if (invoice.Kind is not (InvoiceKind.CreditNote or InvoiceKind.Correction)
            && invoice.PaymentTermsDays is { } paymentTermsDays)
            invoice.DueDate = InvoiceDates.LocalIssueDate(invoice).AddDays(paymentTermsDays);

        // 3. Calculate totals and write the ZUGFeRD XML (needs the number inside).
        InvoiceCalculationResult calculation = InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(invoice));
        byte[] xmlBytes = ZugferdXmlWriter.Write(invoice, calculation);

        // 4. Render the HTML from the DB template with the print model injected as `data`.
        InvoicePdfRenderer.InvoiceHtml html = await pdfRenderer.BuildHtmlAsync(invoice, calculation, templateId);

        // 5. Hybrid PDF: HTML + attached XML through Gotenberg's Factur-X remediate stage
        //    (verified recipe — see .notes/erechnung/findings.md spike section).
        byte[] pdfBytes = await pdfRenderer.RenderHybridPdfAsync(html, xmlBytes);

        // 6. Persist the artifacts and register the PDF for /tmp/{guid} preview.
        FileAttachmentDto xmlAttachment = await fileAttachmentService.CreateAttachment($"{number}.xml", "application/xml", xmlBytes);
        FileAttachmentDto pdfAttachment = await fileAttachmentService.CreateAttachment($"{number}.pdf", "application/pdf", pdfBytes);
        Guid previewCacheId = memoryCacheService.CacheFile(new CachedFile
        {
            MimeType = "application/pdf",
            Data = pdfBytes,
            ServeAtEndpoint = true,
        }, TimeSpan.FromDays(7));

        // 7. Final atomic persist of the issued state + sequence increment (happens LAST).
        await using (InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync())
        {
            Invoice? fresh = await db.Invoices.AsTracking().FirstOrDefaultAsync(i => i.Id == invoiceId);
            if (fresh is null)
                throw new InvalidOperationException($"Invoice {invoiceId} no longer exists.");

            fresh.Number = number;
            fresh.Status = InvoiceStatus.Issued;
            fresh.IssuedAtUtc = issueDateUtc;
            fresh.DueDate = invoice.DueDate;
            fresh.LineTotalAmount = calculation.LineTotalAmount;
            fresh.AllowanceTotalAmount = calculation.AllowanceTotalAmount;
            fresh.ChargeTotalAmount = calculation.ChargeTotalAmount;
            fresh.TaxBasisTotalAmount = calculation.TaxBasisTotalAmount;
            fresh.TaxTotalAmount = calculation.TaxTotalAmount;
            fresh.GrandTotalAmount = calculation.GrandTotalAmount;
            fresh.DuePayableAmount = calculation.DuePayableAmount;
            fresh.PdfAttachmentId = pdfAttachment.Id;
            fresh.XmlAttachmentId = xmlAttachment.Id;
            fresh.UpdatedAtUtc = DateTime.UtcNow;

            InvoiceSettings settings = await db.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
            if (invoice.Kind is InvoiceKind.CreditNote or InvoiceKind.Correction)
            {
                settings.CreditSequence = nextSequence + 1;
                // Year-less patterns never reset, so the range must not claim a year key
                // (null = "never reset"); year-bearing patterns adopt the issue year.
                settings.CreditSequenceYear = resetsYearly ? issueYear : null;
            }
            else
            {
                settings.Sequence = nextSequence + 1;
                settings.SequenceYear = resetsYearly ? issueYear : null;
            }

            await db.SaveChangesAsync();
        }

        return new InvoiceIssueResult
        {
            InvoiceId = invoiceId,
            Number = number,
            PdfAttachmentId = pdfAttachment.Id,
            XmlAttachmentId = xmlAttachment.Id,
            PreviewCacheId = previewCacheId,
        };
    }

    /// <summary>
    /// Sequence value for the next issued invoice. The fortlaufende series restarts at 1 at the
    /// year change ONLY when <paramref name="resetsYearly"/> — i.e. the range's numbering pattern
    /// contains a year placeholder ({yyyy}/{yy}); the year inside the number is what makes the
    /// replayed suffix safe. Year-less patterns never reset (audit M1): the series keeps counting.
    /// 0 is never reused — the first number of any year (and of a fresh system) ends in 0001.
    /// A null <paramref name="sequenceYear"/> (fresh or legacy row) keeps the current series
    /// untouched; a year-bearing range adopts the issue year on this issue, a year-less range
    /// keeps SequenceYear null ("never reset") — see the persist step in <see cref="IssueAsync"/>.
    /// </summary>
    public static long ResolveNextSequence(long currentSequence, int? sequenceYear, int issueYear, bool resetsYearly) =>
        resetsYearly && sequenceYear is not null && sequenceYear != issueYear
            ? 1
            : Math.Max(currentSequence, 1);
}
