using LogiEdge.Service.Invoicing.Data;
using LogiEdge.Service.Invoicing.Dto;
using LogiEdge.Service.Invoicing.Services;

namespace LogiEdge.Test.Invoicing.ServiceTests;

public class BuildingBlockServiceTests : IAsyncLifetime
{
    private static readonly Guid CustomerA = Guid.NewGuid();
    private static readonly Guid CustomerB = Guid.NewGuid();

    private readonly ServiceTestDatabase db = new();
    private BuildingBlockService blocks = null!;

    public async Task InitializeAsync()
    {
        await db.InitializeAsync();
        blocks = new BuildingBlockService(db.Invoicing);
    }

    public async Task DisposeAsync() => await db.DisposeAsync();

    [Fact]
    public async Task CreatePosition_WithEmbeddedAdjustments_RoundTrips()
    {
        BuildingBlockPositionDto created = await blocks.CreatePositionAsync(new BuildingBlockPositionRequest
        {
            Name = "Standardlieferung",
            Description = "Lieferung inkl. Verpackung",
            Detail = "Verpackungsmaterial gemäß Angebot",
            Quantity = 2m,
            UnitCode = "H87",
            NetUnitPrice = 150m,
            VatRate = 19m,
            VatCategory = VatCategory.Standard,
            Adjustments =
            [
                new() { Type = AdjustmentType.Allowance, Percent = 5m, Reason = "Mengenrabatt" },
                new() { Type = AdjustmentType.Charge, Amount = 10m, Reason = "Verpackung" },
            ],
        });

        BuildingBlockPositionDto? reloaded = await blocks.GetPositionAsync(created.Id);

        Assert.NotNull(reloaded);
        Assert.Equal("Standardlieferung", reloaded!.Name);
        Assert.Equal(2m, reloaded.Quantity);
        Assert.Equal(150m, reloaded.NetUnitPrice);
        Assert.Equal(2, reloaded.Adjustments.Count);
        Assert.Contains(reloaded.Adjustments, a => a.Type == AdjustmentType.Allowance && a.Percent == 5m && a.Reason == "Mengenrabatt");
        Assert.Contains(reloaded.Adjustments, a => a.Type == AdjustmentType.Charge && a.Amount == 10m);
    }

    [Fact]
    public async Task ListPositions_ReturnsGlobalPlusRequestedCustomer_SortedByName()
    {
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "B-Global", NetUnitPrice = 1m, VatRate = 19m });
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "A-Global", NetUnitPrice = 2m, VatRate = 19m });
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "C-Customer", NetUnitPrice = 3m, VatRate = 7m, CustomerId = CustomerA });

        List<BuildingBlockPositionDto> none = await blocks.ListPositionsAsync(null);
        Assert.Equal(["A-Global", "B-Global"], none.Select(p => p.Name));

        List<BuildingBlockPositionDto> forCustomerA = await blocks.ListPositionsAsync(CustomerA);
        Assert.Equal(["A-Global", "B-Global", "C-Customer"], forCustomerA.Select(p => p.Name));

        List<BuildingBlockPositionDto> forCustomerB = await blocks.ListPositionsAsync(CustomerB);
        Assert.Equal(["A-Global", "B-Global"], forCustomerB.Select(p => p.Name));
    }

    [Fact]
    public async Task UpdatePosition_ReplacesEmbeddedAdjustments()
    {
        BuildingBlockPositionDto created = await blocks.CreatePositionAsync(new BuildingBlockPositionRequest
        {
            Name = "Alter Name",
            NetUnitPrice = 10m,
            VatRate = 19m,
            Adjustments = [new() { Percent = 5m, Reason = "alt" }],
        });

        BuildingBlockPositionDto updated = await blocks.UpdatePositionAsync(created.Id, new BuildingBlockPositionRequest
        {
            Name = "Neuer Name",
            Description = "Beschreibung",
            Quantity = 3m,
            NetUnitPrice = 20m,
            VatRate = 7m,
            CustomerId = CustomerA,
            Adjustments = [new() { Type = AdjustmentType.Charge, Amount = 4m, Reason = "neu" }],
        });

        Assert.Equal("Neuer Name", updated.Name);
        Assert.Equal(CustomerA, updated.CustomerId);
        Assert.Single(updated.Adjustments);
        Assert.Equal("neu", updated.Adjustments[0].Reason);

        BuildingBlockPositionDto? reloaded = await blocks.GetPositionAsync(created.Id);
        Assert.NotNull(reloaded);
        Assert.Single(reloaded!.Adjustments);
        Assert.NotEqual(created.Adjustments[0].Id, reloaded.Adjustments[0].Id);
    }

    [Fact]
    public async Task DeletePosition_RemovesItAndMissingIdThrows()
    {
        BuildingBlockPositionDto created = await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "X", NetUnitPrice = 1m });

        await blocks.DeletePositionAsync(created.Id);
        Assert.Null(await blocks.GetPositionAsync(created.Id));

        await Assert.ThrowsAsync<InvalidOperationException>(() => blocks.DeletePositionAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Adjustments_CrudAndCustomerScoping()
    {
        BuildingBlockAdjustmentDto global = await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "B-Sonderrabatt",
            Type = AdjustmentType.Allowance,
            Percent = 10m,
            Reason = "Sonder-Rabatt 10 %",
        });
        await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "A-Kundenzuschlag",
            Type = AdjustmentType.Charge,
            Amount = 25m,
            Reason = "Kundenspezifischer Zuschlag",
            VatRate = 19m,
            CustomerId = CustomerA,
        });

        Assert.Equal(["B-Sonderrabatt"], (await blocks.ListAdjustmentsAsync(null)).Select(a => a.Name));
        Assert.Equal(["A-Kundenzuschlag", "B-Sonderrabatt"], (await blocks.ListAdjustmentsAsync(CustomerA)).Select(a => a.Name));
        Assert.Equal(["B-Sonderrabatt"], (await blocks.ListAdjustmentsAsync(CustomerB)).Select(a => a.Name));

        BuildingBlockAdjustmentDto updated = await blocks.UpdateAdjustmentAsync(global.Id, new BuildingBlockAdjustmentRequest
        {
            Name = "C-Sonderrabatt",
            Type = AdjustmentType.Allowance,
            Percent = 15m,
            Reason = "Erhöhter Rabatt",
        });
        Assert.Equal(15m, updated.Percent);

        await blocks.DeleteAdjustmentAsync(global.Id);
        Assert.Null(await blocks.GetAdjustmentAsync(global.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => blocks.DeleteAdjustmentAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task CreateAdjustment_AmountAndPercentBothSet_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "Bad",
            Amount = 5m,
            Percent = 10m,
            Reason = "both set",
        }));

        await Assert.ThrowsAsync<ArgumentException>(() => blocks.CreatePositionAsync(new BuildingBlockPositionRequest
        {
            Name = "Bad position",
            NetUnitPrice = 1m,
            Adjustments = [new() { Amount = 5m, Percent = 10m, Reason = "both set" }],
        }));
    }

    [Fact]
    public async Task ListAllPositions_ReturnsEveryBlockAcrossScopes_SortedByName()
    {
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "C-Global", NetUnitPrice = 1m, VatRate = 19m });
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "A-Global", NetUnitPrice = 2m, VatRate = 19m });
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "B-CustomerA", NetUnitPrice = 3m, VatRate = 7m, CustomerId = CustomerA });
        await blocks.CreatePositionAsync(new BuildingBlockPositionRequest { Name = "D-CustomerB", NetUnitPrice = 4m, VatRate = 0m, CustomerId = CustomerB });

        List<BuildingBlockPositionDto> all = await blocks.ListAllPositionsAsync();

        Assert.Equal(["A-Global", "B-CustomerA", "C-Global", "D-CustomerB"], all.Select(p => p.Name));
        Assert.Equal(2, all.Count(p => p.CustomerId is null));
    }

    [Fact]
    public async Task ListAllAdjustments_ReturnsEveryBlockAcrossScopes_SortedByName()
    {
        await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "B-Global",
            Type = AdjustmentType.Allowance,
            Percent = 5m,
            Reason = "global",
        });
        await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "A-CustomerA",
            Type = AdjustmentType.Charge,
            Amount = 10m,
            Reason = "customer A",
            CustomerId = CustomerA,
        });
        await blocks.CreateAdjustmentAsync(new BuildingBlockAdjustmentRequest
        {
            Name = "C-CustomerB",
            Type = AdjustmentType.Allowance,
            Amount = 20m,
            Reason = "customer B",
            CustomerId = CustomerB,
        });

        List<BuildingBlockAdjustmentDto> all = await blocks.ListAllAdjustmentsAsync();

        Assert.Equal(["A-CustomerA", "B-Global", "C-CustomerB"], all.Select(a => a.Name));
        Assert.Equal(1, all.Count(a => a.CustomerId is null));
    }
}
