using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceSettingsServiceTests : IAsyncLifetime
{
    private readonly ServiceTestDatabase db = new();
    private InvoiceSettingsService settings = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        settings = new InvoiceSettingsService(db.Invoicing);
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task GetAsync_EmptyDatabase_CreatesDefaultRow()
    {
        InvoiceSettingsDto dto = await settings.GetAsync();

        Assert.Equal("RE-{yyyy}-####", dto.NumberingPattern);
        Assert.Equal(0, dto.Sequence);
        Assert.Equal("GS-{yyyy}-####", dto.CreditNumberingPattern);
        Assert.Equal(0, dto.CreditSequence);
        Assert.Equal("EUR", dto.Currency);
        Assert.Equal("DE", dto.SellerCountryCode);
        Assert.Equal("58", dto.DefaultPaymentMeansCode);
        Assert.Null(dto.DefaultTemplateId);
        Assert.Equal(string.Empty, dto.SellerName);

        await using InvoicingDbContext checkDb = await db.Invoicing.CreateDbContextAsync();
        List<LogiEdge.Service.Invoicing.Data.InvoiceSettings> rows = await checkDb.InvoiceSettings.ToListAsync();
        Assert.Single(rows);
        Assert.Equal(1, rows[0].Id);
    }

    [Fact]
    public async Task UpdateAsync_PersistsAllFields()
    {
        InvoiceSettingsDto updated = await settings.UpdateAsync(new InvoiceSettingsDto
        {
            SellerName = "LogiEdge GmbH",
            SellerStreet = "Industriestraße",
            SellerHouseNumber = "7",
            SellerZipCode = "52070",
            SellerCity = "Aachen",
            SellerCountryCode = "DE",
            SellerVatId = "DE987654321",
            SellerTaxNumber = "523/383/33333",
            SellerIban = "DE02120300000000202051",
            SellerBic = "DUTDEXXXXX",
            Currency = "EUR",
            NumberingPattern = "GS-{yy}/{MM}-##",
            Sequence = 42,
            CreditNumberingPattern = "KR-{yy}-{MM}-###",
            CreditSequence = 7,
            DefaultPaymentTermsText = "Zahlbar innerhalb 30 Tagen netto",
            PaymentTermsDays = 14,
            DefaultPaymentMeansCode = "30",
            DefaultTemplateId = Guid.NewGuid(),
        });

        Assert.Equal("LogiEdge GmbH", updated.SellerName);
        Assert.Equal(42, updated.Sequence);
        Assert.Equal("KR-{yy}-{MM}-###", updated.CreditNumberingPattern);
        Assert.Equal(7, updated.CreditSequence);
        Assert.Equal(14, updated.PaymentTermsDays);

        InvoiceSettingsDto reloaded = await settings.GetAsync();
        Assert.Equal(updated, reloaded, new InvoiceSettingsDtoComparer());
    }

    // --- M1: numbering-pattern validation on write (audit 01 M1 / m1-sequence-validation.md) ---

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("RE-")]                    // no #-run: every issue would produce the same number
    [InlineData("RE-{yyyy}")]              // no #-run
    [InlineData("RE-##-##")]               // two #-runs: the formatter only substitutes the first (L2 footgun)
    [InlineData("RE-{YYY}-####")]          // unknown placeholder (case-sensitive)
    [InlineData("RE-{YYYY}-####")]         // unknown placeholder
    [InlineData("RE-{jj}-####")]           // unknown placeholder
    [InlineData("RE-{}-####")]             // empty token
    [InlineData("RE-{-####")]              // unbalanced brace
    [InlineData("RE-}-####")]              // unbalanced brace
    public async Task UpdateAsync_InvalidInvoiceNumberingPattern_Rejected(string pattern)
    {
        InvoiceSettingsDto dto = new() { NumberingPattern = pattern };

        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(dto));

        // Nothing was persisted — the stored settings are untouched.
        InvoiceSettingsDto current = await settings.GetAsync();
        Assert.Equal("RE-{yyyy}-####", current.NumberingPattern);
    }

    [Theory]
    [InlineData("GS-####-####")]
    [InlineData("GS-{YYY}-####")]
    [InlineData("GS-")]
    public async Task UpdateAsync_InvalidCreditNumberingPattern_Rejected(string pattern)
    {
        InvoiceSettingsDto dto = new() { CreditNumberingPattern = pattern };

        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(dto));

        InvoiceSettingsDto current = await settings.GetAsync();
        Assert.Equal("GS-{yyyy}-####", current.CreditNumberingPattern);
    }

    [Fact]
    public async Task UpdateAsync_IdenticalInvoiceAndCreditPatterns_Rejected()
    {
        // Both ranges share the Invoice.Number unique index: identical patterns would let the two
        // independent counters issue the same number.
        InvoiceSettingsDto dto = new()
        {
            NumberingPattern = "RE-####",
            CreditNumberingPattern = "RE-####",
        };

        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(dto));
    }

    [Fact]
    public async Task UpdateAsync_YearlessPatterns_Accepted()
    {
        // Year-less patterns are legal — they simply mean "this range never resets".
        InvoiceSettingsDto dto = new()
        {
            NumberingPattern = "RE-####",
            CreditNumberingPattern = "GS-####",
        };

        InvoiceSettingsDto updated = await settings.UpdateAsync(dto);

        Assert.Equal("RE-####", updated.NumberingPattern);
        Assert.Equal("GS-####", updated.CreditNumberingPattern);
    }

    [Fact]
    public async Task UpdateAsync_AddingYearPlaceholderToYearlessRange_StampsCurrentIssueYear()
    {
        // Flipping a range from year-less to year-bearing while it has an active series must not
        // leave a stale/absent reset key behind: the service stamps the current issue year so the
        // next issue continues the series (no mid-series reset onto already-issued numbers).
        InvoiceSettingsDto yearless = new()
        {
            NumberingPattern = "RE-####",
            CreditNumberingPattern = "GS-{yyyy}-####",
            Sequence = 5,
        };
        await settings.UpdateAsync(yearless);

        InvoiceSettingsDto withYear = new()
        {
            NumberingPattern = "RE-{yyyy}-####",
            CreditNumberingPattern = "GS-{yyyy}-####",
            Sequence = 5,
        };
        await settings.UpdateAsync(withYear);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        LogiEdge.Service.Invoicing.Data.InvoiceSettings persisted =
            await ctx.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
        Assert.Equal(DateTime.UtcNow.Year, persisted.SequenceYear);
        // The credit pattern did not flip, so its year key stays untouched.
        Assert.Null(persisted.CreditSequenceYear);
    }

    [Fact]
    public async Task UpdateAsync_PatternUnchangedOrYearBearing_DoesNotTouchSequenceYear()
    {
        // Pin: a plain settings save with year-bearing patterns must not fabricate a reset key.
        InvoiceSettingsDto dto = await settings.GetAsync();
        await settings.UpdateAsync(dto);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        LogiEdge.Service.Invoicing.Data.InvoiceSettings persisted =
            await ctx.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
        Assert.Null(persisted.SequenceYear);
        Assert.Null(persisted.CreditSequenceYear);
    }

    // --- Payment target (PaymentTermsDays) ---------------------------------------

    [Theory]
    [InlineData(-1)]
    [InlineData(1000)]
    [InlineData(int.MaxValue)]
    public async Task UpdateAsync_InvalidPaymentTermsDays_RejectedAndStoredValueUntouched(int days)
    {
        InvoiceSettingsDto current = await settings.GetAsync();
        current.PaymentTermsDays = 30;
        await settings.UpdateAsync(current);

        InvoiceSettingsDto invalid = await settings.GetAsync();
        invalid.PaymentTermsDays = days;

        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(invalid));

        InvoiceSettingsDto reloaded = await settings.GetAsync();
        Assert.Equal(30, reloaded.PaymentTermsDays);
    }

    [Theory]
    [InlineData(0)]     // due same day is allowed
    [InlineData(999)]
    [InlineData(null)]
    public async Task UpdateAsync_PaymentTermsDays_AcceptsBoundariesAndClears(int? days)
    {
        InvoiceSettingsDto updated = await settings.GetAsync();
        updated.PaymentTermsDays = days;

        InvoiceSettingsDto reloaded = await settings.UpdateAsync(updated);

        Assert.Equal(days, reloaded.PaymentTermsDays);
    }

    private sealed class InvoiceSettingsDtoComparer : IEqualityComparer<InvoiceSettingsDto>
    {
        public bool Equals(InvoiceSettingsDto? x, InvoiceSettingsDto? y) =>
            x is not null && y is not null &&
            x.SellerName == y.SellerName &&
            x.SellerStreet == y.SellerStreet &&
            x.SellerHouseNumber == y.SellerHouseNumber &&
            x.SellerZipCode == y.SellerZipCode &&
            x.SellerCity == y.SellerCity &&
            x.SellerCountryCode == y.SellerCountryCode &&
            x.SellerVatId == y.SellerVatId &&
            x.SellerTaxNumber == y.SellerTaxNumber &&
            x.SellerIban == y.SellerIban &&
            x.SellerBic == y.SellerBic &&
            x.Currency == y.Currency &&
            x.NumberingPattern == y.NumberingPattern &&
            x.Sequence == y.Sequence &&
            x.CreditNumberingPattern == y.CreditNumberingPattern &&
            x.CreditSequence == y.CreditSequence &&
            x.DefaultPaymentTermsText == y.DefaultPaymentTermsText &&
            x.PaymentTermsDays == y.PaymentTermsDays &&
            x.DefaultPaymentMeansCode == y.DefaultPaymentMeansCode &&
            x.DefaultTemplateId == y.DefaultTemplateId;

        public int GetHashCode(InvoiceSettingsDto obj) => 0;
    }
}
