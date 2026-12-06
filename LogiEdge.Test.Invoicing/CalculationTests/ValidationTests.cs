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
    public void Adjustment_WithNegativeAmount_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(amount: -5.00m)));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("non-positive amount", exception.Message);
    }

    [Fact]
    public void Adjustment_WithZeroAmount_Throws()
    {
        InvoiceCalculationInput input = CalculationTestHelpers.Invoice(
            CalculationTestHelpers.Line(1, 1m, 10.00m, 19m, VatCategory.Standard,
                CalculationTestHelpers.Allowance(amount: 0m)));

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("non-positive amount", exception.Message);
    }

    [Fact]
    public void Adjustment_WithNegativePercent_Throws()
    {
        InvoiceCalculationInput input = new(
            InvoiceKind.Invoice, "EUR", 0m,
            new[] { CalculationTestHelpers.Line(1, 1m, 10.00m, 19m) },
            new[] { CalculationTestHelpers.Allowance(percent: -10m) });

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(
            () => InvoiceCalculator.Calculate(input));

        Assert.Contains("non-positive percent", exception.Message);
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

        Assert.Contains("non-positive percent", exception.Message);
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
}
