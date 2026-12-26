using LogiEdge.CustomerService.Data;
using LogiEdge.Shared;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace LogiEdge.CustomerService.Persistence
{
    public class CustomerDbContext : LogiEdgeDbContext<CustomerDbContext>
    {
        public DbSet<Customer> Customers { get; init; }
        public DbSet<Address> Addresses { get; init; }
        public DbSet<CustomerFavorite> CustomerFavorites { get; init; }

        public CustomerDbContext(DbContextOptions<CustomerDbContext> options, IConfiguration configuration) : base(options, configuration) { }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            CustomerModelConfiguration.Configure(modelBuilder);

            // Configured here instead of in the shared CustomerModelConfiguration because that one is also
            // applied by WarehouseDbContext, where the favorites table does not exist (favorites live only in
            // the application database). No FK to Customers: UserId has no FK (Identity is a separate
            // database, same convention as ItemsTableView) and CustomerId is kept as a plain column, so a
            // unique composite index is the only wiring needed.
            modelBuilder.Entity<CustomerFavorite>()
                .HasIndex(f => new { f.UserId, f.CustomerId })
                .IsUnique();
        }
    }
}
