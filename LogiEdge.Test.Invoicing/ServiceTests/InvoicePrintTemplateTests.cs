using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Integrity guard for the default invoice print template (source of truth:
/// .notes/erechnung/default-invoice-template.html, embedded as DefaultInvoiceTemplate.Html).
/// The pipeline sends Gotenberg "&lt;script&gt;const data = {...};&lt;/script&gt;" + the template HTML and the
/// visible page is rendered entirely client-side by the template's script block. If that block fails —
/// e.g. by reading the injected data via window.data, which a top-level const never becomes — the
/// result is a hybrid PDF with a correct embedded XML but a completely blank visual page.
/// </summary>
public class InvoicePrintTemplateTests
{
    [Fact]
    public void DefaultInvoiceTemplate_ReadsInjectedDataGlobal_NotWindowProperty()
    {
        // The pipeline injects the print model as a top-level `const data` in a preceding script tag.
        // Top-level const/let create global lexical bindings, NOT window properties — the template
        // must therefore read the bare `data` identifier (window.data is always undefined there).
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("var d = data || {};", script);
        Assert.DoesNotContain("window.data", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_TitleIsThreeWayByKind()
    {
        // Pitfall #13: a "Correction" kind must not fall back to the "RECHNUNG" headline.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("var isCorrection = d.kind === \"Correction\";", script);
        Assert.Contains("var title = isCreditNote ? \"GUTSCHRIFT\" : (isCorrection ? \"RECHNUNGS-KORREKTUR\" : \"RECHNUNG\");", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_CorrectionBlockIsGatedAndTolerantOfMissingFields()
    {
        // The correction info block renders only for corrections, and each entry is guarded by a
        // truthiness check so old injected data / custom templates without the new fields stay safe.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("if (isCorrection) {", script);
        Assert.Contains("if (d.originalInvoiceNumber)", script);
        Assert.Contains("if (d.precedingInvoiceIssueDate)", script);
        Assert.Contains("fmtDateOnly(d.precedingInvoiceIssueDate)", script);
        Assert.Contains("if (d.correctionReason)", script);
        Assert.Contains("Original-Rechnungsnummer:", script);
        Assert.Contains("Ausstellungsdatum der Originalrechnung:", script);
        Assert.Contains("Korrekturgrund:", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_RendersTheUnitNameBesideTheQuantity_NotAsItsOwnColumn()
    {
        // The unit is part of the quantity cell (e.g. "1.000 Meter"); the separate "Einheit" column
        // was removed, so the adjustment row's leading colspan matches the reduced column count.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.DoesNotContain(">Einheit</th>", DefaultInvoiceTemplate.Html);
        Assert.Contains("var unit = line.unitName || line.unitCode || \"\";", script);
        Assert.Contains("fmtQty(line.quantity) + (unit ? \" \" + esc(unit) : \"\")", script);
        Assert.Contains("<td colspan=\"4\">", script);
        Assert.DoesNotContain("<td colspan=\"5\">", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_ToleratesAMissingPerformanceDate()
    {
        // Draft previews may carry performanceDate = null (the draft has none yet); fmtDateOnly would
        // otherwise render "undefined.undefined.undefined".
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("(d.performanceDate ? fmtDateOnly(d.performanceDate) :", script);
    }

    private static string ExtractScriptBlock(string html)
    {
        // The template has exactly one <script> block (the render IIFE).
        int start = html.IndexOf("<script>", StringComparison.Ordinal);
        int end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "template must contain a <script> block");
        return html[(start + "<script>".Length)..end];
    }
}
