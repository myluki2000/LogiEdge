using LogiEdge.Service.DocumentGenerator;
using LogiEdge.Service.DocumentGenerator.Services;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Service.Invoicing.Services;
using LogiEdge.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace LogiEdge.Service.Invoicing
{
    public class InvoicingServiceModuleConfiguration : IServiceModuleConfiguration
    {
        public void RegisterServices(WebApplicationBuilder builder)
        {
            builder.Services.AddDbContextFactory<InvoicingDbContext>();
            builder.Services.AddSingleton<InvoiceSettingsService>();
            builder.Services.AddSingleton<BuildingBlockService>();
            builder.Services.AddSingleton<InvoiceService>();
            builder.Services.AddSingleton<InvoiceTablePreferencesService>();
            builder.Services.AddSingleton<InvoicePdfRenderer>();
            builder.Services.AddSingleton<InvoiceIssuingService>();
            builder.Services.AddSingleton<InvoicePreviewService>();
        }

        public void OnAppBuilt(WebApplication app)
        {
            using InvoicingDbContext dbContext =
                app.Services.GetService<IDbContextFactory<InvoicingDbContext>>()!.CreateDbContext();
            dbContext.Database.Migrate();

            SeedDefaultInvoiceTemplate(app);
        }

        /// <summary>Name of the seeded default invoice template; also the re-seed marker.</summary>
        private const string DefaultInvoiceTemplateName = "ZUGFeRD Rechnung (Standard)";

        /// <summary>
        /// Idempotent: creates the "ZUGFeRD Rechnung (Standard)" HTML template for the
        /// InvoicePrintModel input type when no template with that name exists yet. The guard
        /// matches by name, not by input type — other templates for the same input type (e.g.
        /// imported customer templates) must not block the re-seed after the default was deleted.
        /// Runs after Migrate and after the DocumentGenerator module's own migration (module
        /// order in Program.cs).
        /// </summary>
        private static void SeedDefaultInvoiceTemplate(WebApplication app)
        {
            DocumentGenerationService documentGeneration = app.Services.GetRequiredService<DocumentGenerationService>();
            string inputTypeName = typeof(InvoicePrintModel).FullName!;

            bool exists = documentGeneration.GetTemplates().GetAwaiter().GetResult()
                .Any(template => template.Name == DefaultInvoiceTemplateName);
            if (exists)
                return;

            // ImportTemplate inserts a fully populated HtmlDocumentGenerationTemplate (CreateTemplateForType
            // would leave the required Html property null and fail on insert). The print header
            // ("Seite x von y", Gotenberg/Chromium template) is part of the seeded default.
            byte[] templateZip = TemplateZip.CreateZip(DefaultInvoiceTemplate.Html, DefaultInvoiceTemplateHeader.Html, null, null);
            documentGeneration.ImportTemplate(DefaultInvoiceTemplateName, typeof(InvoicePrintModel), templateZip)
                .GetAwaiter().GetResult();
        }

        public Assembly Assembly => typeof(InvoicingServiceModuleConfiguration).Assembly;
    }
}
