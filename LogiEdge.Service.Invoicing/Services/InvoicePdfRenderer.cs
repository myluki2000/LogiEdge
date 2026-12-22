using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gotenberg.Sharp.API.Client;
using Gotenberg.Sharp.API.Client.Application.Builders;
using Gotenberg.Sharp.API.Client.Domain.Pages;
using Gotenberg.Sharp.API.Client.Infrastructure;
using LogiEdge.Service.DocumentGenerator.DocumentGeneration;
using LogiEdge.Service.DocumentGenerator.Dto;
using LogiEdge.Service.DocumentGenerator.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Renders invoice PDFs from a DB template with the print model injected as `data`. Shared by the issue
/// pipeline (hybrid Factur-X PDF: HTML + attached CII XML through Gotenberg's remediate stage) and the
/// draft preview (plain PDF, draft watermark, nothing persisted), so template resolution and HTML
/// assembly cannot drift between the two paths.
///
/// Template selection mirrors the invoice settings: an explicit <c>templateId</c> wins, then the
/// configured default, then the first template for the InvoicePrintModel input type (which also covers
/// a stale configured id).
/// </summary>
public class InvoicePdfRenderer(
    InvoiceSettingsService invoiceSettingsService,
    DocumentGenerationService documentGenerationService,
    GotenbergSharpClient gotenbergClient)
{
    private static readonly JsonSerializerOptions PrintModelJsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    /// <summary>
    /// Draft watermark injected around the template HTML for previews. Deliberately injected here rather
    /// than baked into the templates: installed DB templates are not upgraded automatically (see
    /// .notes/erechnung/status.md, ST1/ST3), so a template-side watermark would silently produce
    /// final-looking drafts for anyone who has not re-imported.
    ///
    /// The overlay must stay out of the way while reading/editing the document: pointer-events, user-select
    /// and aria-hidden are all set, so it never intercepts a click and never becomes part of a text
    /// selection in the HTML layer.
    /// </summary>
    private const string DraftWatermarkHtml =
        "<style>.le-draft-watermark{position:fixed;top:0;left:0;width:100%;height:100%;" +
        "display:flex;align-items:center;justify-content:center;pointer-events:none;z-index:9999;" +
        // Not selectable and not part of the accessibility tree — the watermark must never end up in a
        // text selection or a screen-reader pass over the invoice.
        "-webkit-user-select:none;user-select:none;}" +
        ".le-draft-watermark span{font-family:\"Segoe UI\",Arial,sans-serif;font-size:110pt;font-weight:700;" +
        // -45deg: at -30deg the word's rotated bounding box was wider than the printable area and got
        // clipped on both sides (cos45/cos30 ≈ 0.82 → ~18 % narrower horizontally).
        "color:rgba(120,120,120,0.13);letter-spacing:0.12em;transform:rotate(-45deg);white-space:nowrap;" +
        "-webkit-user-select:none;user-select:none;}</style>" +
        "<div class=\"le-draft-watermark\" aria-hidden=\"true\"><span>ENTWURF</span></div>";

    /// <summary>Rendered HTML parts of an invoice document, taken from the resolved template:
    /// the body carries the injected print model, header/footer are the template's repeating
    /// page header/footer (mirrors <c>HtmlPdfDocumentGenerator</c> in the document-generator module).</summary>
    public sealed record InvoiceHtml(string Body, string Header, string Footer);

    /// <summary>Template header/footer placeholder, same as <c>HtmlPdfDocumentGenerator</c>.</summary>
    private const string EmptyHtml = "<html></html>";

    /// <summary>Builds the document HTML: the template plus the print model as a top-level `const data`.</summary>
    /// <param name="preview">True for a draft preview: no document number in the model and the draft
    /// watermark is injected (see <see cref="DraftWatermarkHtml"/>).</param>
    public async Task<InvoiceHtml> BuildHtmlAsync(Invoice invoice, InvoiceCalculationResult calculation, Guid? templateId, bool preview = false)
    {
        DocumentGenerationTemplateDto template = await ResolveTemplateAsync(templateId);

        if (template is not HtmlDocumentGenerationTemplateDto htmlTemplate)
            throw new NotSupportedException($"Unsupported template type: {template.GetType().Name}.");

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation, preview);
        string dataJson = JsonSerializer.Serialize(model, PrintModelJsonOptions);

        // Same injection pattern as HtmlPdfDocumentGenerator; the JSON is escaped against </script>.
        string body = $"<script>const data = {UserInputJson.EscapeForScriptInjection(dataJson)};</script>" +
                      WithWatermark(htmlTemplate.Html, preview);

        return new InvoiceHtml(
            string.IsNullOrEmpty(body) ? EmptyHtml : body,
            string.IsNullOrEmpty(htmlTemplate.HeaderHtml) ? EmptyHtml : htmlTemplate.HeaderHtml,
            string.IsNullOrEmpty(htmlTemplate.FooterHtml) ? EmptyHtml : htmlTemplate.FooterHtml);
    }

    /// <summary>Injects the draft watermark before <c>&lt;/body&gt;</c>; templates without a body close
    /// tag simply get it appended (Chromium renders trailing markup the same).</summary>
    private static string WithWatermark(string templateHtml, bool preview) =>
        !preview
            ? templateHtml
            : templateHtml.Contains("</body>", StringComparison.Ordinal)
                ? templateHtml.Replace("</body>", DraftWatermarkHtml + "</body>", StringComparison.Ordinal)
                : templateHtml + DraftWatermarkHtml;

    /// <summary>Renders a plain PDF (no embedded XML) — used for draft previews.</summary>
    public async Task<byte[]> RenderPdfAsync(InvoiceHtml html)
    {
        HtmlRequestBuilder builder = new HtmlRequestBuilder()
            .AddDocument(doc => doc
                .SetBody(html.Body)
                .SetHeader(html.Header)
                .SetFooter(html.Footer))
            .WithPageProperties(pp => pp.SetPaperSize(PaperSizes.A4));

        return await SendAsync(builder);
    }

    /// <summary>Renders the hybrid Factur-X PDF: the HTML plus the CII XML through the remediate stage.</summary>
    public async Task<byte[]> RenderHybridPdfAsync(InvoiceHtml html, byte[] xmlBytes)
    {
        HtmlRequestBuilder builder = new HtmlRequestBuilder()
            .AddDocument(doc => doc
                .SetBody(html.Body)
                .SetHeader(html.Header)
                .SetFooter(html.Footer))
            .WithPageProperties(pp => pp.SetPaperSize(PaperSizes.A4))
            .WithAssets(a => a.AddItem("factur-x.xml", Encoding.UTF8.GetString(xmlBytes)))
            .WithStages(s => s.Add("remediate", new Dictionary<string, object>
            {
                ["profile"] = "Factur-X",
                ["xml"]     = "factur-x.xml",
                ["level"]   = "EXTENDED",          // must match the XML's guideline declaration
            }));

        return await SendAsync(builder);
    }

    private async Task<DocumentGenerationTemplateDto> ResolveTemplateAsync(Guid? templateId)
    {
        if (templateId is not null)
            return await documentGenerationService.GetTemplate(templateId.Value)
                ?? throw new InvalidOperationException($"Document template {templateId} does not exist.");

        string inputTypeName = typeof(InvoicePrintModel).FullName!;
        IEnumerable<DocumentGenerationTemplateDto> templates = await documentGenerationService.GetTemplates();

        // An explicit selection from the invoice settings takes precedence over first-match.
        Guid? configuredId = (await invoiceSettingsService.GetAsync()).DefaultTemplateId;
        DocumentGenerationTemplateDto? template = configuredId is { } id
            ? templates.FirstOrDefault(x => x.Id == id && x.InputTypeName == inputTypeName)
            : null;

        // Fall back to the first matching template (also covers a stale configured id).
        return template ?? templates.FirstOrDefault(x => x.InputTypeName == inputTypeName)
            ?? throw new InvalidOperationException(
                "No invoice print template found. Create one for the InvoicePrintModel input type first.");
    }

    private async Task<byte[]> SendAsync(HtmlRequestBuilder builder)
    {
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
                $"PDF generation failed: {exception.Message}", exception);
        }
    }
}
