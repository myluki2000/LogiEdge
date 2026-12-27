using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceListQueryTests : IAsyncLifetime
{
    private readonly ServiceTestDatabase db = new();
    private InvoiceService invoices = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        InvoiceSettingsService settings = new(db.Invoicing);
        LogiEdge.CustomerService.Services.CustomerManagementService customers = new(db.Customers);
        invoices = new InvoiceService(db.Invoicing, settings, customers);

        await settings.UpdateAsync(new InvoiceSettingsDto
        {
            SellerName = "LogiEdge GmbH",
            SellerStreet = "Industriestraße",
            SellerHouseNumber = "7",
            SellerZipCode = "52070",
            SellerCity = "Aachen",
            SellerCountryCode = "DE",
            SellerVatId = "DE987654321",
            SellerIban = "DE02120300000000202051",
        });
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task ListAsync_Search_CaseInsensitiveContainsAcrossNumberTitleBuyerOrderReference()
    {
        Guid byNumber = await CreateDraftAsync("Käufer GmbH");
        await PatchAsync(byNumber, i => i.Number = "RE-2026-0042");
        Guid byTitle = await CreateDraftAsync("Anders GmbH");
        await PatchAsync(byTitle, i => i.Title = "Sonderprojekt Alpha");
        Guid byBuyer = await CreateDraftAsync("Baumeister & Söhne");
        Guid byOrderReference = await CreateDraftAsync("Zweiter Käufer", orderReference: "BS-4711");

        Assert.Equal([byNumber], (await invoices.ListAsync(new InvoiceListQuery { Search = "re-2026" })).Items.Select(i => i.Id));
        Assert.Equal([byTitle], (await invoices.ListAsync(new InvoiceListQuery { Search = "SONDERPROJEKT" })).Items.Select(i => i.Id));
        Assert.Equal([byBuyer], (await invoices.ListAsync(new InvoiceListQuery { Search = "baumeister" })).Items.Select(i => i.Id));
        Assert.Equal([byOrderReference], (await invoices.ListAsync(new InvoiceListQuery { Search = "bs-47" })).Items.Select(i => i.Id));

        InvoiceListResultDto noMatch = await invoices.ListAsync(new InvoiceListQuery { Search = "gibt-es-nicht" });
        Assert.Empty(noMatch.Items);
        Assert.Equal(0, noMatch.TotalCount);
    }

    [Fact]
    public async Task ListAsync_Search_NullOrWhitespace_SkipsFilter()
    {
        await CreateDraftAsync();
        await CreateDraftAsync("Zweiter");

        Assert.Equal(2, (await invoices.ListAsync(new InvoiceListQuery())).Items.Count);
        Assert.Equal(2, (await invoices.ListAsync(new InvoiceListQuery { Search = null })).Items.Count);
        Assert.Equal(2, (await invoices.ListAsync(new InvoiceListQuery { Search = "   " })).Items.Count);
    }

    [Fact]
    public async Task ListAsync_Search_PatternWildcardsInInput_BehaveAsWildcards()
    {
        Guid plain = await CreateDraftAsync();
        await PatchAsync(plain, i => i.Number = "RE-100%");
        await CreateDraftAsync("Anderer");

        // The Npgsql provider translates ILIKE with ESCAPE '', so % and _ in the search input act
        // as SQL pattern wildcards (documented provider behavior, no literal escaping).
        Assert.Equal(2, (await invoices.ListAsync(new InvoiceListQuery { Search = "%" })).Items.Count);
        Assert.Equal([plain], (await invoices.ListAsync(new InvoiceListQuery { Search = "RE-100%" })).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_StatusFilter_AnyOf()
    {
        Guid draft = await CreateDraftAsync("Käufer Draft");
        Guid issued = await CreateDraftAsync("Käufer Ausgestellt");
        await PatchAsync(issued, i =>
        {
            i.Status = InvoiceStatus.Issued;
            i.Number = "RE-2026-0001";
            i.IssuedAtUtc = UtcOfLocal(2026, 6, 15, 12, 0);
        });

        InvoiceListResultDto onlyIssued = await invoices.ListAsync(new InvoiceListQuery { Statuses = [InvoiceStatus.Issued] });
        Assert.Equal([issued], onlyIssued.Items.Select(i => i.Id));

        InvoiceListResultDto both = await invoices.ListAsync(new InvoiceListQuery { Statuses = [InvoiceStatus.Draft, InvoiceStatus.Issued] });
        Assert.Equal(2, both.Items.Count);

        InvoiceListResultDto onlyDraft = await invoices.ListAsync(new InvoiceListQuery { Statuses = [InvoiceStatus.Draft] });
        Assert.Equal([draft], onlyDraft.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_KindFilter_AnyOf()
    {
        Guid creditNote = await CreateDraftAsync("Käufer Gutschrift");
        await PatchAsync(creditNote, i => i.Kind = InvoiceKind.CreditNote);
        Guid correction = await CreateDraftAsync("Käufer Korrektur");
        await PatchAsync(correction, i => i.Kind = InvoiceKind.Correction);
        Guid regular = await CreateDraftAsync("Käufer Rechnung");

        InvoiceListResultDto onlyCreditNotes = await invoices.ListAsync(new InvoiceListQuery { Kinds = [InvoiceKind.CreditNote] });
        Assert.Equal([creditNote], onlyCreditNotes.Items.Select(i => i.Id));

        InvoiceListResultDto creditNotesAndCorrections = await invoices.ListAsync(new InvoiceListQuery { Kinds = [InvoiceKind.CreditNote, InvoiceKind.Correction] });
        Assert.Equal(2, creditNotesAndCorrections.Items.Count);
        Assert.DoesNotContain(regular, creditNotesAndCorrections.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_CustomerFilter_AnyOfExcludesAdHocInvoices()
    {
        Guid firstCustomer = Guid.NewGuid();
        Guid secondCustomer = Guid.NewGuid();
        Guid first = await CreateDraftAsync("Käufer Eins");
        await PatchAsync(first, i => i.CustomerId = firstCustomer);
        Guid second = await CreateDraftAsync("Käufer Zwei");
        await PatchAsync(second, i => i.CustomerId = secondCustomer);
        Guid adHoc = await CreateDraftAsync("Ad-hoc AG");

        InvoiceListResultDto oneCustomer = await invoices.ListAsync(new InvoiceListQuery { CustomerIds = [firstCustomer] });
        Assert.Equal([first], oneCustomer.Items.Select(i => i.Id));

        InvoiceListResultDto bothCustomers = await invoices.ListAsync(new InvoiceListQuery { CustomerIds = [firstCustomer, secondCustomer] });
        Assert.Equal(2, bothCustomers.Items.Count);
        Assert.DoesNotContain(adHoc, bothCustomers.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_DateRange_CreatedBasis_InclusiveLocalCalendarDayBounds()
    {
        // Bounds are the server's local calendar days converted to UTC: local 2026-06-14 23:00
        // (Berlin = UTC+2 in June) is 2026-06-14 21:00 UTC — outside a range starting 2026-06-15;
        // local midnight 2026-06-15 and local 2026-06-15 23:59 are inside; local 2026-06-16
        // 00:00 (the exclusive upper bound) is outside.
        Guid beforeRange = await CreateDraftAsync("Vorher");
        await PatchAsync(beforeRange, i => i.CreatedAtUtc = UtcOfLocal(2026, 6, 14, 23, 0));
        Guid firstDay = await CreateDraftAsync("Erster Tag");
        await PatchAsync(firstDay, i => i.CreatedAtUtc = UtcOfLocal(2026, 6, 15, 0, 0));
        Guid lastDay = await CreateDraftAsync("Letzter Tag");
        await PatchAsync(lastDay, i => i.CreatedAtUtc = UtcOfLocal(2026, 6, 15, 23, 59));
        Guid afterRange = await CreateDraftAsync("Nachher");
        await PatchAsync(afterRange, i => i.CreatedAtUtc = UtcOfLocal(2026, 6, 16, 0, 0));

        InvoiceListResultDto result = await invoices.ListAsync(new InvoiceListQuery
        {
            DateBasis = InvoiceListDateBasis.Created,
            DateFrom = new DateOnly(2026, 6, 15),
            DateTo = new DateOnly(2026, 6, 15),
        });

        Assert.Equal(2, result.TotalCount);
        Assert.Contains(firstDay, result.Items.Select(i => i.Id));
        Assert.Contains(lastDay, result.Items.Select(i => i.Id));
        Assert.DoesNotContain(beforeRange, result.Items.Select(i => i.Id));
        Assert.DoesNotContain(afterRange, result.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_DateRange_IssuedBasis_ExcludesDraftsWithoutIssueDate()
    {
        Guid draft = await CreateDraftAsync("Entwurf");
        Guid issuedInRange = await CreateDraftAsync("Ausgestellt");
        await PatchAsync(issuedInRange, i =>
        {
            i.Status = InvoiceStatus.Issued;
            i.Number = "RE-2026-0001";
            i.IssuedAtUtc = UtcOfLocal(2026, 6, 15, 12, 0);
        });
        Guid issuedOutOfRange = await CreateDraftAsync("Später ausgestellt");
        await PatchAsync(issuedOutOfRange, i =>
        {
            i.Status = InvoiceStatus.Issued;
            i.Number = "RE-2026-0002";
            i.IssuedAtUtc = UtcOfLocal(2026, 7, 2, 12, 0);
        });

        InvoiceListResultDto result = await invoices.ListAsync(new InvoiceListQuery
        {
            DateBasis = InvoiceListDateBasis.Issued,
            DateFrom = new DateOnly(2026, 6, 1),
            DateTo = new DateOnly(2026, 6, 30),
        });

        Assert.Equal(1, result.TotalCount);
        Assert.Equal([issuedInRange], result.Items.Select(i => i.Id));
        Assert.DoesNotContain(draft, result.Items.Select(i => i.Id));
        Assert.DoesNotContain(issuedOutOfRange, result.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_DateRange_OpenEndedBounds_OnlyOneSideSet()
    {
        Guid old = await CreateDraftAsync("Alt");
        await PatchAsync(old, i => i.CreatedAtUtc = UtcOfLocal(2020, 1, 1, 8, 0));
        Guid recent = await CreateDraftAsync("Neu");
        await PatchAsync(recent, i => i.CreatedAtUtc = UtcOfLocal(2026, 12, 1, 8, 0));

        InvoiceListResultDto fromOnly = await invoices.ListAsync(new InvoiceListQuery
        {
            DateBasis = InvoiceListDateBasis.Created,
            DateFrom = new DateOnly(2026, 1, 1),
        });
        Assert.Equal([recent], fromOnly.Items.Select(i => i.Id));

        InvoiceListResultDto toOnly = await invoices.ListAsync(new InvoiceListQuery
        {
            DateBasis = InvoiceListDateBasis.Created,
            DateTo = new DateOnly(2020, 12, 31),
        });
        Assert.Equal([old], toOnly.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_Sort_GrandTotal_HonorsDirectionWithCreatedAtDescendingTiebreaker()
    {
        DateTime baseTime = UtcOfLocal(2026, 6, 15, 12, 0);
        Guid olderTied = await CreateDraftAsync("Älter gleich");
        await PatchAsync(olderTied, i => { i.GrandTotalAmount = 100m; i.CreatedAtUtc = baseTime; });
        Guid newerTied = await CreateDraftAsync("Neuer gleich");
        await PatchAsync(newerTied, i => { i.GrandTotalAmount = 100m; i.CreatedAtUtc = baseTime.AddMinutes(5); });
        Guid bigger = await CreateDraftAsync("Größer");
        await PatchAsync(bigger, i => { i.GrandTotalAmount = 250m; i.CreatedAtUtc = baseTime.AddMinutes(10); });

        InvoiceListResultDto ascending = await invoices.ListAsync(new InvoiceListQuery
        {
            SortBy = InvoiceListSortField.GrandTotal,
            SortDescending = false,
        });
        // The two 100€ invoices tie on the sort key and fall back to the CreatedAtUtc-desc
        // tiebreaker: newerTied before olderTied.
        Assert.Equal([newerTied, olderTied, bigger], ascending.Items.Select(i => i.Id));

        InvoiceListResultDto descending = await invoices.ListAsync(new InvoiceListQuery
        {
            SortBy = InvoiceListSortField.GrandTotal,
            SortDescending = true,
        });
        Assert.Equal([bigger, newerTied, olderTied], descending.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_Sort_MapsAllFields()
    {
        DateTime baseTime = UtcOfLocal(2026, 6, 15, 12, 0);
        // a: later number, later buyer alphabetically, CreditNote, earlier due date, has issue date.
        Guid a = await CreateDraftAsync("Zeta GmbH");
        await PatchAsync(a, i =>
        {
            i.Number = "RE-2026-0003";
            i.Kind = InvoiceKind.CreditNote;
            i.Status = InvoiceStatus.Issued;
            i.DueDate = new DateOnly(2026, 6, 20);
            i.IssuedAtUtc = baseTime.AddMinutes(10);
            i.CreatedAtUtc = baseTime;
        });
        // b: earlier number/buyer, Invoice, later due date, no issue date (draft).
        Guid b = await CreateDraftAsync("Alpha GmbH");
        await PatchAsync(b, i =>
        {
            i.Number = "RE-2026-0001";
            i.Kind = InvoiceKind.Invoice;
            i.Status = InvoiceStatus.Draft;
            i.DueDate = new DateOnly(2026, 7, 1);
            i.CreatedAtUtc = baseTime.AddMinutes(5);
        });

        // Enum-backed sorts compare underlying values: Invoice(0) < CreditNote(1).
        Assert.Equal([b, a], await IdsOf(InvoiceListSortField.Number, descending: false));
        Assert.Equal([b, a], await IdsOf(InvoiceListSortField.Buyer, descending: false)); // "Alpha GmbH" < "Zeta GmbH"
        Assert.Equal([b, a], await IdsOf(InvoiceListSortField.Kind, descending: false));
        Assert.Equal([a, b], await IdsOf(InvoiceListSortField.DueDate, descending: false)); // 2026-06-20 < 2026-07-01
        // Postgres ASC sorts NULLs last: b (draft, null issue date) comes after a.
        Assert.Equal([a, b], await IdsOf(InvoiceListSortField.Issued, descending: false));
        Assert.Equal([b, a], await IdsOf(InvoiceListSortField.Status, descending: false)); // Draft(0) < Issued(1)

        async Task<List<Guid>> IdsOf(InvoiceListSortField field, bool descending) =>
            (await invoices.ListAsync(new InvoiceListQuery { SortBy = field, SortDescending = descending }))
                .Items.Select(i => i.Id).ToList();
    }

    [Fact]
    public async Task ListAsync_DefaultSort_CreatedDescending()
    {
        DateTime baseTime = UtcOfLocal(2026, 6, 15, 12, 0);
        Guid older = await CreateDraftAsync("Älter");
        await PatchAsync(older, i => i.CreatedAtUtc = baseTime);
        Guid newer = await CreateDraftAsync("Neuer");
        await PatchAsync(newer, i => i.CreatedAtUtc = baseTime.AddMinutes(5));

        InvoiceListResultDto result = await invoices.ListAsync(new InvoiceListQuery());
        Assert.Equal([newer, older], result.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_Paging_ReturnsPageSliceWithTotalCountAndClampedPaging()
    {
        List<Guid> ids = [];
        for (int n = 0; n < 7; n++)
        {
            Guid id = await CreateDraftAsync($"Käufer {n}");
            await PatchAsync(id, i => i.CreatedAtUtc = UtcOfLocal(2026, 6, 1, 0, 0).AddMinutes(n));
            ids.Add(id);
        }
        // Default sort is CreatedAtUtc desc → ids in reverse creation order.
        List<Guid> expected = ids.AsEnumerable().Reverse().ToList();

        InvoiceListResultDto page1 = await invoices.ListAsync(new InvoiceListQuery { Page = 1, PageSize = 3 });
        Assert.Equal(7, page1.TotalCount);
        Assert.Equal(1, page1.Page);
        Assert.Equal(3, page1.PageSize);
        Assert.Equal(expected.Take(3), page1.Items.Select(i => i.Id));

        InvoiceListResultDto page3 = await invoices.ListAsync(new InvoiceListQuery { Page = 3, PageSize = 3 });
        Assert.Equal(expected.Skip(6), page3.Items.Select(i => i.Id));

        InvoiceListResultDto beyondEnd = await invoices.ListAsync(new InvoiceListQuery { Page = 99, PageSize = 3 });
        Assert.Empty(beyondEnd.Items);
        Assert.Equal(7, beyondEnd.TotalCount);

        // Clamping: Page < 1 → 1; PageSize > 200 → 200.
        InvoiceListResultDto clamped = await invoices.ListAsync(new InvoiceListQuery { Page = 0, PageSize = 500 });
        Assert.Equal(1, clamped.Page);
        Assert.Equal(200, clamped.PageSize);
        Assert.Equal(expected, clamped.Items.Select(i => i.Id));

        InvoiceListResultDto smallPage = await invoices.ListAsync(new InvoiceListQuery { Page = -4, PageSize = 0 });
        Assert.Equal(1, smallPage.Page);
        Assert.Equal(1, smallPage.PageSize);
        Assert.Equal([expected[0]], smallPage.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ListAsync_CombinedFilters_AndCorrectionBackLinksOnPageSlice()
    {
        Invoice original = await invoices.CreateCorrectionAsync(await CreateIssuedInvoiceAsync());
        await PatchAsync(original.Id, i =>
        {
            i.Status = InvoiceStatus.Issued;
            i.Number = "GS-2026-0001";
            i.IssuedAtUtc = UtcOfLocal(2026, 6, 20, 12, 0);
        });
        await CreateDraftAsync("Draft am Rand");

        InvoiceListResultDto result = await invoices.ListAsync(new InvoiceListQuery
        {
            Statuses = [InvoiceStatus.Issued],
            DateBasis = InvoiceListDateBasis.Issued,
            DateFrom = new DateOnly(2026, 6, 1),
            DateTo = new DateOnly(2026, 6, 30),
            SortBy = InvoiceListSortField.Number,
            SortDescending = false,
        });

        Assert.Equal(2, result.TotalCount);
        InvoiceListEntryDto listed = result.Items.Single(i => i.Number == "RE-2026-0001");
        InvoiceCorrectionRefDto backLink = Assert.Single(listed.Corrections);
        Assert.Equal(original.Id, backLink.Id);
        Assert.Equal("GS-2026-0001", backLink.Number);
    }

    [Fact]
    public async Task ListAsync_ReturnsDueOrderAndPerformanceFields()
    {
        Guid id = await CreateDraftAsync("Käufer Vollständig", orderReference: "BS-9999");
        await PatchAsync(id, i =>
        {
            i.DueDate = new DateOnly(2026, 7, 15);
            i.PerformanceDate = new DateOnly(2026, 6, 30);
        });

        InvoiceListEntryDto entry = Assert.Single((await invoices.ListAsync(new InvoiceListQuery())).Items);
        Assert.Equal(new DateOnly(2026, 7, 15), entry.DueDate);
        Assert.Equal(new DateOnly(2026, 6, 30), entry.PerformanceDate);
        Assert.Equal("BS-9999", entry.OrderReference);
    }

    private async Task<Guid> CreateIssuedInvoiceAsync()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        await PatchAsync(created.Id, i =>
        {
            i.Status = InvoiceStatus.Issued;
            i.Number = "RE-2026-0001";
            i.IssuedAtUtc = UtcOfLocal(2026, 6, 15, 12, 0);
        });
        return created.Id;
    }

    private async Task<Guid> CreateDraftAsync(string buyerName = "Käufer GmbH", string? orderReference = null)
    {
        CreateInvoiceRequest request = AdHocRequest();
        request.BuyerName = buyerName;
        request.OrderReference = orderReference;
        InvoiceDto created = await invoices.CreateAsync(request);
        return created.Id;
    }

    private async Task PatchAsync(Guid invoiceId, Action<Invoice> patch)
    {
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking().FirstAsync(i => i.Id == invoiceId);
        patch(invoice);
        await ctx.SaveChangesAsync();
    }

    private static CreateInvoiceRequest AdHocRequest() => new()
    {
        BuyerName = "Käufer GmbH",
        BuyerStreet = "Musterweg",
        BuyerHouseNumber = "1",
        BuyerZipCode = "50667",
        BuyerCity = "Köln",
        BuyerCountryCode = "DE",
    };

    /// <summary>UTC timestamp of a server-local wall-clock time (mirrors the list query's local-date conversion).</summary>
    private static DateTime UtcOfLocal(int year, int month, int day, int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(new DateTime(year, month, day, hour, minute, 0), DateTimeKind.Unspecified),
            TimeZoneInfo.Local);
}
