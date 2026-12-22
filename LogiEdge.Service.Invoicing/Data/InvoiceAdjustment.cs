using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// A trade allowance or charge (discount/surcharge) on a line or at document level.
/// Amount and Percent are mutually exclusive (exactly one must be set, non-zero). Both are
/// stored signed: positive = charge (Zuschlag), negative = allowance (Rabatt); the calculation
/// engine combines them with the document kind's sign (see Calculation/Contracts.cs for the
/// full sign convention).
/// </summary>
public class InvoiceAdjustment
{
    [Key] public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }

    /// <summary>Target line; null for document-level adjustments (level is derivable from this).</summary>
    public Guid? LineId { get; set; }

    /// <summary>Signed amount (positive = charge, negative = allowance). XOR with Percent.</summary>
    public decimal? Amount { get; set; }

    /// <summary>Signed percentage (e.g. 10 for +10 %, -10 for -10 %). XOR with Amount.</summary>
    public decimal? Percent { get; set; }

    /// <summary>Reason text (BT-112/BT-135), emitted as CII Reason.</summary>
    [MaxLength(256)] public required string Reason { get; set; }

    /// <summary>
    /// Required for document-level absolute amounts: the VAT rate of the category the
    /// adjustment is attributed to (must exist among the line rates). Ignored for
    /// percentage adjustments (those are allocated across all categories) and line-level.
    /// </summary>
    public decimal? VatRate { get; set; }

}
