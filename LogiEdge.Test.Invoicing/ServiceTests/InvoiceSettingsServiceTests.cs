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
            DefaultPaymentMeansCode = "30",
            DefaultTemplateId = Guid.NewGuid(),
        });

        Assert.Equal("LogiEdge GmbH", updated.SellerName);
        Assert.Equal(42, updated.Sequence);
        Assert.Equal("KR-{yy}-{MM}-###", updated.CreditNumberingPattern);
        Assert.Equal(7, updated.CreditSequence);

        InvoiceSettingsDto reloaded = await settings.GetAsync();
        Assert.Equal(updated, reloaded, new InvoiceSettingsDtoComparer());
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
            x.DefaultPaymentMeansCode == y.DefaultPaymentMeansCode &&
            x.DefaultTemplateId == y.DefaultTemplateId;

        public int GetHashCode(InvoiceSettingsDto obj) => 0;
    }
}
