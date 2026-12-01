using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// A saved standalone discount/surcharge. Level-agnostic: the target (a specific line or
/// document level) is chosen at insertion time. CustomerId null = global block.
/// </summary>
public class BuildingBlockAdjustment
{
    [Key] public Guid Id { get; set; }

    /// <summary>Display name in the building-block picker.</summary>
    [MaxLength(256)] public required string Name { get; set; }

    public AdjustmentType Type { get; set; } = AdjustmentType.Allowance;

    /// <summary>Absolute amount (positive magnitude). XOR with Percent.</summary>
    public decimal? Amount { get; set; }

    /// <summary>Percentage. XOR with Amount.</summary>
    public decimal? Percent { get; set; }

    /// <summary>Reason text emitted into the CII on insertion.</summary>
    [MaxLength(256)] public required string Reason { get; set; }

    /// <summary>Used when inserted at document level as an absolute amount (VAT rate attribution).</summary>
    public decimal? VatRate { get; set; }

    /// <summary>null = global block.</summary>
    public Guid? CustomerId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
