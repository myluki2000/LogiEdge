using LogiEdge.BaseService.Persistence;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.Service.DocumentGenerator.Persistence;
using LogiEdge.Service.Invoicing.Persistence;
using LogiEdge.Test.Shared.Utility;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LogiEdge.Test.Invoicing.ServiceTests;

/// <summary>
/// Spins up a disposable Postgres container per test method (each test class instantiates one
/// in InitializeAsync, see the WarehouseService test pattern) and exposes context factories
/// pointing at it. Tables are created from the current EF models (no migrations in tests).
/// </summary>
public sealed class ServiceTestDatabase : IAsyncLifetime
{
    public IDbContextFactory<InvoicingDbContext> Invoicing { get; private set; } = null!;
    public IDbContextFactory<CustomerDbContext> Customers { get; private set; } = null!;
    // internal: the context types are internal to their assemblies (visible via InternalsVisibleTo).
    internal IDbContextFactory<ApplicationDbContext> Application { get; private set; } = null!;
    internal IDbContextFactory<DocumentGeneratorDbContext> DocumentGenerator { get; private set; } = null!;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithUsername("root")
        .WithPassword("root")
        .Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        string connectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = "logiedge",
        }.ConnectionString;

        // LogiEdgeDbContext.OnConfiguring unconditionally applies UseNpgsql with the connection string from
        // IConfiguration, so the contexts must be constructed with a real configuration pointing at Testcontainers.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DatabaseConnection"] = connectionString,
            })
            .Build();

        Invoicing = new TestContextFactory<InvoicingDbContext>(
            () => new InvoicingDbContext(new DbContextOptionsBuilder<InvoicingDbContext>().Options, configuration));
        Customers = new TestContextFactory<CustomerDbContext>(
            () => new CustomerDbContext(new DbContextOptionsBuilder<CustomerDbContext>().Options, configuration));
        // Activator.CreateInstance (like production DI): `required` DbSets are a compile-time feature,
        // EF populates them itself — an object initializer would clobber the populated instances.
        Application = new TestContextFactory<ApplicationDbContext>(() =>
            (ApplicationDbContext)Activator.CreateInstance(
                typeof(ApplicationDbContext),
                new DbContextOptionsBuilder<ApplicationDbContext>().Options, configuration)!);
        DocumentGenerator = new TestContextFactory<DocumentGeneratorDbContext>(
            () => new DocumentGeneratorDbContext(new DbContextOptionsBuilder<DocumentGeneratorDbContext>().Options, configuration));

        await using InvoicingDbContext invoicingDb = await Invoicing.CreateDbContextAsync();
        IRelationalDatabaseCreator invoicingCreator = invoicingDb.Database.GetService<IRelationalDatabaseCreator>();
        await invoicingCreator.CreateAsync();
        await invoicingCreator.CreateTablesAsync();

        await using CustomerDbContext customerDb = await Customers.CreateDbContextAsync();
        IRelationalDatabaseCreator customerCreator = customerDb.Database.GetService<IRelationalDatabaseCreator>();
        await customerCreator.CreateTablesAsync();

        await using ApplicationDbContext applicationDb = await Application.CreateDbContextAsync();
        await applicationDb.Database.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();

        await using DocumentGeneratorDbContext documentGeneratorDb = await DocumentGenerator.CreateDbContextAsync();
        await documentGeneratorDb.Database.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
    }

    public async Task DisposeAsync()
    {
        await _postgres.DisposeAsync().AsTask();
    }
}
