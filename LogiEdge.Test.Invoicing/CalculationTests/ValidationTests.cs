using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

public class ValidationTests
{
    [Fact]
    public void ZeroLines_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice();

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("at least one line", exception.Message);
    }

    [Fact]
    public void Invoice_WithNegativeLineBase_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, -2m, 10.00m, 19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("Invoice", exception.Message);
    }

    [Fact]
    public void CreditNote_WithPositiveLineBase_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.CreditNote(
            CalculationTestHelpers.Line(2, 2m, 10.00m, 19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 2", exception.Message);
        Assert.Contains("CreditNote", exception.Message);
    }

    [Fact]
    public void LineAdjustment_WithNeitherAmountNorPercent_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(reason: "Leerer Rabatt")));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("exactly one of Amount or Percent", exception.Message);
        Assert.Contains("neither", exception.Message);
    }

    [Fact]
    public void LineAdjustment_WithBothAmountAndPercent_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Charge(amount: 5.00m, percent: 10m, reason: "Beides")));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("exactly one of Amount or Percent", exception.Message);
        Assert.Contains("both", exception.Message);
    }

    [Fact]
    public void DocumentAdjustment_WithNeitherAmountNorPercent_Throws()
    {
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, 1m, 10.00m, 19m) },
            new[] { CalculationTestHelpers.Allowance(reason: "Leerer Dokumentrabatt") });

        Assert.Throws<InvoiceCalculationException>(() => InvoiceCalculator.Calculate(input));
    }

    [Fact]
    public void Adjustment_WithZeroAmount_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(amount: 0m)));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("zero amount", exception.Message);
    }

    [Fact]
    public void Adjustment_WithZeroPercent_Throws()
    {
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, 1m, 10.00m, 19m) },
            new[] { CalculationTestHelpers.Allowance(percent: 0m) });

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("zero percent", exception.Message);
    }

    [Fact]
    public void LineAdjustment_WithNegativeAmount_IsValidAndReducesTheLineNet()
    {
        // Negative = allowance: the stored sign carries the kind, so the contribution subtracts
        // from the line base (what the old Allowance type produced for a positive magnitude).
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                new AdjustmentCalculationInput(Amount: -5.00m, Percent: null, Reason: "Rabatt", VatRate: null)));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);
        LineCalculationResult line = Assert.Single(result.Lines);
        Assert.Equal(5.00m, line.NetAmount);
        AdjustmentResult adjustment = Assert.Single(line.Adjustments);
        Assert.False(adjustment.IsCharge);
        Assert.Equal(5.00m, adjustment.ActualAmount); // emitted magnitude, kind carried by the indicator
        Assert.Equal(-5.00m, adjustment.ContributionToTaxBasis);
    }

    [Fact]
    public void CreditNoteLine_WithPositivePercent_BehavesAsACharge()
    {
        // Positive percent on a credit-note line: indicator true, emitted ActualAmount takes
        // the document sign (negative), the contribution stays signed with the negative line base.
        InvoiceCalculationInput input = CalculationTestHelpers.CreditNote(
            CalculationTestHelpers.Line(1, -1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Charge(percent: 10m, reason: "Zuschlag")));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);
        LineCalculationResult line = Assert.Single(result.Lines);
        Assert.Equal(-11.00m, line.NetAmount);
        AdjustmentResult adjustment = Assert.Single(line.Adjustments);
        Assert.True(adjustment.IsCharge);
        Assert.Equal(-1.00m, adjustment.ActualAmount);
        Assert.Equal(-1.00m, adjustment.ContributionToTaxBasis);
    }

    [Fact]
    public void DocumentLevelAbsoluteAdjustment_WithoutVatRate_Throws()
    {
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, 1m, 10.00m, 19m) },
            new[] { CalculationTestHelpers.Charge(amount: 5.80m, reason: "Versandkosten") });

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("requires a VatRate", exception.Message);
    }

    [Fact]
    public void DocumentLevelAbsoluteAdjustment_WithRateNotOnAnyLine_Throws()
    {
        // lines are all 19%, the absolute adjustment claims 7%
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[]
            {
                CalculationTestHelpers.Line(1, 1m, 10.00m, 19m),
                CalculationTestHelpers.Line(2, 1m, 20.00m, 19m),
            },
            new[] { CalculationTestHelpers.Charge(amount: 5.80m, reason: "Versandkosten", vatRate: 7m) });

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("does not occur among the lines' rates", exception.Message);
    }

    // EN 16931 BR-CO-04: VAT-category ↔ rate consistency and rate range.

    [Fact]
    public void Line_WithNegativeVatRate_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, -19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("out of range", exception.Message);
    }

    [Theory]
    [InlineData(100.01d)]
    [InlineData(150d)]
    public void Line_WithVatRateAboveHundred_Throws(double rate)
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, (decimal)rate));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("out of range", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void StandardCategory_WithBoundaryRates_IsValid(int rate)
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, rate));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);
    }

    [Fact]
    public void StandardCategory_WithZeroRate_IsValid()
    {
        // A 0% standard rate is a legitimate business case (e.g. zero-rated standard services).
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 0m, VatCategory.Standard));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        VatCategoryResult category = Assert.Single(result.VatCategories);
        Assert.Equal(VatCategory.Standard, category.Category);
        Assert.Equal(0m, category.CalculatedVat);
        CalculationTestHelpers.AssertTotalsIdentity(result);
    }

    [Fact]
    public void ZeroCategory_WithNonZeroRate_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 19m, VatCategory.Zero));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("requires VAT rate 0", exception.Message);
    }

    // Emission-precision guard (audit M7 / F-5): the writer emits quantity/price with 4 decimals
    // and rates with 2, so finer inputs are rejected instead of silently breaking the emitted
    // BilledQuantity × ChargeAmount = LineTotalAmount identities.

    [Fact]
    public void Line_WithQuantityOverFourDecimals_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1.00001m, 10.00m, 19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("quantity", exception.Message);
        Assert.Contains("4 decimal places", exception.Message);
    }

    [Fact]
    public void Line_WithUnitPriceOverFourDecimals_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00001m, 19m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("net unit price", exception.Message);
        Assert.Contains("4 decimal places", exception.Message);
    }

    [Fact]
    public void Line_WithVatRateOverTwoDecimals_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 100.00m, 19.001m));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("position 1", exception.Message);
        Assert.Contains("VAT rate", exception.Message);
        Assert.Contains("2 decimal places", exception.Message);
    }

    [Fact]
    public void Line_WithBoundaryPrecision_IsValid()
    {
        // 4 dp quantity/price and 2 dp rate are the emission precisions themselves.
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1.1234m, 9.9999m, 19.99m));

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(input);

        CalculationTestHelpers.AssertTotalsIdentity(result);
    }
}
