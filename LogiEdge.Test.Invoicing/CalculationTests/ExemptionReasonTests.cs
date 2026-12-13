using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

/// <summary>
/// Zero-VAT enforcement for exemption categories (audit H2, Factur-X BR-E/AE/G/IC-05/-09):
/// lines in categories E/AE/G/K must carry rate 0 — a hard error, never a silent adjustment.
/// The exemption reason itself (BT-120) is a document-level field and not part of the engine.
/// </summary>
public class ExemptionReasonTests
{
    [Theory]
    [InlineData(VatCategory.Exempt)]
    [InlineData(VatCategory.ReverseCharge)]
    [InlineData(VatCategory.Export)]
    [InlineData(VatCategory.IntraCommunity)]
    public void ExemptionCategory_WithNonZeroRate_Throws(VatCategory category)
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 19m, category));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("requires VAT rate 0", exception.Message);
    }

    [Theory]
    [InlineData(VatCategory.Zero)]
    [InlineData(VatCategory.Other)]
    public void NonExemptionCategory_WithNonZeroRate_IsFine(VatCategory category)
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 19m, category));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);
    }

    [Fact]
    public void ExemptionCategory_WithZeroRate_ComputesZeroVat()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 2m, 50.00m, 0m, VatCategory.ReverseCharge));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        VatCategoryResult category = Assert.Single(result.VatCategories);
        Assert.Equal(0m, category.CalculatedVat);
        CalculationTestHelpers.AssertTotalsIdentity(result);
    }
}
