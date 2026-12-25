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
        // Pattern validation (audit M1): rejected writes must not touch the stored settings.
        InvoiceNumberFormatter.Validate(dto.NumberingPattern, nameof(dto.NumberingPattern));
        InvoiceNumberFormatter.Validate(dto.CreditNumberingPattern, nameof(dto.CreditNumberingPattern));
        PaymentTerms.ValidateDays(dto.PaymentTermsDays, nameof(dto.PaymentTermsDays));
        if (string.Equals(dto.NumberingPattern, dto.CreditNumberingPattern, StringComparison.Ordinal))
            throw new ArgumentException(
                "Invoice and credit numbering patterns must not be identical: both ranges share the " +
                "unique index on Invoice.Number and their independent counters could issue the same number.",
                nameof(dto.NumberingPattern));

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        InvoiceSettings settings = await db.InvoiceSettings.AsTracking().FirstOrDefaultAsync(s => s.Id == 1)
                                   ?? new InvoiceSettings();
        if (!db.InvoiceSettings.Local.Contains(settings))
            db.InvoiceSettings.Add(settings);

        // Year-placeholder flip guard (audit M1 / m1-sequence-validation.md edge case b): a range
        // switching from a year-less to a year-bearing pattern stamps its current issue year, so
        // the next issue continues the series instead of resetting onto already-issued numbers.
        // The reverse flip needs no action: a year-less pattern never resets, and the issue
        // pipeline clears the year key on its next issue.
        if (!InvoiceNumberFormatter.HasYearPlaceholder(settings.NumberingPattern)
            && InvoiceNumberFormatter.HasYearPlaceholder(dto.NumberingPattern))
            settings.SequenceYear = DateTime.UtcNow.Year;
        if (!InvoiceNumberFormatter.HasYearPlaceholder(settings.CreditNumberingPattern)
            && InvoiceNumberFormatter.HasYearPlaceholder(dto.CreditNumberingPattern))
            settings.CreditSequenceYear = DateTime.UtcNow.Year;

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
        settings.PaymentTermsDays = dto.PaymentTermsDays;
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
        PaymentTermsDays = settings.PaymentTermsDays,
        DefaultPaymentMeansCode = settings.DefaultPaymentMeansCode,
        DefaultTemplateId = settings.DefaultTemplateId,
    };
}
