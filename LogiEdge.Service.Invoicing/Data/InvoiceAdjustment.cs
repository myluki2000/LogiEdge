using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// A trade allowance or charge (discount/surcharge) on a line or at document level.
/// Amount and Percent are mutually exclusive (exactly one must be set). Both are stored
/// as positive magnitudes; the calculation engine applies signs per adjustment type and
/// document kind (see Calculation/Contracts.cs for the full sign convention).
/// </summary>
public class InvoiceAdjustment
{
    [Key] public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }

    /// <summary>Target line; null for document-level adjustments (level is derivable from this).</summary>
    public Guid? LineId { get; set; }

    public AdjustmentType Type { get; set; } = AdjustmentType.Allowance;

    /// <summary>Absolute amount (positive magnitude). XOR with Percent.</summary>
    public decimal? Amount { get; set; }

    /// <summary>Percentage (e.g. 10 for 10 %). XOR with Amount.</summary>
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
