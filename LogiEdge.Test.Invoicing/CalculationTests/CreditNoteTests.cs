using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class CreditNoteTests
{
    [Fact]
    public void CreditNote_MirrorsInvoice_AllTotalsNegatedConsistently()
    {
        // Same content as LineAdjustmentTests, but with negated quantities (docSign = -1):
        // L1: base Round2(-1 * 100.05) = -100.05; 10% allowance ->
        //     ActualAmount = Round2(-100.05 * 10 / 100) = Round2(-10.005) = -10.01 (half AWAY from zero,
        //     not toward zero which would give -10.00), contribution +10.01 -> net -90.04
        // L2: base Round2(-2 * 30.00) = -60.00; absolute charge 5.50 -> ActualAmount 5.50 * -1 = -5.50,
        //     contribution -5.50 -> net -65.50
        // L3: base Round2(-1 * 1.005) = -1.01 (half away from zero); no adjustments
        LineCalculationInput[] invoiceLines =
        {
            CalculationTestHelpers.Line(1, 1m, 100.05m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(percent: 10m, reason: "Sonderkondition")),
            CalculationTestHelpers.Line(2, 2m, 30.00m, 7m, VatCategory.Standard,
                CalculationTestHelpers.Charge(amount: 5.50m, reason: "Verpackung")),
            CalculationTestHelpers.Line(3, 1m, 1.005m, 19m),
        };
        LineCalculationInput[] creditNoteLines = invoiceLines.Select(line => new LineCalculationInput(
            line.Position, -line.Quantity, line.NetUnitPrice, line.VatRate, line.VatCategory, line.Adjustments)).ToArray();

        InvoiceCalculationResult invoice = InvoiceCalculator.Calculate(CalculationTestHelpers.Invoice(invoiceLines));
        InvoiceCalculationResult creditNote = InvoiceCalculator.Calculate(CalculationTestHelpers.CreditNote(creditNoteLines));

        CalculationTestHelpers.AssertTotalsIdentity(invoice);
        CalculationTestHelpers.AssertTotalsIdentity(creditNote);

        // every header total is the exact negation of the invoice's
        Assert.Equal(-invoice.LineTotalAmount, creditNote.LineTotalAmount);
        Assert.Equal(-invoice.AllowanceTotalAmount, creditNote.AllowanceTotalAmount);
        Assert.Equal(-invoice.ChargeTotalAmount, creditNote.ChargeTotalAmount);
        Assert.Equal(-invoice.TaxBasisTotalAmount, creditNote.TaxBasisTotalAmount);
        Assert.Equal(-invoice.TaxTotalAmount, creditNote.TaxTotalAmount);
        Assert.Equal(-invoice.GrandTotalAmount, creditNote.GrandTotalAmount);
        Assert.Equal(-invoice.DuePayableAmount, creditNote.DuePayableAmount);

        // and the concrete values
        Assert.Equal(-156.55m, creditNote.LineTotalAmount); // -(90.04 + 65.50 + 1.01)
        Assert.Equal(-156.55m, creditNote.TaxBasisTotalAmount);
        Assert.Equal(-21.89m, creditNote.TaxTotalAmount);   // -17.30 - 4.59
        Assert.Equal(-178.44m, creditNote.GrandTotalAmount);
        Assert.Equal(-178.44m, creditNote.DuePayableAmount);

        // per-line mirroring incl. the negative half-away-from-zero cases
        LineCalculationResult cnL1 = creditNote.Lines[0];
        Assert.Equal(-100.05m, cnL1.BaseAmount);
        Assert.Equal(-90.04m, cnL1.NetAmount);
        var cnL1Adj = Assert.Single(cnL1.Adjustments);
        Assert.Equal(-10.01m, cnL1Adj.ActualAmount);       // Round2(-10.005) away from zero
        Assert.Equal(10.01m, cnL1Adj.ContributionToTaxBasis);
        LineCalculationResult cnL2 = creditNote.Lines[1];
        Assert.Equal(-60.00m, cnL2.BaseAmount);
        Assert.Equal(-65.50m, cnL2.NetAmount);
        var cnL2Adj = Assert.Single(cnL2.Adjustments);
        Assert.Equal(-5.50m, cnL2Adj.ActualAmount);        // 5.50 * docSign(-1)
        Assert.Equal(-5.50m, cnL2Adj.ContributionToTaxBasis);
        LineCalculationResult cnL3 = creditNote.Lines[2];
        Assert.Equal(-1.01m, cnL3.BaseAmount);             // Round2(-1.005) away from zero

        // per-category mirroring: cat 19% basis -91.05 VAT Round2(-17.2995) = -17.30;
        // cat 7% basis -65.50 VAT Round2(-4.585) = -4.59 (away from zero)
        Assert.Equal(-91.05m, creditNote.VatCategories[0].TaxBasisAmount);
        Assert.Equal(-17.30m, creditNote.VatCategories[0].CalculatedVat);
        Assert.Equal(-65.50m, creditNote.VatCategories[1].TaxBasisAmount);
        Assert.Equal(-4.59m, creditNote.VatCategories[1].CalculatedVat);
    }

    [Fact]
    public void CreditNote_WithDocumentLevelAdjustments_TotalsMirrorTheInvoice()
    {
        // Mirror of the E19-style document: line total -147.30, 10% allowance parts
        // Round2(-10.00 * 10 / 100) = -1.00 and Round2(-137.30 * 10 / 100) = -13.73
        // -> AllowanceTotalAmount -14.73, tax base -147.30 - (-14.73) = -132.57
        LineCalculationInput[] creditNoteLines =
        {
            CalculationTestHelpers.Line(1, -1m, 10.00m, 19m),
            CalculationTestHelpers.Line(2, -1m, 137.30m, 7m),
        };

        InvoiceCalculationResult creditNote = InvoiceCalculator.Calculate(new(
            InvoiceKind.CreditNote, "EUR", 0m,
            creditNoteLines,
            new[] { CalculationTestHelpers.Allowance(percent: 10m, reason: "Sondernachlass") }));

        CalculationTestHelpers.AssertTotalsIdentity(creditNote);

        Assert.Equal(-147.30m, creditNote.LineTotalAmount);

        var allocation = Assert.Single(creditNote.DocumentAdjustments);
        Assert.Equal(-14.73m, allocation.TotalActualAmount); // parts round independently: -1.00 + -13.73
        Assert.Equal(-1.00m, allocation.Categories[0].ActualAmount);
        Assert.Equal(-13.73m, allocation.Categories[1].ActualAmount);

        Assert.Equal(-14.73m, creditNote.AllowanceTotalAmount);
        Assert.Equal(0m, creditNote.ChargeTotalAmount);
        Assert.Equal(-132.57m, creditNote.TaxBasisTotalAmount); // -147.30 + 14.73

        Assert.Equal(-9.00m, creditNote.VatCategories[0].TaxBasisAmount); // -10.00 + 1.00
        Assert.Equal(-1.71m, creditNote.VatCategories[0].CalculatedVat);
        Assert.Equal(-123.57m, creditNote.VatCategories[1].TaxBasisAmount); // -137.30 + 13.73
        Assert.Equal(-8.65m, creditNote.VatCategories[1].CalculatedVat);

        Assert.Equal(-10.36m, creditNote.TaxTotalAmount);
        Assert.Equal(-142.93m, creditNote.GrandTotalAmount);
        Assert.Equal(-142.93m, creditNote.DuePayableAmount);
    }
}
