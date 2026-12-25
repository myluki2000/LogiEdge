using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Dto;

public class InvoiceDto
{
    public Guid Id { get; set; }
    public InvoiceKind Kind { get; set; }
    public InvoiceStatus Status { get; set; }
    public string? Number { get; set; }
    public DateTime? IssuedAtUtc { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? OrderReference { get; set; }
    /// <summary>For credit notes and corrections: the original invoice number (BT-25).</summary>
    public string? OriginalInvoiceNumber { get; set; }
    /// <summary>For corrections: issue date of the referenced original invoice (BT-26); emitted when set.</summary>
    public DateOnly? PrecedingInvoiceIssueDate { get; set; }
    /// <summary>For corrections: reason for the correction (required at issue); emitted as an IncludedNote with SubjectCode AAI.</summary>
    public string? CorrectionReason { get; set; }
    /// <summary>Free-text VAT exemption reasons (BT-120, max 100 chars each), one per used category E/AE/G/K; required at issue when any line carries such a category.</summary>
    public List<InvoiceExemptionReasonDto> ExemptionReasons { get; set; } = [];
    /// <summary>Service/performance date (Leistungsdatum); required before issuing, null on fresh drafts.</summary>
    public DateOnly? PerformanceDate { get; set; }
    public string Currency { get; set; } = "EUR";

    public Guid? CustomerId { get; set; }
    public required string BuyerName { get; set; }
    public required string BuyerStreet { get; set; }
    public string? BuyerHouseNumber { get; set; }
    public required string BuyerZipCode { get; set; }
    public required string BuyerCity { get; set; }
    public required string BuyerCountryCode { get; set; }
    public string? BuyerVatId { get; set; }

    public required string SellerName { get; set; }
    public required string SellerStreet { get; set; }
    public string? SellerHouseNumber { get; set; }
    public required string SellerZipCode { get; set; }
    public required string SellerCity { get; set; }
    public required string SellerCountryCode { get; set; }
    public string? SellerVatId { get; set; }
    public string? SellerTaxNumber { get; set; }
    public string? SellerIban { get; set; }
    public string? SellerBic { get; set; }

    public string? Notes { get; set; }
    public string? PaymentTermsText { get; set; }
    /// <summary>Payment target in days (0..999 when set); drives the computed due date at issuing.</summary>
    public int? PaymentTermsDays { get; set; }
    /// <summary>Computed payment due date (BT-9); set at issuing for regular invoices when PaymentTermsDays is set.</summary>
    public DateOnly? DueDate { get; set; }
    public string? PaymentMeansCode { get; set; }
    public decimal PrepaidAmount { get; set; }

    public decimal? LineTotalAmount { get; set; }
    public decimal? AllowanceTotalAmount { get; set; }
    public decimal? ChargeTotalAmount { get; set; }
    public decimal? TaxBasisTotalAmount { get; set; }
    public decimal? TaxTotalAmount { get; set; }
    public decimal? GrandTotalAmount { get; set; }
    public decimal? DuePayableAmount { get; set; }

    public Guid? PdfAttachmentId { get; set; }
    public Guid? XmlAttachmentId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<InvoiceLineDto> Lines { get; set; } = [];
    /// <summary>All adjustments (line- and document-level); LineId is null for document-level.</summary>
    public List<InvoiceAdjustmentDto> Adjustments { get; set; } = [];
}

public class InvoiceExemptionReasonDto
{
    public VatCategory VatCategory { get; set; }
    public required string Reason { get; set; }
}

public class InvoiceLineDto
{
    public Guid Id { get; set; }
    public int Position { get; set; }
    public required string Description { get; set; }
    public string? Detail { get; set; }
    public decimal Quantity { get; set; }
    public string UnitCode { get; set; } = "H87";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    public VatCategory VatCategory { get; set; }
    /// <summary>Optional line-level performance date (Leistungsdatum); emitted as Factur-X BT-X-85 when set.</summary>
    public DateOnly? PerformanceDate { get; set; }
    public Guid? BuildingBlockPositionId { get; set; }
}

public class InvoiceAdjustmentDto
{
    public Guid Id { get; set; }
    /// <summary>Target line; null for document-level adjustments.</summary>
    public Guid? LineId { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    /// <summary>Charge vs. allowance from the sign of the stored value (positive = charge, negative =
    /// allowance) — the derivation behind the CII ChargeIndicator.</summary>
    public bool IsCharge => (Amount ?? Percent ?? 0m) > 0m;
    public required string Reason { get; set; }
    public decimal? VatRate { get; set; }
}

/// <summary>Result of a draft PDF preview
/// (<see cref="LogiEdge.Service.Invoicing.Services.InvoicePreviewService"/>): the PDF lives in the
/// memory cache only — no attachment, no invoice change.</summary>
public class InvoicePreviewResult
{
    public Guid InvoiceId { get; set; }

    /// <summary>MemoryCacheService id; the PDF is served inline at /tmp/{cacheId} and as an attachment
    /// at /tmp/{cacheId}/download.</summary>
    public Guid CacheId { get; set; }

    /// <summary>Suggested download name, e.g. "Entwurf-KundenAG-2026-11-18.pdf".</summary>
    public required string FileName { get; set; }

    public DateTime GeneratedAtUtc { get; set; }
}

/// <summary>
/// Current buyer data of a known customer, mapped exactly like the invoice's buyer snapshot at
/// draft creation (CanonicalName + billing address + VAT ID, country as ISO code). Used to warn
/// before issuing a long-lived draft whose customer data changed in the meantime
/// (<see cref="LogiEdge.Service.Invoicing.Services.InvoiceService.GetBuyerChangesAsync"/>).
/// </summary>
public class CustomerBuyerSnapshotDto
{
    public required string Name { get; set; }
    public required string Street { get; set; }
    public string? HouseNumber { get; set; }
    public required string ZipCode { get; set; }
    public required string City { get; set; }
    /// <summary>ISO 3166-1 alpha-2 code resolved from the billing address country.</summary>
    public required string CountryCode { get; set; }
    public string? VatId { get; set; }
}
