using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class SimpleInvoiceTests
{
    [Fact]
    public void TwoLinesSingleRate_NoAdjustments_TotalsAreTrivial()
    {
        // L1: 2 * 100.00 = 200.00 | L2: 3 * 50.00 = 150.00 -> line total 350.00
        // VAT: Round2(350.00 * 19 / 100) = Round2(66.50) = 66.50 -> grand total 416.50
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 2m, 100.00m, 19m),
            CalculationTestHelpers.Line(2, 3m, 50.00m, 19m));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        Assert.Equal(200.00m, result.Lines[0].BaseAmount);
        Assert.Equal(200.00m, result.Lines[0].NetAmount);
        Assert.Empty(result.Lines[0].Adjustments);
        Assert.Equal(150.00m, result.Lines[1].BaseAmount);
        Assert.Equal(150.00m, result.Lines[1].NetAmount);

        Assert.Equal(350.00m, result.LineTotalAmount);
        Assert.Equal(0m, result.AllowanceTotalAmount);
        Assert.Equal(0m, result.ChargeTotalAmount);
        Assert.Equal(350.00m, result.TaxBasisTotalAmount);
        Assert.Equal(66.50m, result.TaxTotalAmount);
        Assert.Equal(416.50m, result.GrandTotalAmount);
        Assert.Equal(416.50m, result.DuePayableAmount);

        var category = Assert.Single(result.VatCategories);
        Assert.Equal(VatCategory.Standard, category.Category);
        Assert.Equal(19m, category.Rate);
        Assert.Equal(350.00m, category.TaxBasisAmount);
        Assert.Equal(66.50m, category.CalculatedVat);

        Assert.Empty(result.DocumentAdjustments);
    }

    [Fact]
    public void MultiRateInvoice_19Plus7_ProducesPerCategoryBreakdownInFirstSeenOrder()
    {
        // L1: 1 * 100.00 = 100.00 @19% | L2: 2 * 25.00 = 50.00 @7% | L3: 1 * 49.90 = 49.90 @7%
        // line total 199.90
        // cat 19%: basis 100.00, VAT Round2(100.00 * 19 / 100) = 19.00
        // cat 7% : basis 50.00 + 49.90 = 99.90, VAT Round2(99.90 * 7 / 100) = Round2(6.993) = 6.99
        // tax total 25.99 -> grand total 225.89
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 19m),
            CalculationTestHelpers.Line(2, 2m, 25.00m, 7m),
            CalculationTestHelpers.Line(3, 1m, 49.90m, 7m));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        Assert.Equal(199.90m, result.LineTotalAmount);
        Assert.Equal(199.90m, result.TaxBasisTotalAmount);

        // first-seen order: 19% (line 1) before 7% (line 2)
        Assert.Equal(2, result.VatCategories.Count);
        VatCategoryResult high = result.VatCategories[0];
        VatCategoryResult low = result.VatCategories[1];

        Assert.Equal(VatCategory.Standard, high.Category);
        Assert.Equal(19m, high.Rate);
        Assert.Equal(100.00m, high.TaxBasisAmount);
        Assert.Equal(19.00m, high.CalculatedVat);

        Assert.Equal(VatCategory.Standard, low.Category);
        Assert.Equal(7m, low.Rate);
        Assert.Equal(99.90m, low.TaxBasisAmount); // 50.00 + 49.90 grouped by rate+category
        Assert.Equal(6.99m, low.CalculatedVat);

        Assert.Equal(25.99m, result.TaxTotalAmount);
        Assert.Equal(225.89m, result.GrandTotalAmount);
        Assert.Equal(225.89m, result.DuePayableAmount);
    }
}
