using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceDuplicateServiceTests : IAsyncLifetime
{
    private readonly ServiceTestDatabase db = new();
    private InvoiceSettingsService settings = null!;
    private InvoiceService invoices = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        settings = new InvoiceSettingsService(db.Invoicing);
        invoices = new InvoiceService(db.Invoicing, settings, new LogiEdge.CustomerService.Services.CustomerManagementService(db.Customers));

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
    public async Task Duplicate_Draft_CreatesDraftCopyWithNullNumberAndTotals_SourceUntouched()
    {
        InvoiceDto source = await CreateDraftAsync(
            lines: [Line("A-1", 2, 100m), Line("A-2", 1, 50m, 7m)],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);

        Invoice copy = await invoices.DuplicateAsync(source.Id);

        Assert.NotEqual(source.Id, copy.Id);
        Assert.Equal(InvoiceStatus.Draft, copy.Status);
        Assert.Null(copy.Number);
        Assert.Null(copy.IssuedAtUtc);
        Assert.All(new[] { copy.LineTotalAmount, copy.AllowanceTotalAmount, copy.ChargeTotalAmount,
            copy.TaxBasisTotalAmount, copy.TaxTotalAmount, copy.GrandTotalAmount, copy.DuePayableAmount }, t => Assert.Null(t));

        // Header snapshot copied as-is.
        Assert.Equal(source.Kind, copy.Kind);
        Assert.Equal(source.Currency, copy.Currency);
        Assert.Equal(source.BuyerName, copy.BuyerName);
        Assert.Equal(source.BuyerCity, copy.BuyerCity);
        Assert.Equal(source.SellerName, copy.SellerName);

        // The source stays an untouched draft with the same lines and adjustments.
        InvoiceDto sourceAfter = (await invoices.GetAsync(source.Id))!;
        Assert.Equal(InvoiceStatus.Draft, sourceAfter.Status);
        Assert.Null(sourceAfter.Number);
        Assert.Equal(source.Lines.Select(l => (l.Id, l.Position, l.Description)),
            sourceAfter.Lines.Select(l => (l.Id, l.Position, l.Description)));
        Assert.Equal(source.Adjustments.Select(adj => adj.Id), sourceAfter.Adjustments.Select(adj => adj.Id));
    }

    [Fact]
    public async Task Duplicate_IssuedInvoice_ResetsNumberTotalsAndAttachments_SourceKeepsEverything()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1")]);
        await MarkIssuedAsync(source.Id, "RE-2026-0042");

        Invoice copy = await invoices.DuplicateAsync(source.Id);

        Assert.Equal(InvoiceStatus.Draft, copy.Status);
        Assert.Null(copy.Number);
        Assert.Null(copy.IssuedAtUtc);
        Assert.Null(copy.PdfAttachmentId);
        Assert.Null(copy.XmlAttachmentId);
        Assert.All(new[] { copy.LineTotalAmount, copy.AllowanceTotalAmount, copy.ChargeTotalAmount,
            copy.TaxBasisTotalAmount, copy.TaxTotalAmount, copy.GrandTotalAmount, copy.DuePayableAmount }, t => Assert.Null(t));

        InvoiceDto sourceAfter = (await invoices.GetAsync(source.Id))!;
        Assert.Equal(InvoiceStatus.Issued, sourceAfter.Status);
        Assert.Equal("RE-2026-0042", sourceAfter.Number);
        Assert.NotNull(sourceAfter.IssuedAtUtc);
        Assert.NotNull(sourceAfter.LineTotalAmount);
        Assert.NotNull(sourceAfter.GrandTotalAmount);
        Assert.NotNull(sourceAfter.PdfAttachmentId);
        Assert.NotNull(sourceAfter.XmlAttachmentId);
    }

    [Fact]
    public async Task Duplicate_PerformanceDatesReset_HeaderAndLineLevel()
    {
        InvoiceDto source = await CreateDraftAsync(lines:
        [
            new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m, PerformanceDate = new DateOnly(2026, 11, 3) },
            Line("A-2"),
        ]);

        Invoice copy = await invoices.DuplicateAsync(source.Id);

        Assert.Null(copy.PerformanceDate);
        Assert.All(copy.Lines, line => Assert.Null(line.PerformanceDate));

        // The source keeps its header and line-level dates.
        InvoiceDto sourceAfter = (await invoices.GetAsync(source.Id))!;
        Assert.Equal(new DateOnly(2026, 11, 18), sourceAfter.PerformanceDate);
        Assert.Equal(new DateOnly(2026, 11, 3), sourceAfter.Lines[0].PerformanceDate);
        Assert.Null(sourceAfter.Lines[1].PerformanceDate);
    }

    [Fact]
    public async Task Duplicate_TitleGetsCopySuffix()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1")]);
        await invoices.SetTitleAsync(source.Id, "Miete November");

        Invoice copy = await invoices.DuplicateAsync(source.Id);

        Assert.Equal("Miete November (Copy)", copy.Title);
        Assert.Equal("Miete November", (await invoices.GetAsync(source.Id))!.Title);
    }

    [Fact]
    public async Task Duplicate_OriginalInvoiceNumber_KeptForCreditNote_ClearedForInvoice()
    {
        InvoiceDto creditNote = await CreateDraftAsync(
            kind: InvoiceKind.CreditNote, lines: [Line("CN-1")], originalInvoiceNumber: "RE-2026-0001",
            precedingInvoiceIssueDate: new DateOnly(2026, 10, 2));

        Invoice copiedCreditNote = await invoices.DuplicateAsync(creditNote.Id);

        Assert.Equal(InvoiceKind.CreditNote, copiedCreditNote.Kind);
        Assert.Equal("RE-2026-0001", copiedCreditNote.OriginalInvoiceNumber);
        Assert.Equal(new DateOnly(2026, 10, 2), copiedCreditNote.PrecedingInvoiceIssueDate);

        // An invoice-kind document can carry a value (e.g. edited in), but the copy clears it.
        InvoiceDto invoice = await CreateDraftAsync(lines: [Line("A-1")], originalInvoiceNumber: "RE-2026-0002",
            precedingInvoiceIssueDate: new DateOnly(2026, 10, 3));

        Invoice copiedInvoice = await invoices.DuplicateAsync(invoice.Id);

        Assert.Equal(InvoiceKind.Invoice, copiedInvoice.Kind);
        Assert.Null(copiedInvoice.OriginalInvoiceNumber);
        Assert.Null(copiedInvoice.PrecedingInvoiceIssueDate);
    }

    [Fact]
    public async Task Duplicate_Correction_KeepsBt25Bt26AndReason_ClearedForInvoice()
    {
        InvoiceDto correction = await CreateDraftAsync(
            kind: InvoiceKind.Correction, lines: [Line("C-1")], originalInvoiceNumber: "RE-2026-0001",
            precedingInvoiceIssueDate: new DateOnly(2026, 10, 2), correctionReason: "Quantity corrected");

        Invoice copied = await invoices.DuplicateAsync(correction.Id);

        Assert.Equal(InvoiceKind.Correction, copied.Kind);
        Assert.Equal("RE-2026-0001", copied.OriginalInvoiceNumber);
        Assert.Equal(new DateOnly(2026, 10, 2), copied.PrecedingInvoiceIssueDate);
        Assert.Equal("Quantity corrected", copied.CorrectionReason);

        // An invoice-kind document can carry stale values (e.g. edited in), but the copy clears all of them.
        InvoiceDto invoice = await CreateDraftAsync(lines: [Line("A-1")], originalInvoiceNumber: "RE-2026-0002",
            precedingInvoiceIssueDate: new DateOnly(2026, 10, 3), correctionReason: "Stale value");

        Invoice copiedInvoice = await invoices.DuplicateAsync(invoice.Id);

        Assert.Equal(InvoiceKind.Invoice, copiedInvoice.Kind);
        Assert.Null(copiedInvoice.OriginalInvoiceNumber);
        Assert.Null(copiedInvoice.PrecedingInvoiceIssueDate);
        Assert.Null(copiedInvoice.CorrectionReason);
    }

    [Fact]
    public async Task Duplicate_LinesRenumberedWithFreshIds_AdjustmentsCopiedWithFreshIdsAndCorrectFks()
    {
        InvoiceDto source = await CreateDraftAsync(
            lines:
            [
                new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m, Adjustments = [new() { Percent = -10m, Reason = "Rabatt" }] },
                Line("A-2", 2, 50m, 7m),
                Line("A-3", 1, 10m),
            ],
            documentAdjustments: [DocAdj("Versand", amount: 5m, vatRate: 19m)]);

        Invoice copy = await invoices.DuplicateAsync(source.Id);

        Assert.Equal(["A-1", "A-2", "A-3"], copy.Lines.Select(l => l.Description));
        Assert.Equal([1, 2, 3], copy.Lines.Select(l => l.Position));

        // Fresh line ids, in source order.
        List<Guid> sourceLineIds = source.Lines.Select(l => l.Id).ToList();
        Assert.All(copy.Lines, line => Assert.DoesNotContain(line.Id, sourceLineIds));
        Assert.Equal(2m, copy.Lines[1].Quantity);
        Assert.Equal(50m, copy.Lines[1].NetUnitPrice);
        Assert.Equal(7m, copy.Lines[1].VatRate);

        // The line-level adjustment follows its (new) line with a fresh id.
        InvoiceAdjustment lineAdjustment = Assert.Single(copy.Adjustments, adj => adj.LineId == copy.Lines[0].Id);
        Assert.Equal(-10m, lineAdjustment.Percent);
        Assert.Equal("Rabatt", lineAdjustment.Reason);
        Guid sourceLineAdjId = source.Adjustments.Single(adj => adj.LineId is not null).Id;
        Assert.NotEqual(sourceLineAdjId, lineAdjustment.Id);

        // The document-level adjustment is copied with a fresh id.
        InvoiceAdjustment documentAdjustment = Assert.Single(copy.Adjustments, adj => adj.LineId is null);
        Assert.Equal("Versand", documentAdjustment.Reason);
        Assert.Equal(5m, documentAdjustment.Amount);
        Assert.Equal(19m, documentAdjustment.VatRate);
        Guid sourceDocAdjId = source.Adjustments.Single(adj => adj.LineId is null).Id;
        Assert.NotEqual(sourceDocAdjId, documentAdjustment.Id);

        // The FKs are persisted against the new invoice and lines.
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice persisted = await ctx.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstAsync(i => i.Id == copy.Id);

        Assert.All(persisted.Lines, line => Assert.Equal(copy.Id, line.InvoiceId));
        // The reload has no ORDER BY: select the first line by id instead of assuming index 0.
        InvoiceLine persistedFirstLine = persisted.Lines.Single(l => l.Id == copy.Lines[0].Id);
        InvoiceAdjustment persistedLineAdj = Assert.Single(persistedFirstLine.Adjustments);
        Assert.Equal(persistedFirstLine.Id, persistedLineAdj.LineId);
        Assert.Equal(copy.Id, persistedLineAdj.InvoiceId);
        InvoiceAdjustment persistedDocAdj = Assert.Single(persisted.Adjustments, a => a.LineId is null);
        Assert.Equal(copy.Id, persistedDocAdj.InvoiceId);
    }

    [Fact]
    public async Task Duplicate_NonExistentId_ThrowsInvalidOperationException()
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.DuplicateAsync(Guid.NewGuid()));

        Assert.Contains("does not exist", exception.Message);
    }

    // --- Helpers ------------------------------------------------------------------

    private static InvoiceLineUpdateDto Line(string description, decimal quantity = 1m, decimal netUnitPrice = 100m, decimal vatRate = 19m) => new()
    {
        Id = Guid.NewGuid(),
        Description = description,
        Quantity = quantity,
        NetUnitPrice = netUnitPrice,
        VatRate = vatRate,
    };

    private static AdjustmentValueDto DocAdj(string reason, decimal? amount = null, decimal? percent = null, decimal? vatRate = null) => new()
    {
        Reason = reason,
        Amount = amount,
        Percent = percent,
        VatRate = vatRate,
    };

    private async Task<InvoiceDto> CreateDraftAsync(
        List<InvoiceLineUpdateDto>? lines = null,
        List<AdjustmentValueDto>? documentAdjustments = null,
        decimal prepaidAmount = 0m,
        string? orderReference = null,
        string? originalInvoiceNumber = null,
        InvoiceKind kind = InvoiceKind.Invoice,
        DateOnly? precedingInvoiceIssueDate = null,
        string? correctionReason = null,
        string buyerName = "Käufer GmbH",
        string buyerCity = "Köln")
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            Kind = kind,
            BuyerName = buyerName,
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = buyerCity,
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
            OrderReference = orderReference,
            OriginalInvoiceNumber = originalInvoiceNumber,
            PrecedingInvoiceIssueDate = precedingInvoiceIssueDate,
            CorrectionReason = correctionReason,
        });

        if (lines is null && documentAdjustments is null && prepaidAmount == 0m)
            return created;

        return await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = buyerName,
            BuyerStreet = "Musterweg",
            BuyerZipCode = "50667",
            BuyerCity = buyerCity,
            BuyerCountryCode = "DE",
            BuyerHouseNumber = "1",
            BuyerVatId = "DE111222333",
            PerformanceDate = new DateOnly(2026, 11, 18),
            PrepaidAmount = prepaidAmount,
            OrderReference = orderReference,
            OriginalInvoiceNumber = originalInvoiceNumber,
            PrecedingInvoiceIssueDate = precedingInvoiceIssueDate,
            CorrectionReason = correctionReason,
            Lines = lines ?? [],
            DocumentAdjustments = documentAdjustments ?? [],
        });
    }

    private async Task MarkIssuedAsync(Guid invoiceId, string number = "RE-2026-0001")
    {
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking().FirstAsync(i => i.Id == invoiceId);
        invoice.Status = InvoiceStatus.Issued;
        invoice.Number = number;
        invoice.IssuedAtUtc = DateTime.UtcNow;
        invoice.LineTotalAmount = 200m;
        invoice.AllowanceTotalAmount = 10m;
        invoice.ChargeTotalAmount = 5m;
        invoice.TaxBasisTotalAmount = 195m;
        invoice.TaxTotalAmount = 36.05m;
        invoice.GrandTotalAmount = 231.05m;
        invoice.DuePayableAmount = 231.05m;
        invoice.PdfAttachmentId = Guid.NewGuid();
        invoice.XmlAttachmentId = Guid.NewGuid();
        await ctx.SaveChangesAsync();
    }
}
