using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace LogiEdge.Service.Invoicing.Persistence;

public class InvoicingDbContext : LogiEdgeDbContext<InvoicingDbContext>
{
    public DbSet<Invoice> Invoices { get; init; } = null!;
    public DbSet<InvoiceLine> InvoiceLines { get; init; } = null!;
    public DbSet<InvoiceAdjustment> InvoiceAdjustments { get; init; } = null!;
    public DbSet<InvoiceExemptionReason> InvoiceExemptionReasons { get; init; } = null!;
    public DbSet<BuildingBlockPosition> BuildingBlockPositions { get; init; } = null!;
    public DbSet<BuildingBlockPositionAdjustment> BuildingBlockPositionAdjustments { get; init; } = null!;
    public DbSet<BuildingBlockAdjustment> BuildingBlockAdjustments { get; init; } = null!;
    public DbSet<InvoiceSettings> InvoiceSettings { get; init; } = null!;
    public DbSet<InvoiceTablePreferences> InvoiceTablePreferences { get; init; } = null!;

    public InvoicingDbContext(DbContextOptions<InvoicingDbContext> options, IConfiguration configuration) : base(options, configuration) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Invoice>(e =>
        {
            e.HasIndex(x => x.Number).IsUnique().HasFilter("\"Number\" IS NOT NULL");
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.Status);

            e.HasMany(x => x.Lines)
                .WithOne()
                .HasForeignKey(l => l.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasMany(x => x.Adjustments)
                .WithOne()
                .HasForeignKey(a => a.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasMany(x => x.ExemptionReasons)
                .WithOne()
                .HasForeignKey(r => r.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InvoiceExemptionReason>(e =>
        {
            e.HasIndex(x => new { x.InvoiceId, x.VatCategory }).IsUnique();
        });

        modelBuilder.Entity<InvoiceLine>(e =>
        {
            e.HasIndex(x => new { x.InvoiceId, x.Position }).IsUnique();

            e.HasMany(x => x.Adjustments)
                .WithOne()
                .HasForeignKey(a => a.LineId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InvoiceAdjustment>(e =>
        {
            e.HasIndex(x => new { x.InvoiceId, x.LineId });
        });

        modelBuilder.Entity<BuildingBlockPosition>(e =>
        {
            e.HasIndex(x => x.CustomerId);

            e.HasMany(x => x.Adjustments)
                .WithOne()
                .HasForeignKey(a => a.PositionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BuildingBlockAdjustment>(e =>
        {
            e.HasIndex(x => x.CustomerId);
        });

        modelBuilder.Entity<InvoiceTablePreferences>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
        });
    }
}
