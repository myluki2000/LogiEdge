// Print header for the default ZUGFeRD invoice template (template zip entry `header.html`,
// processed by Gotenberg/Chromium as the page-margin print header — `pageNumber`/`totalPages`
// classes are replaced by Chromium). SOURCE OF TRUTH:
// .notes/erechnung/default-invoice-template-header.html — this const is a generated copy
// (embedded as a raw string literal because the csproj must not be modified for an
// EmbeddedResource). If the .notes file changes, regenerate this file from it.
// The HTML is a full standalone document with its own <style> block — header/footer templates
// are rendered as separate documents, so the body template's CSS does not apply inside them.

namespace LogiEdge.Service.Invoicing.Services;

public static class DefaultInvoiceTemplateHeader
{
    public const string Html = """
<!doctype html>
<html>
  <head>
    <style>
      .footer {
        margin-right: 1.2cm;
        margin-left: 1.2cm;
        font-family: sans-serif;
        font-size: 12px;
        width: 100%;
        text-align: right;
      }
    </style>
  </head>
  <body>
    <p class="footer">
      Seite <span class="pageNumber"></span> von <span class="totalPages"></span>
    </p>
  </body>
</html>
""";
}
