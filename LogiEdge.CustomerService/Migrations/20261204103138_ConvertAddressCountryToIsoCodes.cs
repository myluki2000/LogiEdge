using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.Shared.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;

#nullable disable

namespace LogiEdge.CustomerService.Migrations
{
    /// <inheritdoc />
    public partial class ConvertAddressCountryToIsoCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Semantics-only change: Address.Country from now on holds ISO 3166-1 alpha-2 codes.
            // Billing and delivery addresses share the same table, so one pass covers all rows.
            // Rebuilds the app configuration (appsettings.json + environment variables) to reach the database,
            // mirroring WebApplication.CreateBuilder; the connection string is not exposed by MigrationBuilder in EF 10.
            IConfiguration configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables()
                .Build();

            string connectionString = configuration.GetConnectionString("DatabaseConnection")
                ?? throw new InvalidOperationException("Connection string 'DatabaseConnection' not found — cannot convert legacy Address.Country values.");
            using CustomerDbContext context = new(
                new DbContextOptionsBuilder<CustomerDbContext>().Options,
                configuration);

            // AsTracking: the base context defaults to QueryTrackingBehavior.NoTracking, which would make SaveChanges a no-op.
            foreach (Address address in context.Addresses.AsTracking().ToList())
            {
                string trimmed = address.Country.Trim();
                if (trimmed.Length == 2 && char.IsLetter(trimmed[0]) && char.IsLetter(trimmed[1]))
                {
                    // Already a code — normalize casing only.
                    address.Country = trimmed.ToUpperInvariant();
                    continue;
                }

                // Unresolvable legacy free text becomes "XX" (Ausland/Foreign) — deliberate sentinel so the column only ever holds codes.
                address.Country = CountryCodes.Resolve(address.Country) ?? "XX";
            }

            context.SaveChanges();
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op: the legacy free-text country names are unrecoverable from the converted codes.
        }
    }
}
