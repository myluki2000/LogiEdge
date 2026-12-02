namespace LogiEdge.Service.Invoicing.Dto;

/// <summary>
/// Preview for merging draft invoices (fetched on merge click, not carried by the list DTO):
/// per-source document-level adjustments and whether all sources agree on them (multiset equality
/// of type/value/VAT rate/reason). When AllDocumentAdjustmentsEqual is false the UI shows a conflict
/// modal with the rows below; the checked row ids are passed to MergeDraftsAsync as kept ids.
/// </summary>
public class MergeInvoicesPreviewDto
{
    public bool AllDocumentAdjustmentsEqual { get; set; }
    public List<MergeSourcePreviewDto> Sources { get; set; } = [];
}

public class MergeSourcePreviewDto
{
    public Guid InvoiceId { get; set; }

    /// <summary>Display label: the number if present, else "Draft (yyyy-MM-dd) — BuyerName".</summary>
    public string Label { get; set; } = "";

    /// <summary>Document-level adjustments of this source (LineId is null).</summary>
    public List<InvoiceAdjustmentDto> DocumentAdjustments { get; set; } = [];
}
