using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LogiEdge.Service.Invoicing.Services;

/// <summary>
/// CRUD for invoice building blocks: saved position templates (with embedded line
/// adjustments) and standalone adjustments. Both are level of customer scoping:
/// CustomerId null = global block, visible when listing for any customer.
/// </summary>
public class BuildingBlockService(IDbContextFactory<InvoicingDbContext> dbContextFactory)
{
    // --- Positions -------------------------------------------------------------

    public async Task<BuildingBlockPositionDto> CreatePositionAsync(BuildingBlockPositionRequest request)
    {
        ValidateAdjustmentValues(request.Adjustments);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        DateTime now = DateTime.UtcNow;
        BuildingBlockPosition block = new()
        {
            Name = request.Name,
            Description = request.Description,
            Detail = request.Detail,
            Quantity = request.Quantity,
            UnitCode = request.UnitCode,
            NetUnitPrice = request.NetUnitPrice,
            VatRate = request.VatRate,
            VatCategory = request.VatCategory,
            CustomerId = request.CustomerId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        foreach (BuildingBlockPositionAdjustmentRequest adjustment in request.Adjustments)
        {
            block.Adjustments.Add(new BuildingBlockPositionAdjustment
            {
                Type = adjustment.Type,
                Amount = adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
            });
        }

        db.BuildingBlockPositions.Add(block);
        await db.SaveChangesAsync();

        return ToPositionDto(block);
    }

    public async Task<BuildingBlockPositionDto?> GetPositionAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockPosition? block = await db.BuildingBlockPositions
            .Include(b => b.Adjustments)
            .FirstOrDefaultAsync(b => b.Id == id);

        return block is null ? null : ToPositionDto(block);
    }

    public async Task<BuildingBlockPositionDto> UpdatePositionAsync(Guid id, BuildingBlockPositionRequest request)
    {
        ValidateAdjustmentValues(request.Adjustments);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockPosition? block = await db.BuildingBlockPositions.AsTracking()
            .Include(b => b.Adjustments)
            .FirstOrDefaultAsync(b => b.Id == id);
        if (block is null)
            throw new InvalidOperationException($"Building block position {id} does not exist.");

        block.Name = request.Name;
        block.Description = request.Description;
        block.Detail = request.Detail;
        block.Quantity = request.Quantity;
        block.UnitCode = request.UnitCode;
        block.NetUnitPrice = request.NetUnitPrice;
        block.VatRate = request.VatRate;
        block.VatCategory = request.VatCategory;
        block.CustomerId = request.CustomerId;
        block.UpdatedAtUtc = DateTime.UtcNow;

        foreach (BuildingBlockPositionAdjustment existing in block.Adjustments)
            db.BuildingBlockPositionAdjustments.Remove(existing);
        block.Adjustments.Clear();

        foreach (BuildingBlockPositionAdjustmentRequest adjustment in request.Adjustments)
        {
            block.Adjustments.Add(new BuildingBlockPositionAdjustment
            {
                Type = adjustment.Type,
                Amount = adjustment.Amount,
                Percent = adjustment.Percent,
                Reason = adjustment.Reason,
            });
        }

        await db.SaveChangesAsync();

        return ToPositionDto(block);
    }

    public async Task DeletePositionAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockPosition? block = await db.BuildingBlockPositions.AsTracking()
            .FirstOrDefaultAsync(b => b.Id == id);
        if (block is null)
            throw new InvalidOperationException($"Building block position {id} does not exist.");

        db.BuildingBlockPositions.Remove(block);
        await db.SaveChangesAsync();
    }

    /// <summary>Global blocks plus the given customer's blocks, sorted by name. Null customerId = global only.</summary>
    public async Task<List<BuildingBlockPositionDto>> ListPositionsAsync(Guid? customerId = null)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Guid? cid = customerId;
        List<BuildingBlockPosition> blocks = await db.BuildingBlockPositions
            .Include(b => b.Adjustments)
            .Where(b => b.CustomerId == null || (cid.HasValue && b.CustomerId == cid.Value))
            .ToListAsync();

        return blocks
            .AsEnumerable()
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToPositionDto)
            .ToList();
    }

    /// <summary>All blocks regardless of scope (global plus every customer), sorted by name. For the management page.</summary>
    public async Task<List<BuildingBlockPositionDto>> ListAllPositionsAsync()
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        List<BuildingBlockPosition> blocks = await db.BuildingBlockPositions
            .Include(b => b.Adjustments)
            .ToListAsync();

        return blocks
            .AsEnumerable()
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToPositionDto)
            .ToList();
    }

    // --- Standalone adjustments -------------------------------------------------

    public async Task<BuildingBlockAdjustmentDto> CreateAdjustmentAsync(BuildingBlockAdjustmentRequest request)
    {
        ValidateSingleAdjustment(request.Amount, request.Percent);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        DateTime now = DateTime.UtcNow;
        BuildingBlockAdjustment block = new()
        {
            Name = request.Name,
            Type = request.Type,
            Amount = request.Amount,
            Percent = request.Percent,
            Reason = request.Reason,
            VatRate = request.VatRate,
            CustomerId = request.CustomerId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        db.BuildingBlockAdjustments.Add(block);
        await db.SaveChangesAsync();

        return ToAdjustmentDto(block);
    }

    public async Task<BuildingBlockAdjustmentDto?> GetAdjustmentAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockAdjustment? block = await db.BuildingBlockAdjustments.FirstOrDefaultAsync(b => b.Id == id);
        return block is null ? null : ToAdjustmentDto(block);
    }

    public async Task<BuildingBlockAdjustmentDto> UpdateAdjustmentAsync(Guid id, BuildingBlockAdjustmentRequest request)
    {
        ValidateSingleAdjustment(request.Amount, request.Percent);

        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockAdjustment? block = await db.BuildingBlockAdjustments.AsTracking()
            .FirstOrDefaultAsync(b => b.Id == id);
        if (block is null)
            throw new InvalidOperationException($"Building block adjustment {id} does not exist.");

        block.Name = request.Name;
        block.Type = request.Type;
        block.Amount = request.Amount;
        block.Percent = request.Percent;
        block.Reason = request.Reason;
        block.VatRate = request.VatRate;
        block.CustomerId = request.CustomerId;
        block.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync();

        return ToAdjustmentDto(block);
    }

    public async Task DeleteAdjustmentAsync(Guid id)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        BuildingBlockAdjustment? block = await db.BuildingBlockAdjustments.AsTracking()
            .FirstOrDefaultAsync(b => b.Id == id);
        if (block is null)
            throw new InvalidOperationException($"Building block adjustment {id} does not exist.");

        db.BuildingBlockAdjustments.Remove(block);
        await db.SaveChangesAsync();
    }

    /// <summary>Global blocks plus the given customer's blocks, sorted by name. Null customerId = global only.</summary>
    public async Task<List<BuildingBlockAdjustmentDto>> ListAdjustmentsAsync(Guid? customerId = null)
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        Guid? cid = customerId;
        List<BuildingBlockAdjustment> blocks = await db.BuildingBlockAdjustments
            .Where(b => b.CustomerId == null || (cid.HasValue && b.CustomerId == cid.Value))
            .ToListAsync();

        return blocks
            .AsEnumerable()
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToAdjustmentDto)
            .ToList();
    }

    /// <summary>All blocks regardless of scope (global plus every customer), sorted by name. For the management page.</summary>
    public async Task<List<BuildingBlockAdjustmentDto>> ListAllAdjustmentsAsync()
    {
        await using InvoicingDbContext db = await dbContextFactory.CreateDbContextAsync();

        List<BuildingBlockAdjustment> blocks = await db.BuildingBlockAdjustments
            .ToListAsync();

        return blocks
            .AsEnumerable()
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToAdjustmentDto)
            .ToList();
    }

    // --- Mapping & validation ----------------------------------------------------

    private static BuildingBlockPositionDto ToPositionDto(BuildingBlockPosition block) => new()
    {
        Id = block.Id,
        Name = block.Name,
        Description = block.Description,
        Detail = block.Detail,
        Quantity = block.Quantity,
        UnitCode = block.UnitCode,
        NetUnitPrice = block.NetUnitPrice,
        VatRate = block.VatRate,
        VatCategory = block.VatCategory,
        CustomerId = block.CustomerId,
        CreatedAtUtc = block.CreatedAtUtc,
        UpdatedAtUtc = block.UpdatedAtUtc,
        Adjustments = block.Adjustments
            .Select(a => new BuildingBlockPositionAdjustmentDto
            {
                Id = a.Id,
                Type = a.Type,
                Amount = a.Amount,
                Percent = a.Percent,
                Reason = a.Reason,
            })
            .ToList(),
    };

    private static BuildingBlockAdjustmentDto ToAdjustmentDto(BuildingBlockAdjustment block) => new()
    {
        Id = block.Id,
        Name = block.Name,
        Type = block.Type,
        Amount = block.Amount,
        Percent = block.Percent,
        Reason = block.Reason,
        VatRate = block.VatRate,
        CustomerId = block.CustomerId,
        CreatedAtUtc = block.CreatedAtUtc,
        UpdatedAtUtc = block.UpdatedAtUtc,
    };

    private static void ValidateAdjustmentValues(List<BuildingBlockPositionAdjustmentRequest> adjustments)
    {
        foreach (BuildingBlockPositionAdjustmentRequest adjustment in adjustments)
            ValidateSingleAdjustment(adjustment.Amount, adjustment.Percent);
    }

    private static void ValidateSingleAdjustment(decimal? amount, decimal? percent)
    {
        if (amount is null && percent is null)
            throw new ArgumentException("Exactly one of Amount or Percent must be set.");
        if (amount is not null && percent is not null)
            throw new ArgumentException("Amount and Percent are mutually exclusive; set only one.");
    }
}
