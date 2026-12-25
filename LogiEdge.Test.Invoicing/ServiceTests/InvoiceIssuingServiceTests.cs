using System.Net;
using System.Text;
using Gotenberg.Sharp.API.Client;
using LogiEdge.BaseService.Data;
using LogiEdge.BaseService.MemoryCache;
using LogiEdge.BaseService.Services;
using LogiEdge.Service.Invoicing.Calculation;
using LogiEdge.Service.DocumentGenerator.Data;
using LogiEdge.Service.DocumentGenerator.Persistence;
using LogiEdge.Service.DocumentGenerator.Services;
using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Runs the real issue pipeline (draft → validate → number/date → ZUGFeRD XML → HTML → Gotenberg)
/// against the test databases with only the HTTP boundary stubbed: the GotenbergSharpClient gets an
/// HttpClient that records the rendered request and returns a canned PDF. Regression guard for the
/// ordering rule — the issue date must be assigned to the working entity BEFORE rendering, and the
/// issued state is persisted LAST (a failed render leaves the draft untouched).
/// </summary>
public class InvoiceIssuingServiceTests : IAsyncLifetime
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

        invoices = new InvoiceService(db.Invoicing, settings,
            new LogiEdge.CustomerService.Services.CustomerManagementService(db.Customers));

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

    [Fact]
    public async Task IssueAsync_CompleteDraft_SetsIssueDateBeforeRendering_AndPersistsIssuedStateLast()
    {
        Guid invoiceId = await CreateCompleteDraftAsync();

        InvoiceIssueResult result = await issuing.IssueAsync(invoiceId);

        // The XML embedded in the Gotenberg request already carries the issue date — it can only be
        // there if the pipeline assigned it to the working entity before writing (the writer throws
        // otherwise). The document number is in the same rendered XML.
        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == invoiceId);

        Assert.NotNull(issued.IssuedAtUtc);
        // BT-2 carries the LOCAL issue date (server time zone), not the raw UTC date.
        string localIssueDate = TimeZoneInfo.ConvertTime(issued.IssuedAtUtc!.Value, TimeZoneInfo.Local).ToString("yyyyMMdd");
        Assert.Contains($"<udt:DateTimeString format=\"102\">{localIssueDate}</udt:DateTimeString>", xml);
        // BT-72 carries the performance date set on the draft, not the issue date.
        Assert.Contains("<udt:DateTimeString format=\"102\">20261118</udt:DateTimeString>", xml);
        Assert.Contains($"<ram:ID>{result.Number}</ram:ID>", xml);

        // The issued state was persisted last with the same date/number, computed totals and both attachments.
        Assert.Equal(InvoiceStatus.Issued, issued.Status);
        Assert.Equal(result.Number, issued.Number);
        Assert.NotNull(issued.PdfAttachmentId);
        Assert.NotNull(issued.XmlAttachmentId);
        Assert.NotNull(issued.GrandTotalAmount);

        // The fortlaufende series restarts at 1 per issue year: the fresh settings (Sequence 0, no
        // SequenceYear yet) issue ...0001, the sequence moves to 2 and adopts the current issue year.
        InvoiceSettings settings = await ctx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(2, settings.Sequence);
        Assert.Equal(DateTime.UtcNow.Year, settings.SequenceYear);
        Assert.EndsWith("0001", result.Number);

        // The HTML sent to Gotenberg is the DB template with the print model injected as `data`,
        // and the Factur-X remediate stage (profile must match the XML's guideline) is configured.
        Assert.Contains("PIPELINE-TEST-TEMPLATE", render.Body);
        Assert.Contains("const data =", render.Body);
        Assert.Contains("remediate", render.Body);
        Assert.Contains("Factur-X", render.Body);
    }

    [Fact]
    public async Task IssueAsync_CreditNoteAndCorrection_DrawFromSecondNumberRange_InvoiceRangeUntouched()
    {
        // One regular invoice takes the first number range (RE-...0001).
        Guid invoiceId = await CreateCompleteDraftAsync();
        InvoiceIssueResult invoiceResult = await issuing.IssueAsync(invoiceId);
        Assert.StartsWith("RE-", invoiceResult.Number);
        Assert.EndsWith("0001", invoiceResult.Number);

        // A credit note (381) draws from the second number range: its own series starts at 0001
        // and the invoice sequence is not touched.
        Guid creditNoteId = await CreateCreditNoteDraftAsync(invoiceResult.Number);
        InvoiceIssueResult creditNoteResult = await issuing.IssueAsync(creditNoteId);
        Assert.StartsWith("GS-", creditNoteResult.Number);
        Assert.EndsWith("0001", creditNoteResult.Number);

        // A correction (384) shares the same second range and continues at 0002.
        Invoice correctionDraft = await invoices.CreateCorrectionAsync(invoiceId);
        Guid correctionId = correctionDraft.Id;
        await using (InvoicingDbContext reasonCtx = await db.Invoicing.CreateDbContextAsync())
        {
            // AsTracking: the shared LogiEdgeDbContext defaults to NoTracking, a detached entity
            // change would be silently dropped by SaveChanges.
            Invoice correction = await reasonCtx.Invoices.AsTracking().FirstAsync(i => i.Id == correctionId);
            correction.CorrectionReason = "Preismenge korrigiert";
            await reasonCtx.SaveChangesAsync();
        }

        InvoiceIssueResult correctionResult = await issuing.IssueAsync(correctionId);
        Assert.StartsWith("GS-", correctionResult.Number);
        Assert.EndsWith("0002", correctionResult.Number);

        // Each range advanced only through its own issues.
        await using InvoicingDbContext checkCtx = await db.Invoicing.CreateDbContextAsync();
        InvoiceSettings settings = await checkCtx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(2, settings.Sequence);
        Assert.Equal(3, settings.CreditSequence);
        Assert.Equal(DateTime.UtcNow.Year, settings.SequenceYear);
        Assert.Equal(DateTime.UtcNow.Year, settings.CreditSequenceYear);
    }

    [Fact]
    public async Task IssueAsync_WithDefaultTemplateHtml_SendsNonEmptyHtmlCarryingInvoiceValues()
    {
        // Regression guard for the blank-page bug: the HTML part sent to Gotenberg must be the full
        // default template (not an empty/placeholder row) with the print model injected, and the
        // injected data must carry the invoice values. Template JS integrity is guarded by
        // InvoicePrintTemplateTests (no container needed).
        await using (DocumentGeneratorDbContext documentDb = await db.DocumentGenerator.CreateDbContextAsync())
        {
            List<HtmlDocumentGenerationTemplate> existing = await documentDb.HtmlTemplates.ToListAsync();
            documentDb.HtmlTemplates.RemoveRange(existing);
            documentDb.HtmlTemplates.Add(new HtmlDocumentGenerationTemplate
            {
                Name = "ZUGFeRD Rechnung (Standard)",
                InputTypeName = typeof(InvoicePrintModel).FullName!,
                Html = DefaultInvoiceTemplate.Html,
            });
            await documentDb.SaveChangesAsync();
        }

        Guid invoiceId = await CreateCompleteDraftAsync();

        InvoiceIssueResult result = await issuing.IssueAsync(invoiceId);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string htmlPart = ExtractMultipartPart(render.Body, "index.html");

        Assert.True(htmlPart.Length > DefaultInvoiceTemplate.Html.Length,
            "the HTML part must be the template plus the injected data script");
        Assert.Contains("<div id=\"root\">", htmlPart);
        Assert.Contains("const data =", htmlPart);
        // The default JsonSerializer encoder escapes non-ASCII in the data JSON ("ä" → "\u00E4", uppercase hex).
        Assert.Contains("K\\u00E4ufer GmbH", htmlPart);
        Assert.Contains(result.Number, htmlPart);
    }

    [Fact]
    public async Task IssueAsync_GotenbergFailure_LeavesDraftWithNothingPersisted()
    {
        Guid invoiceId = await CreateCompleteDraftAsync();
        gotenbergStub.FailNextRender = true;

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => issuing.IssueAsync(invoiceId));
        Assert.Contains("PDF generation failed", exception.Message);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice draft = await ctx.Invoices.FirstAsync(i => i.Id == invoiceId);
        Assert.Equal(InvoiceStatus.Draft, draft.Status);
        Assert.Null(draft.Number);
        Assert.Null(draft.IssuedAtUtc);
        Assert.Null(draft.PdfAttachmentId);

        await using LogiEdge.BaseService.Persistence.ApplicationDbContext appDb =
            await db.Application.CreateDbContextAsync();
        Assert.Empty(await appDb.Attachments.ToListAsync());

        // The numbering sequence is untouched.
        InvoiceSettings settings = await ctx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(0, settings.Sequence);
    }

    [Fact]
    public async Task IssueAsync_LineAndDocumentAdjustments_BothAppearInCapturedXml()
    {
        Guid invoiceId = await CreateDraftWithAdjustmentsAsync();

        InvoiceIssueResult result = await issuing.IssueAsync(invoiceId);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");

        // The line-level charge (1.00) must be inside the line's settlement and roll into the line
        // total (2 x 1000 + 1.00). A missing ThenInclude(l => l.Adjustments) on the issue load used
        // to drop it silently, leaving 2000.00 here and an under-issued invoice.
        int lineStart = xml.IndexOf("<ram:SpecifiedLineTradeSettlement>", StringComparison.Ordinal);
        Assert.True(lineStart >= 0, "no SpecifiedLineTradeSettlement in the captured XML");
        int lineEnd = xml.IndexOf("</ram:SpecifiedLineTradeSettlement>", lineStart, StringComparison.Ordinal);
        string lineSettlement = xml[lineStart..(lineEnd + "</ram:SpecifiedLineTradeSettlement>".Length)];
        Assert.Contains("<ram:Reason>Verpackung</ram:Reason>", lineSettlement);
        Assert.Contains("<ram:ActualAmount>1.00</ram:ActualAmount>", lineSettlement);
        Assert.Contains("<ram:LineTotalAmount>2001.00</ram:LineTotalAmount>", lineSettlement);

        // The document-level adjustments roll into the header totals only — the 1.00 line charge
        // must NOT leak into ChargeTotalAmount (it is already in the line total).
        Assert.Contains("<ram:AllowanceTotalAmount>20.00</ram:AllowanceTotalAmount>", xml);
        Assert.Contains("<ram:ChargeTotalAmount>5.80</ram:ChargeTotalAmount>", xml);
    }

    // --- Payment due date (BT-9) and the {days} placeholder ------------------------

    [Fact]
    public async Task IssueAsync_PaymentTermsDays_ComputesAndPersistsDueDate_AndEmitsBt9()
    {
        Guid invoiceId = await CreateCompleteDraftAsync();
        InvoiceDto created = (await invoices.GetAsync(invoiceId))!;
        await invoices.UpdateAsync(invoiceId, CompleteUpdateRequest(created,
            paymentTermsText: "Zahlbar innerhalb {days} Tagen netto.", paymentTermsDays: 14));

        await issuing.IssueAsync(invoiceId);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == invoiceId);

        // Due date = local issue date + days, persisted next to the issued state.
        DateOnly expectedDueDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(issued.IssuedAtUtc!.Value, TimeZoneInfo.Local)).AddDays(14);
        Assert.Equal(expectedDueDate, issued.DueDate);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");
        // BT-20: the {days} placeholder is resolved against the payment target at emission.
        Assert.Contains("<ram:Description>Zahlbar innerhalb 14 Tagen netto.</ram:Description>", xml);
        // BT-9: the computed absolute due date, format 102.
        Assert.Contains("<ram:DueDateDateTime>", xml);
        Assert.Contains($"<udt:DateTimeString format=\"102\">{expectedDueDate:yyyyMMdd}</udt:DateTimeString>", xml);
    }

    [Fact]
    public async Task IssueAsync_CreditNote_WithPaymentTermsDays_DoesNotComputeDueDate()
    {
        Guid creditNoteId = await CreateCreditNoteDraftAsync("RE-2026-0001");
        InvoiceDto created = (await invoices.GetAsync(creditNoteId))!;
        await invoices.UpdateAsync(creditNoteId, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            OriginalInvoiceNumber = "RE-2026-0001",
            PerformanceDate = new DateOnly(2026, 11, 18),
            PaymentTermsDays = 14,
            Lines = [new() { Id = Guid.NewGuid(), Description = "Regal R1", Quantity = -2m, NetUnitPrice = 1000m, VatRate = 19m }],
        });

        await issuing.IssueAsync(creditNoteId);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == creditNoteId);
        Assert.Null(issued.DueDate);
        Assert.All(gotenbergStub.RenderRequests, render =>
            Assert.DoesNotContain("<ram:DueDateDateTime>", ExtractMultipartPart(render.Body, "factur-x.xml")));
    }

    [Fact]
    public async Task IssueAsync_Correction_WithPaymentTermsDays_DoesNotComputeDueDate()
    {
        Guid sourceId = await CreateCompleteDraftAsync();
        await issuing.IssueAsync(sourceId);

        Invoice correctionDraft = await invoices.CreateCorrectionAsync(sourceId);
        await using (InvoicingDbContext reasonCtx = await db.Invoicing.CreateDbContextAsync())
        {
            Invoice correction = await reasonCtx.Invoices.AsTracking().FirstAsync(i => i.Id == correctionDraft.Id);
            correction.CorrectionReason = "Preismenge korrigiert";
            correction.PaymentTermsDays = 14;
            await reasonCtx.SaveChangesAsync();
        }

        await issuing.IssueAsync(correctionDraft.Id);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice issued = await ctx.Invoices.FirstAsync(i => i.Id == correctionDraft.Id);
        Assert.Null(issued.DueDate);
        Assert.All(gotenbergStub.RenderRequests, render =>
            Assert.DoesNotContain("<ram:DueDateDateTime>", ExtractMultipartPart(render.Body, "factur-x.xml")));
    }

    [Fact]
    public async Task IssueAsync_DaysPlaceholder_WithoutPaymentTermsDays_BlockedAndNothingPersisted()
    {
        Guid invoiceId = await CreateCompleteDraftAsync();
        InvoiceDto created = (await invoices.GetAsync(invoiceId))!;
        await invoices.UpdateAsync(invoiceId, CompleteUpdateRequest(created,
            paymentTermsText: "Zahlbar innerhalb {days} Tagen netto.", paymentTermsDays: null));

        InvoiceCalculationException exception = await Assert.ThrowsAsync<InvoiceCalculationException>(
            () => issuing.IssueAsync(invoiceId));
        Assert.Contains("{days}", exception.Message);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice draft = await ctx.Invoices.FirstAsync(i => i.Id == invoiceId);
        Assert.Equal(InvoiceStatus.Draft, draft.Status);
        Assert.Null(draft.Number);
        Assert.Empty(gotenbergStub.RenderRequests);
    }

    // --- M1: year change vs. numbering pattern (audit 01 M1 / m1-sequence-validation.md) -------

    [Fact]
    public async Task IssueAsync_YearlessInvoicePattern_ContinuesNumberingAcrossYearChange_WithoutReset()
    {
        // Pattern "RE-####" carries no year placeholder: nothing in the number disambiguates the
        // year, so a per-year reset would replay last year's first number and die on the unique
        // index on Invoice.Number (23505) — permanently, because the sequence write rolls back.
        await SetPatternsAsync(invoicePattern: "RE-####");

        Guid firstId = await CreateCompleteDraftAsync();
        InvoiceIssueResult first = await issuing.IssueAsync(firstId);
        Assert.Equal("RE-0001", first.Number);

        // Simulate crossing into a new year: the stored sequence year says "last issued last year".
        await SimulatePreviousIssueYearAsync(creditRange: false);

        Guid secondId = await CreateCompleteDraftAsync();
        InvoiceIssueResult second = await issuing.IssueAsync(secondId);

        // The year-less series simply continues — no reset, no collision.
        Assert.Equal("RE-0002", second.Number);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        InvoiceSettings settings = await ctx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(3, settings.Sequence);
        // A year-less pattern never resets, so the model must not claim a year key (null = "never reset").
        Assert.Null(settings.SequenceYear);
    }

    [Fact]
    public async Task IssueAsync_YearlessCreditPattern_ContinuesNumberingAcrossYearChange_WithoutReset()
    {
        // The credit range has the same mechanics with its own counter and pattern.
        await SetPatternsAsync(creditPattern: "G-####");

        Guid firstId = await CreateCreditNoteDraftAsync("RE-2026-0001");
        InvoiceIssueResult first = await issuing.IssueAsync(firstId);
        Assert.Equal("G-0001", first.Number);

        await SimulatePreviousIssueYearAsync(creditRange: true);

        Guid secondId = await CreateCreditNoteDraftAsync("RE-2026-0001");
        InvoiceIssueResult second = await issuing.IssueAsync(secondId);

        Assert.Equal("G-0002", second.Number);

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        InvoiceSettings settings = await ctx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(3, settings.CreditSequence);
        Assert.Null(settings.CreditSequenceYear);
    }

    [Fact]
    public async Task IssueAsync_MonthOnlyPattern_DoesNotResetAtYearChange()
    {
        // {MM} alone is NOT a year placeholder: there is no monthly reset in the model, so
        // "RE-{MM}-####" must keep counting across the year change (otherwise January replays).
        await SetPatternsAsync(invoicePattern: "RE-{MM}-####");

        Guid firstId = await CreateCompleteDraftAsync();
        InvoiceIssueResult first = await issuing.IssueAsync(firstId);
        Assert.Equal($"RE-{DateTime.UtcNow:MM}-0001", first.Number);

        await SimulatePreviousIssueYearAsync(creditRange: false);

        Guid secondId = await CreateCompleteDraftAsync();
        InvoiceIssueResult second = await issuing.IssueAsync(secondId);

        Assert.Equal($"RE-{DateTime.UtcNow:MM}-0002", second.Number);
    }

    [Fact]
    public async Task IssueAsync_YearBearingPattern_StillRestartsAtOneOnYearChange()
    {
        // Pin for the default semantics: with {yyyy} in the pattern, the year change restarts the
        // series at 1 — the year placeholder disambiguates, so the replayed suffix cannot collide.
        // Simulate "last year" by rewriting the first issued number to last year's shape.
        Guid firstId = await CreateCompleteDraftAsync();
        InvoiceIssueResult first = await issuing.IssueAsync(firstId);
        Assert.Equal($"RE-{DateTime.UtcNow.Year}-0001", first.Number);

        int lastYear = DateTime.UtcNow.Year - 1;
        await using (InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync())
        {
            Invoice issued = await ctx.Invoices.AsTracking().FirstAsync(i => i.Id == firstId);
            issued.Number = $"RE-{lastYear}-0001";
            InvoiceSettings settings = await ctx.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
            settings.SequenceYear = lastYear;
            await ctx.SaveChangesAsync();
        }

        Guid secondId = await CreateCompleteDraftAsync();
        InvoiceIssueResult second = await issuing.IssueAsync(secondId);

        Assert.Equal($"RE-{DateTime.UtcNow.Year}-0001", second.Number);

        await using InvoicingDbContext checkCtx = await db.Invoicing.CreateDbContextAsync();
        InvoiceSettings persisted = await checkCtx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(2, persisted.Sequence);
        Assert.Equal(DateTime.UtcNow.Year, persisted.SequenceYear);
    }

    [Fact]
    public async Task IssueAsync_ShortYearPattern_RestartsAtOneOnYearChange()
    {
        // {yy} counts as a year placeholder: the short-year shape disambiguates, so the yearly
        // reset stays correct (the 100-year wrap caveat is documented in the fix notes).
        string thisYear = DateTime.UtcNow.ToString("yy");
        await SetPatternsAsync(invoicePattern: "RE{yy}-####");

        Guid firstId = await CreateCompleteDraftAsync();
        InvoiceIssueResult first = await issuing.IssueAsync(firstId);
        Assert.Equal($"RE{thisYear}-0001", first.Number);

        int lastYear = DateTime.UtcNow.Year - 1;
        await using (InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync())
        {
            Invoice issued = await ctx.Invoices.AsTracking().FirstAsync(i => i.Id == firstId);
            issued.Number = $"RE{lastYear:yy}-0001";
            InvoiceSettings settings = await ctx.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
            settings.SequenceYear = lastYear;
            await ctx.SaveChangesAsync();
        }

        Guid secondId = await CreateCompleteDraftAsync();
        InvoiceIssueResult second = await issuing.IssueAsync(secondId);

        Assert.Equal($"RE{thisYear}-0001", second.Number);
    }

    // --- Helpers ------------------------------------------------------------------

    private async Task SetPatternsAsync(string? invoicePattern = null, string? creditPattern = null)
    {
        InvoiceSettingsService settingsService = new(db.Invoicing);
        InvoiceSettingsDto current = await settingsService.GetAsync();
        if (invoicePattern is not null)
            current.NumberingPattern = invoicePattern;
        if (creditPattern is not null)
            current.CreditNumberingPattern = creditPattern;
        await settingsService.UpdateAsync(current);
    }

    /// <summary>
    /// Rewinds the stored issue year to the previous year, as if the last issue happened a year ago
    /// and the current issue is the first of the new year (the system clock cannot be moved).
    /// </summary>
    private async Task SimulatePreviousIssueYearAsync(bool creditRange)
    {
        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        InvoiceSettings settings = await ctx.InvoiceSettings.AsTracking().FirstAsync(s => s.Id == 1);
        if (creditRange)
            settings.CreditSequenceYear = DateTime.UtcNow.Year - 1;
        else
            settings.SequenceYear = DateTime.UtcNow.Year - 1;
        await ctx.SaveChangesAsync();
    }

    private async Task<Guid> CreateCompleteDraftAsync()
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Regal R1", Quantity = 2m, NetUnitPrice = 1000m, VatRate = 19m }],
        });

        return created.Id;
    }

    /// <summary>Draft-update request for the complete one-line draft, with optional payment terms/days.</summary>
    private static UpdateInvoiceRequest CompleteUpdateRequest(InvoiceDto created, string? paymentTermsText = null, int? paymentTermsDays = null) => new()
    {
        BuyerName = created.BuyerName,
        BuyerStreet = created.BuyerStreet,
        BuyerHouseNumber = created.BuyerHouseNumber,
        BuyerZipCode = created.BuyerZipCode,
        BuyerCity = created.BuyerCity,
        BuyerCountryCode = created.BuyerCountryCode,
        BuyerVatId = created.BuyerVatId,
        PerformanceDate = new DateOnly(2026, 11, 18),
        PaymentTermsText = paymentTermsText,
        PaymentTermsDays = paymentTermsDays,
        Lines = [new() { Id = Guid.NewGuid(), Description = "Regal R1", Quantity = 2m, NetUnitPrice = 1000m, VatRate = 19m }],
    };

    // --- H2: VAT exemption reasons (BT-120) + zero-VAT enforcement ------------------------------

    [Fact]
    public async Task IssueAsync_ExemptLine_WithoutExemptionReason_Blocked()
    {
        Guid invoiceId = await CreateExemptionDraftAsync(VatCategory.Exempt, exemptionReason: null);

        InvoiceCalculationException exception = await Assert.ThrowsAsync<InvoiceCalculationException>(
            () => issuing.IssueAsync(invoiceId));

        Assert.Contains("exemption reason", exception.Message);
        Assert.Contains("BT-120", exception.Message);
    }

    [Fact]
    public async Task IssueAsync_ReverseCharge_WithoutBuyerVatId_Blocked()
    {
        Guid invoiceId = await CreateExemptionDraftAsync(
            VatCategory.ReverseCharge, "Steuerschuldnerschaft des Leistungsempfängers", buyerVatId: null);

        InvoiceCalculationException exception = await Assert.ThrowsAsync<InvoiceCalculationException>(
            () => issuing.IssueAsync(invoiceId));

        Assert.Contains("Buyer VAT ID", exception.Message);
    }

    [Fact]
    public async Task IssueAsync_ExemptionCategory_WithReason_IssuesAndEmitsBt120Once()
    {
        Guid invoiceId = await CreateExemptionDraftAsync(VatCategory.ReverseCharge, "Steuerschuldnerschaft des Leistungsempfängers");

        InvoiceIssueResult result = await issuing.IssueAsync(invoiceId);
        Assert.NotEmpty(result.Number);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string xml = ExtractMultipartPart(render.Body, "factur-x.xml");

        // Exactly once: on the header's AE category element (per-category BT-120, no line emission).
        Assert.Equal(1, xml.Split("<ram:ExemptionReason>Steuerschuldnerschaft des Leistungsempfängers</ram:ExemptionReason>").Length - 1);
        // BR-AE-09: the category's VAT amount is zero.
        Assert.Contains("<ram:CalculatedAmount>0.00</ram:CalculatedAmount>", xml);
    }

    [Fact]
    public async Task IssueAsync_SecondExemptionCategory_WithoutItsOwnReason_Blocked()
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
        });
        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            PerformanceDate = new DateOnly(2026, 11, 18),
            // Reason only for E; the AE line must be blocked until AE gets its own reason.
            ExemptionReasons = [new() { VatCategory = VatCategory.Exempt, Reason = "Grund A" }],
            Lines =
            [
                new() { Id = Guid.NewGuid(), Description = "Versandkosten", Quantity = 1m, NetUnitPrice = 100m, VatRate = 0m, VatCategory = VatCategory.Exempt },
                new() { Id = Guid.NewGuid(), Description = "Reverse charge", Quantity = 1m, NetUnitPrice = 200m, VatRate = 0m, VatCategory = VatCategory.ReverseCharge },
            ],
        });

        InvoiceCalculationException exception = await Assert.ThrowsAsync<InvoiceCalculationException>(
            () => issuing.IssueAsync(created.Id));
        Assert.Contains("exemption reason", exception.Message);
        Assert.Contains("AE", exception.Message);
    }

    [Fact]
    public async Task UpdateAsync_ExemptionReasons_RoundTripsTrimmed_AndLengthCapped()
    {
        Guid invoiceId = await CreateExemptionDraftAsync(VatCategory.Exempt, "  Grund A  ");

        InvoiceDto? reloaded = await invoices.GetAsync(invoiceId);
        Assert.NotNull(reloaded);
        InvoiceExemptionReasonDto reason = Assert.Single(reloaded.ExemptionReasons);
        Assert.Equal(VatCategory.Exempt, reason.VatCategory);
        Assert.Equal("Grund A", reason.Reason);

        InvoiceDto invoice = reloaded;
        await Assert.ThrowsAsync<InvoiceCalculationException>(() => invoices.UpdateAsync(invoiceId, new UpdateInvoiceRequest
        {
            BuyerName = invoice.BuyerName,
            BuyerStreet = invoice.BuyerStreet,
            BuyerHouseNumber = invoice.BuyerHouseNumber,
            BuyerZipCode = invoice.BuyerZipCode,
            BuyerCity = invoice.BuyerCity,
            BuyerCountryCode = invoice.BuyerCountryCode,
            BuyerVatId = invoice.BuyerVatId,
            PerformanceDate = invoice.PerformanceDate,
            ExemptionReasons = [new() { VatCategory = VatCategory.Exempt, Reason = new string('x', 101) }],
            Lines =
            [
                new() { Id = invoice.Lines[0].Id, Description = "Position 1", Quantity = 1m, NetUnitPrice = 100m, VatRate = 0m, VatCategory = VatCategory.Exempt },
            ],
        }));
    }

    /// <summary>A draft with a single zero-rated line in the given category and an optional exemption reason for that category.</summary>
    private async Task<Guid> CreateExemptionDraftAsync(VatCategory category, string? exemptionReason, string? buyerVatId = "DE111222333")
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = buyerVatId,
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            PerformanceDate = new DateOnly(2026, 11, 18),
            ExemptionReasons = exemptionReason is null ? [] : [new() { VatCategory = category, Reason = exemptionReason }],
            Lines =
            [
                new()
                {
                    Id = Guid.NewGuid(),
                    Description = "Consulting",
                    Quantity = 1m,
                    NetUnitPrice = 1000m,
                    VatRate = 0m,
                    VatCategory = category,
                },
            ],
        });

        return created.Id;
    }

    /// <summary>A credit note draft (381) referencing <paramref name="originalInvoiceNumber"/> (BT-25) with one negative line.</summary>
    private async Task<Guid> CreateCreditNoteDraftAsync(string originalInvoiceNumber)
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            Kind = InvoiceKind.CreditNote,
            OriginalInvoiceNumber = originalInvoiceNumber,
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            OriginalInvoiceNumber = originalInvoiceNumber,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines = [new() { Id = Guid.NewGuid(), Description = "Regal R1", Quantity = -2m, NetUnitPrice = 1000m, VatRate = 19m }],
        });

        return created.Id;
    }

    /// <summary>One line (2 x 1000 @19%) with a line-level charge, plus document-level allowance + charge.</summary>
    private async Task<Guid> CreateDraftWithAdjustmentsAsync()
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerHouseNumber = "1",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
            BuyerVatId = "DE111222333",
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerHouseNumber = created.BuyerHouseNumber,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            BuyerVatId = created.BuyerVatId,
            PerformanceDate = new DateOnly(2026, 11, 18),
            Lines =
            [
                new()
                {
                    Id = Guid.NewGuid(),
                    Description = "Regal R1",
                    Quantity = 2m,
                    NetUnitPrice = 1000m,
                    VatRate = 19m,
                    Adjustments = [new() { Amount = 1.00m, Reason = "Verpackung" }],
                },
            ],
            DocumentAdjustments =
            [
                new() { Amount = -20.00m, Reason = "Sonderrabatt", VatRate = 19m },
                new() { Amount = 5.80m, Reason = "Versandkosten", VatRate = 19m },
            ],
        });

        return created.Id;
    }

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

    [Fact]
    public async Task IssueAsync_WithConfiguredDefaultTemplate_UsesConfiguredTemplate_NotFirstMatch()
    {
        // The template selected in the invoice settings wins over the first-match fallback.
        await AddInvoiceTemplateAsync("First available", "TEMPLATE-FIRST");
        HtmlDocumentGenerationTemplate configured = await AddInvoiceTemplateAsync("Configured", "TEMPLATE-CONFIGURED");

        InvoiceSettingsService settingsService = new(db.Invoicing);
        InvoiceSettingsDto current = await settingsService.GetAsync();
        current.DefaultTemplateId = configured.Id;
        await settingsService.UpdateAsync(current);

        Guid invoiceId = await CreateCompleteDraftAsync();
        await issuing.IssueAsync(invoiceId);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        Assert.Contains("TEMPLATE-CONFIGURED", render.Body);
        Assert.DoesNotContain("TEMPLATE-FIRST", render.Body);
    }

    [Fact]
    public async Task IssueAsync_WithStaleConfiguredTemplate_FallsBackToFirstAvailable()
    {
        // A configured template id that no longer exists must not block issuing.
        InvoiceSettingsService settingsService = new(db.Invoicing);
        InvoiceSettingsDto current = await settingsService.GetAsync();
        current.DefaultTemplateId = Guid.NewGuid();
        await settingsService.UpdateAsync(current);

        Guid invoiceId = await CreateCompleteDraftAsync();
        await issuing.IssueAsync(invoiceId);

        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        Assert.Contains("PIPELINE-TEST-TEMPLATE", render.Body); // the only template from InitializeAsync
    }

    private async Task<HtmlDocumentGenerationTemplate> AddInvoiceTemplateAsync(string name, string marker)
    {
        await using DocumentGeneratorDbContext documentDb = await db.DocumentGenerator.CreateDbContextAsync();
        HtmlDocumentGenerationTemplate template = new()
        {
            Name = name,
            InputTypeName = typeof(InvoicePrintModel).FullName!,
            Html = $"<html><body><!--{marker}--></body></html>",
        };
        documentDb.HtmlTemplates.Add(template);
        await documentDb.SaveChangesAsync();
        return template;
    }

    private sealed class StubGotenbergHandler : HttpMessageHandler
    {
        public List<RenderRequest> RenderRequests { get; } = [];
        public bool FailNextRender { get; set; }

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

            if (FailNextRender)
            {
                FailNextRender = false;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("stub failure", Encoding.UTF8, "text/plain"),
                };
            }

            ByteArrayContent pdf = new(StubPdf);
            pdf.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = pdf };
        }
    }

    private sealed record RenderRequest(string Url, string Body);
}
