using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// A saved invoice position template (line + its embedded line adjustments).
/// CustomerId null = global block, visible for every customer.
/// Insertion into an invoice is always a deep copy; editing the invoice never touches the block.
/// </summary>
public class BuildingBlockPosition
{
    [Key] public Guid Id { get; set; }

    /// <summary>Display name in the building-block picker.</summary>
    [MaxLength(256)] public required string Name { get; set; }

    /// <summary>Item name (BT-153) used when inserted.</summary>
    [MaxLength(512)] public string? Description { get; set; }

    /// <summary>Item description/detail (BT-154) used when inserted.</summary>
    public string? Detail { get; set; }

    public decimal Quantity { get; set; } = 1m;
    [MaxLength(3)] public string UnitCode { get; set; } = "H87";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    public VatCategory VatCategory { get; set; } = VatCategory.Standard;

    /// <summary>null = global block.</summary>
    public Guid? CustomerId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<BuildingBlockPositionAdjustment> Adjustments { get; set; } = [];
}

/// <summary>Embedded line adjustment on a position block (copied into the invoice line on insertion).</summary>
public class BuildingBlockPositionAdjustment
{
    [Key] public Guid Id { get; set; }
    public Guid PositionId { get; set; }

    public AdjustmentType Type { get; set; } = AdjustmentType.Allowance;

    /// <summary>Absolute amount (positive magnitude). XOR with Percent.</summary>
    public decimal? Amount { get; set; }

    /// <summary>Percentage. XOR with Amount.</summary>
    public decimal? Percent { get; set; }

    [MaxLength(256)] public required string Reason { get; set; }
}
