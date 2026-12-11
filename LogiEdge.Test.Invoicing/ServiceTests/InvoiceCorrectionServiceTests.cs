using System.Net;
using System.Text;
using Gotenberg.Sharp.API.Client;
using LogiEdge.BaseService.MemoryCache;
using LogiEdge.BaseService.Services;
using LogiEdge.Service.DocumentGenerator.Data;
using LogiEdge.Service.DocumentGenerator.Persistence;
using LogiEdge.Service.DocumentGenerator.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using LogiEdge.Test.Invoicing.CalculationTests;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Covers InvoiceService.CreateCorrectionAsync — the full mirror pre-fill of an issued source
/// (D2/D3/D17: quantity and absolute Amount signs flipped, Percent carried over unchanged,
/// PrepaidAmount negated, performance dates kept, BT-25/BT-26 pre-filled, draft invariants) —
/// the source-status guards, and the correction-specific issue-validation rules (BT-25 + reason
/// for 384, BT-25 for 381 per D9). The two issue tests run the real issue pipeline with only
/// the Gotenberg HTTP boundary stubbed (same pattern as InvoiceIssuingServiceTests), so the 384
/// emission is pinned end-to-end.
/// </summary>
public class InvoiceCorrectionServiceTests : IAsyncLifetime
{
    private static readonly byte[] StubPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%LogiEdge test stub\n");

    private readonly ServiceTestDatabase db = new();
    private StubGotenbergHandler gotenbergStub = null!;
    private InvoiceService invoices = null!;
    private InvoiceIssuingService issuing = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        InvoiceSettingsService settings = new(db.Invoicing);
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

        // The pipeline resolves the print template by the InvoicePrintModel input type.
        await using (DocumentGeneratorDbContext documentDb = await db.DocumentGenerator.CreateDbContextAsync())
        {
            documentDb.HtmlTemplates.Add(new HtmlDocumentGenerationTemplate
            {
                Name = "ZUGFeRD Rechnung (Standard)",
                InputTypeName = typeof(InvoicePrintModel).FullName!,
                Html = "<html><body><!--PIPELINE-TEST-TEMPLATE--></body></html>",
            });
            await documentDb.SaveChangesAsync();
        }

        gotenbergStub = new StubGotenbergHandler();

        ServiceCollection documentServices = new();
        documentServices.AddSingleton<IDbContextFactory<DocumentGeneratorDbContext>>(db.DocumentGenerator);
        DocumentGenerationService documentGenerationService = new(documentServices.BuildServiceProvider());

        invoices = new InvoiceService(db.Invoicing, settings, new LogiEdge.CustomerService.Services.CustomerManagementService(db.Customers));

        GotenbergSharpClient gotenberg = new(new HttpClient(gotenbergStub) { BaseAddress = new Uri("http://gotenberg.test/") });
        InvoicePdfRenderer renderer = new(settings, documentGenerationService, gotenberg);

        issuing = new InvoiceIssuingService(
            db.Invoicing,
            invoices,
            renderer,
            new FileAttachmentService(db.Application),
            new MemoryCacheService(new MemoryCache(new MemoryCacheOptions())));
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    // --- Pre-fill --------------------------------------------------------------------------

    [Fact]
    public async Task CreateCorrection_IssuedSource_PrefillsCorrectionHeaderAndDraftInvariants()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1", 2, 100m)]);
        await invoices.SetTitleAsync(source.Id, "Miete Dezember");
        await MarkIssuedAsync(source.Id, "RE-2026-0042");
        InvoiceDto issuedSource = (await invoices.GetAsync(source.Id))!;

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        Assert.Equal(InvoiceKind.Correction, correction.Kind);
        Assert.Equal(InvoiceStatus.Draft, correction.Status);
        Assert.Equal("Miete Dezember (Correction)", correction.Title);

        // BT-25/BT-26 pre-filled from the source; the reason stays empty until the user fills it.
        Assert.Equal("RE-2026-0042", correction.OriginalInvoiceNumber);
        Assert.Equal(DateOnly.FromDateTime(issuedSource.IssuedAtUtc!.Value), correction.PrecedingInvoiceIssueDate);
        Assert.Null(correction.CorrectionReason);

        // Draft invariants: nothing issued-state until the correction is issued itself, even
        // though the source already carries number, totals and attachments.
        Assert.Null(correction.Number);
        Assert.Null(correction.IssuedAtUtc);
        Assert.Null(correction.PdfAttachmentId);
        Assert.Null(correction.XmlAttachmentId);
        Assert.All(new[] { correction.LineTotalAmount, correction.AllowanceTotalAmount, correction.ChargeTotalAmount,
            correction.TaxBasisTotalAmount, correction.TaxTotalAmount, correction.GrandTotalAmount, correction.DuePayableAmount }, t => Assert.Null(t));
    }

    [Fact]
    public async Task CreateCorrection_KeepsPerformanceDates_SnapshotAndTermsVerbatim()
    {
        InvoiceDto source = await CreateDraftAsync(
            lines:
            [
                new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m, PerformanceDate = new DateOnly(2026, 11, 3) },
                Line("A-2"),
            ],
            orderReference: "BEST-2026-77",
            notes: "Bitte schnell prüfen",
            paymentTermsText: "Zahlbar innerhalb 14 Tagen netto",
            paymentMeansCode: "58");
        await MarkIssuedAsync(source.Id);

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        // The correction refers to the original's performance — dates are carried over, not reset
        // (the opposite of the duplicate flow).
        Assert.Equal(new DateOnly(2026, 11, 18), correction.PerformanceDate);
        Assert.Equal(new DateOnly(2026, 11, 3), correction.Lines.Single(l => l.Description == "A-1").PerformanceDate);
        Assert.Null(correction.Lines.Single(l => l.Description == "A-2").PerformanceDate);

        // Terms/notes carried verbatim.
        Assert.Equal("BEST-2026-77", correction.OrderReference);
        Assert.Equal("Bitte schnell prüfen", correction.Notes);
        Assert.Equal("Zahlbar innerhalb 14 Tagen netto", correction.PaymentTermsText);
        Assert.Equal("58", correction.PaymentMeansCode);
        Assert.Equal(source.Currency, correction.Currency);

        // Buyer and seller snapshots copied verbatim.
        Assert.Equal(source.CustomerId, correction.CustomerId);
        Assert.Equal(source.BuyerName, correction.BuyerName);
        Assert.Equal(source.BuyerStreet, correction.BuyerStreet);
        Assert.Equal(source.BuyerHouseNumber, correction.BuyerHouseNumber);
        Assert.Equal(source.BuyerZipCode, correction.BuyerZipCode);
        Assert.Equal(source.BuyerCity, correction.BuyerCity);
        Assert.Equal(source.BuyerCountryCode, correction.BuyerCountryCode);
        Assert.Equal(source.BuyerVatId, correction.BuyerVatId);
        Assert.Equal(source.SellerName, correction.SellerName);
        Assert.Equal(source.SellerStreet, correction.SellerStreet);
        Assert.Equal(source.SellerHouseNumber, correction.SellerHouseNumber);
        Assert.Equal(source.SellerZipCode, correction.SellerZipCode);
        Assert.Equal(source.SellerCity, correction.SellerCity);
        Assert.Equal(source.SellerCountryCode, correction.SellerCountryCode);
        Assert.Equal(source.SellerVatId, correction.SellerVatId);
        Assert.Equal(source.SellerTaxNumber, correction.SellerTaxNumber);
        Assert.Equal(source.SellerIban, correction.SellerIban);
        Assert.Equal(source.SellerBic, correction.SellerBic);
    }

    [Fact]
    public async Task CreateCorrection_NegatesPrepaidAmount()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1")], prepaidAmount: 500m);
        await MarkIssuedAsync(source.Id);

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        // Negated so DuePayable offsets exactly (GT -1000 / PP -500 -> DP -500 pattern).
        Assert.Equal(-500m, correction.PrepaidAmount);
        Assert.Equal(500m, (await invoices.GetAsync(source.Id))!.PrepaidAmount);
    }

    [Fact]
    public async Task CreateCorrection_MirrorsLines_QuantityFlipped_FreshIdsRenumbered()
    {
        InvoiceDto source = await CreateDraftAsync(lines:
        [
            new() { Id = Guid.NewGuid(), Description = "A-1", Detail = "Detail 1", Quantity = 2m, NetUnitPrice = 100m, VatRate = 19m },
            new() { Id = Guid.NewGuid(), Description = "A-2", Quantity = 3m, NetUnitPrice = 50m, VatRate = 7m },
            Line("A-3", 1, 250m),
        ]);
        await MarkIssuedAsync(source.Id);

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        // Only the quantity flips; positions are renumbered 1..n in source order.
        Assert.Equal([-2m, -3m, -1m], correction.Lines.Select(l => l.Quantity));
        Assert.Equal([1, 2, 3], correction.Lines.Select(l => l.Position));
        Assert.Equal(["A-1", "A-2", "A-3"], correction.Lines.Select(l => l.Description));

        // Fresh ids; every other line field preserved.
        List<Guid> sourceLineIds = source.Lines.Select(l => l.Id).ToList();
        Assert.All(correction.Lines, line => Assert.DoesNotContain(line.Id, sourceLineIds));
        InvoiceLine mirrorA1 = correction.Lines.Single(l => l.Description == "A-1");
        Assert.Equal("Detail 1", mirrorA1.Detail);
        Assert.Equal(100m, mirrorA1.NetUnitPrice);
        Assert.Equal(19m, mirrorA1.VatRate);
        InvoiceLine mirrorA2 = correction.Lines.Single(l => l.Description == "A-2");
        Assert.Equal(50m, mirrorA2.NetUnitPrice);
        Assert.Equal(7m, mirrorA2.VatRate);
        Assert.All(correction.Lines, line =>
        {
            Assert.Equal("H87", line.UnitCode);
            Assert.Null(line.BuildingBlockPositionId);
        });
    }

    [Fact]
    public async Task CreateCorrection_Adjustments_AmountFlippedPercentUnchanged_FreshIds_FksPersisted()
    {
        InvoiceDto source = await CreateDraftAsync(
            lines:
            [
                new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m,
                    Adjustments = [new() { Amount = -15m, Reason = "Rabatt" }] },
                new() { Id = Guid.NewGuid(), Description = "A-2", NetUnitPrice = 200m, VatRate = 19m,
                    Adjustments = [new() { Percent = 10m, Reason = "Zuschlag" }] },
            ],
            documentAdjustments:
            [
                DocAdj("Versand", amount: 5m, vatRate: 19m),
                DocAdj("Sondernachlass", percent: -10m),
            ]);
        await MarkIssuedAsync(source.Id);

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        // Line-level absolute: Amount sign flipped, Percent stays null.
        InvoiceAdjustment lineAbsolute = Assert.Single(correction.Adjustments,
            adj => adj.LineId == correction.Lines.Single(l => l.Description == "A-1").Id);
        Assert.Equal(15m, lineAbsolute.Amount);
        Assert.Null(lineAbsolute.Percent);
        Assert.Equal("Rabatt", lineAbsolute.Reason);

        // Line-level percent: carried over UNCHANGED — the flipped line base already negates the
        // contribution (D2 correction 2026-12-10; flipping the percent too would double-negate).
        InvoiceAdjustment linePercent = Assert.Single(correction.Adjustments,
            adj => adj.LineId == correction.Lines.Single(l => l.Description == "A-2").Id);
        Assert.Null(linePercent.Amount);
        Assert.Equal(10m, linePercent.Percent);
        Assert.Equal("Zuschlag", linePercent.Reason);

        // Document-level: Amount flipped (VatRate kept), Percent unchanged.
        InvoiceAdjustment docAbsolute = Assert.Single(correction.Adjustments, adj => adj.LineId is null && adj.Amount is not null);
        Assert.Equal(-5m, docAbsolute.Amount);
        Assert.Null(docAbsolute.Percent);
        Assert.Equal(19m, docAbsolute.VatRate);
        InvoiceAdjustment docPercent = Assert.Single(correction.Adjustments, adj => adj.LineId is null && adj.Percent is not null);
        Assert.Null(docPercent.Amount);
        Assert.Equal(-10m, docPercent.Percent);

        // Fresh ids everywhere.
        List<Guid> sourceAdjustmentIds = source.Adjustments.Select(adj => adj.Id).ToList();
        Assert.All(correction.Adjustments, adj => Assert.DoesNotContain(adj.Id, sourceAdjustmentIds));

        // The FKs are persisted against the new invoice and lines (both-collections fix-up).
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice persisted = await ctx.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstAsync(i => i.Id == correction.Id);

        Assert.All(persisted.Lines, line => Assert.Equal(correction.Id, line.InvoiceId));
        foreach (InvoiceLine persistedLine in persisted.Lines)
        {
            foreach (InvoiceAdjustment persistedAdjustment in persistedLine.Adjustments)
            {
                Assert.Equal(persistedLine.Id, persistedAdjustment.LineId);
                Assert.Equal(correction.Id, persistedAdjustment.InvoiceId);
            }
        }
        InvoiceAdjustment persistedDocAbsolute = Assert.Single(persisted.Adjustments, a => a.LineId is null && a.Amount is not null);
        Assert.Equal(correction.Id, persistedDocAbsolute.InvoiceId);
    }

    // --- Guards -----------------------------------------------------------------------------

    [Fact]
    public async Task CreateCorrection_DraftSource_ThrowsInvalidOperationException()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1")]);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.CreateCorrectionAsync(source.Id));

        Assert.Contains("Only issued invoices can be corrected", exception.Message);
    }

    [Fact]
    public async Task CreateCorrection_VoidedSource_ThrowsInvalidOperationException()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1")]);
        await MarkIssuedAsync(source.Id);
        await invoices.VoidAsync(source.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.CreateCorrectionAsync(source.Id));
    }

    [Fact]
    public async Task CreateCorrection_NonExistentId_ThrowsInvalidOperationException()
    {
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => invoices.CreateCorrectionAsync(Guid.NewGuid()));

        Assert.Contains("does not exist", exception.Message);
    }

    [Fact]
    public async Task CreateCorrection_SourceUntouched_RemainsIssuedWithEverything()
    {
        InvoiceDto source = await CreateDraftAsync(
            lines: [new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m,
                Adjustments = [new() { Amount = -10m, Reason = "Rabatt" }] }],
            documentAdjustments: [DocAdj("Versand", amount: 5m, vatRate: 19m)],
            prepaidAmount: 100m);
        await MarkIssuedAsync(source.Id, "RE-2026-0042");

        await invoices.CreateCorrectionAsync(source.Id);

        // § 14 UStG / GoBD: the original is never modified or voided by a correction.
        InvoiceDto sourceAfter = (await invoices.GetAsync(source.Id))!;
        Assert.Equal(InvoiceStatus.Issued, sourceAfter.Status);
        Assert.Equal("RE-2026-0042", sourceAfter.Number);
        Assert.NotNull(sourceAfter.IssuedAtUtc);
        Assert.NotNull(sourceAfter.GrandTotalAmount);
        Assert.NotNull(sourceAfter.PdfAttachmentId);
        Assert.NotNull(sourceAfter.XmlAttachmentId);
        Assert.Equal(100m, sourceAfter.PrepaidAmount);
        Assert.Equal(source.Lines.Select(l => (l.Id, l.Position, l.Quantity, l.Description)),
            sourceAfter.Lines.Select(l => (l.Id, l.Position, l.Quantity, l.Description)));
        Assert.Equal(source.Adjustments.Select(adj => adj.Id), sourceAfter.Adjustments.Select(adj => adj.Id));
    }

    // --- Issue validation -------------------------------------------------------------------

    [Fact]
    public async Task ValidateForIssue_Correction_MissingOriginalInvoiceNumber_Throws()
    {
        Guid invoiceId = await CreateValidationDraftAsync(
            kind: InvoiceKind.Correction, quantity: -1m, originalInvoiceNumber: null, correctionReason: "Falsche Menge");

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == invoiceId);

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("original invoice number is required for a correction invoice (BT-25)", exception.Message);
    }

    [Fact]
    public async Task ValidateForIssue_Correction_MissingCorrectionReason_Throws()
    {
        Guid invoiceId = await CreateValidationDraftAsync(
            kind: InvoiceKind.Correction, quantity: -1m, originalInvoiceNumber: "RE-2026-0001", correctionReason: null);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == invoiceId);

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("reason for correction is required", exception.Message);
    }

    [Fact]
    public async Task ValidateForIssue_CreditNote_MissingOriginalInvoiceNumber_Throws()
    {
        // D9 (interim): credit notes require BT-25 too.
        Guid invoiceId = await CreateValidationDraftAsync(
            kind: InvoiceKind.CreditNote, quantity: -1m, originalInvoiceNumber: null, correctionReason: null);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice invoice = await ctx.Invoices.AsTracking()
            .Include(i => i.Lines)
            .FirstAsync(i => i.Id == invoiceId);

        InvoiceCalculationException exception = Assert.Throws<InvoiceCalculationException>(() => invoices.ValidateForIssue(invoice));
        Assert.Contains("original invoice number is required for a credit note (BT-25)", exception.Message);
    }

    [Fact]
    public async Task IssueAsync_CompleteCorrectionDraft_IssuesAndEmits384WithBt25Bt26AndReason()
    {
        InvoiceDto source = await CreateDraftAsync(lines: [Line("A-1", 2, 100m)], notes: "Hinweis");
        await MarkIssuedAsync(source.Id, "RE-2026-0042");

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);
        await CompleteCorrectionAsync(correction.Id, "Falsche Menge");

        InvoiceIssueResult result = await issuing.IssueAsync(correction.Id);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");

        // Type code 384 + name, BT-25 reference, and the reason as a dedicated AAI note emitted
        // before the plain notes note.
        Assert.Contains("<ram:TypeCode>384</ram:TypeCode>", xml);
        Assert.Contains("<ram:Name>RECHNUNGS-KORREKTUR</ram:Name>", xml);
        Assert.Contains("<ram:IssuerAssignedID>RE-2026-0042</ram:IssuerAssignedID>", xml);
        int reasonNoteIndex = xml.IndexOf("<ram:Content>Falsche Menge</ram:Content>", StringComparison.Ordinal);
        int notesNoteIndex = xml.IndexOf("<ram:Content>Hinweis</ram:Content>", StringComparison.Ordinal);
        Assert.True(reasonNoteIndex >= 0, "correction reason note missing from the emitted XML");
        Assert.True(notesNoteIndex > reasonNoteIndex, "the AAI reason note must be emitted before the plain notes note");
        Assert.Contains("<ram:SubjectCode>AAI</ram:SubjectCode>", xml);
        Assert.Contains($"<ram:ID>{result.Number}</ram:ID>", xml);

        // BT-26: the source's issue date, pre-filled from IssuedAtUtc.
        InvoiceDto correctionDto = (await invoices.GetAsync(correction.Id))!;
        DateOnly precedingInvoiceIssueDate = correctionDto.PrecedingInvoiceIssueDate!.Value;
        int bt26Start = xml.IndexOf("<ram:FormattedIssueDateTime>", StringComparison.Ordinal);
        int bt26End = xml.IndexOf("</ram:FormattedIssueDateTime>", bt26Start, StringComparison.Ordinal);
        Assert.True(bt26Start >= 0 && bt26End > bt26Start, "BT-26 FormattedIssueDateTime block missing from the emitted XML");
        Assert.Contains($"format=\"102\">{precedingInvoiceIssueDate:yyyyMMdd}<", xml.Substring(bt26Start, bt26End - bt26Start));

        // The issued state is persisted with the mirrored (negative) totals.
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == correction.Id);
        Assert.Equal(InvoiceStatus.Issued, issued.Status);
        Assert.Equal(result.Number, issued.Number);
        Assert.NotNull(issued.PdfAttachmentId);
        Assert.NotNull(issued.XmlAttachmentId);
        Assert.Equal(-238.00m, issued.GrandTotalAmount); // mirror of 2 x 100 @19%: -200 + -38 VAT
        Assert.Equal(-238.00m, issued.DuePayableAmount);
    }

    [Fact]
    public async Task IssueAsync_CreditNoteWithOriginalInvoiceNumber_Issues()
    {
        InvoiceDto creditNote = await CreateDraftAsync(
            kind: InvoiceKind.CreditNote,
            lines: [Line("CN-1", -2m, 100m)],
            originalInvoiceNumber: "RE-2026-0001");

        InvoiceIssueResult result = await issuing.IssueAsync(creditNote.Id);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");
        Assert.Contains("<ram:TypeCode>381</ram:TypeCode>", xml);
        Assert.Contains("<ram:Name>GUTSCHRIFT</ram:Name>", xml);
        Assert.Contains("<ram:IssuerAssignedID>RE-2026-0001</ram:IssuerAssignedID>", xml);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == creditNote.Id);
        Assert.Equal(InvoiceStatus.Issued, issued.Status);
        Assert.Equal(result.Number, issued.Number);
    }

    // --- Mirror invariant through the calculation engine --------------------------------------

    [Fact]
    public async Task CreateCorrection_StoredMirror_NegatesSourceTotalsThroughTheEngine()
    {
        // Service-level pin of the corrected D2 rule on real stored data (the full arithmetic
        // pin lives in CorrectionInvoiceTests): source and correction must offset exactly.
        InvoiceDto source = await CreateDraftAsync(
            lines:
            [
                Line("A-1", 2m, 100m, 19m),
                new() { Id = Guid.NewGuid(), Description = "A-2", Quantity = 1m, NetUnitPrice = 220m, VatRate = 19m,
                    Adjustments = [new() { Amount = -20m, Reason = "Skonto" }] },
                new() { Id = Guid.NewGuid(), Description = "A-3", Quantity = 1m, NetUnitPrice = 100m, VatRate = 7m,
                    Adjustments = [new() { Percent = 20m, Reason = "Zuschlag" }] },
            ],
            documentAdjustments:
            [
                DocAdj("Versand", amount: 20m, vatRate: 19m),
                DocAdj("Mengenrabatt", amount: -12m, vatRate: 7m),
                DocAdj("Sondernachlass", percent: -5m),
            ],
            prepaidAmount: 50m);
        await MarkIssuedAsync(source.Id);

        Invoice correction = await invoices.CreateCorrectionAsync(source.Id);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice sourceEntity = await LoadInvoiceAsync(ctx, source.Id);
        Invoice correctionEntity = await LoadInvoiceAsync(ctx, correction.Id);

        InvoiceCalculationResult sourceResult = InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(sourceEntity));
        InvoiceCalculationResult correctionResult = InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(correctionEntity));

        CalculationTestHelpers.AssertTotalsIdentity(sourceResult);
        CalculationTestHelpers.AssertTotalsIdentity(correctionResult);

        // Every line net and every document total offsets exactly.
        Assert.Equal(sourceResult.Lines.Select(l => l.NetAmount), correctionResult.Lines.Select(l => -l.NetAmount));
        Assert.Equal(-sourceResult.LineTotalAmount, correctionResult.LineTotalAmount);
        Assert.Equal(sourceResult.VatCategories.Select(c => c.TaxBasisAmount), correctionResult.VatCategories.Select(c => -c.TaxBasisAmount));
        Assert.Equal(sourceResult.VatCategories.Select(c => c.CalculatedVat), correctionResult.VatCategories.Select(c => -c.CalculatedVat));
        Assert.Equal(-sourceResult.TaxBasisTotalAmount, correctionResult.TaxBasisTotalAmount);
        Assert.Equal(-sourceResult.TaxTotalAmount, correctionResult.TaxTotalAmount);
        Assert.Equal(-sourceResult.GrandTotalAmount, correctionResult.GrandTotalAmount);
        Assert.Equal(-sourceResult.DuePayableAmount, correctionResult.DuePayableAmount);

        // Concrete values (same fixture as the engine-level mirror-invariant pin).
        Assert.Equal(520.00m, sourceResult.LineTotalAmount);
        Assert.Equal(-520.00m, correctionResult.LineTotalAmount);
        Assert.Equal(585.14m, sourceResult.GrandTotalAmount);
        Assert.Equal(-585.14m, correctionResult.GrandTotalAmount);
        Assert.Equal(535.14m, sourceResult.DuePayableAmount);  // 585.14 - PP 50
        Assert.Equal(-535.14m, correctionResult.DuePayableAmount); // -585.14 - PP (-50)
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
        string? notes = null,
        string? paymentTermsText = null,
        string? paymentMeansCode = null,
        InvoiceKind kind = InvoiceKind.Invoice,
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
        });

        if (lines is null && documentAdjustments is null && prepaidAmount == 0m
            && notes is null && paymentTermsText is null && paymentMeansCode is null)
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
            Notes = notes,
            PaymentTermsText = paymentTermsText,
            PaymentMeansCode = paymentMeansCode,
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

    /// <summary>Completes a correction draft the way the editor would: keeps every mirrored
    /// field (lines with their flipped quantities, adjustments, BT-25/BT-26) and fills the reason.</summary>
    private async Task<InvoiceDto> CompleteCorrectionAsync(Guid invoiceId, string correctionReason)
    {
        InvoiceDto dto = (await invoices.GetAsync(invoiceId))!;
        return await invoices.UpdateAsync(invoiceId, new UpdateInvoiceRequest
        {
            BuyerName = dto.BuyerName,
            BuyerStreet = dto.BuyerStreet,
            BuyerHouseNumber = dto.BuyerHouseNumber,
            BuyerZipCode = dto.BuyerZipCode,
            BuyerCity = dto.BuyerCity,
            BuyerCountryCode = dto.BuyerCountryCode,
            BuyerVatId = dto.BuyerVatId,
            OrderReference = dto.OrderReference,
            OriginalInvoiceNumber = dto.OriginalInvoiceNumber,
            PrecedingInvoiceIssueDate = dto.PrecedingInvoiceIssueDate,
            CorrectionReason = correctionReason,
            PerformanceDate = dto.PerformanceDate,
            Notes = dto.Notes,
            PaymentTermsText = dto.PaymentTermsText,
            PaymentMeansCode = dto.PaymentMeansCode,
            PrepaidAmount = dto.PrepaidAmount,
            Lines = [.. dto.Lines.Select(l => new InvoiceLineUpdateDto
            {
                Id = l.Id,
                Description = l.Description,
                Detail = l.Detail,
                Quantity = l.Quantity,
                UnitCode = l.UnitCode,
                NetUnitPrice = l.NetUnitPrice,
                VatRate = l.VatRate,
                VatCategory = l.VatCategory,
                PerformanceDate = l.PerformanceDate,
                BuildingBlockPositionId = l.BuildingBlockPositionId,
                Adjustments = [.. dto.Adjustments
                    .Where(a => a.LineId == l.Id)
                    .Select(a => new AdjustmentValueDto { Amount = a.Amount, Percent = a.Percent, Reason = a.Reason })],
            })],
            DocumentAdjustments = [.. dto.Adjustments
                .Where(a => a.LineId is null)
                .Select(a => new AdjustmentValueDto { Amount = a.Amount, Percent = a.Percent, Reason = a.Reason, VatRate = a.VatRate })],
        });
    }

    /// <summary>A minimal draft of the given kind for the ValidateForIssue rule tests.</summary>
    private async Task<Guid> CreateValidationDraftAsync(InvoiceKind kind, decimal quantity, string? originalInvoiceNumber, string? correctionReason)
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            Kind = kind,
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
            OriginalInvoiceNumber = originalInvoiceNumber,
            CorrectionReason = correctionReason,
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
            OriginalInvoiceNumber = originalInvoiceNumber,
            CorrectionReason = correctionReason,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "A-1", Quantity = quantity, NetUnitPrice = 100m, VatRate = 19m }],
        });

        return created.Id;
    }

    private static async Task<Invoice> LoadInvoiceAsync(InvoicingDbContext ctx, Guid invoiceId)
        => await ctx.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstAsync(i => i.Id == invoiceId);

    // --- Gotenberg stub (same pattern as InvoiceIssuingServiceTests) -------------------------

    private sealed class StubGotenbergHandler : HttpMessageHandler
    {
        public List<RenderRequest> RenderRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Post)
            {
                // Version probe (GET /version) — plain-text version of a Gotenberg 9 that supports the remediate stage.
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("9.0.0", Encoding.UTF8, "text/plain"),
                };
            }

            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            RenderRequests.Add(new RenderRequest(request.RequestUri!.ToString(), body));

            ByteArrayContent pdf = new(StubPdf);
            pdf.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = pdf };
        }
    }

    private sealed record RenderRequest(string Url, string Body);

    private static string ExtractMultipartPart(string body, string fileName)
    {
        // The Gotenberg client emits unquoted filenames: `name=files; filename=factur-x.xml`.
        int marker = body.IndexOf($"filename={fileName}", StringComparison.Ordinal);
        string parts = string.Join(" | ",
            body.Split("\r\n").Where(l => l.Contains("Content-Disposition", StringComparison.OrdinalIgnoreCase)));
        Assert.True(marker >= 0, $"multipart part '{fileName}' not found in the rendered request. Parts: {parts}");

        int contentStart = body.IndexOf("\r\n\r\n", marker, StringComparison.Ordinal);
        Assert.True(contentStart >= 0, "part header of '{fileName}' is malformed");
        contentStart += 4;

        int contentEnd = body.IndexOf("\r\n--", contentStart, StringComparison.Ordinal);
        Assert.True(contentEnd >= 0, "end of part '{fileName}' not found");

        return body[contentStart..contentEnd];
    }
}
