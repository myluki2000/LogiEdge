using LogiEdge.BaseService.MemoryCache;
using LogiEdge.BaseService.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Renders a preliminary PDF of a <b>draft</b> invoice so the user can check layout, wording and totals
/// before "Generate &amp; issue" makes the invoice immutable.
///
/// Deliberately side-effect free: no document number is drawn from the settings sequence, no attachments
/// are created and the invoice row is never written. The bytes live in the memory cache (served at
/// /tmp/{id}) and expire with the TTL. Validation is deliberately NOT run — looking at a half-filled
/// invoice is the point; the calculation engine's own errors (no lines, zero-percent adjustment, …) are
/// surfaced to the caller instead, exactly as the editor's totals panel shows them.
///
/// See .notes/erechnung/invoice-preview-design.md.
/// </summary>
public class InvoicePreviewService(
    IDbContextFactory<InvoicingDbContext> dbContextFactory,
    InvoicePdfRenderer pdfRenderer,
    MemoryCacheService memoryCacheService)
{
    /// <summary>How long a rendered preview stays reachable at /tmp/{id}.</summary>
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromHours(1);

    public async Task<InvoicePreviewResult> GeneratePreviewAsync(Guid invoiceId, Guid? templateId = null)
    {
        Invoice invoice;
        await using (InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync())
        {
            invoice = await db.Invoices.AsNoTracking()
                .Include(i => i.Lines)
                .ThenInclude(l => l.Adjustments)
                .Include(i => i.Adjustments)
                .Include(i => i.ExemptionReasons)
                .FirstOrDefaultAsync(i => i.Id == invoiceId)
                ?? throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");

            if (invoice.Status != InvoiceStatus.Draft)
                throw new InvalidOperationException("Only draft invoices can be previewed.");
        }

        // Engine errors (empty invoice, invalid adjustment, …) propagate as InvoiceCalculationException.
        InvoiceCalculationResult calculation =
            InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(invoice));

        InvoicePdfRenderer.InvoiceHtml html = await pdfRenderer.BuildHtmlAsync(invoice, calculation, templateId, preview: true);
        byte[] pdfBytes = await pdfRenderer.RenderPdfAsync(html);

        string fileName = BuildPreviewFileName(invoice);
        Guid cacheId = memoryCacheService.CacheFile(new CachedFile
        {
            MimeType = "application/pdf",
            Data = pdfBytes,
            ServeAtEndpoint = true,
            FileName = fileName,
        }, PreviewLifetime);

        return new InvoicePreviewResult
        {
            InvoiceId = invoiceId,
            CacheId = cacheId,
            FileName = fileName,
            GeneratedAtUtc = DateTime.UtcNow,
        };
    }

    /// <summary>Download name for the preview: never the invoice number (a draft has none), and never
    /// mistaken for a final document.</summary>
    private static string BuildPreviewFileName(Invoice invoice)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string buyer = string.Join("-", (invoice.BuyerName ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string(word.Select(c => invalid.Contains(c) ? '_' : c).ToArray())));
        if (buyer.Length > 40)
            buyer = buyer[..40];

        string stamp = invoice.PerformanceDate?.ToString("yyyy-MM-dd") ?? DateTime.UtcNow.ToString("yyyy-MM-dd");
        return $"Entwurf-{(buyer.Length > 0 ? buyer + "-" : string.Empty)}{stamp}.pdf";
    }
}
