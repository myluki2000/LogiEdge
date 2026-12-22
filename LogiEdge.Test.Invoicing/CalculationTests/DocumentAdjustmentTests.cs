using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class DocumentAdjustmentTests
{
    [Fact]
    public void DocumentLevelPercent_TwoRates_IsAllocatedPerCategoryLikeE19()
    {
        // L1: 10.00 @19% | L2: 137.30 @7% -> line total 147.30 (mirrors the official E19 example)
        // 10% allowance allocated per category:
        //   cat 19%: Round2(10.00 * 10 / 100) = 1.00 on basis 10.00
        //   cat 7% : Round2(137.30 * 10 / 100) = 13.73 on basis 137.30
        // AllowanceTotalAmount = sum of the parts = 14.73 -> tax base 147.30 - 14.73 = 132.57
        // cat 19%: basis 9.00,  VAT Round2(9.00 * 19 / 100) = 1.71
        // cat 7% : basis 123.57, VAT Round2(123.57 * 7 / 100) = Round2(8.6499) = 8.65
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[]
            {
                CalculationTestHelpers.Line(1, 1m, 10.00m, 19m),
                CalculationTestHelpers.Line(2, 1m, 137.30m, 7m),
            },
            new[] { CalculationTestHelpers.Allowance(percent: 10m, reason: "Sondernachlass") });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        Assert.Equal(147.30m, result.LineTotalAmount);

        var allocation = Assert.Single(result.DocumentAdjustments);
        Assert.False(allocation.IsCharge);
        Assert.Equal("Sondernachlass", allocation.Reason);
        Assert.Equal(14.73m, allocation.TotalActualAmount);

        // one part per VAT category, in first-seen order (19% line comes first)
        Assert.Equal(2, allocation.Categories.Count);
        var partHigh = allocation.Categories[0];
        var partLow = allocation.Categories[1];
        Assert.Equal(19m, partHigh.Rate);
        Assert.Equal(10.00m, partHigh.BasisAmount);
        Assert.Equal(1.00m, partHigh.ActualAmount);
        Assert.Equal(7m, partLow.Rate);
        Assert.Equal(137.30m, partLow.BasisAmount);
        Assert.Equal(13.73m, partLow.ActualAmount);

        // AllowanceTotalAmount is the sum of the independently rounded parts
        Assert.Equal(allocation.Categories.Sum(part => part.ActualAmount), result.AllowanceTotalAmount);
        Assert.Equal(14.73m, result.AllowanceTotalAmount);
        Assert.Equal(0m, result.ChargeTotalAmount);
        Assert.Equal(132.57m, result.TaxBasisTotalAmount);

        Assert.Equal(9.00m, result.VatCategories[0].TaxBasisAmount);
        Assert.Equal(1.71m, result.VatCategories[0].CalculatedVat);
        Assert.Equal(123.57m, result.VatCategories[1].TaxBasisAmount);
        Assert.Equal(8.65m, result.VatCategories[1].CalculatedVat);

        Assert.Equal(10.36m, result.TaxTotalAmount); // 1.71 + 8.65
        Assert.Equal(142.93m, result.GrandTotalAmount); // 132.57 + 10.36
        Assert.Equal(142.93m, result.DuePayableAmount);
    }

    [Fact]
    public void DocumentLevelPercent_ThreeCategories_PartsRoundIndependentlyWithoutRemainderCorrection()
    {
        // Three categories with bases 1.05 / 1.15 / 1.25 and a 10% allowance:
        //   part 19%: Round2(1.05 * 10 / 100) = Round2(0.105) = 0.11 (half away from zero)
        //   part 7% : Round2(1.15 * 10 / 100) = Round2(0.115) = 0.12 (half away from zero)
        //   part 0% : Round2(1.25 * 10 / 100) = Round2(0.125) = 0.13 (half away from zero)
        // sum of parts = 0.36, while a whole-base rounding would give
        //   Round2(3.45 * 10 / 100) = Round2(0.345) = 0.35.
        // Documented behavior: no remainder correction, so AllowanceTotalAmount is 0.36, not 0.35.
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[]
            {
                CalculationTestHelpers.Line(1, 1m, 1.05m, 19m),
                CalculationTestHelpers.Line(2, 1m, 1.15m, 7m),
                CalculationTestHelpers.Line(3, 1m, 1.25m, 0m, VatCategory.Zero),
            },
            new[] { CalculationTestHelpers.Allowance(percent: 10m, reason: "Rabatt") });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        Assert.Equal(3.45m, result.LineTotalAmount); // 1.05 + 1.15 + 1.25

        var allocation = Assert.Single(result.DocumentAdjustments);
        Assert.Equal(3, allocation.Categories.Count);
        Assert.Equal(0.11m, allocation.Categories[0].ActualAmount);
        Assert.Equal(0.12m, allocation.Categories[1].ActualAmount);
        Assert.Equal(0.13m, allocation.Categories[2].ActualAmount);
        Assert.Equal(0.36m, allocation.TotalActualAmount); // 0.11 + 0.12 + 0.13, NOT Round2(0.345) = 0.35

        Assert.Equal(0.36m, result.AllowanceTotalAmount);
        Assert.Equal(3.09m, result.TaxBasisTotalAmount); // 3.45 - 0.36

        // cat 19%: basis 1.05 - 0.11 = 0.94, VAT Round2(0.94 * 19 / 100) = Round2(0.1786) = 0.18
        // cat 7% : basis 1.15 - 0.12 = 1.03, VAT Round2(1.03 * 7 / 100) = Round2(0.0721) = 0.07
        // cat 0% : basis 1.25 - 0.13 = 1.12, VAT 0
        Assert.Equal(0.94m, result.VatCategories[0].TaxBasisAmount);
        Assert.Equal(0.18m, result.VatCategories[0].CalculatedVat);
        Assert.Equal(1.03m, result.VatCategories[1].TaxBasisAmount);
        Assert.Equal(0.07m, result.VatCategories[1].CalculatedVat);
        Assert.Equal(1.12m, result.VatCategories[2].TaxBasisAmount);
        Assert.Equal(0m, result.VatCategories[2].CalculatedVat);

        Assert.Equal(0.25m, result.TaxTotalAmount); // 0.18 + 0.07
        Assert.Equal(3.34m, result.GrandTotalAmount); // 3.09 + 0.25
        Assert.Equal(3.34m, result.DuePayableAmount);
    }

    [Fact]
    public void DocumentLevelAbsolute_IsAttributedToItsExplicitRateAndLeavesOtherCategoriesUntouched()
    {
        // L1: 100.00 @19% | L2: 50.00 @7% -> line total 150.00
        // absolute charge 5.80 with VatRate 7% (mirrors the "Versandkosten" in E19):
        //   attributed to the first 7% category, BasisAmount = that category's base 50.00
        // ChargeTotalAmount = 5.80 -> tax base 150.00 + 5.80 = 155.80
        // cat 19%: basis 100.00 (untouched), VAT Round2(100.00 * 19 / 100) = 19.00
        // cat 7% : basis 50.00 + 5.80 = 55.80, VAT Round2(55.80 * 7 / 100) = Round2(3.906) = 3.91
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[]
            {
                CalculationTestHelpers.Line(1, 1m, 100.00m, 19m),
                CalculationTestHelpers.Line(2, 1m, 50.00m, 7m),
            },
            new[] { CalculationTestHelpers.Charge(amount: 5.80m, reason: "Versandkosten", vatRate: 7m) });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        Assert.Equal(150.00m, result.LineTotalAmount);
        Assert.Equal(0m, result.AllowanceTotalAmount);
        Assert.Equal(5.80m, result.ChargeTotalAmount);
        Assert.Equal(155.80m, result.TaxBasisTotalAmount);

        var allocation = Assert.Single(result.DocumentAdjustments);
        Assert.True(allocation.IsCharge);
        Assert.Equal("Versandkosten", allocation.Reason);
        Assert.Equal(5.80m, allocation.TotalActualAmount);

        // exactly one part: the 7% category with its signed base as BasisAmount
        var part = Assert.Single(allocation.Categories);
        Assert.Equal(VatCategory.Standard, part.Category);
        Assert.Equal(7m, part.Rate);
        Assert.Equal(50.00m, part.BasisAmount);
        Assert.Equal(5.80m, part.ActualAmount);

        // the 19% category is untouched by the attribution
        Assert.Equal(100.00m, result.VatCategories[0].TaxBasisAmount);
        Assert.Equal(19.00m, result.VatCategories[0].CalculatedVat);
        Assert.Equal(55.80m, result.VatCategories[1].TaxBasisAmount);
        Assert.Equal(3.91m, result.VatCategories[1].CalculatedVat);

        Assert.Equal(22.91m, result.TaxTotalAmount); // 19.00 + 3.91
        Assert.Equal(178.71m, result.GrandTotalAmount); // 155.80 + 22.91
        Assert.Equal(178.71m, result.DuePayableAmount);
    }
}
