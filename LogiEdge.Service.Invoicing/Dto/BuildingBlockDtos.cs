using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Dto;

public class BuildingBlockPositionDto
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? Detail { get; set; }
    public decimal Quantity { get; set; }
    public string UnitCode { get; set; } = "H87";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    public VatCategory VatCategory { get; set; }
    /// <summary>null = global block.</summary>
    public Guid? CustomerId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<BuildingBlockPositionAdjustmentDto> Adjustments { get; set; } = [];
}

public class BuildingBlockPositionAdjustmentDto
{
    public Guid Id { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public required string Reason { get; set; }
}

public class BuildingBlockAdjustmentDto
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    /// <summary>Charge vs. allowance from the sign of the stored value (positive = charge, negative =
    /// allowance) — the derivation behind the CII ChargeIndicator.</summary>
    public bool IsCharge => (Amount ?? Percent ?? 0m) > 0m;
    public required string Reason { get; set; }
    public decimal? VatRate { get; set; }
    /// <summary>null = global block.</summary>
    public Guid? CustomerId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
