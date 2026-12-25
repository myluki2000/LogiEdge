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
    public void DefaultInvoiceTemplate_RendersTheCountryName_NotTheCountryCode()
    {
        // The seller/buyer address must read "Germany", not "DE": countryName is resolved
        // server-side (InvoiceCalculationMapper), and the raw code is only the fallback for old
        // injected data or custom print models without the field.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("esc(d.seller.countryName || d.seller.countryCode)", script);
        Assert.Contains("esc(d.buyer.countryName || d.buyer.countryCode)", script);
        Assert.DoesNotContain("<br/>\" + esc(d.seller.countryCode)", script);
        Assert.DoesNotContain("<br/>\" + esc(d.buyer.countryCode)", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_ToleratesAMissingPerformanceDate()
    {
        // Draft previews may carry performanceDate = null (the draft has none yet); fmtDateOnly would
        // otherwise render "undefined.undefined.undefined".
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("(d.performanceDate ? fmtDateOnly(d.performanceDate) :", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_RendersDueDateLineInPaymentBlock_GatedOnDueDate()
    {
        // BT-9: the payment block shows an extra "Fällig am:" line when dueDate is set; the truthiness
        // guard keeps invoices without a payment target (and old injected data without the field) free
        // of the line. DateOnly serializes as "yyyy-MM-dd", formatted via the same fmtDateOnly helper
        // as performanceDate (manual dd.MM.yyyy — new Date() would shift the day in negative offsets).
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("if (d.dueDate) paymentParts.push(\"<b>F\\u00e4llig am:</b> \" + fmtDateOnly(d.dueDate));", script);
        int guardIndex = script.IndexOf("if (d.dueDate)", StringComparison.Ordinal);
        int paymentBlockIndex = script.IndexOf("if (paymentParts.length > 0)", StringComparison.Ordinal);
        Assert.True(guardIndex >= 0 && guardIndex < paymentBlockIndex,
            "the dueDate push must happen before the payment block is emitted");
    }

    [Fact]
    public void DefaultInvoiceTemplate_RendersPerCategoryExemptionReason_WhenPresent()
    {
        // BT-120: each vatCategories entry may carry an exemptionReason (E/AE/G/K); the VAT table
        // renders it as an extra small row under the category, guarded by a truthiness check so
        // S/Z/O rows and old injected data without the field stay unchanged.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.Contains("if (cat.exemptionReason)", script);
        Assert.Contains("Befreiungsgrund:", script);
    }

    [Fact]
    public void DefaultInvoiceTemplate_RendersVatCategoryCodeInParenthesisBehindTheRate()
    {
        // The VAT category (BT-118 code, e.g. "S"/"G") is part of the rate cell (e.g. "19 % (S)"),
        // not a separate column; the guard keeps old injected data without `vatCategoryCode` safe.
        string script = ExtractScriptBlock(DefaultInvoiceTemplate.Html);

        Assert.DoesNotContain(">USt-Kategorie</th>", DefaultInvoiceTemplate.Html);
        Assert.Contains("var vatCategory = line.vatCategoryCode ? \" (\" + esc(line.vatCategoryCode) + \")\" : \"\";", script);
        Assert.Contains("+ \" %\" + vatCategory + \"</td>\"", script);
    }

    [Fact]
    public void DefaultInvoiceTemplateHeader_RendersPageNumberRightAligned()
    {
        // The print header ("Seite x von y", right-aligned) relies on the Chromium/Gotenberg
        // magic classes: the print engine replaces those spans with the current page and the
        // total page count. It is a full standalone document with its own <style> block — the
        // body template's CSS never reaches the header/footer templates.
        Assert.Contains("<span class=\"pageNumber\"></span>", DefaultInvoiceTemplateHeader.Html);
        Assert.Contains("<span class=\"totalPages\"></span>", DefaultInvoiceTemplateHeader.Html);
        Assert.Contains("Seite ", DefaultInvoiceTemplateHeader.Html);
        Assert.Contains("text-align: right", DefaultInvoiceTemplateHeader.Html);
        Assert.Contains("font-size: 12px", DefaultInvoiceTemplateHeader.Html);
        Assert.Contains("margin-right: 1.2cm", DefaultInvoiceTemplateHeader.Html);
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
