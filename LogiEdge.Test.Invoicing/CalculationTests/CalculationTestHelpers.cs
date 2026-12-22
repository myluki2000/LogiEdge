using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Test.Invoicing.CalculationTests;

internal static class CalculationTestHelpers
{
    public static AdjustmentCalculationInput Allowance(decimal? amount = null, decimal? percent = null, string reason = "Rabatt", decimal? vatRate = null)
        => new(Amount: amount is null ? null : -amount.Value, Percent: percent is null ? null : -percent.Value, reason, vatRate);

    public static AdjustmentCalculationInput Charge(decimal? amount = null, decimal? percent = null, string reason = "Zuschlag", decimal? vatRate = null)
        => new(amount, percent, reason, vatRate);

    public static LineCalculationInput Line(int position, decimal quantity, decimal price, decimal rate, VatCategory category = VatCategory.Standard, params AdjustmentCalculationInput[] adjustments)
        => new(position, quantity, price, rate, category, adjustments);

    public static InvoiceCalculationInput Invoice(params LineCalculationInput[] lines)
        => new(InvoiceKind.Invoice, "EUR", 0m, lines, Array.Empty<AdjustmentCalculationInput>());

    public static InvoiceCalculationInput CreditNote(params LineCalculationInput[] lines)
        => new(InvoiceKind.CreditNote, "EUR", 0m, lines, Array.Empty<AdjustmentCalculationInput>());

    public static InvoiceCalculationInput Correction(params LineCalculationInput[] lines)
        => new(InvoiceKind.Correction, "EUR", 0m, lines, Array.Empty<AdjustmentCalculationInput>());

    /// <summary>
    /// Asserts the header totals identity TaxBasisTotal == LineTotal - AllowanceTotal + ChargeTotal
    /// (BR-CO-13 in the bundled Factur-X schematron; referred to as BR-CO-18 in the task) and its
    /// consistency with the VAT breakdown: the tax basis total equals the sum of the per-category
    /// tax bases, each category's VAT equals Round2(basis * rate / 100), and
    /// GrandTotal == TaxBasisTotal + TaxTotal. Run on every result under test.
    /// </summary>
    public static void AssertTotalsIdentity(InvoiceCalculationResult result)
    {
        decimal expectedTaxBasis = result.LineTotalAmount - result.AllowanceTotalAmount + result.ChargeTotalAmount;
        Assert.Equal(expectedTaxBasis, result.TaxBasisTotalAmount);
        Assert.Equal(result.VatCategories.Sum(category => category.TaxBasisAmount), result.TaxBasisTotalAmount);

        foreach (VatCategoryResult category in result.VatCategories)
            Assert.Equal(MoneyMath.Round2(category.TaxBasisAmount * category.Rate / 100m), category.CalculatedVat);

        Assert.Equal(result.TaxBasisTotalAmount + result.TaxTotalAmount, result.GrandTotalAmount);
    }
}
