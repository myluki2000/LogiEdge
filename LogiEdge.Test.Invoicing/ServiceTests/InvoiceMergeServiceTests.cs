using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class InvoiceMergeServiceTests : IAsyncLifetime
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
    public async Task GetMergePreviewAsync_IdenticalDocumentAdjustments_AllEqualIsTrueAndPerSourceListsReturned()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1", 2, 100m)],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("B-1", 3, 50m)],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);

        MergeInvoicesPreviewDto preview = await invoices.GetMergePreviewAsync([a.Id, b.Id]);

        Assert.True(preview.AllDocumentAdjustmentsEqual);
        Assert.Equal([a.Id, b.Id], preview.Sources.Select(s => s.InvoiceId));
        foreach (MergeSourcePreviewDto source in preview.Sources)
        {
            InvoiceAdjustmentDto adjustment = Assert.Single(source.DocumentAdjustments);
            Assert.Equal(-10m, adjustment.Percent);
            Assert.Null(adjustment.Amount);
            Assert.Equal("Rabatt", adjustment.Reason);
            Assert.Null(adjustment.LineId);
        }

        // Drafts have no number yet: label falls back to "Draft (date) — buyer".
        Assert.All(preview.Sources, s => Assert.StartsWith("Draft (", s.Label));
    }

    [Fact]
    public async Task GetMergePreviewAsync_DifferingDocumentAdjustments_AllEqualIsFalse()
    {
        // Different reason.
        Assert.False(await AreDocAdjustmentsEqualAsync(
            DocAdj("Rabatt", percent: -10m),
            DocAdj("Sonderrabatt", percent: -10m)));

        // Different absolute amount.
        Assert.False(await AreDocAdjustmentsEqualAsync(
            DocAdj("Versand", amount: 10m, vatRate: 19m),
            DocAdj("Versand", amount: 20m, vatRate: 19m)));

        // Percent vs. absolute amount (same magnitude).
        Assert.False(await AreDocAdjustmentsEqualAsync(
            DocAdj("Rabatt", percent: -10m),
            DocAdj("Rabatt", amount: -10m, vatRate: 19m)));

        // Different count (multiplicities count).
        Assert.False(await AreDocAdjustmentsEqualAsync(
            [DocAdj("Rabatt", percent: -10m)],
            [DocAdj("Rabatt", percent: -10m), DocAdj("Versand", amount: 5m, vatRate: 19m)]));

        // Line-level adjustments do not participate in the comparison.
        InvoiceDto a = await CreateDraftAsync(
            lines: [new() { Id = Guid.NewGuid(), Description = "L", NetUnitPrice = 100m, VatRate = 19m, Adjustments = [new() { Percent = -5m, Reason = "Zeilenrabatt" }] }],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("L")],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);
        Assert.True((await invoices.GetMergePreviewAsync([a.Id, b.Id])).AllDocumentAdjustmentsEqual);
    }

    [Fact]
    public async Task MergeDrafts_TwoSources_CombinesLinesInSourceOrder_RenumberedPositions1ToN_AndLineAdjustmentsFollowTheirLines()
    {
        Guid blockId = Guid.NewGuid();
        InvoiceDto a = await CreateDraftAsync(lines:
        [
            new() { Id = Guid.NewGuid(), Description = "A-1", Quantity = 2m, NetUnitPrice = 100m, VatRate = 19m, Adjustments = [new() { Percent = -10m, Reason = "Rabatt A" }] },
            Line("A-2", 1, 50m, 7m),
        ]);
        InvoiceDto b = await CreateDraftAsync(lines:
        [
            new() { Id = Guid.NewGuid(), Description = "B-1", Quantity = 3m, NetUnitPrice = 10m, VatRate = 19m, BuildingBlockPositionId = blockId },
        ]);

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        Assert.Equal(["A-1", "A-2", "B-1"], merged.Lines.Select(l => l.Description));
        Assert.Equal([1, 2, 3], merged.Lines.Select(l => l.Position));

        InvoiceLineDto first = merged.Lines[0];
        Assert.Equal(2m, first.Quantity);
        Assert.Equal(100m, first.NetUnitPrice);
        Assert.Equal(19m, first.VatRate);

        // The line-level adjustment follows its (new) line.
        InvoiceAdjustmentDto lineAdjustment = Assert.Single(merged.Adjustments, adj => adj.LineId == first.Id);
        Assert.Equal(-10m, lineAdjustment.Percent);
        Assert.Equal("Rabatt A", lineAdjustment.Reason);
        Assert.Empty(merged.Lines[1].Id is Guid otherLine ? merged.Adjustments.Where(adj => adj.LineId == otherLine) : []);

        // Provenance pointer survives the deep copy.
        Assert.Equal(blockId, merged.Lines[2].BuildingBlockPositionId);
    }

    [Fact]
    public async Task MergeDrafts_KeptIdsSubset_OnlySelectedDocumentAdjustmentsCopied()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1")],
            documentAdjustments:
            [
                DocAdj("Rabatt", percent: -10m),
                DocAdj("Versand", amount: 5m, vatRate: 19m),
            ]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("B-1")],
            documentAdjustments: [DocAdj("Sonderrabatt", percent: -7m)]);

        Guid rabattId = a.Adjustments.Single(adj => adj.Reason == "Rabatt").Id;
        Guid sonderrabattId = b.Adjustments.Single(adj => adj.Reason == "Sonderrabatt").Id;

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id], [rabattId, sonderrabattId]);

        List<InvoiceAdjustmentDto> documentAdjustments = merged.Adjustments.Where(adj => adj.LineId is null).ToList();
        Assert.Equal(2, documentAdjustments.Count);
        Assert.Contains(documentAdjustments, adj => adj.Reason == "Rabatt" && adj.Percent == -10m);
        Assert.Contains(documentAdjustments, adj => adj.Reason == "Sonderrabatt" && adj.Percent == -7m);
        Assert.DoesNotContain(documentAdjustments, adj => adj.Reason == "Versand");
    }

    [Fact]
    public async Task MergeDrafts_NullKeptIds_AllDocumentAdjustmentsCopied()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1")],
            documentAdjustments:
            [
                DocAdj("Rabatt", percent: -10m),
                DocAdj("Versand", amount: 5m, vatRate: 19m),
            ]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("B-1")],
            documentAdjustments: [DocAdj("Sonderrabatt", percent: -7m)]);

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        List<InvoiceAdjustmentDto> documentAdjustments = merged.Adjustments.Where(adj => adj.LineId is null).ToList();
        Assert.Equal(3, documentAdjustments.Count);
        Assert.Contains(documentAdjustments, adj => adj.Reason == "Rabatt");
        Assert.Contains(documentAdjustments, adj => adj.Reason == "Versand" && adj.Amount == 5m && adj.VatRate == 19m);
        Assert.Contains(documentAdjustments, adj => adj.Reason == "Sonderrabatt");

        // Copies are new rows, not the source rows.
        List<Guid> sourceIds = [.. a.Adjustments.Select(adj => adj.Id), .. b.Adjustments.Select(adj => adj.Id)];
        Assert.DoesNotContain(documentAdjustments, adj => sourceIds.Contains(adj.Id));
    }

    [Fact]
    public async Task MergeDrafts_IdenticalDocumentAdjustmentInBothSources_BothCopiesKept()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1")],
            documentAdjustments: [DocAdj("Versandkosten", amount: 8m, vatRate: 19m)]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("B-1")],
            documentAdjustments: [DocAdj("Versandkosten", amount: 8m, vatRate: 19m)]);

        // Identical multisets ⇒ no conflict modal needed.
        Assert.True((await invoices.GetMergePreviewAsync([a.Id, b.Id])).AllDocumentAdjustmentsEqual);

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        // No dedupe (user decision D3): both copies of the identical adjustment persist.
        List<InvoiceAdjustmentDto> documentAdjustments = merged.Adjustments.Where(adj => adj.LineId is null).ToList();
        Assert.Equal(2, documentAdjustments.Count);
        Assert.All(documentAdjustments, adj =>
        {
            Assert.True(adj.Amount > 0); // positive sign = charge
            Assert.Equal(8m, adj.Amount);
            Assert.Equal("Versandkosten", adj.Reason);
            Assert.Equal(19m, adj.VatRate);
        });

        // Same result when both rows are passed explicitly as kept ids.
        Guid aAdjId = a.Adjustments.Single().Id;
        Guid bAdjId = b.Adjustments.Single().Id;
        InvoiceDto mergedExplicit = await invoices.MergeDraftsAsync([a.Id, b.Id], [aAdjId, bAdjId]);
        Assert.Equal(2, mergedExplicit.Adjustments.Count(adj => adj.LineId is null));
    }

    [Fact]
    public async Task MergeDrafts_SourcesRemainUntouchedDrafts_AfterMerge()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1")],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);

        await invoices.MergeDraftsAsync([a.Id, b.Id]);

        // Compare DB state before vs. after the merge (both sides at Postgres microsecond precision).
        InvoiceDto aBefore = (await invoices.GetAsync(a.Id))!;
        InvoiceDto bBefore = (await invoices.GetAsync(b.Id))!;
        foreach ((InvoiceDto dto, InvoiceDto fromDb) pair in new[] { (a, aBefore), (b, bBefore) })
        {
            InvoiceDto after = (await invoices.GetAsync(pair.dto.Id))!;

            // Still an ordinary editable draft — no new status, no number, no reference to the merge.
            Assert.Equal(InvoiceStatus.Draft, after.Status);
            Assert.Null(after.Number);
            Assert.Equal(pair.fromDb.UpdatedAtUtc, after.UpdatedAtUtc);
            Assert.Equal(pair.dto.Lines.Select(l => (l.Id, l.Position, l.Description)),
                after.Lines.Select(l => (l.Id, l.Position, l.Description)));
            Assert.Equal(pair.dto.Adjustments.Select(adj => adj.Id), after.Adjustments.Select(adj => adj.Id));
        }
    }

    [Fact]
    public async Task MergeDrafts_ResultIsDraft_NoNumber_TotalsNull_BuyerCurrencyKindFromPrimary()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")], orderReference: "SO-1");
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        Assert.Equal(InvoiceStatus.Draft, merged.Status);
        Assert.Null(merged.Number);
        Assert.Null(merged.IssuedAtUtc);
        Assert.All(new[] { merged.LineTotalAmount, merged.AllowanceTotalAmount, merged.ChargeTotalAmount,
            merged.TaxBasisTotalAmount, merged.TaxTotalAmount, merged.GrandTotalAmount, merged.DuePayableAmount }, t => Assert.Null(t));

        // Header from the primary (first selected).
        Assert.Equal(a.Kind, merged.Kind);
        Assert.Equal(a.Currency, merged.Currency);
        Assert.Equal(a.BuyerName, merged.BuyerName);
        Assert.Equal(a.BuyerStreet, merged.BuyerStreet);
        Assert.Equal(a.BuyerCity, merged.BuyerCity);
        Assert.Equal(a.BuyerCountryCode, merged.BuyerCountryCode);
        Assert.Equal(a.BuyerVatId, merged.BuyerVatId);
        Assert.Equal(a.CustomerId, merged.CustomerId);

        // Seller snapshot from the primary; terms inherited from the primary as-is
        // (UpdateAsync replaces them wholesale, so they may already be null on the sources).
        Assert.Equal("LogiEdge GmbH", merged.SellerName);
        Assert.Equal("DE987654321", merged.SellerVatId);
        Assert.Equal(a.PaymentTermsText, merged.PaymentTermsText);
        Assert.Equal(a.PaymentMeansCode, merged.PaymentMeansCode);

        // Notes are not merged.
        Assert.Null(merged.Notes);
    }

    [Fact]
    public async Task MergeDrafts_PrepaidAmountsSummed_OrderReferencesJoinedWithSemicolon()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")], prepaidAmount: 25m, orderReference: "SO-1");
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")], prepaidAmount: 7.5m, orderReference: "SO-2");
        InvoiceDto c = await CreateDraftAsync(lines: [Line("C-1")]); // no order reference

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id, c.Id]);

        Assert.Equal(32.5m, merged.PrepaidAmount);
        Assert.Equal("SO-1; SO-2", merged.OrderReference);

        // OriginalInvoiceNumber (credit notes) is joined the same way...
        InvoiceDto cnA = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-A")], originalInvoiceNumber: "RE-2026-0001");
        InvoiceDto cnB = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-B")], originalInvoiceNumber: "RE-2026-0002");
        InvoiceDto mergedCn = await invoices.MergeDraftsAsync([cnA.Id, cnB.Id]);
        Assert.Equal("RE-2026-0001; RE-2026-0002", mergedCn.OriginalInvoiceNumber);

        // ...but falls back to the primary's value when the join would exceed 64 chars.
        string longRef = new('R', 40);
        InvoiceDto cnC = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-C")], originalInvoiceNumber: longRef);
        InvoiceDto cnD = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-D")], originalInvoiceNumber: longRef);
        InvoiceDto mergedLong = await invoices.MergeDraftsAsync([cnC.Id, cnD.Id]);
        Assert.Equal(longRef, mergedLong.OriginalInvoiceNumber);
    }

    [Fact]
    public async Task MergeDrafts_OneSourceIssued_ThrowsInvalidOperationException()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);
        await MarkIssuedAsync(b.Id);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("draft", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MergeDrafts_DifferentBuyerSnapshot_Throws()
    {
        // Different known customers.
        Guid customerA = await AddCustomerAsync("Kunde A GmbH", "Deutschland", "DE111111111");
        Guid customerB = await AddCustomerAsync("Kunde B AG", "Deutschland", "DE222222222");
        InvoiceDto a = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerA });
        InvoiceDto b = await invoices.CreateAsync(new CreateInvoiceRequest { CustomerId = customerB });

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("buyer", exception.Message, StringComparison.OrdinalIgnoreCase);

        // Same buyer name but a different snapshot field (city).
        InvoiceDto c = await CreateDraftAsync(lines: [Line("C-1")]);
        InvoiceDto d = await CreateDraftAsync(lines: [Line("D-1")], buyerCity: "München");
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([c.Id, d.Id]));
    }

    [Fact]
    public async Task MergeDrafts_DifferentCurrency_Throws()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")]);

        await settings.UpdateAsync(new InvoiceSettingsDto
        {
            SellerName = "LogiEdge GmbH",
            SellerStreet = "Industriestraße",
            SellerZipCode = "52070",
            SellerCity = "Aachen",
            SellerCountryCode = "DE",
            SellerVatId = "DE987654321",
            Currency = "USD",
        });
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);

        Assert.Equal("EUR", a.Currency);
        Assert.Equal("USD", b.Currency);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("currency", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MergeDrafts_DifferentKind_Throws()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")]);
        InvoiceDto b = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("B-1")]);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("kind", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MergeDrafts_CorrectionSource_Throws()
    {
        // Audit M3: merging drops CorrectionReason/PrecedingInvoiceIssueDate and silently
        // truncates the OriginalInvoiceNumber join, so corrections cannot participate in merging.
        InvoiceDto a = await CreateDraftAsync(
            kind: InvoiceKind.Correction, lines: [Line("A-1")], originalInvoiceNumber: "RE-2026-0001");
        InvoiceDto b = await CreateDraftAsync(
            kind: InvoiceKind.Correction, lines: [Line("B-1")], originalInvoiceNumber: "RE-2026-0002");

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("correction", exception.Message, StringComparison.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.GetMergePreviewAsync([a.Id, b.Id]));
    }

    [Fact]
    public async Task MergeDrafts_CorrectionMixedWithOtherKind_ThrowsCorrectionErrorNotKindMismatch()
    {
        InvoiceDto correction = await CreateDraftAsync(
            kind: InvoiceKind.Correction, lines: [Line("C-1")], originalInvoiceNumber: "RE-2026-0001");
        InvoiceDto invoice = await CreateDraftAsync(lines: [Line("I-1")]);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([correction.Id, invoice.Id]));
        Assert.Contains("correction", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MergeDrafts_InvoicesAndCreditNotes_StillMerge()
    {
        // Regression: the correction exclusion must not affect regular invoices or credit notes.
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);
        InvoiceDto mergedInvoices = await invoices.MergeDraftsAsync([a.Id, b.Id]);
        Assert.Equal(InvoiceKind.Invoice, mergedInvoices.Kind);
        Assert.Equal(["A-1", "B-1"], mergedInvoices.Lines.Select(l => l.Description));

        InvoiceDto cnA = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-A")], originalInvoiceNumber: "RE-2026-0001");
        InvoiceDto cnB = await CreateDraftAsync(kind: InvoiceKind.CreditNote, lines: [Line("CN-B")], originalInvoiceNumber: "RE-2026-0002");
        InvoiceDto mergedCreditNotes = await invoices.MergeDraftsAsync([cnA.Id, cnB.Id]);
        Assert.Equal(InvoiceKind.CreditNote, mergedCreditNotes.Kind);
        Assert.Equal("RE-2026-0001; RE-2026-0002", mergedCreditNotes.OriginalInvoiceNumber);
    }

    [Fact]
    public async Task MergeDrafts_SingleIdOrDuplicateIds_ThrowsArgumentException()
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("A-1")]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);

        await Assert.ThrowsAsync<ArgumentException>(() => invoices.MergeDraftsAsync([a.Id]));
        await Assert.ThrowsAsync<ArgumentException>(() => invoices.MergeDraftsAsync([a.Id, a.Id]));
        await Assert.ThrowsAsync<ArgumentException>(() => invoices.GetMergePreviewAsync([b.Id]));
    }

    [Fact]
    public async Task MergeDrafts_AllSourcesHaveZeroLines_Throws()
    {
        InvoiceDto a = await CreateDraftAsync();
        InvoiceDto b = await CreateDraftAsync(
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.MergeDraftsAsync([a.Id, b.Id]));
        Assert.Contains("no lines", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MergeDrafts_ZeroLineSourceAmongOthers_MergesOtherLinesOnly()
    {
        InvoiceDto a = await CreateDraftAsync(
            documentAdjustments: [DocAdj("Versand", amount: 5m, vatRate: 19m)]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1"), Line("B-2")]);

        InvoiceDto merged = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        Assert.Equal(["B-1", "B-2"], merged.Lines.Select(l => l.Description));
        Assert.Equal([1, 2], merged.Lines.Select(l => l.Position));

        // The zero-line source still contributes its document-level adjustment.
        InvoiceAdjustmentDto charge = Assert.Single(merged.Adjustments, adj => adj.LineId is null);
        Assert.Equal("Versand", charge.Reason);
        Assert.Equal(5m, charge.Amount);
    }

    [Fact]
    public async Task MergeDrafts_ResultPassesValidateForIssue_AndCalculatesCleanly()
    {
        // Source A: 100.00 @ 19% + absolute allowance -10.00 attributed to 19%.
        // Source B: 50.00 @ 7% + absolute charge +5.80 attributed to 7%.
        InvoiceDto a = await CreateDraftAsync(
            lines: [Line("A-1", 1, 100.00m, 19m)],
            documentAdjustments: [DocAdj("Rabatt", amount: -10.00m, vatRate: 19m)]);
        InvoiceDto b = await CreateDraftAsync(
            lines: [Line("B-1", 1, 50.00m, 7m)],
            documentAdjustments: [DocAdj("Versandkosten", amount: 5.80m, vatRate: 7m)]);

        InvoiceDto mergedDto = await invoices.MergeDraftsAsync([a.Id, b.Id]);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice merged = await ctx.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .ThenInclude(l => l.Adjustments)
            .Include(i => i.Adjustments)
            .FirstAsync(i => i.Id == mergedDto.Id);

        invoices.ValidateForIssue(merged); // must not throw

        InvoiceCalculationResult result = InvoiceCalculator.Calculate(InvoiceCalculationMapper.ToCalculationInput(merged));

        Assert.Equal(150.00m, result.LineTotalAmount);
        Assert.Equal(10.00m, result.AllowanceTotalAmount);
        Assert.Equal(5.80m, result.ChargeTotalAmount);
        Assert.Equal(145.80m, result.TaxBasisTotalAmount); // 150.00 - 10.00 + 5.80
        Assert.Equal(21.01m, result.TaxTotalAmount); // Round2(90.00 * 19%) + Round2(55.80 * 7%) = 17.10 + 3.91
        Assert.Equal(166.81m, result.GrandTotalAmount);
        Assert.Equal(166.81m, result.DuePayableAmount);
    }

    [Fact]
    public async Task MergeDrafts_UnknownKeptAdjustmentId_ThrowsArgumentException()
    {
        InvoiceDto a = await CreateDraftAsync(
            lines: [new() { Id = Guid.NewGuid(), Description = "A-1", NetUnitPrice = 100m, VatRate = 19m, Adjustments = [new() { Percent = -5m, Reason = "Zeilenrabatt" }] }],
            documentAdjustments: [DocAdj("Rabatt", percent: -10m)]);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("B-1")]);

        // A made-up id.
        ArgumentException unknownException =
            await Assert.ThrowsAsync<ArgumentException>(() => invoices.MergeDraftsAsync([a.Id, b.Id], [Guid.NewGuid()]));
        Assert.Contains("Unknown document adjustment", unknownException.Message);

        // A line-level adjustment id is not a document-level adjustment.
        Guid lineAdjustmentId = a.Adjustments.Single(adj => adj.LineId is not null).Id;
        await Assert.ThrowsAsync<ArgumentException>(() => invoices.MergeDraftsAsync([a.Id, b.Id], [lineAdjustmentId]));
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

    private async Task<bool> AreDocAdjustmentsEqualAsync(AdjustmentValueDto adjustmentA, AdjustmentValueDto adjustmentB)
        => await AreDocAdjustmentsEqualAsync([adjustmentA], [adjustmentB]);

    private async Task<bool> AreDocAdjustmentsEqualAsync(List<AdjustmentValueDto> adjustmentsA, List<AdjustmentValueDto> adjustmentsB)
    {
        InvoiceDto a = await CreateDraftAsync(lines: [Line("L")], documentAdjustments: adjustmentsA);
        InvoiceDto b = await CreateDraftAsync(lines: [Line("L")], documentAdjustments: adjustmentsB);
        return (await invoices.GetMergePreviewAsync([a.Id, b.Id])).AllDocumentAdjustmentsEqual;
    }

    private async Task<InvoiceDto> CreateDraftAsync(
        List<InvoiceLineUpdateDto>? lines = null,
        List<AdjustmentValueDto>? documentAdjustments = null,
        decimal prepaidAmount = 0m,
        string? orderReference = null,
        string? originalInvoiceNumber = null,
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
            Lines = lines ?? [],
            DocumentAdjustments = documentAdjustments ?? [],
        });
    }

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
