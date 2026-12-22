using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class LineAdjustmentTests
{
    [Fact]
    public void LineLevelPercentAndAbsolute_Adjustments_AreAppliedWithHalfAwayFromZeroRounding()
    {
        // L1: base Round2(1 * 100.05) = 100.05; 10% allowance ->
        //     ActualAmount = Round2(100.05 * 10 / 100) = Round2(10.005) = 10.01 (half away from zero),
        //     contribution -10.01 -> net 90.04
        // L2: base Round2(2 * 30.00) = 60.00; absolute charge 5.50 -> ActualAmount +5.50,
        //     contribution +5.50 -> net 65.50; VAT on it: Round2(65.50 * 7 / 100) = Round2(4.585) = 4.59 (half case)
        // L3: base Round2(1 * 1.005) = 1.01 (base rounding, half away from zero); no adjustments
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.05m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(percent: 10m, reason: "Sonderkondition")),
            CalculationTestHelpers.Line(2, 2m, 30.00m, 7m, VatCategory.Standard,
                CalculationTestHelpers.Charge(amount: 5.50m, reason: "Verpackung")),
            CalculationTestHelpers.Line(3, 1m, 1.005m, 19m));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        // line-level results
        LineCalculationResult l1 = result.Lines[0];
        Assert.Equal(100.05m, l1.BaseAmount);
        Assert.Equal(90.04m, l1.NetAmount);
        var l1Adj = Assert.Single(l1.Adjustments);
        Assert.False(l1Adj.IsCharge);
        Assert.Equal(-10m, l1Adj.Percent); // stored signed: negative = allowance
        Assert.Equal(10.01m, l1Adj.ActualAmount);      // Round2(10.005), half away from zero
        Assert.Equal(-10.01m, l1Adj.ContributionToTaxBasis);

        LineCalculationResult l2 = result.Lines[1];
        Assert.Equal(60.00m, l2.BaseAmount);
        Assert.Equal(65.50m, l2.NetAmount);
        var l2Adj = Assert.Single(l2.Adjustments);
        Assert.True(l2Adj.IsCharge);
        Assert.Equal(5.50m, l2Adj.Amount);
        Assert.Equal(5.50m, l2Adj.ActualAmount);       // 5.50 * docSign(+1)
        Assert.Equal(5.50m, l2Adj.ContributionToTaxBasis);

        LineCalculationResult l3 = result.Lines[2];
        Assert.Equal(1.01m, l3.BaseAmount);            // Round2(1.005), half away from zero
        Assert.Equal(1.01m, l3.NetAmount);
        Assert.Empty(l3.Adjustments);

        // header totals: line-level adjustments are already inside the line nets, so the
        // document-level allowance/charge totals stay 0 and the identity holds trivially
        Assert.Equal(156.55m, result.LineTotalAmount); // 90.04 + 65.50 + 1.01
        Assert.Equal(0m, result.AllowanceTotalAmount);
        Assert.Equal(0m, result.ChargeTotalAmount);
        Assert.Equal(156.55m, result.TaxBasisTotalAmount);

        // cat 19%: basis 90.04 + 1.01 = 91.05, VAT Round2(91.05 * 19 / 100) = Round2(17.2995) = 17.30
        // cat 7% : basis 65.50,       VAT Round2(4.585) = 4.59
        Assert.Equal(2, result.VatCategories.Count);
        Assert.Equal(91.05m, result.VatCategories[0].TaxBasisAmount);
        Assert.Equal(17.30m, result.VatCategories[0].CalculatedVat);
        Assert.Equal(65.50m, result.VatCategories[1].TaxBasisAmount);
        Assert.Equal(4.59m, result.VatCategories[1].CalculatedVat);

        Assert.Equal(21.89m, result.TaxTotalAmount);   // 17.30 + 4.59
        Assert.Equal(178.44m, result.GrandTotalAmount); // 156.55 + 21.89
        Assert.Equal(178.44m, result.DuePayableAmount);
    }
}
