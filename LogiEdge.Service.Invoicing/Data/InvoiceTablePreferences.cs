using System.ComponentModel.DataAnnotations;

namespace LogiEdge.Service.Invoicing.Data;

/// <summary>
/// Per-user display preferences for the invoice overview table (visible columns, column order,
/// page size). UserId has no foreign key because Identity lives in a separate database (same
/// convention as CustomerFavorite in LogiEdge.CustomerService); the unique index on UserId is
/// configured in InvoicingDbContext.
/// </summary>
public class InvoiceTablePreferences
{
    [Key] public Guid Id { get; set; }

    /// <summary>The user this preference row belongs to; no FK (Identity lives in a separate database), guarded by the unique index.</summary>
    public string UserId { get; set; } = null!;

    /// <summary>Comma-separated ordered column ids as sent by the UI (e.g. "number,status,buyer"); stored verbatim.</summary>
    public string Columns { get; set; } = string.Empty;

    /// <summary>The user's preferred page size for the overview list.</summary>
    public int PageSize { get; set; } = 25;

    /// <summary>UTC timestamp of the last save.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
