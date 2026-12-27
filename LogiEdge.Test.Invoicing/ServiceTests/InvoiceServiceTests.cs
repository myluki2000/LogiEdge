using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Dto;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceServiceTests : IAsyncLifetime
{
    private readonly ServiceTestDatabase db = new();
    private InvoiceSettingsService settings = null!;
    private BuildingBlockService blocks = null!;
    private InvoiceService invoices = null!;
    private LogiEdge.CustomerService.Services.CustomerManagementService customers = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        settings = new InvoiceSettingsService(db.Invoicing);
        blocks = new BuildingBlockService(db.Invoicing);
        customers = new LogiEdge.CustomerService.Services.CustomerManagementService(db.Customers);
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
            DefaultPaymentTermsText = "Zahlbar innerhalb 30 Tagen netto",
        });
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task CreateAsync_KnownCustomer_PrefillsBuyerSnapshotWithVatIdAndResolvedCountry()
    {
        Guid customerId = await AddCustomerAsync("Muster GmbH", "Deutschland", "DE123456789");

        InvoiceDto dto = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerId, OrderReference = "SO-100" });

        Assert.Equal(InvoiceStatus.Draft, dto.Status);
        Assert.Null(dto.Number);
        Assert.Equal(customerId, dto.CustomerId);
        Assert.Equal("Muster GmbH", dto.BuyerName);
        Assert.Equal("Bahnhofstraße", dto.BuyerStreet);
        Assert.Equal("5", dto.BuyerHouseNumber);
        Assert.Equal("10115", dto.BuyerZipCode);
        Assert.Equal("Berlin", dto.BuyerCity);
        Assert.Equal("DE", dto.BuyerCountryCode);
        Assert.Equal("DE123456789", dto.BuyerVatId);

        // Seller snapshot + defaults come from the settings.
        Assert.Equal("LogiEdge GmbH", dto.SellerName);
        Assert.Equal("DE987654321", dto.SellerVatId);
        Assert.Equal("DE02120300000000202051", dto.SellerIban);
        Assert.Equal("Zahlbar innerhalb 30 Tagen netto", dto.PaymentTermsText);
        Assert.Equal("58", dto.PaymentMeansCode);
        Assert.Equal("EUR", dto.Currency);
    }

    [Fact]
    public async Task GetBuyerChangesAsync_NullWhileUnchanged_ThenCurrentSnapshotAfterCustomerChanges()
    {
        Guid customerId = await AddCustomerAsync("Muster GmbH", "Deutschland", "DE123456789");
        InvoiceDto invoice = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerId });

        Assert.Null(await invoices.GetBuyerChangesAsync(invoice.Id));

        await customers.SetBillingAddressAsync(customerId, new AddressDto
        {
            Street = "Hafenstraße",
            HouseNumber = "22",
            ZipCode = "20359",
            City = "Hamburg",
            Country = "Deutschland",
        });
        await customers.UpdateCustomerAsync(customerId, "Muster GmbH & Co. KG", "Muster", null);

        CustomerBuyerSnapshotDto? changes = await invoices.GetBuyerChangesAsync(invoice.Id);
        Assert.NotNull(changes);
        Assert.Equal("Muster GmbH & Co. KG", changes!.Name);
        Assert.Equal("Hafenstraße", changes.Street);
        Assert.Equal("22", changes.HouseNumber);
        Assert.Equal("20359", changes.ZipCode);
        Assert.Equal("Hamburg", changes.City);
        Assert.Equal("DE", changes.CountryCode);
        Assert.Null(changes.VatId);

        // The invoice snapshot itself is never auto-updated by the check.
        InvoiceDto? reloaded = await invoices.GetAsync(invoice.Id);
        Assert.Equal("Muster GmbH", reloaded!.BuyerName);
        Assert.Equal("Bahnhofstraße", reloaded.BuyerStreet);
        Assert.Equal("DE123456789", reloaded.BuyerVatId);
    }

    [Fact]
    public async Task GetBuyerChangesAsync_AdHocInvoiceWithoutCustomer_ReturnsNull()
    {
        InvoiceDto invoice = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "AdHoc AG",
            BuyerStreet = "Hauptstraße",
            BuyerZipCode = "80331",
            BuyerCity = "München",
            BuyerCountryCode = "DE",
        });

        Assert.Null(invoice.CustomerId);
        Assert.Null(await invoices.GetBuyerChangesAsync(invoice.Id));
    }

    [Fact]
    public async Task CreateAsync_AdHocBuyer_UsesProvidedFields()
    {
        InvoiceDto dto = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            Kind = InvoiceKind.CreditNote,
            BuyerName = "AdHoc AG",
            BuyerStreet = "Hauptstraße",
            BuyerHouseNumber = "12",
            BuyerZipCode = "80331",
            BuyerCity = "München",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE555444333",
        });

        Assert.Equal(InvoiceKind.CreditNote, dto.Kind);
        Assert.Null(dto.CustomerId);
        Assert.Equal("AdHoc AG", dto.BuyerName);
        Assert.Equal("München", dto.BuyerCity);
        Assert.Equal("DE555444333", dto.BuyerVatId);
        Assert.Equal("LogiEdge GmbH", dto.SellerName);
    }

    [Fact]
    public async Task CreateAsync_KnownCustomerWithoutResolvableCountry_Throws()
    {
        Guid customerId = await AddCustomerAsync("Alien Corp", "Mars", null);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerId }));
        Assert.Contains("Mars", exception.Message);
    }

    [Fact]
    public async Task UpdateDraft_ReplacesContentAndRenumbersPositions()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());

        InvoiceDto updated = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = "Geänderter Käufer",
            BuyerStreet = "Neue Straße",
            BuyerZipCode = "12345",
            BuyerCity = "Neustadt",
            BuyerCountryCode = "DE",
            PerformanceDate = new DateOnly(2026, 11, 18),
            Notes = "Danke für den Auftrag",
            PaymentTermsText = "Sofort fällig",
            PaymentMeansCode = "30",
            PrepaidAmount = 50m,
            Lines =
            [
                new()
                {
                    Id = Guid.NewGuid(),
                    Description = "Zeile A",
                    Quantity = 2m,
                    NetUnitPrice = 100m,
                    VatRate = 19m,
                    Adjustments = [new() { Percent = -10m, Reason = "Rabatt" }],
                },
                new() { Id = Guid.NewGuid(), Description = "Zeile B", NetUnitPrice = 50m, VatRate = 7m },
            ],
            DocumentAdjustments = [new() { Amount = 5m, Reason = "Verpackung", VatRate = 19m }],
        });

        Assert.Equal(["Zeile A", "Zeile B"], updated.Lines.Select(l => l.Description));
        Assert.Equal([1, 2], updated.Lines.Select(l => l.Position));
        Assert.Equal("Geänderter Käufer", updated.BuyerName);
        Assert.Equal("Danke für den Auftrag", updated.Notes);
        Assert.Equal(50m, updated.PrepaidAmount);

        InvoiceAdjustmentDto lineAdjustment = Assert.Single(updated.Adjustments, a => a.LineId is not null);
        Assert.Equal("Rabatt", lineAdjustment.Reason);
        Assert.Equal(updated.Lines[0].Id, lineAdjustment.LineId);
        InvoiceAdjustmentDto documentAdjustment = Assert.Single(updated.Adjustments, a => a.LineId is null);

        // Totals are only set at issue.
        Assert.Null(updated.GrandTotalAmount);

        InvoiceDto? reloaded = await invoices.GetAsync(created.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(2, reloaded!.Lines.Count);
    }

    [Fact]
    public async Task UpdateDraft_ExistingLineKeepsItsIdAcrossUpdates()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        Guid lineA = Guid.NewGuid();
        Guid lineB = Guid.NewGuid();

        InvoiceDto firstUpdate = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines = [new() { Id = lineA, Description = "Zeile A", NetUnitPrice = 100m, VatRate = 19m }],
        });
        Assert.Equal(lineA, Assert.Single(firstUpdate.Lines).Id);

        InvoiceDto secondUpdate = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines =
            [
                new() { Id = lineA, Description = "Zeile A geändert", NetUnitPrice = 100m, VatRate = 19m },
                new() { Id = lineB, Description = "Zeile B", NetUnitPrice = 50m, VatRate = 7m },
            ],
        });

        Assert.Equal([lineA, lineB], secondUpdate.Lines.Select(l => l.Id));
        Assert.Equal([1, 2], secondUpdate.Lines.Select(l => l.Position));
        Assert.Equal(["Zeile A geändert", "Zeile B"], secondUpdate.Lines.Select(l => l.Description));
    }

    [Fact]
    public async Task UpdateDraft_ReorderingLines_SavesWithoutCircularIndexDependency()
    {
        // Regression: reordering (a swap/rotation of unique (InvoiceId, Position) values between
        // Modified rows) used to fail with EF's "circular dependency detected in the data to be
        // saved" — UpdateAsync now shuffles the positions out of the way in a throwaway save first.
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        Guid lineA = Guid.NewGuid();
        Guid lineB = Guid.NewGuid();
        Guid lineC = Guid.NewGuid();

        UpdateInvoiceRequest Initial() => new()
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines =
            [
                new() { Id = lineA, Description = "Zeile A", NetUnitPrice = 100m, VatRate = 19m },
                new() { Id = lineB, Description = "Zeile B", NetUnitPrice = 50m, VatRate = 19m },
                new() { Id = lineC, Description = "Zeile C", NetUnitPrice = 25m, VatRate = 19m },
            ],
        };
        await invoices.UpdateAsync(created.Id, Initial());

        // Rotate C to the front and swap A/B — a rotation plus a swap, the worst case for the
        // unique index sort.
        UpdateInvoiceRequest Reordered() => new()
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines =
            [
                new() { Id = lineC, Description = "Zeile C", NetUnitPrice = 25m, VatRate = 19m },
                new() { Id = lineB, Description = "Zeile B", NetUnitPrice = 50m, VatRate = 19m },
                new() { Id = lineA, Description = "Zeile A", NetUnitPrice = 100m, VatRate = 19m },
            ],
        };
        InvoiceDto reordered = await invoices.UpdateAsync(created.Id, Reordered());

        Assert.Equal([lineC, lineB, lineA], reordered.Lines.Select(l => l.Id));
        Assert.Equal([1, 2, 3], reordered.Lines.Select(l => l.Position));
        Assert.Equal(["Zeile C", "Zeile B", "Zeile A"], reordered.Lines.Select(l => l.Description));

        InvoiceDto? reloaded = await invoices.GetAsync(created.Id);
        Assert.Equal([lineC, lineB, lineA], reloaded!.Lines.OrderBy(l => l.Position).Select(l => l.Id));
    }

    [Fact]
    public async Task UpdateDraft_SyncsLinesById_RemovesMissingAndAdoptsNewIds()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        Guid lineA = Guid.NewGuid();
        Guid lineB = Guid.NewGuid();
        Guid lineC = Guid.NewGuid();

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines =
            [
                new() { Id = lineA, Description = "Zeile A", NetUnitPrice = 100m, VatRate = 19m },
                new() { Id = lineB, Description = "Zeile B", NetUnitPrice = 50m, VatRate = 7m },
            ],
        });

        InvoiceDto synced = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines =
            [
                new() { Id = lineB, Description = "Zeile B", NetUnitPrice = 50m, VatRate = 7m },
                new() { Id = lineC, Description = "Zeile C", NetUnitPrice = 25m, VatRate = 19m },
            ],
        });

        Assert.Equal([lineB, lineC], synced.Lines.Select(l => l.Id));
        Assert.Equal([1, 2], synced.Lines.Select(l => l.Position));
    }

    [Fact]
    public async Task UpdateDelete_InsertsOnNonDraft_Throw()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        await MarkIssuedAsync(created.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
            {
                BuyerName = "X", BuyerStreet = "Y", BuyerZipCode = "1", BuyerCity = "Z", BuyerCountryCode = "DE",
                PerformanceDate = new DateOnly(2026, 11, 18),
            }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.DeleteAsync(created.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.InsertPositionFromBlockAsync(created.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task DeleteDraft_RemovesInvoiceAndCascadesLinesAndAdjustments()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines =
            [
                new()
                {
                    Id = Guid.NewGuid(),
                    Description = "Zeile A",
                    Quantity = 2m,
                    NetUnitPrice = 100m,
                    VatRate = 19m,
                    Adjustments = [new() { Percent = -10m, Reason = "Rabatt" }],
                },
                new() { Id = Guid.NewGuid(), Description = "Zeile B", NetUnitPrice = 50m, VatRate = 19m },
            ],
            DocumentAdjustments = [new() { Amount = -5m, Reason = "Skonto" }],
        });

        await invoices.DeleteAsync(created.Id);

        Assert.Null(await invoices.GetAsync(created.Id));

        // Lines and adjustments cascade with the invoice (EF DeleteBehavior.Cascade).
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Assert.False(await ctx.InvoiceLines.AnyAsync(l => l.InvoiceId == created.Id));
        Assert.False(await ctx.InvoiceAdjustments.AnyAsync(a => a.InvoiceId == created.Id));

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.DeleteAsync(created.Id));
    }

    [Fact]
    public async Task DeleteAsync_Issued_ThrowsWithClearMessage()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        await MarkIssuedAsync(created.Id, "RE-2026-0011");

        InvalidOperationException issuedException =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.DeleteAsync(created.Id));
        Assert.Contains("Only draft", issuedException.Message);

        // The invoice itself must still exist untouched.
        InvoiceDto? reloaded = await invoices.GetAsync(created.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(InvoiceStatus.Issued, reloaded!.Status);
    }

    [Fact]
    public async Task InsertPositionFromBlock_DeepCopy_EditingInvoiceLeavesBlockUntouched()
    {
        BuildingBlockPositionDto block = await blocks.CreatePositionAsync(new BuildingBlockPositionRequest
        {
            Name = "Zubehör",
            Description = "Montagematerial",
            Quantity = 1m,
            NetUnitPrice = 42.50m,
            VatRate = 19m,
            Adjustments =
            [
                new() { Percent = -10m, Reason = "Rabatt" },
                new() { Amount = 3m, Reason = "Zuschlag" },
            ],
        });

        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        InvoiceDto withLine = await invoices.InsertPositionFromBlockAsync(created.Id, block.Id);

        InvoiceLineDto line = Assert.Single(withLine.Lines);
        Assert.Equal("Montagematerial", line.Description);
        Assert.Equal(block.Id, line.BuildingBlockPositionId);
        Assert.Equal(42.50m, line.NetUnitPrice);

        // The embedded adjustments were deep-copied as line-level adjustments (new ids).
        List<InvoiceAdjustmentDto> lineAdjustments = withLine.Adjustments.Where(a => a.LineId is not null).ToList();
        Assert.Equal(2, lineAdjustments.Count);
        Assert.All(lineAdjustments, a => Assert.NotEqual(block.Adjustments[0].Id, a.Id));

        // Edit the invoice line: replace all lines with different content.
        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Komplett ersetzt", NetUnitPrice = 1m, VatRate = 0m }],
        });

        // The block is untouched: same values and the same embedded adjustment ids.
        BuildingBlockPositionDto? reloadedBlock = await blocks.GetPositionAsync(block.Id);
        Assert.NotNull(reloadedBlock);
        Assert.Equal("Zubehör", reloadedBlock!.Name);
        Assert.Equal(42.50m, reloadedBlock.NetUnitPrice);
        Assert.Equal(block.Adjustments.Select(a => a.Id).OrderBy(x => x), reloadedBlock.Adjustments.Select(a => a.Id).OrderBy(x => x));
    }

    [Fact]
    public async Task InsertAdjustmentFromBlock_BothLevels_DeepCopyAndValidation()
    {
        BuildingBlockAdjustmentDto block = await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "Sonder-Rabatt 10 %",
            Percent = -10m,
            Reason = "Sonderrabatt",
            VatRate = 19m,
        });

        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        InvoiceDto withLine = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Zeile", NetUnitPrice = 100m, VatRate = 19m }],
        });

        InvoiceDto withDocumentAdjustment = await invoices.InsertAdjustmentFromBlockAsync(created.Id, block.Id);
        InvoiceAdjustmentDto documentAdjustment = Assert.Single(withDocumentAdjustment.Adjustments);
        Assert.Null(documentAdjustment.LineId);
        Assert.Equal(-10m, documentAdjustment.Percent);
        Assert.Equal(19m, documentAdjustment.VatRate);

        InvoiceDto withLineAdjustment = await invoices.InsertAdjustmentFromBlockAsync(created.Id, block.Id, withLine.Lines[0].Id);
        InvoiceAdjustmentDto lineAdjustment = Assert.Single(withLineAdjustment.Adjustments, a => a.LineId is not null);
        Assert.Equal(withLine.Lines[0].Id, lineAdjustment.LineId);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.InsertAdjustmentFromBlockAsync(created.Id, block.Id, Guid.NewGuid()));

        // Replace the invoice adjustments; the block itself must stay untouched.
        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Zeile", NetUnitPrice = 100m, VatRate = 19m }],
        });

        BuildingBlockAdjustmentDto? reloadedBlock = await blocks.GetAdjustmentAsync(block.Id);
        Assert.NotNull(reloadedBlock);
        Assert.Equal(-10m, reloadedBlock!.Percent);
        Assert.Equal("Sonderrabatt", reloadedBlock.Reason);
    }

    [Fact]
    public async Task ListAsync_ReturnsLightEntriesNewestFirst()
    {
        InvoiceDto first = await invoices.CreateAsync(AdHocRequest());
        await Task.Delay(20); // distinct CreatedAtUtc ordering
        InvoiceDto second = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Zweiter", BuyerStreet = "Str.", BuyerZipCode = "1", BuyerCity = "Stadt", BuyerCountryCode = "DE",
        });

        List<InvoiceListEntryDto> entries = (await invoices.ListAsync(new InvoiceListQuery())).Items;

        Assert.Equal(2, entries.Count);
        Assert.Equal([second.Id, first.Id], entries.Select(e => e.Id));
        Assert.All(entries, e => Assert.False(string.IsNullOrEmpty(e.BuyerName)));
    }

    [Fact]
    public async Task SetTitleAsync_SetsUserFacingTitle_AndThrowsForUnknownId()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());

        await invoices.SetTitleAsync(created.Id, "Q4 Sonderrechnung Musterkunde");

        InvoiceDto? fetched = await invoices.GetAsync(created.Id);
        Assert.Equal("Q4 Sonderrechnung Musterkunde", fetched!.Title);

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.SetTitleAsync(Guid.NewGuid(), "Kein Beleg"));
    }

    [Fact]
    public async Task ValidateForIssue_MissingPerformanceDate_Throws()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Zeile", NetUnitPrice = 100m, VatRate = 19m }],
        });

        // Simulate a draft that never got a performance date (e.g. created before the field existed).
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == created.Id);
        invoice.PerformanceDate = null;
        await ctx.SaveChangesAsync();

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("Performance date", exception.Message);
    }

    [Fact]
    public async Task UpdateDraft_WithoutPerformanceDate_Succeeds_ButIssueValidationFails()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());

        // Saving without a performance date is allowed — drafts may be incomplete.
        InvoiceDto updated = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            Lines = [new() { Id = Guid.NewGuid(), Description = "Zeile", NetUnitPrice = 100m, VatRate = 19m }],
        });
        Assert.Null(updated.PerformanceDate);

        // ...but issuing requires it.
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == created.Id);

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("Performance date", exception.Message);
    }

    [Fact]
    public async Task UpdateDraft_MissingBuyerFields_Succeeds_ButIssueValidationFails()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());

        // Saving with incomplete buyer fields is allowed — drafts may be incomplete.
        InvoiceDto updated = await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = string.Empty,
            BuyerStreet = string.Empty,
            BuyerZipCode = string.Empty,
            BuyerCity = string.Empty,
            BuyerCountryCode = string.Empty,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Zeile", NetUnitPrice = 100m, VatRate = 19m }],
        });
        Assert.Equal(string.Empty, updated.BuyerName);

        // ...but issuing requires them.
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == created.Id);

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("Buyer name", exception.Message);
    }

    // --- Helpers ------------------------------------------------------------------

    // --- Payment target (PaymentTermsDays) ---------------------------------------

    [Fact]
    public async Task CreateAsync_SnapshotsPaymentTermsDaysFromSettings_LaterChangesDoNotAffectDraft()
    {
        InvoiceSettingsDto current = await settings.GetAsync();
        current.PaymentTermsDays = 14;
        await settings.UpdateAsync(current);

        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        Assert.Equal(14, created.PaymentTermsDays);

        // Snapshot pattern: changing the general setting later does not touch existing drafts.
        current = await settings.GetAsync();
        current.PaymentTermsDays = 30;
        await settings.UpdateAsync(current);

        InvoiceDto reloaded = (await invoices.GetAsync(created.Id))!;
        Assert.Equal(14, reloaded.PaymentTermsDays);
    }

    [Fact]
    public async Task CreateAsync_KnownCustomer_CustomerPaymentTermsDays_OverridesGeneralSetting()
    {
        InvoiceSettingsDto current = await settings.GetAsync();
        current.PaymentTermsDays = 30;
        await settings.UpdateAsync(current);

        Guid customerId = await AddCustomerAsync("Muster GmbH", "Deutschland", "DE123456789");
        await customers.UpdateCustomerAsync(customerId, "Muster GmbH", "Muster", "DE123456789", paymentTermsDays: 14);

        InvoiceDto dto = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerId });
        Assert.Equal(14, dto.PaymentTermsDays);
    }

    [Fact]
    public async Task CreateAsync_KnownCustomer_WithoutCustomerPaymentTermsDays_FallsBackToGeneralSetting()
    {
        InvoiceSettingsDto current = await settings.GetAsync();
        current.PaymentTermsDays = 30;
        await settings.UpdateAsync(current);

        Guid customerId = await AddCustomerAsync("Muster GmbH", "Deutschland", "DE123456789");

        InvoiceDto dto = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerId });
        Assert.Equal(30, dto.PaymentTermsDays);
    }

    [Fact]
    public async Task UpdateAsync_SetsAndClearsPaymentTermsDays()
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());
        Assert.Null(created.PaymentTermsDays);

        InvoiceDto withDays = await invoices.UpdateAsync(created.Id, UpdateRequest(created, paymentTermsDays: 7));
        Assert.Equal(7, withDays.PaymentTermsDays);

        InvoiceDto cleared = await invoices.UpdateAsync(created.Id, UpdateRequest(created, paymentTermsDays: null));
        Assert.Null(cleared.PaymentTermsDays);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1000)]
    public async Task UpdateAsync_InvalidPaymentTermsDays_Rejected(int days)
    {
        InvoiceDto created = await invoices.CreateAsync(AdHocRequest());

        await Assert.ThrowsAsync<ArgumentException>(
            () => invoices.UpdateAsync(created.Id, UpdateRequest(created, paymentTermsDays: days)));
    }

    /// <summary>Minimal draft-update request echoing the created buyer snapshot (UpdateAsync replaces it wholesale).</summary>
    private static UpdateInvoiceRequest UpdateRequest(InvoiceDto invoice, int? paymentTermsDays = null) => new()
    {
        BuyerName = invoice.BuyerName,
        BuyerStreet = invoice.BuyerStreet,
        BuyerHouseNumber = invoice.BuyerHouseNumber,
        BuyerZipCode = invoice.BuyerZipCode,
        BuyerCity = invoice.BuyerCity,
        BuyerCountryCode = invoice.BuyerCountryCode,
        BuyerVatId = invoice.BuyerVatId,
        PaymentTermsDays = paymentTermsDays,
    };

    private static CreateInvoiceRequest AdHocRequest() => new()
    {
        BuyerName = "Käufer GmbH",
        BuyerStreet = "Musterweg",
        BuyerHouseNumber = "1",
        BuyerZipCode = "50667",
        BuyerCity = "Köln",
        BuyerCountryCode = "DE",
        BuyerVatId = "DE111222333",
    };

    private async Task<Guid> AddCustomerAsync(string name, string country, string? vatId)
    {
        await using CustomerDbContext ctx = await db.Customers.CreateDbContextAsync();
        Customer customer = new()
        {
            Id = Guid.NewGuid(),
            Abbreviation = "CUS-" + Guid.NewGuid().ToString("N")[..8],
            CanonicalName = name,
            ShortName = name[..Math.Min(6, name.Length)],
            VatId = vatId,
        };
        customer.BillingAddress = new Address
        {
            Id = Guid.NewGuid(),
            Street = "Bahnhofstraße",
            HouseNumber = "5",
            ZipCode = "10115",
            City = "Berlin",
            Country = country,
            BillingCustomerId = customer.Id,
        };
        ctx.Customers.Add(customer);
        await ctx.SaveChangesAsync();
        return customer.Id;
    }

    [Fact]
    public async Task ListAsync_CorrectionBackLinks_IssuedOnlyDirectReferencesOrderedByNumber()
    {
        InvoiceDto original = await invoices.CreateAsync(AdHocRequest());
        await MarkIssuedAsync(original.Id, "RE-2026-0001");

        // A draft correction must NOT show up as a back-link — it has not corrected anything yet.
        Invoice firstCorrection = await invoices.CreateCorrectionAsync(original.Id);
        InvoiceListEntryDto listedWhileDraft = (await invoices.ListAsync(new InvoiceListQuery())).Items.Single(i => i.Id == original.Id);
        Assert.Empty(listedWhileDraft.Corrections);

        await MarkIssuedAsync(firstCorrection.Id, "GS-2026-0001");

        // A second correction of the same original → two refs; and a correction OF the first
        // correction links to the correction itself, not back to the original.
        Invoice secondCorrection = await invoices.CreateCorrectionAsync(original.Id);
        await MarkIssuedAsync(secondCorrection.Id, "GS-2026-0003");
        Invoice chainedCorrection = await invoices.CreateCorrectionAsync(firstCorrection.Id);
        await MarkIssuedAsync(chainedCorrection.Id, "GS-2026-0002");

        List<InvoiceListEntryDto> list = (await invoices.ListAsync(new InvoiceListQuery())).Items;

        InvoiceListEntryDto listed = list.Single(i => i.Id == original.Id);
        Assert.Equal(2, listed.Corrections.Count);
        Assert.Equal(firstCorrection.Id, listed.Corrections[0].Id);
        Assert.Equal("GS-2026-0001", listed.Corrections[0].Number);
        Assert.Equal(secondCorrection.Id, listed.Corrections[1].Id);
        Assert.Equal("GS-2026-0003", listed.Corrections[1].Number);

        InvoiceListEntryDto listedCorrection = list.Single(i => i.Id == firstCorrection.Id);
        InvoiceCorrectionRefDto chainedRef = Assert.Single(listedCorrection.Corrections);
        Assert.Equal(chainedCorrection.Id, chainedRef.Id);
        Assert.Equal("GS-2026-0002", chainedRef.Number);

        // Uncorrected invoices carry no refs at all.
        Assert.Empty(list.Single(i => i.Id == secondCorrection.Id).Corrections);
        Assert.Empty(list.Single(i => i.Id == chainedCorrection.Id).Corrections);
    }

    private async Task MarkIssuedAsync(Guid invoiceId, string number = "RE-2026-0001")
    {
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking().FirstAsync(i => i.Id == invoiceId);
        invoice.Status = InvoiceStatus.Issued;
        invoice.Number = number;
        invoice.IssuedAtUtc = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
    }
}
