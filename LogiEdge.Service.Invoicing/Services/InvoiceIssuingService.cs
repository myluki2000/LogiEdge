using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gotenberg.Sharp.API.Client;
using Gotenberg.Sharp.API.Client.Application.Builders;
using Gotenberg.Sharp.API.Client.Domain.Pages;
using Gotenberg.Sharp.API.Client.Infrastructure;
using LogiEdge.BaseService.Dto;
using LogiEdge.BaseService.MemoryCache;
using LogiEdge.BaseService.Services;
using LogiEdge.Service.DocumentGenerator.DocumentGeneration;
using LogiEdge.Service.DocumentGenerator.Dto;
using LogiEdge.Service.DocumentGenerator.Services;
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
    InvoiceSettingsService invoiceSettingsService,
    DocumentGenerationService documentGenerationService,
    FileAttachmentService fileAttachmentService,
    MemoryCacheService memoryCacheService,
    GotenbergSharpClient gotenbergClient)
{
    private static readonly JsonSerializerOptions PrintModelJsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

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
                .FirstOrDefaultAsync(i => i.Id == invoiceId)
                ?? throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");

            if (invoice.Status != InvoiceStatus.Draft)
                throw new InvalidOperationException("Only draft invoices can be issued.");
        }

        invoiceService.ValidateForIssue(invoice);

        // 2. Compute the document number from the settings pattern (persisted in step 7).
        DateTime issueDateUtc = DateTime.UtcNow;
        string number;
        await using (InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync())
        {
            InvoiceSettings? settings = await db.InvoiceSettings.FindAsync(1)
                ?? throw new InvalidOperationException("Invoice settings are missing.");
            number = InvoiceNumberFormatter.Format(settings.NumberingPattern, settings.Sequence, issueDateUtc);
        }

        // Assign both on the working entity BEFORE rendering: the XML writer and the print
        // model require them, while the DB row is only updated in step 7 (after success).
        invoice.Number = number;
        invoice.IssuedAtUtc = issueDateUtc;

        // 3. Calculate totals and write the ZUGFeRD XML (needs the number inside).
        InvoiceCalculationResult calculation = InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(invoice));
        byte[] xmlBytes = ZugferdXmlWriter.Write(invoice, calculation);

        // 4. Render the HTML from the DB template with the print model injected as `data`.
        string html = await BuildHtmlAsync(templateId, invoice, calculation);

        // 5. Hybrid PDF: HTML + attached XML through Gotenberg's Factur-X remediate stage
        //    (verified recipe — see .notes/erechnung/findings.md spike section).
        byte[] pdfBytes = await GenerateHybridPdfAsync(number, html, xmlBytes);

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
            settings.Sequence++;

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

    private async Task<byte[]> GenerateHybridPdfAsync(string number, string html, byte[] xmlBytes)
    {
        HtmlRequestBuilder builder = new HtmlRequestBuilder()
            .AddDocument(doc => doc.SetBody(html))
            .WithPageProperties(pp => pp.SetPaperSize(PaperSizes.A4))
            .WithAssets(a => a.AddItem("factur-x.xml", Encoding.UTF8.GetString(xmlBytes)))
            .WithStages(s => s.Add("remediate", new Dictionary<string, object>
            {
                ["profile"] = "Factur-X",
                ["xml"]     = "factur-x.xml",
                ["level"]   = "EXTENDED",          // must match the XML's guideline declaration
            }))
            .ConfigureRequest(c => c.SetResultFileName($"{number}.pdf"));

        try
        {
            Stream pdfStream = await gotenbergClient.HtmlToPdfAsync(builder);
            using MemoryStream pdfMemoryStream = new();
            await pdfStream.CopyToAsync(pdfMemoryStream);
            return pdfMemoryStream.ToArray();
        }
        catch (GotenbergApiException exception)
        {
            throw new InvalidOperationException(
                $"PDF generation failed, the invoice was not issued: {exception.Message}", exception);
        }
    }

    private async Task<string> BuildHtmlAsync(Guid? templateId, Invoice invoice, InvoiceCalculationResult calculation)
    {
        DocumentGenerationTemplateDto template;
        if (templateId is null)
        {
            string inputTypeName = typeof(InvoicePrintModel).FullName!;
            IEnumerable<DocumentGenerationTemplateDto> templates = await documentGenerationService.GetTemplates();

            // An explicit selection from the invoice settings takes precedence over first-match.
            Guid? configuredId = (await invoiceSettingsService.GetAsync()).DefaultTemplateId;
            template = configuredId is { } id
                ? templates.FirstOrDefault(x => x.Id == id && x.InputTypeName == inputTypeName)
                : null;

            // Fall back to the first matching template (also covers a stale configured id).
            template ??= templates.FirstOrDefault(x => x.InputTypeName == inputTypeName)
                ?? throw new InvalidOperationException(
                    "No invoice print template found. Create one for the InvoicePrintModel input type first.");
        }
        else
        {
            template = await documentGenerationService.GetTemplate(templateId.Value)
                ?? throw new InvalidOperationException($"Document template {templateId} does not exist.");
        }

        if (template is not HtmlDocumentGenerationTemplateDto htmlTemplate)
            throw new NotSupportedException($"Unsupported template type: {template.GetType().Name}.");

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation);
        string dataJson = JsonSerializer.Serialize(model, PrintModelJsonOptions);

        // Same injection pattern as HtmlPdfDocumentGenerator; the JSON is escaped against </script>.
        return $"<script>const data = {UserInputJson.EscapeForScriptInjection(dataJson)};</script>{htmlTemplate.Html}";
    }
}
