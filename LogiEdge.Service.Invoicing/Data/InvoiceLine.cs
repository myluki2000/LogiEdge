using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

public class InvoiceLine
{
    [Key] public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }

    /// <summary>1-based display position (BT-126 LineID).</summary>
    public int Position { get; set; }

    /// <summary>Item name (BT-153).</summary>
    [MaxLength(512)] public required string Description { get; set; }

    /// <summary>Item description/detail (BT-154).</summary>
    public string? Detail { get; set; }

    /// <summary>Signed quantity: negative for credit notes.</summary>
    public decimal Quantity { get; set; } = 1m;

    /// <summary>UN/ECE rec 20 unit code (BT-129); default H87 = "each".</summary>
    [MaxLength(3)] public string UnitCode { get; set; } = "H87";

    /// <summary>Signed net unit price (BT-146): negative for credit notes.</summary>
    public decimal NetUnitPrice { get; set; }

    /// <summary>VAT rate in percent, e.g. 19, 7, 0 (BT-151).</summary>
    public decimal VatRate { get; set; }

    public VatCategory VatCategory { get; set; } = VatCategory.Standard;

    /// <summary>Optional line-level performance date (Leistungsdatum); emitted as Factur-X BT-X-85 when set.</summary>
    public DateOnly? PerformanceDate { get; set; }

    /// <summary>Provenance: building block position this line was inserted from (null = free-form).</summary>
    public Guid? BuildingBlockPositionId { get; set; }

    public List<InvoiceAdjustment> Adjustments { get; set; } = [];
}
