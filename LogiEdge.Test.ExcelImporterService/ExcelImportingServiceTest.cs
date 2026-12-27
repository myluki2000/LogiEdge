using System.Diagnostics;
using LogiEdge.CustomerService.Data;
using LogiEdge.CustomerService.Persistence;
using LogiEdge.CustomerService.Services;
using LogiEdge.ExcelImporterService.Data;
using LogiEdge.ExcelImporterService.Services;
using LogiEdge.Shared;
using LogiEdge.Test.Shared.Utility;
using LogiEdge.WarehouseService.Data;
using LogiEdge.WarehouseService.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LogiEdge.Test.ExcelImporterService
{
    /// <summary>
    /// Each test method gets its own DatabaseFixture (fresh database), because both scenarios import
    /// into the same warehouse/customer names and would otherwise contaminate each other.
    /// </summary>
    public class ExcelImportingServiceTest : IAsyncLifetime
    {
        private readonly DatabaseFixture dbFixture = new();

        public async Task InitializeAsync() => await dbFixture.InitializeAsync();

        public async Task DisposeAsync() => await dbFixture.DisposeAsync();
        private static readonly Guid TestAuthorId = new("aaaaaaaa-bbbb-cccc-dddd-eeeeffff0001");

        /// <summary>
        /// Stand-in for the host's system user provider; imports under test are attributed to TestAuthorId.
        /// </summary>
        private sealed class TestSystemUserProvider : ISystemUserProvider
        {
            public Task<Guid> GetSystemUserIdAsync() => Task.FromResult(TestAuthorId);
        }


        [Fact]
        public void TestSingleFile()
        {
            ExcelImportingService service = new(null!, dbFixture.WarehouseDbContextFactory, dbFixture.CustomerDbContextFactory, new TestSystemUserProvider());

            ExcelImporterConfig config = service.LoadConfigFromPath("./Resources/TestSingleFileConfig.json");

            service.RunImportUsingConfig(config, TestAuthorId);

            using CustomerDbContext customerCtx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            using WarehouseDbContext warehouseCtx = dbFixture.WarehouseDbContextFactory.CreateDbContext();

            // assert that the customer was auto-created with both names set to the imported name
            Customer createdCustomer = customerCtx.Customers.First();
            Assert.Equal("ExampleCustomer", createdCustomer.CanonicalName);
            Assert.Equal("ExampleCustomer", createdCustomer.ShortName);

            // assert warehouse was created with the correct name
            Assert.Equal("ExampleWarehouse", warehouseCtx.Warehouses.First().Name);

            List<Item> items = warehouseCtx.Items
                .Include(x => x.ItemStates)
                .ToList();

            // assert that all imported comments are attributed to the given author
            List<Comment> comments = warehouseCtx.Items.SelectMany(x => x.Comments).ToList();
            Assert.All(comments, c => Assert.Equal(TestAuthorId, c.AuthorId));

            // assert all items have exactly 1 item state
            Assert.All(items, x => Assert.Single(x.ItemStates));

            // assert there are 2 items with number 1140213 in the warehouse
            Assert.Equal(2, items.Count(x => x.ItemNumber == "1140213"));
            // assert that one item is stored at location "F 7-1" and the other at "E 3-3"
            List<ItemState> matchingItems = items
                .Where(x => x.ItemNumber == "1140213")
                .SelectMany(x => x.ItemStates)
                .ToList();

            Assert.Contains(matchingItems, x => x.Location == "F 7-1" && x.Date == new DateTime(2022, 1, 5).ToUniversalTime());
            Assert.Contains(matchingItems, x => x.Location == "E 3-3" && x.Date == new DateTime(2022, 1, 6).ToUniversalTime());

            // assert there are 20 items with number 1300055 in the warehouse
            Assert.Equal(20, items.Count(x => x.ItemNumber == "1300055"));
            // assert that 9 are stored at TR 7-2, another 9 at TR 7-4, 1 at TR 5-1, and 1 at TML 1
            List<ItemState> matchingItems2 = items
                .Where(x => x.ItemNumber == "1300055")
                .SelectMany(x => x.ItemStates)
                .ToList();
            Assert.Equal(9, matchingItems2.Count(x => x.Location == "TR 7-2"));
            Assert.Equal(9, matchingItems2.Count(x => x.Location == "TR 7-4"));
            Assert.Equal(1, matchingItems2.Count(x => x.Location == "TR 5-1"));
            Assert.Equal(1, matchingItems2.Count(x => x.Location == "TML 1"));
            // assert that all arrived on 2022-01-27
            Assert.All(matchingItems2, x => Assert.Equal(new DateTime(2022, 1, 27).ToUniversalTime(), x.Date));
        }

        /// <summary>
        /// Tests new items arriving and other items shipping between 2 versions of the file. Also tests what happens if
        /// an item has a arrival date which is in the future, after the date of the file.
        /// </summary>
        [Fact]
        public void TestShippedAndArrived()
        {
            ExcelImportingService service = new(null!, dbFixture.WarehouseDbContextFactory, dbFixture.CustomerDbContextFactory, new TestSystemUserProvider());

            ExcelImporterConfig config = service.LoadConfigFromPath("./Resources/TestShippedAndArrivedConfig.json");

            service.RunImportUsingConfig(config, TestAuthorId);

            using CustomerDbContext customerCtx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            using WarehouseDbContext warehouseCtx = dbFixture.WarehouseDbContextFactory.CreateDbContext();

            // assert that the customer was auto-created with both names set to the imported name
            Customer createdCustomer = customerCtx.Customers.First();
            Assert.Equal("ExampleCustomer", createdCustomer.CanonicalName);
            Assert.Equal("ExampleCustomer", createdCustomer.ShortName);

            // assert warehouse was created with the correct name
            Assert.Equal("ExampleWarehouse", warehouseCtx.Warehouses.First().Name);

            List<Item> itemsInWarehouse = warehouseCtx.Items
                .Include(x => x.ItemStates)
                .AsEnumerable()
                .Where(x => x.ItemStates.MaxBy(x => x.Date).IsInWarehouse)
                .ToList();

            // assert correct final count of items
            Assert.Equal(37, itemsInWarehouse.Count);
        }

        /// <summary>
        /// Tests that the import does not crash when a customer with the same abbreviation as the configured
        /// customer name already exists (which would violate the unique abbreviation index). Instead, the warehouse
        /// data is imported into the already existing customer.
        /// </summary>
        [Fact]
        public void TestExistingCustomerWithSameAbbreviation()
        {
            // seed a customer whose abbreviation matches the one the importer derives from "ExampleCustomer"
            using CustomerDbContext seedCtx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            seedCtx.Customers.Add(new Customer()
            {
                CanonicalName = "Example Corp",
                ShortName = "ExampleCorp",
                Abbreviation = "EX",
            });
            seedCtx.SaveChanges();

            ExcelImportingService service = new(null!, dbFixture.WarehouseDbContextFactory, dbFixture.CustomerDbContextFactory, new TestSystemUserProvider());

            ExcelImporterConfig config = service.LoadConfigFromPath("./Resources/TestSingleFileConfig.json");

            service.RunImportUsingConfig(config, TestAuthorId);

            using CustomerDbContext customerCtx = dbFixture.CustomerDbContextFactory.CreateDbContext();
            using WarehouseDbContext warehouseCtx = dbFixture.WarehouseDbContextFactory.CreateDbContext();

            // assert that no new customer was created and the existing one was kept
            Customer existingCustomer = customerCtx.Customers.Single();
            Assert.Equal("Example Corp", existingCustomer.CanonicalName);
            Assert.Equal("EX", existingCustomer.Abbreviation);

            // assert that all imported items belong to the existing customer
            List<Item> items = warehouseCtx.Items.ToList();
            Assert.NotEmpty(items);
            Assert.All(items, x => Assert.Equal(existingCustomer.Id, x.CustomerId));
        }
    }

    public class DatabaseFixture : IDisposable, IAsyncLifetime
    {
        public IDbContextFactory<WarehouseDbContext> WarehouseDbContextFactory { get; private set; }
        public IDbContextFactory<CustomerDbContext> CustomerDbContextFactory { get; private set; }

        private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder()
            .WithImage("postgres:17-alpine")
            .WithUsername("root")
            .WithPassword("root")
            .Build();

        public void Dispose()
        {
        }

        public async Task InitializeAsync()
        {
            await postgres.StartAsync();

            string connectionString = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
            {
                Database = "logiedge",
            }.ConnectionString;

            // LogiEdgeDbContext.OnConfiguring unconditionally applies UseNpgsql with the connection string from
            // IConfiguration, so both contexts must be constructed with a real configuration pointing at Testcontainers.
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DatabaseConnection"] = connectionString,
                })
                .Build();

            WarehouseDbContextFactory = new TestContextFactory<WarehouseDbContext>(
                () => new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>().Options, configuration));
            CustomerDbContextFactory = new TestContextFactory<CustomerDbContext>(
                () => new CustomerDbContext(new DbContextOptionsBuilder<CustomerDbContext>().Options, configuration));

            await using CustomerDbContext customerDbContext = await CustomerDbContextFactory.CreateDbContextAsync();
            IRelationalDatabaseCreator customerDbCreator = customerDbContext.Database.GetService<IRelationalDatabaseCreator>();
            await customerDbCreator.CreateAsync();
            await customerDbCreator.CreateTablesAsync();

            await using WarehouseDbContext warehouseDbContext = await WarehouseDbContextFactory.CreateDbContextAsync();
            IRelationalDatabaseCreator warehouseDbCreator = warehouseDbContext.Database.GetService<IRelationalDatabaseCreator>();
            await warehouseDbCreator.CreateTablesAsync();
        }

        public async Task DisposeAsync()
        {
            await postgres.DisposeAsync().AsTask();
        }
    }
}
