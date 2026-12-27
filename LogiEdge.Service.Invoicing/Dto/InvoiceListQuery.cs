using LogiEdge.Service.Invoicing.Data;

namespace LogiEdge.Service.Invoicing.Dto;

/// <summary>Which date column the list's date range filter applies to.</summary>
public enum InvoiceListDateBasis
{
    Created,
    Issued,
}

/// <summary>Sortable columns of the invoice list (mapped to EF expressions in InvoiceService.ListAsync).</summary>
public enum InvoiceListSortField
{
    Number,
    Buyer,
    Kind,
    Status,
    GrandTotal,
    Created,
    Issued,
    DueDate,
}

/// <summary>Server-side query for the invoice overview list (search, filters, sort, paging).</summary>
public sealed record InvoiceListQuery
{
    /// <summary>
    /// Case-insensitive contains match across Number, Title, BuyerName, OrderReference; ignored when
    /// null/whitespace. Note: the Npgsql provider translates ILIKE with ESCAPE '', so "%" and "_"
    /// in the input act as SQL pattern wildcards (no literal escaping).
    /// </summary>
    public string? Search { get; init; }
    public IReadOnlyList<InvoiceStatus>? Statuses { get; init; }
    public IReadOnlyList<InvoiceKind>? Kinds { get; init; }
    public IReadOnlyList<Guid>? CustomerIds { get; init; }
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public InvoiceListDateBasis DateBasis { get; init; } = InvoiceListDateBasis.Issued;
    public InvoiceListSortField SortBy { get; init; } = InvoiceListSortField.Created;
    public bool SortDescending { get; init; } = true;
    /// <summary>1-based page number; clamped to &gt;= 1.</summary>
    public int Page { get; init; } = 1;
    /// <summary>Page size; clamped to 1..200.</summary>
    public int PageSize { get; init; } = 25;
}

/// <summary>One page of the invoice list plus paging metadata.</summary>
public sealed record InvoiceListResultDto
{
    public List<InvoiceListEntryDto> Items { get; init; } = new();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
}
