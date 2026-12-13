// Print header for the default ZUGFeRD invoice template (template zip entry `header.html`,
// processed by Gotenberg/Chromium as the page-margin print header — `pageNumber`/`totalPages`
// classes are replaced by Chromium). SOURCE OF TRUTH:
// .notes/erechnung/default-invoice-template-header.html — this const is a generated copy
// (embedded as a raw string literal because the csproj must not be modified for an
// EmbeddedResource). If the .notes file changes, regenerate this file from it.

namespace LogiEdge.Service.Invoicing.Services;

public static class DefaultInvoiceTemplateHeader
{
    public const string Html = """
<!-- Print header for the default ZUGFeRD invoice template (template zip entry `header.html`).
     Gotenberg passes it to Chromium as the print header, rendered in the page-margin area of
     every page. The `pageNumber` / `totalPages` classes are replaced by Chromium itself
     (Gotenberg docs: "Display and Summary Header and Footer"). Inline styles only — the body
     template's CSS does not apply inside the header/footer templates. -->
<div style="width: 100%; font-family: 'Segoe UI', Arial, sans-serif; font-size: 8pt; color: #666; text-align: right;">Seite <span class="pageNumber"></span> von <span class="totalPages"></span></div>
""";
}
