using LogiEdge.CustomerService.Dto;
using LogiEdge.CustomerService.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Shared.Utility;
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
    /// <summary>Base for the throwaway positions used while reordering: real positions are 1..n
    /// (n = line count), so this range can never collide with a real or temporary position.</summary>
    private const int TemporaryPositionOffset = 1_000_000;

    public async Task<InvoiceDto> CreateAsync(CreateInvoiceRequest request)
    {
        InvoiceSettingsDto settings = await settingsService.GetAsync();

        (string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId, int? CustomerPaymentTermsDays) buyer =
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
            PrecedingInvoiceIssueDate = request.PrecedingInvoiceIssueDate,
            CorrectionReason = request.CorrectionReason,
            PaymentTermsText = settings.DefaultPaymentTermsText,
            // Payment target snapshot: the customer's override beats the general setting; both
            // optional (null = no due date). Later settings changes never touch existing drafts.
            PaymentTermsDays = buyer.CustomerPaymentTermsDays ?? settings.PaymentTermsDays,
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
            .Include(i => i.ExemptionReasons)
            .FirstOrDefaultAsync(i => i.Id == id);

        return invoice is null ? null : ToDto(invoice);
    }

    /// <summary>
    /// Sets the user-facing title of an invoice in any status (draft, issued). The title is a
    /// memory aid only and is intentionally not emitted to ZUGFeRD XML or PDF output.
    /// </summary>
    public async Task SetTitleAsync(Guid invoiceId, string title)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsTracking()
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");

        invoice.Title = title;

        await db.SaveChangesAsync();
    }

    /// <summary>Replaces buyer info, terms, prepaid and notes. Lines are synced by id (existing lines updated in place, new lines created with the client-supplied id, missing lines removed); adjustments are replaced wholesale. DRAFT only.</summary>
    public async Task<InvoiceDto> UpdateAsync(Guid id, UpdateInvoiceRequest request)
    {
        List<AdjustmentValueDto> allAdjustments = [.. request.Lines.SelectMany(l => l.Adjustments), .. request.DocumentAdjustments];
        foreach (AdjustmentValueDto adjustment in allAdjustments)
            ValidateSingleAdjustment(adjustment.Amount, adjustment.Percent, $"Adjustment '{adjustment.Reason}'");

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsTracking()
            .Include(i => i.Lines)
            .Include(i => i.Adjustments)
            .Include(i => i.ExemptionReasons)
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
        invoice.PrecedingInvoiceIssueDate = request.PrecedingInvoiceIssueDate;
        invoice.CorrectionReason = request.CorrectionReason;
        foreach (InvoiceExemptionReasonValueDto reason in request.ExemptionReasons)
            if (reason.Reason is { Length: > 100 })
                throw new InvoiceCalculationException(
                    $"The exemption reason for VAT category {reason.VatCategory.ToCode()} must not exceed 100 characters (BT-120).");
        foreach (InvoiceExemptionReason existing in invoice.ExemptionReasons)
            db.InvoiceExemptionReasons.Remove(existing);
        invoice.ExemptionReasons.Clear();
        foreach (InvoiceExemptionReasonValueDto reason in request.ExemptionReasons)
        {
            string? value = reason.Reason.NullIfEmpty();
            if (value is not null)
                invoice.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = reason.VatCategory, Reason = value });
        }
        invoice.PerformanceDate = request.PerformanceDate;
        invoice.Notes = request.Notes;
        invoice.PaymentTermsText = request.PaymentTermsText;
        invoice.PaymentTermsDays = PaymentTerms.ValidateDays(request.PaymentTermsDays, nameof(request.PaymentTermsDays));
        invoice.PaymentMeansCode = request.PaymentMeansCode;
        invoice.PrepaidAmount = request.PrepaidAmount;

        // Replace all adjustments (line- and document-level) wholesale.
        foreach (InvoiceAdjustment existing in invoice.Adjustments)
            db.InvoiceAdjustments.Remove(existing);
        invoice.Adjustments.Clear();

        Dictionary<Guid, InvoiceLine> existingLinesById = invoice.Lines.ToDictionary(line => line.Id);
        HashSet<Guid> requestedLineIds = request.Lines.Select(line => line.Id).ToHashSet();

        // Reordering rewrites the unique (InvoiceId, Position) index values of several Modified
        // rows in one batch; a swap or rotation is a circular dependency EF cannot order —
        // whichever row is updated first would violate the index against the other's current
        // value. Move every line out of the way in a throwaway first save, then let the loop
        // below assign the final positions in the real save.
        bool needsPositionShuffle = false;
        int expectedPosition = 1;
        foreach (InvoiceLineUpdateDto lineDto in request.Lines)
        {
            if (existingLinesById.TryGetValue(lineDto.Id, out InvoiceLine? existingLine)
                && existingLine.Position != expectedPosition)
                needsPositionShuffle = true;
            expectedPosition++;
        }
        if (needsPositionShuffle)
        {
            int temporary = 1;
            foreach (InvoiceLine line in invoice.Lines)
                line.Position = TemporaryPositionOffset + temporary++;
            await db.SaveChangesAsync();
        }

        foreach (InvoiceLine existing in invoice.Lines.ToList())
        {
            if (!requestedLineIds.Contains(existing.Id))
            {
                db.InvoiceLines.Remove(existing);
                invoice.Lines.Remove(existing);
            }
            else
            {
                // Adjustments are replaced wholesale; detach the removed entities before new ones are attached.
                existing.Adjustments.Clear();
            }
        }

        int position = 1;
        foreach (InvoiceLineUpdateDto lineDto in request.Lines)
        {
            InvoiceLine target;
            if (existingLinesById.TryGetValue(lineDto.Id, out InvoiceLine? existingLine))
            {
                target = existingLine;
                target.Position = position++;
                target.Description = lineDto.Description;
                target.Detail = lineDto.Detail;
                target.Quantity = lineDto.Quantity;
                target.UnitCode = lineDto.UnitCode;
                target.NetUnitPrice = lineDto.NetUnitPrice;
                target.VatRate = lineDto.VatRate;
                target.VatCategory = lineDto.VatCategory;
                target.PerformanceDate = lineDto.PerformanceDate;
                target.BuildingBlockPositionId = lineDto.BuildingBlockPositionId;
            }
            else
            {
                target = new InvoiceLine
                {
                    Id = lineDto.Id,
                    Position = position++,
                    Description = lineDto.Description,
                    Detail = lineDto.Detail,
                    Quantity = lineDto.Quantity,
                    UnitCode = lineDto.UnitCode,
                    NetUnitPrice = lineDto.NetUnitPrice,
                    VatRate = lineDto.VatRate,
                    VatCategory = lineDto.VatCategory,
                    PerformanceDate = lineDto.PerformanceDate,
                    BuildingBlockPositionId = lineDto.BuildingBlockPositionId,
                };
                // Explicit Add: a navigation-only attach would make EF infer Modified from the
                // non-default client key and UPDATE a row that does not exist yet.
                db.InvoiceLines.Add(target);
                invoice.Lines.Add(target);
            }

            foreach (AdjustmentValueDto adjustment in lineDto.Adjustments)
            {
                // Registered in both collections (as loaded rows are): the invoice fixes up the
                // required InvoiceId, the line fixes up LineId.
                InvoiceAdjustment lineAdjustment = new()
                {
                    Amount = adjustment.Amount,
                    Percent = adjustment.Percent,
                    Reason = adjustment.Reason,
                };
                target.Adjustments.Add(lineAdjustment);
                invoice.Adjustments.Add(lineAdjustment);
            }
        }

        foreach (AdjustmentValueDto adjustment in request.DocumentAdjustments)
        {
            invoice.Adjustments.Add(new InvoiceAdjustment
            {
                LineId = null,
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

    /// <summary>
    /// One page of the invoice overview list: server-side search (case-insensitive contains across
    /// Number/Title/BuyerName/OrderReference), any-of status/kind/customer filters, an inclusive
    /// local-calendar date range on the chosen basis (Created or Issued), sort with a stable
    /// CreatedAtUtc-desc tiebreaker, and paging. Correction back-links are resolved for the
    /// returned page slice only.
    /// </summary>
    public async Task<InvoiceListResultDto> ListAsync(InvoiceListQuery query, CancellationToken ct = default)
    {
        int page = Math.Max(1, query.Page);
        int pageSize = Math.Clamp(query.PageSize, 1, 200);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();
        IQueryable<Invoice> filtered = db.Invoices.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string pattern = $"%{query.Search.Trim()}%";
            filtered = filtered.Where(i =>
                (i.Number != null && EF.Functions.ILike(i.Number, pattern))
                || EF.Functions.ILike(i.Title, pattern)
                || EF.Functions.ILike(i.BuyerName, pattern)
                || (i.OrderReference != null && EF.Functions.ILike(i.OrderReference, pattern)));
        }

        if (query.Statuses is { Count: > 0 } statuses)
            filtered = filtered.Where(i => statuses.Contains(i.Status));

        if (query.Kinds is { Count: > 0 } kinds)
            filtered = filtered.Where(i => kinds.Contains(i.Kind));

        if (query.CustomerIds is { Count: > 0 } customerIds)
            filtered = filtered.Where(i => i.CustomerId != null && customerIds.Contains(i.CustomerId.Value));

        // Inclusive local-calendar date range converted to UTC bounds on the chosen basis. On the
        // Issued basis, drafts (null IssuedAtUtc) are excluded whenever a date bound is active.
        if (query.DateFrom is { } dateFrom)
        {
            DateTime fromUtc = LocalDateStartUtc(dateFrom);
            filtered = query.DateBasis == InvoiceListDateBasis.Created
                ? filtered.Where(i => i.CreatedAtUtc >= fromUtc)
                : filtered.Where(i => i.IssuedAtUtc != null && i.IssuedAtUtc >= fromUtc);
        }

        if (query.DateTo is { } dateTo)
        {
            DateTime untilExclusiveUtc = LocalDateStartUtc(dateTo.AddDays(1));
            filtered = query.DateBasis == InvoiceListDateBasis.Created
                ? filtered.Where(i => i.CreatedAtUtc < untilExclusiveUtc)
                : filtered.Where(i => i.IssuedAtUtc != null && i.IssuedAtUtc < untilExclusiveUtc);
        }

        int totalCount = await filtered.CountAsync(ct);

        IOrderedQueryable<Invoice> ordered = query.SortBy switch
        {
            InvoiceListSortField.Number => query.SortDescending
                ? filtered.OrderByDescending(i => i.Number)
                : filtered.OrderBy(i => i.Number),
            InvoiceListSortField.Buyer => query.SortDescending
                ? filtered.OrderByDescending(i => i.BuyerName)
                : filtered.OrderBy(i => i.BuyerName),
            InvoiceListSortField.Kind => query.SortDescending
                ? filtered.OrderByDescending(i => i.Kind)
                : filtered.OrderBy(i => i.Kind),
            InvoiceListSortField.Status => query.SortDescending
                ? filtered.OrderByDescending(i => i.Status)
                : filtered.OrderBy(i => i.Status),
            InvoiceListSortField.GrandTotal => query.SortDescending
                ? filtered.OrderByDescending(i => i.GrandTotalAmount)
                : filtered.OrderBy(i => i.GrandTotalAmount),
            InvoiceListSortField.Created => query.SortDescending
                ? filtered.OrderByDescending(i => i.CreatedAtUtc)
                : filtered.OrderBy(i => i.CreatedAtUtc),
            InvoiceListSortField.Issued => query.SortDescending
                ? filtered.OrderByDescending(i => i.IssuedAtUtc)
                : filtered.OrderBy(i => i.IssuedAtUtc),
            InvoiceListSortField.DueDate => query.SortDescending
                ? filtered.OrderByDescending(i => i.DueDate)
                : filtered.OrderBy(i => i.DueDate),
            _ => filtered.OrderByDescending(i => i.CreatedAtUtc),
        };
        ordered = ordered.ThenByDescending(i => i.CreatedAtUtc);

        List<InvoiceListEntryDto> items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new InvoiceListEntryDto
            {
                Id = i.Id,
                Kind = i.Kind,
                Status = i.Status,
                Number = i.Number,
                Title = i.Title,
                CustomerId = i.CustomerId,
                IssuedAtUtc = i.IssuedAtUtc,
                BuyerName = i.BuyerName,
                Currency = i.Currency,
                GrandTotalAmount = i.GrandTotalAmount,
                CreatedAtUtc = i.CreatedAtUtc,
                DueDate = i.DueDate,
                OrderReference = i.OrderReference,
                PerformanceDate = i.PerformanceDate,
            })
            .ToListAsync(ct);

        // "Corrected" back-links: an issued correction references the document it corrects by
        // number (BT-25 free text, no FK). Only DIRECT references are attached (a correction of
        // a correction links to the correction); only issued corrections count — a draft has not
        // corrected anything yet. Resolved for the page slice only.
        List<string> pageNumbers = items.Where(i => i.Number != null).Select(i => i.Number!).ToList();
        if (pageNumbers.Count > 0)
        {
            var corrections = await db.Invoices
                .AsNoTracking()
                .Where(i => i.Kind == InvoiceKind.Correction
                            && i.Status == InvoiceStatus.Issued
                            && i.OriginalInvoiceNumber != null
                            && i.Number != null
                            && pageNumbers.Contains(i.OriginalInvoiceNumber))
                .Select(i => new { i.Id, i.Number, i.OriginalInvoiceNumber })
                .ToListAsync(ct);

            foreach (InvoiceListEntryDto invoice in items)
            {
                if (invoice.Number is null)
                    continue;

                List<InvoiceCorrectionRefDto> refs = corrections
                    .Where(c => c.OriginalInvoiceNumber == invoice.Number && c.Number != null)
                    .OrderBy(c => c.Number, StringComparer.Ordinal)
                    .Select(c => new InvoiceCorrectionRefDto { Id = c.Id, Number = c.Number! })
                    .ToList();
                if (refs.Count > 0)
                    invoice.Corrections = refs;
            }
        }

        return new InvoiceListResultDto { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    /// <summary>Local (server time zone) midnight of the given calendar date, converted to UTC.</summary>
    private static DateTime LocalDateStartUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified),
            TimeZoneInfo.Local);

    /// <summary>
    /// Pre-issue buyer check: the invoice's known customer's CURRENT buyer data (same mapping as
    /// the snapshot taken at draft creation), or null when there is nothing to warn about — no
    /// customer link (ad-hoc buyer) or the draft's snapshot still matches the customer data.
    /// Unusable customer data (deleted customer, missing billing address, unresolvable country)
    /// also yields null: the issue must not be blocked by a broken warning check.
    /// </summary>
    public async Task<CustomerBuyerSnapshotDto?> GetBuyerChangesAsync(Guid invoiceId)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice?.CustomerId is not { } customerId)
            return null;

        CustomerBuyerSnapshotDto current;
        try
        {
            (string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? _, int? PaymentTermsDays) buyer =
                await ResolveKnownBuyerAsync(customerId);
            current = new CustomerBuyerSnapshotDto
            {
                Name = buyer.Name,
                Street = buyer.Street,
                HouseNumber = buyer.HouseNumber,
                ZipCode = buyer.ZipCode,
                City = buyer.City,
                CountryCode = buyer.CountryCode,
                VatId = buyer.VatId,
            };
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        bool unchanged =
            BuyerFieldEqual(invoice.BuyerName, current.Name)
            && BuyerFieldEqual(invoice.BuyerStreet, current.Street)
            && BuyerFieldEqual(invoice.BuyerHouseNumber, current.HouseNumber)
            && BuyerFieldEqual(invoice.BuyerZipCode, current.ZipCode)
            && BuyerFieldEqual(invoice.BuyerCity, current.City)
            && BuyerFieldEqual(invoice.BuyerCountryCode, current.CountryCode)
            && BuyerFieldEqual(invoice.BuyerVatId, current.VatId);

        return unchanged ? null : current;
    }

    /// <summary>Snapshot-vs-customer comparison: null and empty count as equal (the editor trims/empties fields).</summary>
    private static bool BuyerFieldEqual(string? snapshot, string? current) =>
        string.Equals(snapshot ?? string.Empty, current ?? string.Empty, StringComparison.Ordinal);

    // --- Duplicate ------------------------------------------------------------------

    /// <summary>
    /// Deep-copies an invoice in any status (draft, issued) into a new editable draft:
    /// header fields, lines and adjustments are copied with fresh ids and line positions are
    /// renumbered 1..n. Number, issue date, totals, attachments and all performance dates are
    /// reset, so the copy is completed like a freshly created draft before issuing. The source
    /// invoice stays untouched. Single transaction: one SaveChangesAsync.
    /// </summary>
    public async Task<Invoice> DuplicateAsync(Guid sourceId)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? source = await db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .Include(i => i.ExemptionReasons)
            .FirstOrDefaultAsync(i => i.Id == sourceId);
        if (source is null)
            throw new InvalidOperationException($"Invoice {sourceId} does not exist.");

        DateTime now = DateTime.UtcNow;
        Invoice copy = new()
        {
            Kind = source.Kind,
            Status = InvoiceStatus.Draft,
            Currency = source.Currency,
            CustomerId = source.CustomerId,
            BuyerName = source.BuyerName,
            BuyerStreet = source.BuyerStreet,
            BuyerHouseNumber = source.BuyerHouseNumber,
            BuyerZipCode = source.BuyerZipCode,
            BuyerCity = source.BuyerCity,
            BuyerCountryCode = source.BuyerCountryCode,
            BuyerVatId = source.BuyerVatId,
            SellerName = source.SellerName,
            SellerStreet = source.SellerStreet,
            SellerHouseNumber = source.SellerHouseNumber,
            SellerZipCode = source.SellerZipCode,
            SellerCity = source.SellerCity,
            SellerCountryCode = source.SellerCountryCode,
            SellerVatId = source.SellerVatId,
            SellerTaxNumber = source.SellerTaxNumber,
            SellerIban = source.SellerIban,
            SellerBic = source.SellerBic,
            Title = source.Title is null ? null! : source.Title + " (Copy)",
            OrderReference = source.OrderReference,
            OriginalInvoiceNumber = source.Kind == InvoiceKind.Invoice ? null : source.OriginalInvoiceNumber,
            PrecedingInvoiceIssueDate = source.Kind == InvoiceKind.Invoice ? null : source.PrecedingInvoiceIssueDate,
            CorrectionReason = source.Kind == InvoiceKind.Invoice ? null : source.CorrectionReason,
            PerformanceDate = null,
            Notes = source.Notes,
            PaymentTermsText = source.PaymentTermsText,
            PaymentTermsDays = source.PaymentTermsDays,
            PaymentMeansCode = source.PaymentMeansCode,
            PrepaidAmount = source.PrepaidAmount,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        int position = 1;
        foreach (InvoiceLine line in source.Lines.OrderBy(l => l.Position))
        {
            InvoiceLine copiedLine = new()
            {
                Position = position++,
                Description = line.Description,
                Detail = line.Detail,
                Quantity = line.Quantity,
                UnitCode = line.UnitCode,
                NetUnitPrice = line.NetUnitPrice,
                VatRate = line.VatRate,
                VatCategory = line.VatCategory,
                PerformanceDate = null,
                BuildingBlockPositionId = line.BuildingBlockPositionId,
            };

            foreach (InvoiceAdjustment adjustment in line.Adjustments)
            {
                // Registered in both collections (as loaded rows are): the invoice fixes up the
                // required InvoiceId, the line fixes up LineId.
                InvoiceAdjustment copied = new()
                {
                    Amount = adjustment.Amount,
                    Percent = adjustment.Percent,
                    Reason = adjustment.Reason,
                };
                copiedLine.Adjustments.Add(copied);
                copy.Adjustments.Add(copied);
            }

            copy.Lines.Add(copiedLine);
        }

        foreach (InvoiceAdjustment adjustment in source.Adjustments.Where(a => a.LineId is null))
        {
            copy.Adjustments.Add(new InvoiceAdjustment
            {
                LineId = null,
                Amount = adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
                VatRate = adjustment.VatRate,
            });
        }

        foreach (InvoiceExemptionReason reason in source.ExemptionReasons)
            copy.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = reason.VatCategory, Reason = reason.Reason });

        db.Invoices.Add(copy);
        await db.SaveChangesAsync();

        return copy;
    }

    // --- Correction ----------------------------------------------------------------

    /// <summary>
    /// Creates a correction invoice (384) as the full mirror of an issued source: every line
    /// quantity sign-flipped (price untouched), every adjustment deep-copied with the sign of
    /// Amount flipped while Percent is carried over unchanged — the engine computes a percent
    /// contribution as base × Percent / 100 against the already-flipped line base, so flipping
    /// the percent too would double-negate it and break the exact cancellation — PrepaidAmount
    /// negated so DuePayable offsets exactly, and the performance dates carried over (the
    /// correction refers to the original's performance).
    /// The header references are pre-filled (BT-25 = the source number, BT-26 = the source issue
    /// date) and the correction reason stays empty until the user fills it in; number, totals
    /// and attachments stay null, so the copy is a fresh draft completed like any other. The
    /// source invoice stays untouched. Single transaction: one SaveChangesAsync.
    /// </summary>
    public async Task<Invoice> CreateCorrectionAsync(Guid sourceId)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Invoice? source = await db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .Include(i => i.ExemptionReasons)
            .FirstOrDefaultAsync(i => i.Id == sourceId);
        if (source is null)
            throw new InvalidOperationException($"Invoice {sourceId} does not exist.");
        if (source.Status != InvoiceStatus.Issued)
            throw new InvalidOperationException("Only issued invoices can be corrected.");

        DateTime now = DateTime.UtcNow;
        Invoice correction = new()
        {
            Kind = InvoiceKind.Correction,
            Status = InvoiceStatus.Draft,
            Currency = source.Currency,
            CustomerId = source.CustomerId,
            BuyerName = source.BuyerName,
            BuyerStreet = source.BuyerStreet,
            BuyerHouseNumber = source.BuyerHouseNumber,
            BuyerZipCode = source.BuyerZipCode,
            BuyerCity = source.BuyerCity,
            BuyerCountryCode = source.BuyerCountryCode,
            BuyerVatId = source.BuyerVatId,
            SellerName = source.SellerName,
            SellerStreet = source.SellerStreet,
            SellerHouseNumber = source.SellerHouseNumber,
            SellerZipCode = source.SellerZipCode,
            SellerCity = source.SellerCity,
            SellerCountryCode = source.SellerCountryCode,
            SellerVatId = source.SellerVatId,
            SellerTaxNumber = source.SellerTaxNumber,
            SellerIban = source.SellerIban,
            SellerBic = source.SellerBic,
            Title = source.Title is null ? null! : source.Title + " (Correction)",
            OrderReference = source.OrderReference,
            OriginalInvoiceNumber = source.Number,
            PrecedingInvoiceIssueDate = source.IssuedAtUtc is { } issuedAtUtc ? DateOnly.FromDateTime(issuedAtUtc) : null,
            PerformanceDate = source.PerformanceDate,
            Notes = source.Notes,
            PaymentTermsText = source.PaymentTermsText,
            PaymentMeansCode = source.PaymentMeansCode,
            PrepaidAmount = -source.PrepaidAmount,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        int position = 1;
        foreach (InvoiceLine line in source.Lines.OrderBy(l => l.Position))
        {
            InvoiceLine copiedLine = new()
            {
                Position = position++,
                Description = line.Description,
                Detail = line.Detail,
                Quantity = -line.Quantity,
                UnitCode = line.UnitCode,
                NetUnitPrice = line.NetUnitPrice,
                VatRate = line.VatRate,
                VatCategory = line.VatCategory,
                PerformanceDate = line.PerformanceDate,
                BuildingBlockPositionId = line.BuildingBlockPositionId,
            };

            foreach (InvoiceAdjustment adjustment in line.Adjustments)
            {
                // Registered in both collections (as loaded rows are): the invoice fixes up the
                // required InvoiceId, the line fixes up LineId.
                InvoiceAdjustment copied = new()
                {
                    Amount = -adjustment.Amount,
                    Percent = adjustment.Percent,
                    Reason = adjustment.Reason,
                };
                copiedLine.Adjustments.Add(copied);
                correction.Adjustments.Add(copied);
            }

            correction.Lines.Add(copiedLine);
        }

        foreach (InvoiceAdjustment adjustment in source.Adjustments.Where(a => a.LineId is null))
        {
            correction.Adjustments.Add(new InvoiceAdjustment
            {
                LineId = null,
                Amount = -adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
                VatRate = adjustment.VatRate,
            });
        }

        foreach (InvoiceExemptionReason reason in source.ExemptionReasons)
            correction.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = reason.VatCategory, Reason = reason.Reason });

        db.Invoices.Add(correction);
        await db.SaveChangesAsync();

        return correction;
    }

    // --- Merge drafts ----------------------------------------------------------

    /// <summary>
    /// Validates merge eligibility (>= 2 unique draft invoices, no corrections, with the same
    /// kind, buyer and currency) and returns each source's document-level adjustments. AllDocumentAdjustmentsEqual
    /// is true when every source carries the same multiset of (type, value, VAT rate, reason);
    /// in that case the UI can skip the conflict modal. Re-runs the full validation, so a draft
    /// edited or issued between selection and click is rejected here with a clear message.
    /// </summary>
    public async Task<MergeInvoicesPreviewDto> GetMergePreviewAsync(IReadOnlyList<Guid> sourceInvoiceIds)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        List<Invoice> sources = await LoadSourcesForMergeAsync(db, sourceInvoiceIds);

        return new MergeInvoicesPreviewDto
        {
            AllDocumentAdjustmentsEqual = DocumentAdjustmentsEqual(sources),
            Sources = sources
                .Select(source => new MergeSourcePreviewDto
                {
                    InvoiceId = source.Id,
                    Label = source.Number ?? $"Draft ({source.CreatedAtUtc:yyyy-MM-dd}) — {source.BuyerName}",
                    DocumentAdjustments = source.Adjustments
                        .Where(a => a.LineId is null)
                        .Select(ToAdjustmentDto)
                        .ToList(),
                })
                .ToList(),
        };
    }

    /// <summary>
    /// Merges draft invoices into one new draft invoice: header from the first selected source
    /// (primary), lines concatenated in selection order and renumbered 1..n, line-level adjustments
    /// follow their lines, checked document-level adjustments copied as new rows (identical copies
    /// are kept when checked from multiple sources — no dedupe), PrepaidAmount summed, order
    /// references joined with "; ", notes empty. Source invoices stay untouched editable drafts.
    /// Single transaction: one SaveChangesAsync.
    /// </summary>
    public async Task<InvoiceDto> MergeDraftsAsync(IReadOnlyList<Guid> sourceInvoiceIds, IReadOnlyList<Guid>? keptDocumentAdjustmentIds = null)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        List<Invoice> sources = await LoadSourcesForMergeAsync(db, sourceInvoiceIds);
        HashSet<Guid>? keptIds = ResolveKeptDocumentAdjustmentIds(sources, keptDocumentAdjustmentIds);

        if (sources.Sum(s => s.Lines.Count) == 0)
            throw new InvalidOperationException("The selected invoices have no lines.");

        Invoice primary = sources[0];
        DateTime now = DateTime.UtcNow;
        Invoice merged = new()
        {
            Kind = primary.Kind,
            Status = InvoiceStatus.Draft,
            Currency = primary.Currency,
            CustomerId = primary.CustomerId,
            BuyerName = primary.BuyerName,
            BuyerStreet = primary.BuyerStreet,
            BuyerHouseNumber = primary.BuyerHouseNumber,
            BuyerZipCode = primary.BuyerZipCode,
            BuyerCity = primary.BuyerCity,
            BuyerCountryCode = primary.BuyerCountryCode,
            BuyerVatId = primary.BuyerVatId,
            SellerName = primary.SellerName,
            SellerStreet = primary.SellerStreet,
            SellerHouseNumber = primary.SellerHouseNumber,
            SellerZipCode = primary.SellerZipCode,
            SellerCity = primary.SellerCity,
            SellerCountryCode = primary.SellerCountryCode,
            SellerVatId = primary.SellerVatId,
            SellerTaxNumber = primary.SellerTaxNumber,
            SellerIban = primary.SellerIban,
            SellerBic = primary.SellerBic,
            PaymentTermsText = primary.PaymentTermsText,
            PaymentMeansCode = primary.PaymentMeansCode,
            PrepaidAmount = sources.Sum(s => s.PrepaidAmount),
            OrderReference = JoinReferencesInSourceOrder(sources.Select(s => s.OrderReference), primary.OrderReference),
            OriginalInvoiceNumber = JoinReferencesInSourceOrder(sources.Select(s => s.OriginalInvoiceNumber), primary.OriginalInvoiceNumber),
            // Set performance date to the latest date among all sources
            PerformanceDate = sources.Max(s => s.PerformanceDate),
            Notes = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        int position = 1;
        foreach (Invoice source in sources)
        {
            foreach (InvoiceLine line in source.Lines.OrderBy(l => l.Position))
            {
                InvoiceLine mergedLine = new()
                {
                    Position = position++,
                    Description = line.Description,
                    Detail = line.Detail,
                    Quantity = line.Quantity,
                    UnitCode = line.UnitCode,
                    NetUnitPrice = line.NetUnitPrice,
                    VatRate = line.VatRate,
                    VatCategory = line.VatCategory,
                    PerformanceDate = line.PerformanceDate,
                    BuildingBlockPositionId = line.BuildingBlockPositionId,
                };

                foreach (InvoiceAdjustment adjustment in line.Adjustments)
                {
                    // Registered in both collections (as loaded rows are): the invoice fixes up the
                    // required InvoiceId, the line fixes up LineId.
                    InvoiceAdjustment copied = new()
                    {
                        Amount = adjustment.Amount,
                        Percent = adjustment.Percent,
                        Reason = adjustment.Reason,
                    };
                    mergedLine.Adjustments.Add(copied);
                    merged.Adjustments.Add(copied);
                }

                merged.Lines.Add(mergedLine);
            }
        }

        foreach (Invoice source in sources)
        {
            foreach (InvoiceAdjustment adjustment in source.Adjustments.Where(a => a.LineId is null))
            {
                if (keptIds is not null && !keptIds.Contains(adjustment.Id))
                    continue;

                merged.Adjustments.Add(new InvoiceAdjustment
                {
                    LineId = null,
                    Amount = adjustment.Amount,
                    Percent = adjustment.Percent,
                    Reason = adjustment.Reason,
                    VatRate = adjustment.VatRate,
                });
            }
        }

        // Keep an exemption reason only while every source agrees on the same reason for that
        // category; differing or missing values are dropped so the issue gate makes the user
        // state one for the merged document.
        foreach (InvoiceExemptionReason reason in primary.ExemptionReasons.Where(r => sources.All(s =>
            s.ExemptionReasons.FirstOrDefault(x => x.VatCategory == r.VatCategory)?.Reason == r.Reason)))
            merged.ExemptionReasons.Add(new InvoiceExemptionReason { VatCategory = reason.VatCategory, Reason = reason.Reason });

        db.Invoices.Add(merged);
        await db.SaveChangesAsync();

        return ToDto(merged);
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
    /// alpha-2 code, the performance date (BT-72) is set, the seller VAT ID is set and payment
    /// means 58/30 carry a seller IBAN. Lines in exemption categories (E/AE/G/K) require the
    /// document-level exemption reason (BT-120), and reverse charge additionally requires the
    /// buyer's VAT ID. Corrections additionally require the original invoice number (BT-25) and
    /// a correction reason; credit notes require the original invoice number (BT-25).
    /// Throws InvoiceCalculationException with user-facing messages.
    /// </summary>
    public void ValidateForIssue(Invoice invoice)
    {
        if (invoice.Lines.Count == 0)
            throw new InvoiceCalculationException("The invoice has no lines.");

        if (invoice.PerformanceDate is null)
            throw new InvoiceCalculationException("Performance date is required (set it on the invoice).");

        if (invoice.Kind == InvoiceKind.Correction)
        {
            if (string.IsNullOrWhiteSpace(invoice.OriginalInvoiceNumber))
                throw new InvoiceCalculationException("The original invoice number is required for a correction invoice (BT-25).");
            if (string.IsNullOrWhiteSpace(invoice.CorrectionReason))
                throw new InvoiceCalculationException("The reason for correction is required.");
        }
        else if (invoice.Kind == InvoiceKind.CreditNote && string.IsNullOrWhiteSpace(invoice.OriginalInvoiceNumber))
        {
            throw new InvoiceCalculationException("The original invoice number is required for a credit note (BT-25).");
        }

        if (string.IsNullOrWhiteSpace(invoice.BuyerName))
            throw new InvoiceCalculationException("Buyer name is required (set it in the buyer card).");
        if (string.IsNullOrWhiteSpace(invoice.BuyerStreet))
            throw new InvoiceCalculationException("Buyer street is required (set it in the buyer card).");
        if (string.IsNullOrWhiteSpace(invoice.BuyerZipCode))
            throw new InvoiceCalculationException("Buyer zip code is required (set it in the buyer card).");
        if (string.IsNullOrWhiteSpace(invoice.BuyerCity))
            throw new InvoiceCalculationException("Buyer city is required (set it in the buyer card).");
        if (string.IsNullOrWhiteSpace(invoice.BuyerCountryCode))
            throw new InvoiceCalculationException("Buyer country code is required (set it in the buyer card).");

        // Runs the engine's own validation (signs, XOR, rates); rethrows its user-facing messages.
        InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(invoice));

        if (invoice.BuyerCountryCode.Length != 2)
            throw new InvoiceCalculationException($"Buyer country code '{invoice.BuyerCountryCode}' must be a 2-letter ISO code.");

        if (string.IsNullOrWhiteSpace(invoice.SellerVatId))
            throw new InvoiceCalculationException("Seller VAT ID is missing (set it in the invoice settings).");

        // Factur-X BR-E/AE/G/IC-10: a VAT breakdown (BG-23) with category E/AE/G/K must carry an
        // exemption reason (BT-120) — one reason per used category, emitted on that category's
        // ApplicableTradeTax element.
        foreach (VatCategory category in invoice.Lines.Select(l => l.VatCategory).Distinct()
                     .Where(c => c.RequiresExemptionReason()).Order())
        {
            if (string.IsNullOrWhiteSpace(invoice.ExemptionReasons
                    .FirstOrDefault(e => e.VatCategory == category)?.Reason))
                throw new InvoiceCalculationException(
                    $"An exemption reason (BT-120) is required for VAT category {category.ToCode()} (set it on the invoice).");
        }

        // Factur-X BR-AE-08: reverse charge requires the buyer's VAT registration.
        if (invoice.Lines.Any(l => l.VatCategory == VatCategory.ReverseCharge) && string.IsNullOrWhiteSpace(invoice.BuyerVatId))
            throw new InvoiceCalculationException("Buyer VAT ID is required for reverse charge (AE) invoices (set it in the buyer card).");

        if ((invoice.PaymentMeansCode == "58" || invoice.PaymentMeansCode == "30") && string.IsNullOrWhiteSpace(invoice.SellerIban))
            throw new InvoiceCalculationException($"Payment means {invoice.PaymentMeansCode} requires a seller IBAN (set it in the invoice settings).");

        // If the payment terms text contains the {days} placeholder, the payment target (days) must be set on the invoice.
        if (PaymentTerms.ContainsDaysPlaceholder(invoice.PaymentTermsText) && invoice.PaymentTermsDays is null)
            throw new InvoiceCalculationException(
                $"The payment terms text contains {PaymentTerms.DaysPlaceholder} but no payment target (days) is set " +
                "(set the payment target on the invoice or remove the placeholder).");
    }

    // --- Helpers ---------------------------------------------------------------

    private async Task<Invoice> LoadDraftForUpdateAsync(InvoicingDbContext db, Guid invoiceId)
    {
        Invoice? invoice = await db.Invoices.AsTracking()
            .Include(i => i.Lines)
            .Include(i => i.Adjustments)
            .Include(i => i.ExemptionReasons)
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null)
            throw new InvalidOperationException($"Invoice {invoiceId} does not exist.");
        if (invoice.Status != InvoiceStatus.Draft)
            throw new InvalidOperationException("Only draft invoices can be modified.");

        return invoice;
    }

    /// <summary>
    /// Loads the selected invoices in selection order (primary = first selected) and validates
    /// merge eligibility: >= 2 unique ids, all exist, all drafts, no corrections, same
    /// kind/buyer/currency.
    /// </summary>
    private async Task<List<Invoice>> LoadSourcesForMergeAsync(InvoicingDbContext db, IReadOnlyList<Guid> sourceInvoiceIds)
    {
        if (sourceInvoiceIds is null || sourceInvoiceIds.Count < 2)
            throw new ArgumentException("At least two invoices must be selected to merge.");

        Guid? duplicatedId = sourceInvoiceIds.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicatedId is not null)
            throw new ArgumentException($"Invoice {duplicatedId} is selected more than once.");

        List<Invoice> loaded = await db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .Include(i => i.ExemptionReasons)
            .Where(i => sourceInvoiceIds.Contains(i.Id))
            .ToListAsync();

        if (loaded.Count != sourceInvoiceIds.Count)
        {
            Guid missingId = sourceInvoiceIds.First(id => loaded.All(i => i.Id != id));
            throw new InvalidOperationException($"Invoice {missingId} does not exist.");
        }

        // Preserve the selection order: the primary is the first selected invoice.
        Dictionary<Guid, Invoice> byId = loaded.ToDictionary(i => i.Id);
        List<Invoice> sources = [.. sourceInvoiceIds.Select(id => byId[id])];

        if (sources.Any(i => i.Status != InvoiceStatus.Draft))
            throw new InvalidOperationException("Only draft invoices can be merged.");

        // Merge drops correction reference fields (CorrectionReason / PrecedingInvoiceIssueDate)
        // and truncates the OriginalInvoiceNumber join silently (audit M3), which would make the
        // merged correction un-issuable — corrections therefore cannot participate in merging.
        if (sources.Any(i => i.Kind == InvoiceKind.Correction))
            throw new InvalidOperationException("Invoice corrections cannot be merged.");

        if (sources.Select(i => i.Kind).Distinct().Count() > 1)
            throw new InvalidOperationException(
                $"All selected invoices must have the same kind ({string.Join(", ", sources.Select(i => i.Kind).Distinct())}).");

        Invoice primary = sources[0];
        foreach (Invoice source in sources.Skip(1))
        {
            if (!BuyersEqual(primary, source))
                throw new InvalidOperationException(
                    $"All selected invoices must have the same buyer ({primary.BuyerName} vs {source.BuyerName}).");
        }

        if (sources.Select(i => i.Currency).Distinct().Count() > 1)
            throw new InvalidOperationException(
                $"All selected invoices must use the same currency ({string.Join(", ", sources.Select(i => i.Currency).Distinct())}).");

        return sources;
    }

    /// <summary>
    /// null → keep every document-level adjustment of all sources. Otherwise each id must be a
    /// document-level adjustment of one of the sources (and appear at most once); returned as a set.
    /// </summary>
    private static HashSet<Guid>? ResolveKeptDocumentAdjustmentIds(List<Invoice> sources, IReadOnlyList<Guid>? keptDocumentAdjustmentIds)
    {
        if (keptDocumentAdjustmentIds is null)
            return null;

        Guid? duplicatedId = keptDocumentAdjustmentIds.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicatedId is not null)
            throw new ArgumentException($"The document adjustment {duplicatedId} is selected more than once.");

        HashSet<Guid> knownIds = [.. sources.SelectMany(s => s.Adjustments.Where(a => a.LineId is null).Select(a => a.Id))];
        if (keptDocumentAdjustmentIds.Any(id => !knownIds.Contains(id)))
        {
            Guid unknownId = keptDocumentAdjustmentIds.First(id => !knownIds.Contains(id));
            throw new ArgumentException($"Unknown document adjustment {unknownId}.");
        }

        return [.. keptDocumentAdjustmentIds];
    }

    /// <summary>Same buyer ⇔ same CustomerId and all 7 buyer snapshot fields equal (string equality as stored).</summary>
    private static bool BuyersEqual(Invoice a, Invoice b) =>
        a.CustomerId == b.CustomerId
        && a.BuyerName == b.BuyerName
        && a.BuyerStreet == b.BuyerStreet
        && a.BuyerHouseNumber == b.BuyerHouseNumber
        && a.BuyerZipCode == b.BuyerZipCode
        && a.BuyerCity == b.BuyerCity
        && a.BuyerCountryCode == b.BuyerCountryCode
        && a.BuyerVatId == b.BuyerVatId;

    /// <summary>
    /// Non-empty values joined with "; " in source order; falls back to the primary's value when
    /// the join exceeds 64 chars (OriginalInvoiceNumber is MaxLength(64)).
    /// </summary>
    private static string? JoinReferencesInSourceOrder(IEnumerable<string?> values, string? primaryValue)
    {
        List<string> nonEmpty = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .ToList();
        if (nonEmpty.Count == 0)
            return null;

        string joined = string.Join("; ", nonEmpty);
        return joined.Length <= 64 ? joined : primaryValue;
    }

    /// <summary>Equivalence key of a document-level adjustment (design §1.4): signed value, VAT rate, reason.</summary>
    private static (decimal Value, decimal? VatRate, string Reason) AdjustmentKey(InvoiceAdjustment adjustment)
    {
        // Amount XOR Percent is enforced at write time; both being null would be corrupt data.
        decimal value = adjustment.Amount ?? adjustment.Percent
            ?? throw new InvalidOperationException($"Adjustment '{adjustment.Reason}' has neither an amount nor a percent.");

        return (value, adjustment.VatRate, adjustment.Reason);
    }

    /// <summary>True when every source carries the same multiset of document-level adjustment keys (order-insensitive, multiplicities count).</summary>
    private static bool DocumentAdjustmentsEqual(List<Invoice> sources)
    {
        List<List<(decimal Value, decimal? VatRate, string Reason)>> keyLists = sources
            .Select(source => source.Adjustments
                .Where(a => a.LineId is null)
                .Select(AdjustmentKey)
                .OrderBy(key => key.Value)
                .ThenBy(key => key.VatRate ?? -1m)
                .ThenBy(key => key.Reason, StringComparer.Ordinal)
                .ToList())
            .ToList();

        return keyLists.All(keys => keys.SequenceEqual(keyLists[0]));
    }

    private static (string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId, int? PaymentTermsDays)
        ResolveAdHocBuyer(CreateInvoiceRequest request)
    {
        ValidateBuyerFields(request.BuyerName, request.BuyerStreet, request.BuyerZipCode, request.BuyerCity, request.BuyerCountryCode);

        return (
            request.BuyerName!.Trim(),
            request.BuyerStreet!.Trim(),
            request.BuyerHouseNumber.NullIfEmpty(),
            request.BuyerZipCode!.Trim(),
            request.BuyerCity!.Trim(),
            request.BuyerCountryCode!.Trim().ToUpperInvariant(),
            request.BuyerVatId,
            null,
            null);
    }

    private async Task<(string Name, string Street, string? HouseNumber, string ZipCode, string City, string CountryCode, string? VatId, Guid? CustomerId, int? PaymentTermsDays)>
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

        return (customer.CanonicalName, billing.Street, billing.HouseNumber, billing.ZipCode, billing.City, countryCode, customer.VatId, customer.Id, customer.PaymentTermsDays);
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
        Title = invoice.Title,
        OrderReference = invoice.OrderReference,
        OriginalInvoiceNumber = invoice.OriginalInvoiceNumber,
        PrecedingInvoiceIssueDate = invoice.PrecedingInvoiceIssueDate,
        CorrectionReason = invoice.CorrectionReason,
        ExemptionReasons = [.. invoice.ExemptionReasons.Select(e => new InvoiceExemptionReasonDto
        {
            VatCategory = e.VatCategory,
            Reason = e.Reason,
        })],
        PerformanceDate = invoice.PerformanceDate,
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
        PaymentTermsDays = invoice.PaymentTermsDays,
        DueDate = invoice.DueDate,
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
                PerformanceDate = l.PerformanceDate,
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
        Amount = adjustment.Amount,
        Percent = adjustment.Percent,
        Reason = adjustment.Reason,
        VatRate = adjustment.VatRate,
    };
}
