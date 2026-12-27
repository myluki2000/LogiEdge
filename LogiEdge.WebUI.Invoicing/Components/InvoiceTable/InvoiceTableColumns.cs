using LogiEdge.Service.Invoicing.Dto;

namespace LogiEdge.WebUI.Invoicing.Components.InvoiceTable;

/// <summary>One displayable column of the invoice list table.</summary>
public sealed record InvoiceTableColumnDef
{
    /// <summary>Stable column id; matches the ids persisted in the backend's InvoiceTablePreferences.Columns.</summary>
    public required string Id { get; init; }

    /// <summary>InvoicingUi resource key for the column header.</summary>
    public required string HeaderKey { get; init; }

    /// <summary>Sort field applied when the user clicks this column's header sort button; null = not sortable.</summary>
    public InvoiceListSortField? SortField { get; init; }
}

/// <summary>
/// Catalog of the invoice list's displayable columns. Column ids are the persisted contract with
/// InvoiceTablePreferences; display order comes from the col= URL parameters / stored preferences.
/// </summary>
public static class InvoiceTableColumns
{
    public static IReadOnlyList<InvoiceTableColumnDef> All { get; } =
    [
        new() { Id = "number", HeaderKey = "NumberColumnHeader", SortField = InvoiceListSortField.Number },
        new() { Id = "title", HeaderKey = "TitleColumnHeader" },
        new() { Id = "buyer", HeaderKey = "BuyerLabel", SortField = InvoiceListSortField.Buyer },
        new() { Id = "kind", HeaderKey = "KindColumnHeader", SortField = InvoiceListSortField.Kind },
        new() { Id = "status", HeaderKey = "StatusColumnHeader", SortField = InvoiceListSortField.Status },
        new() { Id = "grandTotal", HeaderKey = "GrandTotalLabel", SortField = InvoiceListSortField.GrandTotal },
        new() { Id = "created", HeaderKey = "CreatedColumnHeader", SortField = InvoiceListSortField.Created },
        new() { Id = "issued", HeaderKey = "IssuedColumnHeader", SortField = InvoiceListSortField.Issued },
        new() { Id = "dueDate", HeaderKey = "DueDateColumnHeader", SortField = InvoiceListSortField.DueDate },
        new() { Id = "orderRef", HeaderKey = "OrderReferenceLabel" },
        new() { Id = "currency", HeaderKey = "CurrencyLabel" },
    ];

    /// <summary>Fallback column set used when neither col= URL parameters nor stored preferences exist.</summary>
    public static IReadOnlyList<string> DefaultVisible { get; } =
        ["number", "status", "buyer", "kind", "grandTotal", "created"];

    public static InvoiceTableColumnDef? Find(string id) => All.FirstOrDefault(c => c.Id == id);
}
