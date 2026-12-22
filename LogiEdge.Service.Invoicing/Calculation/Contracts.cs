using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Calculation;

// =============================================================================
// Calculation contract. The engine is InvoiceCalculator.Calculate (implemented in InvoiceCalculator.cs);
// the XML writer and the UI consume the result records below.
//
// SIGN CONVENTION (important — read before implementing or consuming):
// * All amounts in results are SIGNED: positive for invoices, negative for credit notes.
// * Inputs carry user-entered values: Quantity/NetUnitPrice may be signed (a credit
//   note line has a negative quantity or price); adjustment Amount/Percent are stored
//   SIGNED — positive = charge (Zuschlag), negative = allowance (Rabatt). Exactly one
//   of Amount/Percent is set and must be non-zero (validated).
// * docSign = Kind == CreditNote ? -1 : +1.
// * Line base b = Round2(Quantity * NetUnitPrice). Validated: invoice -> b > 0, credit note -> b < 0,
//   correction -> b != 0 (no sign constraint: pure additions are all-positive, mirrors flip the
//   source's signs — positive, negative and mixed are all valid for kind Correction).
// * Percent adjustment (line- or document-level) on a signed base b: computed value
//   V = Round2(b * Percent / 100) — signed by both the base and the stored percent.
//   Contribution to the tax base = V. Emitted CII ActualAmount = |V| * docSign.
// * Absolute adjustment: contribution = Amount * docSign; emitted CII ActualAmount = |Amount| * docSign.
//   (So an allowance always reduces what the customer owes and a charge always increases it,
//    in both document kinds: the stored sign selects the kind, docSign aligns it with the
//    document's overall sign.)
// * IsCharge (results and the XML ChargeIndicator) = sign of the stored value > 0.
// * Line net = b + sum of its line-adjustment contributions.
// * Document-level PERCENT adjustments are allocated across VAT categories: for each category
//   with signed base catBase (sum of that category's line nets), the part is computed with the
//   same percent formula using catBase. Parts round independently; no remainder correction.
// * Document-level ABSOLUTE adjustments are attributed to the first VAT category whose rate
//   equals VatRate (validated to exist); their XML BasisAmount is that category's signed catBase.
// * Per category: TaxBasis = catLineNets + sum of contributions of adjustments attributed to it;
//   CalculatedVat = Round2(TaxBasis * Rate / 100).
// * AllowanceTotalAmount = minus the sum of contributions over DOCUMENT-level allowances;
//   ChargeTotalAmount = the sum of contributions over document-level charges (both signed,
//   matching the document kind). Line-level adjustments are already reflected in the line nets
//   (and thus LineTotalAmount) and must NOT be counted again — this is what keeps
//   BR-CO-12/BR-CO-13 (Factur-X schematron) satisfied:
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
/// One adjustment as input to the engine. Amount and Percent are stored signed
/// (positive = charge, negative = allowance); exactly one must be non-null and non-zero
/// (validated). VatRate is only meaningful for document-level absolute adjustments
/// (see InvoiceCalculationInput.DocumentAdjustments).
/// </summary>
public sealed record AdjustmentCalculationInput(
    decimal? Amount,
    decimal? Percent,
    string Reason,
    decimal? VatRate)
{
    /// <summary>Charge vs. allowance from the sign of the stored value (positive = charge, negative =
    /// allowance) — the derivation behind the CII ChargeIndicator.</summary>
    public bool IsCharge => (Amount ?? Percent ?? 0m) > 0m;
}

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

/// <summary>
/// One adjustment's computed outcome. IsCharge is computed from the sign of the stored value;
/// ActualAmount is the signed CII value (see convention above).
/// </summary>
public sealed record AdjustmentResult(
    decimal? Amount,
    decimal? Percent,
    string Reason,
    decimal ActualAmount,
    decimal ContributionToTaxBasis)
{
    /// <summary>Charge vs. allowance from the sign of the stored value (positive = charge) — the
    /// derivation behind the CII ChargeIndicator. Computed from Amount/Percent, NOT from
    /// ActualAmount, whose sign is the document sign (see convention above).</summary>
    public bool IsCharge => (Amount ?? Percent ?? 0m) > 0m;
}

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

/// <summary>
/// A document-level adjustment expanded into its per-category parts.
/// TotalActualAmount carries the document sign (positive for invoices, negative for
/// credit notes), while IsCharge indicates whether this adjustment is a charge or
/// an allowance — the kind cannot be derived from the emission-space amounts (their
/// sign is always the document sign). This mirrors the CII ChargeIndicator and
/// ActualAmount semantics (see convention above).
/// </summary>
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
