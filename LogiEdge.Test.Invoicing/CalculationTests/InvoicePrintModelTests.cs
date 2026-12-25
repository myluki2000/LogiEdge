using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Services;
using LogiEdge.Test.Invoicing.ZugferdTests;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class InvoicePrintModelTests
{
    [Fact]
    public void PrintAdjustmentComputedAmount_CarriesTheSignedContribution_NotTheEmissionMagnitude()
    {
        (Invoice invoice, InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(ZugferdTestHelper.MultiRateAdjustmentsInvoice());

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation);

        // L1: -10 % allowance on base 9.00 -> contribution -0.90; the emission-space ActualAmount
        // is the positive magnitude +0.90 on a 380 invoice and must NOT leak into the print model.
        PrintAdjustment allowance = Assert.Single(model.Lines[0].Adjustments);
        Assert.Null(allowance.Amount);
        Assert.Equal(-10m, allowance.Percent);
        Assert.Equal(-0.90m, allowance.ComputedAmount);
        Assert.Equal(calculation.Lines[0].Adjustments[0].ContributionToTaxBasis, allowance.ComputedAmount);

        // L2: absolute charge +1.00 -> positive contribution.
        PrintAdjustment charge = Assert.Single(model.Lines[1].Adjustments);
        Assert.Equal(1.00m, charge.ComputedAmount);
        Assert.Equal(calculation.Lines[1].Adjustments[0].ContributionToTaxBasis, charge.ComputedAmount);
    }

    [Fact]
    public void PrintAdjustmentComputedAmount_CreditNote_AllowanceIsPositiveBecauseItsBasisIsNegative()
    {
        (Invoice invoice, InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(ZugferdTestHelper.CreditNoteFixture());

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation);

        // Credit note: quantity -2 x 149.90 -> base -299.80; -10 % allowance contributes
        // (-299.80) x -10/100 = +29.98. The contribution sign is the document-arithmetic sign
        // (the line net moves toward zero), even though the label stays "allowance".
        PrintAdjustment allowance = Assert.Single(model.Lines[0].Adjustments);
        Assert.Equal(29.98m, allowance.ComputedAmount);
        Assert.Equal(calculation.Lines[0].Adjustments[0].ContributionToTaxBasis, allowance.ComputedAmount);
    }

    [Fact]
    public void ToPrintModel_ResolvesTheUnitNameForTheTemplate_AndKeepsTheRawCode()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.Lines[0].UnitCode = "MTR";
        invoice.Lines[1].UnitCode = "ZZZ"; // legacy/free-text code, not in MeasureUnits.All

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation);

        // The templates render client-side and cannot look codes up, so the mapper resolves the
        // German display name (the templates' language); unknown codes fall back to the code itself.
        Assert.Equal("MTR", model.Lines[0].UnitCode);
        Assert.Equal("Meter", model.Lines[0].UnitName);
        Assert.Equal("ZZZ", model.Lines[1].UnitCode);
        Assert.Equal("ZZZ", model.Lines[1].UnitName);
    }

    [Fact]
    public void ToPrintModel_ResolvesTheEnglishCountryNameForTheTemplate_AndKeepsTheRawCode()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.BuyerCountryCode = "ZZ"; // unknown code, not in CountryCodes

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation);

        // The addresses must read "Germany", not "DE" (user decision: English names, unlike the
        // German unit names); unknown codes fall back to the code itself, and the raw code always
        // stays in the model for custom templates.
        Assert.Equal("DE", model.Seller.CountryCode);
        Assert.Equal("Germany", model.Seller.CountryName);
        Assert.Equal("ZZ", model.Buyer.CountryCode);
        Assert.Equal("ZZ", model.Buyer.CountryName);
    }

    [Fact]
    public void ToPrintModel_Preview_MarksTheModelAndToleratesAMissingPerformanceDate()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PerformanceDate = null;
        invoice.Number = "RE-2026-0001"; // a preview must suppress the number even if the entity carries one

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation, preview: true);

        // A preview must never look like an issued document: no number, flagged as preview, and the
        // missing performance date is tolerated (the issue path still throws on it).
        Assert.True(model.IsPreview);
        Assert.Null(model.Number);
        Assert.Null(model.PerformanceDate);
        Assert.Equal(2, model.Lines.Count);

        Assert.Throws<InvalidOperationException>(
            () => InvoiceCalculationMapper.ToPrintModel(calculated, calculation));
    }

    [Fact]
    public void ToPrintModel_Correction_MapsOriginalInvoiceReferenceAndReason()
    {
        (Invoice invoice, InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(ZugferdTestHelper.CorrectionStorno());

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation);

        // Kind.ToString() must yield "Correction" so the template's three-way title logic
        // (RECHNUNG / GUTSCHRIFT / RECHNUNGS-KORREKTUR) picks the right headline (pitfall #13).
        Assert.Equal("Correction", model.Kind);
        Assert.Equal("RE-2026-0004", model.OriginalInvoiceNumber);
        Assert.Equal(new DateOnly(2026, 11, 20), model.PrecedingInvoiceIssueDate);
        Assert.Equal("Falsch berechnete Positionen auf der Originalrechnung.", model.CorrectionReason);
    }

    [Fact]
    public void ToPrintModel_CreditNote_KeepsUnsetCorrectionFieldsNull()
    {
        (Invoice invoice, InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(ZugferdTestHelper.CreditNoteFixture());

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation);

        // The credit-note fixture carries BT-25 only; date + reason must map through as null
        // (the template tolerates missing fields — pitfall #13).
        Assert.Equal("CreditNote", model.Kind);
        Assert.Equal("RE-2026-0003", model.OriginalInvoiceNumber);
        Assert.Null(model.PrecedingInvoiceIssueDate);
        Assert.Null(model.CorrectionReason);
    }

    [Fact]
    public void ToPrintModel_MapsDueDateAndResolvesTheDaysPlaceholderInPaymentTermsText()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PaymentTermsDays = 14;
        invoice.DueDate = new DateOnly(2026, 12, 15);
        invoice.PaymentTermsText = "Zahlbar innerhalb von {days} Tagen.";

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation);

        // The {days} placeholder is resolved at emission (same contract as the XML BT-20 description),
        // and the computed due date reaches the templates as `dueDate` (camelCase JSON).
        Assert.Equal(new DateOnly(2026, 12, 15), model.DueDate);
        Assert.Equal("Zahlbar innerhalb von 14 Tagen.", model.PaymentTermsText);
    }

    [Fact]
    public void ToPrintModel_WithoutPaymentTarget_KeepsDueDateNullAndLeavesThePlaceholderUntouched()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PaymentTermsDays = null;
        invoice.DueDate = null;
        invoice.PaymentTermsText = "Zahlbar innerhalb von {days} Tagen.";

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation);

        // Pre-issue previews keep the raw placeholder as a hint, and the templates render no
        // "Fällig am:" line when dueDate is null.
        Assert.Null(model.DueDate);
        Assert.Equal("Zahlbar innerhalb von {days} Tagen.", model.PaymentTermsText);
    }

    [Fact]
    public void ToPrintModel_Preview_ShowsPreliminaryDueDateFromTodayPlusDays()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.Status = InvoiceStatus.Draft;
        invoice.IssuedAtUtc = null; // a real draft has no issue timestamp yet
        invoice.PaymentTermsDays = 14;
        invoice.DueDate = null; // drafts never carry a due date before issueing

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation, preview: true);

        // The preview basis is the server-local today — the same date issueing would use when the
        // invoice is issued today, so preview and final document agree.
        Assert.Equal(DateOnly.FromDateTime(DateTime.Now).AddDays(14), model.DueDate);
    }

    [Fact]
    public void ToPrintModel_Preview_WithoutPaymentTarget_KeepsDueDateNull()
    {
        Invoice invoice = ZugferdTestHelper.SimpleInvoice();
        invoice.PaymentTermsDays = null;

        (Invoice calculated, InvoiceCalculationResult calculation) = ZugferdTestHelper.Calculate(invoice);

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(calculated, calculation, preview: true);

        Assert.Null(model.DueDate);
    }

    [Fact]
    public void ToPrintModel_Preview_CreditNote_NeverGetsAPreliminaryDueDate()
    {
        (Invoice invoice, InvoiceCalculationResult calculation) =
            ZugferdTestHelper.Calculate(ZugferdTestHelper.CreditNoteFixture());
        invoice.PaymentTermsDays = 14;

        InvoicePrintModel model = InvoiceCalculationMapper.ToPrintModel(invoice, calculation, preview: true);

        // Credit notes/corrections never carry a due date — issueing skips them, so previews must
        // not suggest one either.
        Assert.Null(model.DueDate);
    }
}
