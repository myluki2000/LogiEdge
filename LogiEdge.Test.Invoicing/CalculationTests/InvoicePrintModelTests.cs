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
}
