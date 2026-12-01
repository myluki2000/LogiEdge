using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Calculation;

// =============================================================================
// Calculation contract. The engine is InvoiceCalculator.Calculate (implemented in InvoiceCalculator.cs);
// the XML writer and the UI consume the result records below.
//
// SIGN CONVENTION (important — read before implementing or consuming):
// * All amounts in results are SIGNED: positive for invoices, negative for credit notes.
// * Inputs carry user-entered magnitudes: Quantity/NetUnitPrice may be signed (a credit
//   note line has a negative quantity or price), adjustment Amount/Percent are always
//   positive magnitudes; the engine applies the signs.
// * docSign = Kind == CreditNote ? -1 : +1.
// * Line base b = Round2(Quantity * NetUnitPrice). Validated: invoice -> b > 0, credit note -> b < 0.
// * Percent adjustment on a signed base b: ActualAmount = Round2(b * Percent / 100) (signed!).
//   Contribution to the tax base = IsCharge ? +ActualAmount : -ActualAmount.
// * Absolute adjustment: ActualAmount = Amount * docSign (signed).
//   Contribution = IsCharge ? +ActualAmount : -ActualAmount.
//   (So an allowance always reduces what the customer owes and a charge always increases it,
//    in both document kinds.)
// * Line net = b + sum of its line-adjustment contributions.
// * Document-level PERCENT adjustments are allocated across VAT categories: for each category
//   with signed base catBase (sum of that category's line nets), the part is computed with the
//   same percent formula using catBase. Parts round independently; no remainder correction.
// * Document-level ABSOLUTE adjustments are attributed to the first VAT category whose rate
//   equals VatRate (validated to exist); their XML BasisAmount is that category's signed catBase.
// * Per category: TaxBasis = catLineNets + sum of contributions of adjustments attributed to it;
//   CalculatedVat = Round2(TaxBasis * Rate / 100).
// * AllowanceTotalAmount = sum of ActualAmount over DOCUMENT-level allowances only (signed);
//   ChargeTotalAmount = sum over document-level charges only. Line-level adjustments are already
//   reflected in the line nets (and thus LineTotalAmount) and must NOT be counted again — this is
//   what keeps BR-CO-12/BR-CO-13 (Factur-X schematron) satisfied:
// * TaxBasisTotalAmount = LineTotalAmount - AllowanceTotalAmount + ChargeTotalAmount
//   (equals the sum of the per-category tax bases; EN16931 BR-CO-18 holds numerically).
// * GrandTotalAmount = TaxBasisTotalAmount + TaxTotalAmount.
// * DuePayableAmount = GrandTotalAmount - PrepaidAmount.
// =============================================================================

/// <summary>Shared rounding: 2 decimals, half away from zero.</summary>
public static class MoneyMath
{
    public static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// One adjustment as input to the engine. Amount and Percent are positive magnitudes,
/// exactly one must be non-null (validated). VatRate is only meaningful for document-level
/// absolute adjustments (see InvoiceCalculationInput.DocumentAdjustments).
/// </summary>
public sealed record AdjustmentCalculationInput(
    bool IsCharge,
    decimal? Amount,
    decimal? Percent,
    string Reason,
    decimal? VatRate);

public sealed record LineCalculationInput(
    int Position,
    decimal Quantity,
    decimal NetUnitPrice,
    decimal VatRate,
    VatCategory VatCategory,
    IReadOnlyList<AdjustmentCalculationInput> Adjustments);

public sealed record InvoiceCalculationInput(
    InvoiceKind Kind,
    string Currency,
    decimal PrepaidAmount,
    IReadOnlyList<LineCalculationInput> Lines,
    IReadOnlyList<AdjustmentCalculationInput> DocumentAdjustments);

/// <summary>One adjustment's computed outcome. ActualAmount is the signed CII value (see convention above).</summary>
public sealed record AdjustmentResult(
    bool IsCharge,
    decimal? Amount,
    decimal? Percent,
    string Reason,
    decimal ActualAmount,
    decimal ContributionToTaxBasis);

public sealed record LineCalculationResult(
    int Position,
    decimal BaseAmount,
    decimal NetAmount,
    IReadOnlyList<AdjustmentResult> Adjustments);

/// <summary>VAT breakdown for one (rate, category) pair; all values signed.</summary>
public sealed record VatCategoryResult(
    VatCategory Category,
    decimal Rate,
    decimal TaxBasisAmount,
    decimal CalculatedVat);

/// <summary>One VAT-category part of an allocated document-level adjustment (E19 pattern: one CII element per category).</summary>
public sealed record DocumentAdjustmentCategoryPart(
    VatCategory Category,
    decimal Rate,
    decimal BasisAmount,
    decimal ActualAmount);

/// <summary>A document-level adjustment expanded into its per-category parts.</summary>
public sealed record DocumentAdjustmentAllocation(
    bool IsCharge,
    string Reason,
    decimal TotalActualAmount,
    IReadOnlyList<DocumentAdjustmentCategoryPart> Categories);

public sealed record InvoiceCalculationResult(
    IReadOnlyList<LineCalculationResult> Lines,
    IReadOnlyList<DocumentAdjustmentAllocation> DocumentAdjustments,
    IReadOnlyList<VatCategoryResult> VatCategories,
    decimal LineTotalAmount,
    decimal AllowanceTotalAmount,
    decimal ChargeTotalAmount,
    decimal TaxBasisTotalAmount,
    decimal TaxTotalAmount,
    decimal GrandTotalAmount,
    decimal DuePayableAmount);

/// <summary>Thrown when the invoice content cannot be calculated (see messages for details).</summary>
public class InvoiceCalculationException : Exception
{
    public InvoiceCalculationException(string message) : base(message) { }
}
