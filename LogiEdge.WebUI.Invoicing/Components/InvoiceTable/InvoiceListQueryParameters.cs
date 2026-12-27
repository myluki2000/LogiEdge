using System.Globalization;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using Microsoft.Extensions.Primitives;

namespace LogiEdge.WebUI.Invoicing.Components.InvoiceTable;

/// <summary>
/// Maps the /invoices URL query parameters to/from <see cref="InvoiceListQuery"/> — the URL is the
/// source of truth for all list state (same pattern as the Warehouse items page). The repeatable,
/// order-significant col= parameters carry the visible column configuration.
/// </summary>
public static class InvoiceListQueryParameters
{
    public static InvoiceListQuery FromQuery(Dictionary<string, StringValues> query) => new()
    {
        Search = NullIfBlank(First(query, "q")),
        Statuses = ParseEnumList<InvoiceStatus>(query, "status"),
        Kinds = ParseEnumList<InvoiceKind>(query, "kind"),
        CustomerIds = ParseGuidList(query, "customer"),
        DateFrom = ParseDate(query, "from"),
        DateTo = ParseDate(query, "to"),
        DateBasis = string.Equals(First(query, "dateBy"), "created", StringComparison.OrdinalIgnoreCase)
            ? InvoiceListDateBasis.Created
            : InvoiceListDateBasis.Issued,
        SortBy = ParseSortField(First(query, "sort")) ?? InvoiceListSortField.Created,
        SortDescending = !string.Equals(First(query, "order"), "asc", StringComparison.OrdinalIgnoreCase),
        Page = ParsePositiveInt(query, "page", 1),
        PageSize = ParsePositiveInt(query, "size", 25),
    };

    public static Dictionary<string, StringValues> ToQueryParameters(InvoiceListQuery query, IReadOnlyList<string> visibleColumns)
    {
        Dictionary<string, StringValues> result = [];

        if (!string.IsNullOrEmpty(query.Search))
            result["q"] = query.Search;
        if (query.Statuses is { Count: > 0 })
            result["status"] = string.Join(',', query.Statuses);
        if (query.Kinds is { Count: > 0 })
            result["kind"] = string.Join(',', query.Kinds);
        if (query.CustomerIds is { Count: > 0 })
            result["customer"] = string.Join(',', query.CustomerIds);
        if (query.DateFrom is { } from)
            result["from"] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (query.DateTo is { } to)
            result["to"] = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (query.DateBasis != InvoiceListDateBasis.Issued)
            result["dateBy"] = "created";

        result["sort"] = ToUrlName(query.SortBy);
        result["order"] = query.SortDescending ? "desc" : "asc";
        if (query.Page > 1)
            result["page"] = query.Page.ToString(CultureInfo.InvariantCulture);
        if (query.PageSize != 25)
            result["size"] = query.PageSize.ToString(CultureInfo.InvariantCulture);
        if (visibleColumns.Count > 0)
            result["col"] = new StringValues([.. visibleColumns]);

        return result;
    }

    /// <summary>Visible column ids from the repeatable col= parameters; null when none are present (stored preferences apply then).</summary>
    public static IReadOnlyList<string>? ColumnsFromQuery(Dictionary<string, StringValues> query)
    {
        if (!query.TryGetValue("col", out StringValues values) || values.Count == 0)
            return null;

        List<string> columns = [.. values
            .SelectMany(v => v.Split(','))
            .Select(v => v.Trim())
            .Where(v => v.Length > 0 && InvoiceTableColumns.Find(v) is not null)];

        return columns.Count > 0 ? columns : null;
    }

    /// <summary>True when any filter/search/date state deviates from "show everything".</summary>
    public static bool HasActiveFilters(InvoiceListQuery query) =>
        !string.IsNullOrEmpty(query.Search)
        || query.Statuses is { Count: > 0 }
        || query.Kinds is { Count: > 0 }
        || query.CustomerIds is { Count: > 0 }
        || query.DateFrom is not null
        || query.DateTo is not null;

    /// <summary>Clears all filters/search/date state (sort, paging and page size are kept) and jumps back to page 1.</summary>
    public static InvoiceListQuery WithFiltersCleared(InvoiceListQuery query) => query with
    {
        Search = null,
        Statuses = null,
        Kinds = null,
        CustomerIds = null,
        DateFrom = null,
        DateTo = null,
        DateBasis = InvoiceListDateBasis.Issued,
        Page = 1,
    };

    /// <summary>URL name of a sort field: the enum name with a lowercase first letter (e.g. GrandTotal → "grandTotal").</summary>
    public static string ToUrlName(InvoiceListSortField field)
    {
        string name = field.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static InvoiceListSortField? ParseSortField(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        // explicit loop: FirstOrDefault over a value-type sequence would yield the 0 enum member, not null
        foreach (InvoiceListSortField field in Enum.GetValues<InvoiceListSortField>())
        {
            if (string.Equals(ToUrlName(field), name, StringComparison.OrdinalIgnoreCase))
                return field;
        }

        return null;
    }

    private static string? First(Dictionary<string, StringValues> query, string key) =>
        query.TryGetValue(key, out StringValues values) ? values.FirstOrDefault() : null;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static List<T>? ParseEnumList<T>(Dictionary<string, StringValues> query, string key)
        where T : struct, Enum
    {
        string? raw = First(query, key);
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        List<T> values = [];
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<T>(part, ignoreCase: true, out T value) && !values.Contains(value))
                values.Add(value);
        }

        return values.Count > 0 ? values : null;
    }

    private static List<Guid>? ParseGuidList(Dictionary<string, StringValues> query, string key)
    {
        string? raw = First(query, key);
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        List<Guid> values = [];
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out Guid value) && !values.Contains(value))
                values.Add(value);
        }

        return values.Count > 0 ? values : null;
    }

    private static DateOnly? ParseDate(Dictionary<string, StringValues> query, string key) =>
        DateOnly.TryParse(First(query, key), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date
            : null;

    private static int ParsePositiveInt(Dictionary<string, StringValues> query, string key, int fallback) =>
        int.TryParse(First(query, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
            ? value
            : fallback;
}
