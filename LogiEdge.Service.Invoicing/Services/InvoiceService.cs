using LogiEdge.CustomerService.Dto;
using LogiEdge.CustomerService.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Utility;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// Draft lifecycle for invoices and credit notes. Buyer/seller data are snapshots taken at
/// creation time (known customers prefilled from CustomerManagementService, seller profile
/// from InvoiceSettings), so issued documents stay stable afterwards. Lines and adjustments
/// can be added via UpdateAsync or by inserting building blocks (deep copy).
/// </summary>
public class InvoiceService(
    IDbContextFactory<InvoicingDbContext> dbContextFactory,
    InvoiceSettingsService settingsService,
    CustomerManagementService customerService)
{
    public async Task<InvoiceDto> CreateAsync(CreateInvoiceRequest request)
    {
        InvoiceSettingsDto settings = await settingsService.GetAsync();

        (string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId) buyer =
            request.CustomerId is null
                ? ResolveAdHocBuyer(request)
                : await ResolveKnownBuyerAsync(request.CustomerId.Value);

        DateTime now = DateTime.UtcNow;
        Invoice invoice = new()
        {
            Kind = request.Kind,
            Status = InvoiceStatus.Draft,
            Currency = settings.Currency,
            CustomerId = buyer.CustomerId,
            BuyerName = buyer.Name,
            BuyerStreet = buyer.Street,
            BuyerHouseNumber = buyer.HouseNumber,
            BuyerZipCode = buyer.ZipCode,
            BuyerCity = buyer.City,
            BuyerCountryCode = buyer.CountryCode,
            BuyerVatId = buyer.VatId,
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
            OrderReference = request.OrderReference,
            OriginalInvoiceNumber = request.OriginalInvoiceNumber,
            PaymentTermsText = settings.DefaultPaymentTermsText,
            PaymentMeansCode = settings.DefaultPaymentMeansCode,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        return ToDto(invoice);
    }

    public async Task<InvoiceDto?> GetAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstOrDefaultAsync(i => i.Id == id);

        return invoice is null ? null : ToDto(invoice);
    }

    /// <summary>Replaces buyer info, lines (renumbered 1..n), adjustments, terms, prepaid and notes. DRAFT only.</summary>
    public async Task<InvoiceDto> UpdateAsync(Guid id, UpdateInvoiceRequest request)
    {
        ValidateBuyerFields(request.BuyerName, request.BuyerStreet, request.BuyerZipCode, request.BuyerCity, request.BuyerCountryCode);

        List<AdjustmentValueDto> allAdjustments = [.. request.Lines.SelectMany(l => l.Adjustments), .. request.DocumentAdjustments];
        foreach (AdjustmentValueDto adjustment in allAdjustments)
            ValidateSingleAdjustment(adjustment.Amount, adjustment.Percent, $"Adjustment '{adjustment.Reason}'");

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsTracking()
            .Include(i => i.Lines)
            .Include(i => i.Adjustments)
            .FirstOrDefaultAsync(i => i.Id == id);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {id} does not exist.");
        if (invoice.Status != InvoiceStatus.Draft)
            throw new InvalidOperationException("Only draft invoices can be updated.");

        invoice.BuyerName = request.BuyerName;
        invoice.BuyerStreet = request.BuyerStreet;
        invoice.BuyerHouseNumber = request.BuyerHouseNumber;
        invoice.BuyerZipCode = request.BuyerZipCode;
        invoice.BuyerCity = request.BuyerCity;
        invoice.BuyerCountryCode = request.BuyerCountryCode;
        invoice.BuyerVatId = request.BuyerVatId;

        invoice.OrderReference = request.OrderReference;
        invoice.OriginalInvoiceNumber = request.OriginalInvoiceNumber;
        invoice.Notes = request.Notes;
        invoice.PaymentTermsText = request.PaymentTermsText;
        invoice.PaymentMeansCode = request.PaymentMeansCode;
        invoice.PrepaidAmount = request.PrepaidAmount;

        // Replace all adjustments (line- and document-level) and lines wholesale.
        foreach (InvoiceAdjustment existing in invoice.Adjustments)
            db.InvoiceAdjustments.Remove(existing);
        invoice.Adjustments.Clear();

        foreach (InvoiceLine existing in invoice.Lines)
            db.InvoiceLines.Remove(existing);
        invoice.Lines.Clear();

        int position = 1;
        foreach (InvoiceLineUpdateDto lineDto in request.Lines)
        {
            InvoiceLine line = new()
            {
                Position = position++,
                Description = lineDto.Description,
                Detail = lineDto.Detail,
                Quantity = lineDto.Quantity,
                UnitCode = lineDto.UnitCode,
                NetUnitPrice = lineDto.NetUnitPrice,
                VatRate = lineDto.VatRate,
                VatCategory = lineDto.VatCategory,
                BuildingBlockPositionId = lineDto.BuildingBlockPositionId,
            };

            foreach (AdjustmentValueDto adjustment in lineDto.Adjustments)
            {
                // Registered in both collections (as loaded rows are): the invoice fixes up the
                // required InvoiceId, the line fixes up LineId.
                InvoiceAdjustment lineAdjustment = new()
                {
                    Type = adjustment.Type,
                    Amount = adjustment.Amount,
                    Percent = adjustment.Percent,
                    Reason = adjustment.Reason,
                };
                line.Adjustments.Add(lineAdjustment);
                invoice.Adjustments.Add(lineAdjustment);
            }

            invoice.Lines.Add(line);
        }

        foreach (AdjustmentValueDto adjustment in request.DocumentAdjustments)
        {
            invoice.Adjustments.Add(new InvoiceAdjustment
            {
                LineId = null,
                Type = adjustment.Type,
                Amount = adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
                VatRate = adjustment.VatRate,
            });
        }

        invoice.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return ToDto(invoice);
    }

    public async Task DeleteAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {id} does not exist.");
        if (invoice.Status != InvoiceStatus.Draft)
            throw new InvalidOperationException("Only draft invoices can be deleted.");

        db.Invoices.Remove(invoice);
        await db.SaveChangesAsync();
    }

    /// <summary>Light list entries for overview views, newest first.</summary>
    public async Task<List<InvoiceListEntryDto>> ListAsync()
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        return await db.Invoices
            .AsNoTracking()
            .OrderByDescending(i => i.CreatedAtUtc)
            .Select(i => new InvoiceListEntryDto
            {
                Id = i.Id,
                Kind = i.Kind,
                Status = i.Status,
                Number = i.Number,
                IssuedAtUtc = i.IssuedAtUtc,
                BuyerName = i.BuyerName,
                Currency = i.Currency,
                GrandTotalAmount = i.GrandTotalAmount,
                CreatedAtUtc = i.CreatedAtUtc,
            })
            .ToListAsync();
    }

    /// <summary>Issued → Voided. The document number is kept (it was already handed out).</summary>
    public async Task<InvoiceDto> VoidAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstOrDefaultAsync(i => i.Id == id);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {id} does not exist.");
        if (invoice.Status != InvoiceStatus.Issued)
            throw new InvalidOperationException("Only issued invoices can be voided.");

        invoice.Status = InvoiceStatus.Voided;
        invoice.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return ToDto(invoice);
    }

    // --- Building block insertion (deep copy, DRAFT only) ----------------------

    /// <summary>
    /// Deep-copies a building block position into the invoice as a new line: its embedded
    /// adjustments become line-level InvoiceAdjustments and the new line carries the block id
    /// as provenance. The block itself is never mutated.
    /// </summary>
    public async Task<InvoiceDto> InsertPositionFromBlockAsync(Guid invoiceId, Guid blockId)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await LoadDraftForUpdateAsync(db, invoiceId);

        BuildingBlockPosition? block = await db.BuildingBlockPositions.AsNoTracking()
            .Include(b => b.Adjustments)
            .FirstOrDefaultAsync(b => b.Id == blockId);
        if (block is null)
            throw new InvalidOperationException($"Building block position {blockId} does not exist.");

        InvoiceLine line = new()
        {
            Position = invoice.Lines.Count > 0 ? invoice.Lines.Max(l => l.Position) + 1 : 1,
            Description = block.Description ?? block.Name,
            Detail = block.Detail,
            Quantity = block.Quantity,
            UnitCode = block.UnitCode,
            NetUnitPrice = block.NetUnitPrice,
            VatRate = block.VatRate,
            VatCategory = block.VatCategory,
            BuildingBlockPositionId = block.Id,
        };

        foreach (BuildingBlockPositionAdjustment adjustment in block.Adjustments)
        {
            // Registered in both collections (as loaded rows are): the invoice fixes up the
            // required InvoiceId, the line fixes up LineId.
            InvoiceAdjustment lineAdjustment = new()
            {
                Type = adjustment.Type,
                Amount = adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
            };
            line.Adjustments.Add(lineAdjustment);
            invoice.Adjustments.Add(lineAdjustment);
        }

        invoice.Lines.Add(line);
        invoice.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return ToDto(invoice);
    }

    /// <summary>
    /// Deep-copies a standalone building block adjustment into the invoice (blocks are
    /// level-agnostic by design): a null lineId inserts at document level, otherwise it must
    /// reference an existing line of this invoice (line-level). The block itself is never mutated.
    /// </summary>
    public async Task<InvoiceDto> InsertAdjustmentFromBlockAsync(Guid invoiceId, Guid blockId, Guid? lineId = null)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await LoadDraftForUpdateAsync(db, invoiceId);

        if (lineId is not null && !invoice.Lines.Any(l => l.Id == lineId.Value))
            throw new InvalidOperationException($"Line {lineId} does not belong to invoice {invoiceId}.");

        BuildingBlockAdjustment? block = await db.BuildingBlockAdjustments.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == blockId);
        if (block is null)
            throw new InvalidOperationException($"Building block adjustment {blockId} does not exist.");

        invoice.Adjustments.Add(new InvoiceAdjustment
        {
            LineId = lineId,
            Type = block.Type,
            Amount = block.Amount,
            Percent = block.Percent,
            Reason = block.Reason,
            VatRate = block.VatRate,
        });

        invoice.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return ToDto(invoice);
    }

    // --- Issue validation --------------------------------------------------------

    /// <summary>
    /// Checks that a fully drafted invoice can be issued: at least one line, the calculation
    /// engine accepts it (signs, XOR amount/percent, VAT attribution), buyer country is an ISO
    /// alpha-2 code, the seller VAT ID is set and payment means 58/30 carry a seller IBAN.
    /// Throws InvoiceCalculationException with user-facing messages.
    /// </summary>
    public void ValidateForIssue(Invoice invoice)
    {
        if (invoice.Lines.Count == 0)
            throw new InvoiceCalculationException("The invoice has no lines.");

        // Runs the engine's own validation (signs, XOR, rates); rethrows its user-facing messages.
        InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(invoice));

        if (invoice.BuyerCountryCode.Length != 2)
            throw new InvoiceCalculationException($"Buyer country code '{invoice.BuyerCountryCode}' must be a 2-letter ISO code.");

        if (string.IsNullOrWhiteSpace(invoice.SellerVatId))
            throw new InvoiceCalculationException("Seller VAT ID is missing (set it in the invoice settings).");

        if ((invoice.PaymentMeansCode == "58" || invoice.PaymentMeansCode == "30") && string.IsNullOrWhiteSpace(invoice.SellerIban))
            throw new InvoiceCalculationException($"Payment means {invoice.PaymentMeansCode} requires a seller IBAN (set it in the invoice settings).");
    }

    // --- Helpers ---------------------------------------------------------------

    private async Task<Invoice> LoadDraftForUpdateAsync(InvoicingDbContext db, Guid invoiceId)
    {
        Invoice? invoice = await db.Invoices.AsTracking()
            .Include(i => i.Lines)
            .Include(i => i.Adjustments)
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");
        if (invoice.Status != InvoiceStatus.Draft)
            throw new InvalidOperationException("Only draft invoices can be modified.");

        return invoice;
    }

    private static (string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId)
        ResolveAdHocBuyer(CreateInvoiceRequest request)
    {
        ValidateBuyerFields(request.BuyerName, request.BuyerStreet, request.BuyerZipCode, request.BuyerCity, request.BuyerCountryCode);

        return (
            request.BuyerName!.Trim(),
            request.BuyerStreet!.Trim(),
            string.IsNullOrWhiteSpace(request.BuyerHouseNumber) ? null : request.BuyerHouseNumber.Trim(),
            request.BuyerZipCode!.Trim(),
            request.BuyerCity!.Trim(),
            request.BuyerCountryCode!.Trim().ToUpperInvariant(),
            request.BuyerVatId,
            null);
    }

    private async Task<(string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId)>
        ResolveKnownBuyerAsync(Guid customerId)
    {
        CustomerDto? customer = await customerService.GetCustomerByIdAsync(customerId);
        if (customer is null)
            throw new InvalidOperationException($"Customer {customerId} does not exist.");

        AddressDto? billing = customer.BillingAddress;
        if (billing is null)
            throw new InvalidOperationException($"Customer '{customer.CanonicalName}' has no billing address.");

        string? countryCode = CountryCodes.Resolve(billing.Country);
        if (countryCode is null)
            throw new InvalidOperationException(
                $"Could not resolve an ISO country code for customer address country '{billing.Country}'. " +
                "Fix the customer address or use an ad-hoc buyer.");

        return (customer.CanonicalName, billing.Street, billing.HouseNumber, billing.ZipCode, billing.City, countryCode, customer.VatId, customer.Id);
    }

    private static void ValidateBuyerFields(string? name, string? street, string? zipCode, string? city, string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Buyer name is required.");
        if (string.IsNullOrWhiteSpace(street)) throw new ArgumentException("Buyer street is required.");
        if (string.IsNullOrWhiteSpace(zipCode)) throw new ArgumentException("Buyer zip code is required.");
        if (string.IsNullOrWhiteSpace(city)) throw new ArgumentException("Buyer city is required.");
        if (string.IsNullOrWhiteSpace(countryCode)) throw new ArgumentException("Buyer country code is required.");
    }

    private static void ValidateSingleAdjustment(decimal? amount, decimal? percent, string what)
    {
        if (amount is null && percent is null)
            throw new ArgumentException($"{what}: exactly one of Amount or Percent must be set.");
        if (amount is not null && percent is not null)
            throw new ArgumentException($"{what}: Amount and Percent are mutually exclusive; set only one.");
    }

    private static InvoiceDto ToDto(Invoice invoice) => new()
    {
        Id = invoice.Id,
        Kind = invoice.Kind,
        Status = invoice.Status,
        Number = invoice.Number,
        IssuedAtUtc = invoice.IssuedAtUtc,
        OrderReference = invoice.OrderReference,
        OriginalInvoiceNumber = invoice.OriginalInvoiceNumber,
        Currency = invoice.Currency,

        CustomerId = invoice.CustomerId,
        BuyerName = invoice.BuyerName,
        BuyerStreet = invoice.BuyerStreet,
        BuyerHouseNumber = invoice.BuyerHouseNumber,
        BuyerZipCode = invoice.BuyerZipCode,
        BuyerCity = invoice.BuyerCity,
        BuyerCountryCode = invoice.BuyerCountryCode,
        BuyerVatId = invoice.BuyerVatId,

        SellerName = invoice.SellerName,
        SellerStreet = invoice.SellerStreet,
        SellerHouseNumber = invoice.SellerHouseNumber,
        SellerZipCode = invoice.SellerZipCode,
        SellerCity = invoice.SellerCity,
        SellerCountryCode = invoice.SellerCountryCode,
        SellerVatId = invoice.SellerVatId,
        SellerTaxNumber = invoice.SellerTaxNumber,
        SellerIban = invoice.SellerIban,
        SellerBic = invoice.SellerBic,

        Notes = invoice.Notes,
        PaymentTermsText = invoice.PaymentTermsText,
        PaymentMeansCode = invoice.PaymentMeansCode,
        PrepaidAmount = invoice.PrepaidAmount,

        LineTotalAmount = invoice.LineTotalAmount,
        AllowanceTotalAmount = invoice.AllowanceTotalAmount,
        ChargeTotalAmount = invoice.ChargeTotalAmount,
        TaxBasisTotalAmount = invoice.TaxBasisTotalAmount,
        TaxTotalAmount = invoice.TaxTotalAmount,
        GrandTotalAmount = invoice.GrandTotalAmount,
        DuePayableAmount = invoice.DuePayableAmount,

        PdfAttachmentId = invoice.PdfAttachmentId,
        XmlAttachmentId = invoice.XmlAttachmentId,

        CreatedAtUtc = invoice.CreatedAtUtc,
        UpdatedAtUtc = invoice.UpdatedAtUtc,

        Lines = invoice.Lines
            .OrderBy(l => l.Position)
            .Select(l => new InvoiceLineDto
            {
                Id = l.Id,
                Position = l.Position,
                Description = l.Description,
                Detail = l.Detail,
                Quantity = l.Quantity,
                UnitCode = l.UnitCode,
                NetUnitPrice = l.NetUnitPrice,
                VatRate = l.VatRate,
                VatCategory = l.VatCategory,
                BuildingBlockPositionId = l.BuildingBlockPositionId,
            })
            .ToList(),

        Adjustments =
        [
            .. invoice.Lines.OrderBy(l => l.Position).SelectMany(l => l.Adjustments.Select(ToAdjustmentDto)),
            .. invoice.Adjustments.Where(a => a.LineId is null).Select(ToAdjustmentDto),
        ],
    };

    private static InvoiceAdjustmentDto ToAdjustmentDto(InvoiceAdjustment adjustment) => new()
    {
        Id = adjustment.Id,
        LineId = adjustment.LineId,
        Type = adjustment.Type,
        Amount = adjustment.Amount,
        Percent = adjustment.Percent,
        Reason = adjustment.Reason,
        VatRate = adjustment.VatRate,
    };
}
