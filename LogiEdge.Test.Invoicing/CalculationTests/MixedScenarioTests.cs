using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class MixedScenarioTests
{
    [Fact]
    public void RealisticMixedInvoice_MultiRate_LineAndDocumentAdjustments_PrepaidAmount()
    {
        // Hand-computed scenario (EUR, prepaid 50.00):
        //
        // L1: 4 * 250.00 = 1000.00 @19%; line-level 5% allowance "Sonderkondition":
        //     actual Round2(1000.00 * 5 / 100) = 50.00, contribution -50.00 -> net 950.00
        // L2: 2 * 120.00 = 240.00 @19%; line-level absolute charge 8.40 "Verpackung":
        //     actual +8.40, contribution +8.40 -> net 248.40
        // L3: 1 * 350.00 = 350.00 @7%; no adjustments -> net 350.00
        // LineTotalAmount = 950.00 + 248.40 + 350.00 = 1548.40
        //
        // Document-level 2% allowance "Mengenrabatt" (parts round independently):
        //   cat 19%: basis 950.00 + 248.40 = 1198.40 -> Round2(1198.40 * 2 / 100) = Round2(23.968) = 23.97
        //   cat 7% : basis 350.00 -> Round2(350.00 * 2 / 100) = 7.00
        //   AllowanceTotalAmount = 23.97 + 7.00 = 30.97
        // Document-level absolute charge 15.00 @7% "Lieferpauschale":
        //   attributed to the 7% category (basis 350.00), ChargeTotalAmount = 15.00
        //   (the line-level charge of 8.40 is already inside the line nets, not in the header total)
        //
        // TaxBasisTotalAmount = 1548.40 - 30.97 + 15.00 = 1532.43
        // cat 19%: basis 1198.40 - 23.97 = 1174.43, VAT Round2(1174.43 * 19 / 100) = Round2(223.1417) = 223.14
        // cat 7% : basis 350.00 + 15.00 - 7.00 = 358.00, VAT Round2(358.00 * 7 / 100) = 25.06
        // TaxTotalAmount = 223.14 + 25.06 = 248.20
        // GrandTotalAmount = 1532.43 + 248.20 = 1780.63
        // DuePayableAmount = 1780.63 - 50.00 (prepaid) = 1730.63
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 50.00m,
            new[]
            {
                CalculationTestHelpers.Line(1, 4m, 250.00m, 19m, VatCategory.Standard,
                    CalculationTestHelpers.Allowance(percent: 5m, reason: "Sonderkondition")),
                CalculationTestHelpers.Line(2, 2m, 120.00m, 19m, VatCategory.Standard,
                    CalculationTestHelpers.Charge(amount: 8.40m, reason: "Verpackung")),
                CalculationTestHelpers.Line(3, 1m, 350.00m, 7m),
            },
            new[]
            {
                CalculationTestHelpers.Allowance(percent: 2m, reason: "Mengenrabatt"),
                CalculationTestHelpers.Charge(amount: 15.00m, reason: "Lieferpauschale", vatRate: 7m),
            });

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);

        // lines
        Assert.Equal(1000.00m, result.Lines[0].BaseAmount);
        Assert.Equal(950.00m, result.Lines[0].NetAmount);
        Assert.Equal(240.00m, result.Lines[1].BaseAmount);
        Assert.Equal(248.40m, result.Lines[1].NetAmount);
        Assert.Equal(350.00m, result.Lines[2].BaseAmount);
        Assert.Equal(350.00m, result.Lines[2].NetAmount);

        // document-level allocations (first-seen category order: 19% then 7%)
        var percentAllocation = result.DocumentAdjustments[0];
        Assert.False(percentAllocation.IsCharge);
        Assert.Equal("Mengenrabatt", percentAllocation.Reason);
        Assert.Equal(30.97m, percentAllocation.TotalActualAmount);
        Assert.Equal(2, percentAllocation.Categories.Count);
        Assert.Equal(1198.40m, percentAllocation.Categories[0].BasisAmount);
        Assert.Equal(23.97m, percentAllocation.Categories[0].ActualAmount);
        Assert.Equal(350.00m, percentAllocation.Categories[1].BasisAmount);
        Assert.Equal(7.00m, percentAllocation.Categories[1].ActualAmount);

        var absoluteAllocation = result.DocumentAdjustments[1];
        Assert.True(absoluteAllocation.IsCharge);
        Assert.Equal("Lieferpauschale", absoluteAllocation.Reason);
        Assert.Equal(15.00m, absoluteAllocation.TotalActualAmount);
        var absolutePart = Assert.Single(absoluteAllocation.Categories);
        Assert.Equal(7m, absolutePart.Rate);
        Assert.Equal(350.00m, absolutePart.BasisAmount);
        Assert.Equal(15.00m, absolutePart.ActualAmount);

        // header totals
        Assert.Equal(1548.40m, result.LineTotalAmount);
        Assert.Equal(30.97m, result.AllowanceTotalAmount);
        Assert.Equal(15.00m, result.ChargeTotalAmount);
        Assert.Equal(1532.43m, result.TaxBasisTotalAmount);

        Assert.Equal(2, result.VatCategories.Count);
        Assert.Equal(19m, result.VatCategories[0].Rate);
        Assert.Equal(1174.43m, result.VatCategories[0].TaxBasisAmount);
        Assert.Equal(223.14m, result.VatCategories[0].CalculatedVat);
        Assert.Equal(7m, result.VatCategories[1].Rate);
        Assert.Equal(358.00m, result.VatCategories[1].TaxBasisAmount);
        Assert.Equal(25.06m, result.VatCategories[1].CalculatedVat);

        Assert.Equal(248.20m, result.TaxTotalAmount);
        Assert.Equal(1780.63m, result.GrandTotalAmount);
        Assert.Equal(1730.63m, result.DuePayableAmount); // 1780.63 - 50.00 prepaid
    }
}
