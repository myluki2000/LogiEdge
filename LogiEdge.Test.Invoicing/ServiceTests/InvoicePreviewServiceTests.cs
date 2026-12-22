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

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Draft PDF preview (see .notes/erechnung/invoice-preview-design.md): the render half of the issue
/// pipeline without any side effect. The Gotenberg boundary is stubbed like in InvoiceIssuingServiceTests,
/// so the assertions look at the request that would have been sent (plain PDF: no remediate stage, no
/// attached XML) and at the databases, which must stay untouched.
/// </summary>
public class InvoicePreviewServiceTests : IAsyncLifetime
{
    private static readonly byte[] StubPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%LogiEdge preview stub\n");

    private readonly ServiceTestDatabase db = new();
    private StubGotenbergHandler gotenbergStub = null!;
    private IMemoryCache cache = null!;
    private InvoiceService invoices = null!;
    private InvoicePreviewService preview = null!;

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
        });

        // The renderer resolves the print template by the InvoicePrintModel input type.
        await using (DocumentGeneratorDbContext documentDb = await db.DocumentGenerator.CreateDbContextAsync())
        {
            documentDb.HtmlTemplates.Add(new HtmlDocumentGenerationTemplate
            {
                Name = "ZUGFeRD Rechnung (Standard)",
                InputTypeName = typeof(InvoicePrintModel).FullName!,
                Html = "<html><body><!--PREVIEW-TEST-TEMPLATE--></body></html>",
            });
            await documentDb.SaveChangesAsync();
        }

        gotenbergStub = new StubGotenbergHandler();
        cache = new MemoryCache(new MemoryCacheOptions());

        ServiceCollection documentServices = new();
        documentServices.AddSingleton<IDbContextFactory<DocumentGeneratorDbContext>>(db.DocumentGenerator);
        DocumentGenerationService documentGenerationService = new(documentServices.BuildServiceProvider());

        invoices = new InvoiceService(db.Invoicing, settings,
            new LogiEdge.CustomerService.Services.CustomerManagementService(db.Customers));

        InvoicePdfRenderer renderer = new(settings, documentGenerationService,
            new GotenbergSharpClient(new HttpClient(gotenbergStub) { BaseAddress = new Uri("http://gotenberg.test/") }));

        preview = new InvoicePreviewService(db.Invoicing, renderer, new MemoryCacheService(cache));
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task GeneratePreviewAsync_CompleteDraft_RendersPlainWatermarkedPdf_AndPersistsNothing()
    {
        Guid invoiceId = await CreateDraftAsync();

        InvoicePreviewResult result = await preview.GeneratePreviewAsync(invoiceId);

        // Plain PDF request: the template + injected data, but no Factur-X assets and no remediate stage.
        RenderRequest render = Assert.Single(gotenbergStub.RenderRequests);
        string html = render.Body;
        Assert.Contains("PREVIEW-TEST-TEMPLATE", html);
        Assert.Contains("const data =", html);
        Assert.Contains("ENTWURF", html);
        Assert.DoesNotContain("remediate", html);
        Assert.DoesNotContain("factur-x.xml", html);

        // Preview print model: no number, marked as preview, the draft's own values.
        Assert.Contains("\"isPreview\":true", html);
        Assert.Contains("\"number\":null", html);
        Assert.Contains("\"performanceDate\":\"2026-11-18\"", html);

        // The bytes are reachable at /tmp/{id} with a server-chosen download name ...
        Assert.True(cache.TryGetValue(result.CacheId, out CachedFile? cached));
        Assert.NotNull(cached);
        Assert.Equal("application/pdf", cached!.MimeType);
        Assert.Equal(StubPdf, cached.Data);
        Assert.StartsWith("Entwurf-Käufer-GmbH-", result.FileName);
        Assert.EndsWith(".pdf", result.FileName);

        // ... and nothing else happened: no attachments, no invoice change, no sequence increment.
        await using LogiEdge.BaseService.Persistence.ApplicationDbContext appDb =
            await db.Application.CreateDbContextAsync();
        Assert.Empty(await appDb.Attachments.ToListAsync());

        await using InvoicingDbContext ctx = await db.Invoicing.CreateDbContextAsync();
        Invoice untouched = await ctx.Invoices.FirstAsync(i => i.Id == invoiceId);
        Assert.Equal(InvoiceStatus.Draft, untouched.Status);
        Assert.Null(untouched.Number);
        Assert.Null(untouched.IssuedAtUtc);
        Assert.Null(untouched.PdfAttachmentId);
        Assert.Null(untouched.XmlAttachmentId);
        Assert.Null(untouched.GrandTotalAmount);

        InvoiceSettings settings = await ctx.InvoiceSettings.FirstAsync(s => s.Id == 1);
        Assert.Equal(0, settings.Sequence);
    }

    [Fact]
    public async Task GeneratePreviewAsync_DraftWithoutPerformanceDate_StillRenders()
    {
        Guid invoiceId = await CreateDraftAsync(withPerformanceDate: false);

        InvoicePreviewResult result = await preview.GeneratePreviewAsync(invoiceId);

        // A draft may legitimately have no performance date yet: the model carries null and the
        // templates render a placeholder (no throw, unlike the issue path).
        Assert.NotEqual(Guid.Empty, result.CacheId);
        Assert.Contains("\"performanceDate\":null", gotenbergStub.RenderRequests.Single().Body);
    }

    [Fact]
    public async Task GeneratePreviewAsync_DraftWithoutLines_SurfacesTheCalculationError()
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
        });

        InvoiceCalculationException exception = await Assert.ThrowsAsync<InvoiceCalculationException>(
            () => preview.GeneratePreviewAsync(created.Id));
        Assert.Contains("at least one line", exception.Message);

        // Nothing was rendered and nothing cached.
        Assert.Empty(gotenbergStub.RenderRequests);
    }

    [Fact]
    public async Task GeneratePreviewAsync_IssuedInvoice_IsRejected()
    {
        Guid invoiceId = await CreateDraftAsync();
        InvoiceIssuingService issuing = BuildIssuingService();
        await issuing.IssueAsync(invoiceId);
        gotenbergStub.RenderRequests.Clear();

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => preview.GeneratePreviewAsync(invoiceId));
        Assert.Contains("Only draft invoices can be previewed", exception.Message);
        Assert.Empty(gotenbergStub.RenderRequests);
    }

    // --- Helpers ---------------------------------------------------------------------------

    private InvoiceIssuingService BuildIssuingService()
    {
        InvoiceSettingsService settings = new(db.Invoicing);
        ServiceCollection documentServices = new();
        documentServices.AddSingleton<IDbContextFactory<DocumentGeneratorDbContext>>(db.DocumentGenerator);
        DocumentGenerationService documentGenerationService = new(documentServices.BuildServiceProvider());

        InvoicePdfRenderer renderer = new(settings, documentGenerationService,
            new GotenbergSharpClient(new HttpClient(gotenbergStub) { BaseAddress = new Uri("http://gotenberg.test/") }));

        return new InvoiceIssuingService(
            db.Invoicing,
            invoices,
            renderer,
            new FileAttachmentService(db.Application),
            new MemoryCacheService(new MemoryCache(new MemoryCacheOptions())));
    }

    private async Task<Guid> CreateDraftAsync(bool withPerformanceDate = true)
    {
        InvoiceDto created = await invoices.CreateAsync(new CreateInvoiceRequest
        {
            BuyerName = "Käufer GmbH",
            BuyerStreet = "Musterweg",
            BuyerZipCode = "50667",
            BuyerCity = "Köln",
            BuyerCountryCode = "DE",
        });

        await invoices.UpdateAsync(created.Id, new UpdateInvoiceRequest
        {
            BuyerName = created.BuyerName,
            BuyerStreet = created.BuyerStreet,
            BuyerZipCode = created.BuyerZipCode,
            BuyerCity = created.BuyerCity,
            BuyerCountryCode = created.BuyerCountryCode,
            PerformanceDate = withPerformanceDate ? new DateOnly(2026, 11, 18) : null,
            Lines = [new() { Id = Guid.NewGuid(), Description = "Regal R1", Quantity = 2m, NetUnitPrice = 1000m, VatRate = 19m }],
        });

        return created.Id;
    }

    private sealed class StubGotenbergHandler : HttpMessageHandler
    {
        public List<RenderRequest> RenderRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Post)
            {
                // Version probe (GET /version).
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
}
