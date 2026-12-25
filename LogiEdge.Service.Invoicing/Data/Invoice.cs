using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// An invoice or credit note (Gutschrift). Buyer and seller data are snapshots taken at
/// creation time so issued documents stay stable when the underlying customer/settings change.
/// </summary>
public class Invoice
{
    [Key] public Guid Id { get; set; }

    public InvoiceKind Kind { get; set; } = InvoiceKind.Invoice;
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;

    /// <summary>Document number; assigned atomically at issue, null while draft.</summary>
    public string? Number { get; set; }

    /// <summary>Issue date (BT-26); set at issue.</summary>
    public DateTime? IssuedAtUtc { get; set; }

    /// <summary>
    /// Free-text title for user display only — a memory aid, especially for drafts without a number yet.
    /// Intentionally NOT emitted to the ZUGFeRD XML or the PDF print model.
    /// </summary>
    [MaxLength(200)] public string Title { get; set; } = string.Empty;

    /// <summary>Buyer order reference (BT-92), EXTENDED profile.</summary>
    public string? OrderReference { get; set; }

    /// <summary>For credit notes and corrections: the original invoice number (emitted as InvoiceReferencedDocument/IssuerAssignedID, BT-25).</summary>
    [MaxLength(64)] public string? OriginalInvoiceNumber { get; set; }

    /// <summary>
    /// For corrections (and optionally credit notes): issue date of the referenced original invoice;
    /// emitted as InvoiceReferencedDocument/FormattedIssueDateTime (BT-26) when set.
    /// </summary>
    public DateOnly? PrecedingInvoiceIssueDate { get; set; }

    /// <summary>
    /// For corrections: reason for the correction (required at issue); emitted as a dedicated
    /// IncludedNote with SubjectCode AAI (BT-22 usage note) before the plain notes note.
    /// </summary>
    [MaxLength(500)] public string? CorrectionReason { get; set; }

    /// <summary>
    /// Service/performance date (Leistungsdatum) — emitted as the actual delivery date (BT-72).
    /// Required before issuing; drafts created without one stay null until edited.
    /// </summary>
    public DateOnly? PerformanceDate { get; set; }

    // --- Exemption reasons (document level) ----------------------------------

    /// <summary>
    /// Document-level free-text VAT exemption reasons (BT-120), one per exemption category
    /// (E/AE/G/K) used on the invoice; each is required at issue for its category and emitted on
    /// that category's header VAT breakdown element (BR-E/AE/G/IC-10). Max 100 chars per reason.
    /// </summary>
    public List<InvoiceExemptionReason> ExemptionReasons { get; set; } = [];

    [MaxLength(3)] public string Currency { get; set; } = "EUR";

    // --- Buyer snapshot -----------------------------------------------------

    /// <summary>Known customer the invoice was created from (null for ad-hoc buyers); logical reference, no DB constraint.</summary>
    public Guid? CustomerId { get; set; }

    [MaxLength(256)] public required string BuyerName { get; set; }
    [MaxLength(256)] public required string BuyerStreet { get; set; }
    [MaxLength(32)] public string? BuyerHouseNumber { get; set; }
    [MaxLength(16)] public required string BuyerZipCode { get; set; }
    [MaxLength(128)] public required string BuyerCity { get; set; }
    /// <summary>ISO 3166-1 alpha-2 country code (BT-39/BT-50).</summary>
    [MaxLength(2)] public required string BuyerCountryCode { get; set; }
    [MaxLength(32)] public string? BuyerVatId { get; set; }

    // --- Seller snapshot (from InvoiceSettings at creation time) ------------

    [MaxLength(256)] public required string SellerName { get; set; }
    [MaxLength(256)] public required string SellerStreet { get; set; }
    [MaxLength(32)] public string? SellerHouseNumber { get; set; }
    [MaxLength(16)] public required string SellerZipCode { get; set; }
    [MaxLength(128)] public required string SellerCity { get; set; }
    [MaxLength(2)] public required string SellerCountryCode { get; set; }
    [MaxLength(32)] public string? SellerVatId { get; set; }
    [MaxLength(64)] public string? SellerTaxNumber { get; set; }
    [MaxLength(34)] public string? SellerIban { get; set; }
    [MaxLength(11)] public string? SellerBic { get; set; }

    // --- Terms & notes -------------------------------------------------------

    /// <summary>Free-text notes (BT-22), emitted as IncludedNote.</summary>
    public string? Notes { get; set; }

    /// <summary>Payment terms free text (BT-20), e.g. "Zahlbar innerhalb 30 Tagen netto".</summary>
    public string? PaymentTermsText { get; set; }

    /// <summary>
    /// Payment target ("Zahlungsziel") in days (0..999 when set); snapshotted from the customer
    /// override or the general setting at creation and editable per invoice while a draft.
    /// Drives <see cref="DueDate"/> at issuing.
    /// </summary>
    public int? PaymentTermsDays { get; set; }

    /// <summary>
    /// Computed payment due date (BT-9): local issue date + <see cref="PaymentTermsDays"/>.
    /// Set at issuing for regular invoices only (credit notes and corrections never carry one);
    /// null while a draft or when no payment target is set.
    /// </summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>UN/ECE Recommendation No. 20, code list for payment means (list 53); e.g. "58" = credit transfer.</summary>
    [MaxLength(3)] public string? PaymentMeansCode { get; set; }

    /// <summary>Prepaid amount (BT-115); positive for invoices, signed as entered otherwise.</summary>
    public decimal PrepaidAmount { get; set; }

    // --- Computed totals (set at issue; null while draft) --------------------

    public decimal? LineTotalAmount { get; set; }
    public decimal? AllowanceTotalAmount { get; set; }
    public decimal? ChargeTotalAmount { get; set; }
    public decimal? TaxBasisTotalAmount { get; set; }
    public decimal? TaxTotalAmount { get; set; }
    public decimal? GrandTotalAmount { get; set; }
    public decimal? DuePayableAmount { get; set; }

    // --- Attachments (ids into the BaseService Attachment table) -------------

    /// <summary>Attachment id of the hybrid PDF (set at issue).</summary>
    public Guid? PdfAttachmentId { get; set; }

    /// <summary>Attachment id of the ZUGFeRD XML (set at issue).</summary>
    public Guid? XmlAttachmentId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<InvoiceLine> Lines { get; set; } = [];
    public List<InvoiceAdjustment> Adjustments { get; set; } = [];
}
