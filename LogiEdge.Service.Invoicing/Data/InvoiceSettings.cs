using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// Single-row settings table (Id is always 1): seller profile, numbering and defaults.
/// The seller snapshot on invoices is copied from here at invoice creation time.
/// </summary>
public class InvoiceSettings
{
    [Key] public int Id { get; set; } = 1;

    // --- Seller profile ------------------------------------------------------

    [MaxLength(256)] public string SellerName { get; set; } = string.Empty;
    [MaxLength(256)] public string SellerStreet { get; set; } = string.Empty;
    [MaxLength(32)] public string? SellerHouseNumber { get; set; }
    [MaxLength(16)] public string SellerZipCode { get; set; } = string.Empty;
    [MaxLength(128)] public string SellerCity { get; set; } = string.Empty;
    [MaxLength(2)] public string SellerCountryCode { get; set; } = "DE";
    [MaxLength(32)] public string? SellerVatId { get; set; }
    /// <summary>Tax number (FC registration), e.g. German Steuernummer.</summary>
    [MaxLength(64)] public string? SellerTaxNumber { get; set; }
    [MaxLength(34)] public string? SellerIban { get; set; }
    [MaxLength(11)] public string? SellerBic { get; set; }

    // --- Numbering -----------------------------------------------------------

    [MaxLength(3)] public string Currency { get; set; } = "EUR";

    /// <summary>
    /// Numbering pattern, e.g. "RE-{yyyy}-####". Supported placeholders: {yyyy}, {yy}, {MM}.
    /// '#' characters form the zero-padded sequence part (width = count of '#').
    /// </summary>
    [MaxLength(64)] public string NumberingPattern { get; set; } = "RE-{yyyy}-####";

    /// <summary>Next sequence value to assign (incremented atomically inside the issue transaction).</summary>
    public long Sequence { get; set; }

    /// <summary>
    /// Year (UTC issue year) the current <see cref="Sequence"/> belongs to. A new issue year restarts
    /// the series at 1 (<see cref="InvoiceIssuingService.ResolveNextSequence"/>) — but only when
    /// <see cref="NumberingPattern"/> contains a year placeholder ({yyyy}/{yy}). A year-less pattern
    /// never resets; the issue pipeline then keeps this column null ("never reset"). Null also before
    /// the first issue and on legacy rows written before this column existed — those keep their
    /// current series.
    /// </summary>
    public int? SequenceYear { get; set; }

    // --- Numbering, second range (credit notes & corrections) ------------------

    /// <summary>
    /// Numbering pattern of the second number range, shared by credit notes (381) and correction
    /// invoices (384) but kept separate from the invoice range (380), e.g. "GS-{yyyy}-####".
    /// Same placeholder/sequence rules as <see cref="NumberingPattern"/>. The defaults differ so an
    /// unconfigured system never produces the same number from both ranges.
    /// </summary>
    [MaxLength(64)] public string CreditNumberingPattern { get; set; } = "GS-{yyyy}-####";

    /// <summary>Next sequence value of the second number range (same atomic increment as <see cref="Sequence"/>).</summary>
    public long CreditSequence { get; set; }

    /// <summary>
    /// Year (UTC issue year) the current <see cref="CreditSequence"/> belongs to; the second range
    /// restarts at 1 per issue year exactly like the invoice range (see <see cref="SequenceYear"/>),
    /// subject to the same year-placeholder condition on <see cref="CreditNumberingPattern"/>.
    /// </summary>
    public int? CreditSequenceYear { get; set; }

    // --- Defaults ------------------------------------------------------------

    public string? DefaultPaymentTermsText { get; set; }
    /// <summary>
    /// General payment target ("Zahlungsziel") in days, e.g. 14 (0..999 when set; null = no due date).
    /// </summary>
    public int? PaymentTermsDays { get; set; }
    /// <summary>UN/ECE Recommendation No. 20, code list for payment means (list 53), default "58" = credit transfer.</summary>
    [MaxLength(3)] public string? DefaultPaymentMeansCode { get; set; } = "58";
    /// <summary>
    /// Template (DocumentTemplates) used when issuing an invoice without an explicit template choice.
    /// Must reference a template for the InvoicePrintModel input type; null = first available such template.
    /// </summary>
    public Guid? DefaultTemplateId { get; set; }
}
