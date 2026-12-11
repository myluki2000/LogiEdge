using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Single-row settings (seller profile, numbering, defaults). GetAsync creates the default
/// row on first use so the app works out of the box.
/// </summary>
public class InvoiceSettingsService(IDbContextFactory<InvoicingDbContext> dbContextFactory)
{
    public async Task<InvoiceSettingsDto> GetAsync()
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        InvoiceSettings? settings = await db.InvoiceSettings.AsTracking().FirstOrDefaultAsync(s => s.Id == 1);
        if (settings is null)
        {
            settings = new InvoiceSettings();
            db.InvoiceSettings.Add(settings);
            await db.SaveChangesAsync();
        }

        return ToDto(settings);
    }

    public async Task<InvoiceSettingsDto> UpdateAsync(InvoiceSettingsDto dto)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        InvoiceSettings settings = await db.InvoiceSettings.AsTracking().FirstOrDefaultAsync(s => s.Id == 1)
                                   ?? new InvoiceSettings();
        if (!db.InvoiceSettings.Local.Contains(settings))
            db.InvoiceSettings.Add(settings);

        Apply(dto, settings);
        await db.SaveChangesAsync();

        return ToDto(settings);
    }

    private static void Apply(InvoiceSettingsDto dto, InvoiceSettings settings)
    {
        settings.SellerName = dto.SellerName;
        settings.SellerStreet = dto.SellerStreet;
        settings.SellerHouseNumber = dto.SellerHouseNumber;
        settings.SellerZipCode = dto.SellerZipCode;
        settings.SellerCity = dto.SellerCity;
        settings.SellerCountryCode = dto.SellerCountryCode;
        settings.SellerVatId = dto.SellerVatId;
        settings.SellerTaxNumber = dto.SellerTaxNumber;
        settings.SellerIban = dto.SellerIban;
        settings.SellerBic = dto.SellerBic;

        settings.Currency = dto.Currency;
        settings.NumberingPattern = dto.NumberingPattern;
        settings.Sequence = dto.Sequence;
        settings.CreditNumberingPattern = dto.CreditNumberingPattern;
        settings.CreditSequence = dto.CreditSequence;

        settings.DefaultPaymentTermsText = dto.DefaultPaymentTermsText;
        settings.DefaultPaymentMeansCode = dto.DefaultPaymentMeansCode;
        settings.DefaultTemplateId = dto.DefaultTemplateId;
    }

    private static InvoiceSettingsDto ToDto(InvoiceSettings settings) => new()
    {
        SellerName = settings.SellerName,
        SellerStreet = settings.SellerStreet,
        SellerHouseNumber = settings.SellerHouseNumber,
        SellerZipCode = settings.SellerZipCode,
        SellerCity = settings.SellerCity,
        SellerCountryCode = settings.SellerCountryCode,
        SellerVatId = settings.SellerVatId,
        SellerTaxNumber = settings.SellerTaxNumber,
        SellerIban = settings.SellerIban,
        SellerBic = settings.SellerBic,

        Currency = settings.Currency,
        NumberingPattern = settings.NumberingPattern,
        Sequence = settings.Sequence,
        CreditNumberingPattern = settings.CreditNumberingPattern,
        CreditSequence = settings.CreditSequence,

        DefaultPaymentTermsText = settings.DefaultPaymentTermsText,
        DefaultPaymentMeansCode = settings.DefaultPaymentMeansCode,
        DefaultTemplateId = settings.DefaultTemplateId,
    };
}
