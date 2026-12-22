using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// Document-level VAT exemption reason (BT-120) for one VAT category used on the invoice
/// (E/AE/G/K). One row per used category; emitted on that category's header VAT breakdown
/// (BG-23) ApplicableTradeTax element (Factur-X BR-E/AE/G/IC-10).
/// </summary>
public class InvoiceExemptionReason
{
    [Key] public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }

    public VatCategory VatCategory { get; set; }

    /// <summary>Free-text exemption reason; max 100 chars (EN16931 BR-67).</summary>
    [MaxLength(100)] public required string Reason { get; set; }
}
