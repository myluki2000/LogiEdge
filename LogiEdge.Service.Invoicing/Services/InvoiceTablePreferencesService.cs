using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Per-user display preferences for the invoice overview table (visible columns, column order,
/// page size), one row per user. The caller (UI layer) resolves and passes the user id — services
/// never touch the AuthenticationStateProvider (CustomerFavoritesService pattern). Column ids are
/// stored verbatim; no validation beyond non-null.
/// </summary>
public class InvoiceTablePreferencesService(IDbContextFactory<InvoicingDbContext> dbContextFactory)
{
    /// <summary>Returns the user's stored preferences, or null when nothing has been saved yet.</summary>
    public async Task<InvoiceTablePreferences?> GetAsync(string userId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userId);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync(ct);
        return await db.InvoiceTablePreferences.FirstOrDefaultAsync(p => p.UserId == userId, ct);
    }

    /// <summary>
    /// Upserts the user's preferences: updates the existing row when present, inserts a new one
    /// otherwise. <paramref name="columns"/> is the ordered visible column list, joined with commas.
    /// </summary>
    public async Task SaveAsync(string userId, IReadOnlyList<string> columns, int pageSize, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(columns);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync(ct);
        // AsTracking: the context defaults to NoTracking, and the upsert below updates in place.
        InvoiceTablePreferences? existing = await db.InvoiceTablePreferences.AsTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (existing is null)
        {
            db.InvoiceTablePreferences.Add(new InvoiceTablePreferences
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Columns = string.Join(",", columns),
                PageSize = pageSize,
                UpdatedAtUtc = DateTime.UtcNow,
            });
        }
        else
        {
            existing.Columns = string.Join(",", columns);
            existing.PageSize = pageSize;
            existing.UpdatedAtUtc = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}
