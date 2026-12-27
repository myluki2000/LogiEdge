using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceTablePreferencesTests : IAsyncLifetime
{
    private readonly ServiceTestDatabase db = new();
    private InvoiceTablePreferencesService preferences = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        preferences = new InvoiceTablePreferencesService(db.Invoicing);
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task GetAsync_UnknownUser_ReturnsNull()
    {
        Assert.Null(await preferences.GetAsync("user-without-prefs"));
    }

    [Fact]
    public async Task SaveAsync_ThenGet_RoundTripsColumnsAndPageSize()
    {
        DateTime before = DateTime.UtcNow;
        await preferences.SaveAsync("user-1", ["number", "status", "buyer", "dueDate"], 50);

        InvoiceTablePreferences? stored = await preferences.GetAsync("user-1");
        Assert.NotNull(stored);
        Assert.Equal("user-1", stored!.UserId);
        Assert.Equal("number,status,buyer,dueDate", stored.Columns);
        Assert.Equal(50, stored.PageSize);
        Assert.InRange(stored.UpdatedAtUtc, before, DateTime.UtcNow);
    }

    [Fact]
    public async Task SaveAsync_TwiceForSameUser_UpdatesTheExistingRow()
    {
        await preferences.SaveAsync("user-1", ["number", "status"], 25);
        InvoiceTablePreferences? first = await preferences.GetAsync("user-1");

        await preferences.SaveAsync("user-1", ["grandTotal", "issued"], 100);
        InvoiceTablePreferences? second = await preferences.GetAsync("user-1");

        Assert.NotNull(second);
        Assert.Equal(first!.Id, second!.Id); // same row updated, no duplicate
        Assert.Equal("grandTotal,issued", second.Columns);
        Assert.Equal(100, second.PageSize);
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Assert.Equal(1, await ctx.InvoiceTablePreferences.CountAsync(p => p.UserId == "user-1"));
    }

    [Fact]
    public async Task SaveAsync_DifferentUsers_GetIndependentRows()
    {
        await preferences.SaveAsync("user-1", ["number"], 25);
        await preferences.SaveAsync("user-2", ["buyer", "title"], 100);

        InvoiceTablePreferences? first = await preferences.GetAsync("user-1");
        InvoiceTablePreferences? second = await preferences.GetAsync("user-2");
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first!.Id, second!.Id);
        Assert.Equal("number", first.Columns);
        Assert.Equal("buyer,title", second.Columns);
    }

    [Fact]
    public async Task SaveAsync_StoredColumnsAreVerbatim_NoColumnIdValidation()
    {
        // The service stores whatever column ids the UI sends — unknown ids are not rejected.
        await preferences.SaveAsync("user-1", ["someFutureColumn", "number"], 25);

        InvoiceTablePreferences? stored = await preferences.GetAsync("user-1");
        Assert.Equal("someFutureColumn,number", stored!.Columns);
    }

    [Fact]
    public async Task GetAsync_NullUserId_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => preferences.GetAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => preferences.SaveAsync(null!, ["number"], 25));
    }
}
