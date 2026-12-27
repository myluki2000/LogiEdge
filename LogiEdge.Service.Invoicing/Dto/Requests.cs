using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Dto;

// =============================================================================
// Request DTOs for the invoicing services (see Services/**). Response shapes live
// in InvoiceDto.cs / BuildingBlockDtos.cs / InvoiceSettingsDto.cs.
// =============================================================================

public class CreateInvoiceRequest
{
    public InvoiceKind Kind { get; set; } = InvoiceKind.Invoice;

    /// <summary>Known customer to prefill the buyer snapshot from (incl. VatId + resolved country). Null = ad-hoc buyer using the fields below.</summary>
    public Guid? CustomerId { get; set; }

    public string? OrderReference { get; set; }

    /// <summary>For credit notes and corrections: the original invoice number (BT-25).</summary>
    public string? OriginalInvoiceNumber { get; set; }

    /// <summary>For corrections: issue date of the referenced original invoice (BT-26); emitted when set.</summary>
    public DateOnly? PrecedingInvoiceIssueDate { get; set; }

    /// <summary>For corrections: reason for the correction (required at issue); emitted as an IncludedNote with SubjectCode AAI.</summary>
    public string? CorrectionReason { get; set; }

    // --- Ad-hoc buyer fields (only used when CustomerId is null) -------------

    public string? BuyerName { get; set; }
    public string? BuyerStreet { get; set; }
    public string? BuyerHouseNumber { get; set; }
    public string? BuyerZipCode { get; set; }
    public string? BuyerCity { get; set; }
    /// <summary>ISO 3166-1 alpha-2 code.</summary>
    public string? BuyerCountryCode { get; set; }
    public string? BuyerVatId { get; set; }
}

public class UpdateInvoiceRequest
{
    // --- Buyer snapshot (replaced wholesale) ---------------------------------

    public required string BuyerName { get; set; }
    public required string BuyerStreet { get; set; }
    public string? BuyerHouseNumber { get; set; }
    public required string BuyerZipCode { get; set; }
    public required string BuyerCity { get; set; }
    public required string BuyerCountryCode { get; set; }
    public string? BuyerVatId { get; set; }

    // --- Terms & notes --------------------------------------------------------

    public string? OrderReference { get; set; }
    public string? OriginalInvoiceNumber { get; set; }
    /// <summary>For corrections: issue date of the referenced original invoice (BT-26); emitted when set.</summary>
    public DateOnly? PrecedingInvoiceIssueDate { get; set; }
    /// <summary>For corrections: reason for the correction (required at issue); emitted as an IncludedNote with SubjectCode AAI.</summary>
    public string? CorrectionReason { get; set; }
    /// <summary>Free-text VAT exemption reasons (BT-120, max 100 chars each), one per used category E/AE/G/K; replaces the stored set wholesale.</summary>
    public List<InvoiceExemptionReasonValueDto> ExemptionReasons { get; set; } = [];
    /// <summary>Delivery/performance date (Leistungsdatum); optional on drafts, required before issuing — emitted as the actual delivery date (BT-72).</summary>
    public DateOnly? PerformanceDate { get; set; }
    public string? Notes { get; set; }
    public string? PaymentTermsText { get; set; }
    /// <summary>Payment target in days (0..999 when set; null clears the due date).</summary>
    public int? PaymentTermsDays { get; set; }
    public string? PaymentMeansCode { get; set; }
    public decimal PrepaidAmount { get; set; }

    // --- Lines & adjustments (replaced wholesale; positions renumbered 1..n) --

    public List<InvoiceLineUpdateDto> Lines { get; set; } = [];
    public List<AdjustmentValueDto> DocumentAdjustments { get; set; } = [];
}

public class InvoiceExemptionReasonValueDto
{
    public VatCategory VatCategory { get; set; }
    public required string Reason { get; set; }
}

public class InvoiceLineUpdateDto
{
    /// <summary>Stable line key supplied by the editor: existing invoice lines are updated in place, unknown ids are created with this id.</summary>
    public required Guid Id { get; set; }

    public required string Description { get; set; }
    public string? Detail { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string UnitCode { get; set; } = "H87";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    public VatCategory VatCategory { get; set; } = VatCategory.Standard;

    /// <summary>Optional line-level performance date (Leistungsdatum); emitted as Factur-X BT-X-85 when set.</summary>
    public DateOnly? PerformanceDate { get; set; }

    /// <summary>Provenance pointer when the line was inserted from a building block (preserved on round-trip).</summary>
    public Guid? BuildingBlockPositionId { get; set; }

    /// <summary>Line-level adjustments of this line.</summary>
    public List<AdjustmentValueDto> Adjustments { get; set; } = [];
}

/// <summary>Values for one trade allowance/charge. Amount and Percent are signed (positive = charge, negative = allowance); exactly one must be set.</summary>
public class AdjustmentValueDto
{
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public required string Reason { get; set; }

    /// <summary>Document-level absolute amounts only: VAT rate of the category the adjustment is attributed to.</summary>
    public decimal? VatRate { get; set; }
}

/// <summary>Light list entry for invoice overview views (no lines/adjustments).</summary>
public class InvoiceListEntryDto
{
    public Guid Id { get; set; }
    public InvoiceKind Kind { get; set; }
    public InvoiceStatus Status { get; set; }
    public string? Number { get; set; }
    public string Title { get; set; } = string.Empty;
    /// <summary>Known customer the invoice was created from (null for ad-hoc buyers); used by the list's customer filter.</summary>
    public Guid? CustomerId { get; set; }
    public DateTime? IssuedAtUtc { get; set; }
    public required string BuyerName { get; set; }
    public string Currency { get; set; } = "EUR";
    public decimal? GrandTotalAmount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>Computed payment due date (BT-9); null while draft or without payment target.</summary>
    public DateOnly? DueDate { get; set; }
    /// <summary>Buyer order reference (BT-92); searchable in the overview list.</summary>
    public string? OrderReference { get; set; }
    /// <summary>Service/performance date (Leistungsdatum, BT-72).</summary>
    public DateOnly? PerformanceDate { get; set; }
    /// <summary>
    /// Issued correction invoices (384) that directly reference this invoice via BT-25
    /// (OriginalInvoiceNumber), ordered by number. Empty when nothing corrected it. Draft
    /// corrections are not included (a draft has not corrected anything yet); corrections of
    /// corrections link to the correction they correct, not further back.
    /// </summary>
    public List<InvoiceCorrectionRefDto> Corrections { get; set; } = [];
}

/// <summary>Minimal reference to a correction invoice for the overview's "corrected" back-links.</summary>
public class InvoiceCorrectionRefDto
{
    public Guid Id { get; set; }
    public required string Number { get; set; }
}

/// <summary>Outcome of a successful issue: ids for downloads and the /tmp/{guid} preview.</summary>
public class InvoiceIssueResult
{
    public Guid InvoiceId { get; set; }
    public required string Number { get; set; }
    public Guid PdfAttachmentId { get; set; }
    public Guid XmlAttachmentId { get; set; }

    /// <summary>MemoryCacheService id; the PDF is served at /tmp/{id} for preview.</summary>
    public Guid PreviewCacheId { get; set; }
}

// --- Building blocks ----------------------------------------------------------

public class BuildingBlockPositionRequest
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? Detail { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string UnitCode { get; set; } = "H87";
    public decimal NetUnitPrice { get; set; }
    public decimal VatRate { get; set; }
    public VatCategory VatCategory { get; set; } = VatCategory.Standard;

    /// <summary>null = global block, visible for every customer.</summary>
    public Guid? CustomerId { get; set; }

    public List<BuildingBlockPositionAdjustmentRequest> Adjustments { get; set; } = [];
}

public class BuildingBlockPositionAdjustmentRequest
{
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public required string Reason { get; set; }
}

public class BuildingBlockAdjustmentRequest
{
    public required string Name { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public required string Reason { get; set; }

    /// <summary>Used when inserted at document level as an absolute amount (VAT rate attribution).</summary>
    public decimal? VatRate { get; set; }

    /// <summary>null = global block, visible for every customer.</summary>
    public Guid? CustomerId { get; set; }
}
