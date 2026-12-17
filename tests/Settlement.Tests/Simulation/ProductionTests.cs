using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Recipes, production chains, tools and labour settings (stage 3).</summary>
public class ProductionTests
{
    private static EconomyFixture Village(int settlers = 2) => new(settlers, wood: 0, stone: 0, forest: false);

    private static BuildingId Build(EconomyFixture f, string defId, Vec2 at) =>
        f.World.AddBuilding(defId, at, 0, complete: true).Id;

    [Fact]
    public void MillTurnsGrainIntoFlourInTheStorage()
    {
        var f = Village();
        f.World.AddToStorages("grain", 10, EconomyFixture.StorePos);
        var mill = Build(f, "mill", new Vec2(60, 60));
        f.RunUntil(() => f.Stock("flour") >= 6, 600);

        Assert.True(f.Stock("grain") <= 4);
        Assert.Equal(10, f.Stock("grain") + f.Stock("flour") + Buffered(f, mill, "grain") + Buffered(f, mill, "flour")
                         + CarriedOrReserved(f));
        Assert.True(f.World.Stats.ProducedToday.GetValueOrDefault("flour") >= 6);
        Assert.True(f.World.Stats.ConsumedToday.GetValueOrDefault("grain") >= 6);
    }

    private static int Buffered(EconomyFixture f, BuildingId id, string res)
    {
        var s = f.World.GetState(id)!;
        return (s.Input?.Amount(res) ?? 0) + (s.Output?.Amount(res) ?? 0);
    }

    private static int CarriedOrReserved(EconomyFixture f) => f.World.Settlers.Sum(s => s.CargoAmount);

    [Fact]
    public void FullBreadChainRunsFromFarmToBread()
    {
        var f = Village(settlers: 6);
        Build(f, "farm", new Vec2(70, 40));
        // A ripe field next to the farm (growing itself is covered by FarmingTests).
        var field = f.World.GetState(Build(f, "field", new Vec2(88, 40)))!.Field!;
        field.Stage = Settlement.Simulation.Farming.FieldStage.Ripe;
        field.Growing = "grain";
        field.Remaining = 20;
        Build(f, "mill", new Vec2(70, 62));
        Build(f, "bakery", new Vec2(70, 80));
        f.RunUntil(() => f.Stock("bread") >= 4, 1500);
        foreach (var res in new[] { "grain", "flour", "bread" })
            Assert.True(f.World.Stats.TotalProduced(res) > 0, res);
    }

    [Fact]
    public void IronChainMakesToolsFromOre()
    {
        var f = Village(settlers: 3);
        f.World.AddToStorages("iron_ore", 4, EconomyFixture.StorePos);
        f.World.AddToStorages("wood", 6, EconomyFixture.StorePos);
        f.World.AddToStorages("tools", 1, EconomyFixture.StorePos); // the smith needs one to work
        Build(f, "smelter", new Vec2(60, 60));
        Build(f, "smithy", new Vec2(60, 76));
        f.RunUntil(() => f.World.Stats.TotalProduced("tools") >= 1, 1200);
        Assert.True(f.World.Stats.TotalProduced("iron") >= 1);
    }

    [Fact]
    public void ScarceInputIsNotHoardedByOneWorkshop()
    {
        // Both the smelter and the smithy use wood; six logs must feed both.
        var f = Village(settlers: 3);
        f.World.AddToStorages("iron_ore", 4, EconomyFixture.StorePos);
        f.World.AddToStorages("wood", 6, EconomyFixture.StorePos);
        f.World.AddToStorages("tools", 1, EconomyFixture.StorePos);
        var smelter = Build(f, "smelter", new Vec2(60, 60));
        var smithy = Build(f, "smithy", new Vec2(60, 76));
        f.Run(120);
        Assert.True(f.World.GetState(smelter)!.Input!.Amount("wood") > 0 || f.World.Stats.TotalProduced("iron") > 0);
        Assert.True(f.World.GetState(smithy)!.Input!.Amount("wood") < 6);
    }

    [Fact]
    public void BuildingWithoutInputsReportsNoInputs()
    {
        var f = Village();
        var mill = Build(f, "mill", new Vec2(60, 60));
        f.Run(20);
        Assert.Equal(WorkStatus.NoInputs, f.World.GetState(mill)!.Status);
        Assert.Single(f.World.GetState(mill)!.Workers); // the idle building keeps only one worker
    }

    [Fact]
    public void SmithyWithoutToolsCannotWork()
    {
        var f = Village();
        f.World.AddToStorages("iron", 5, EconomyFixture.StorePos);
        f.World.AddToStorages("wood", 5, EconomyFixture.StorePos);
        var smithy = Build(f, "smithy", new Vec2(60, 60));
        f.Run(30);
        Assert.Equal(WorkStatus.NoTools, f.World.GetState(smithy)!.Status);
        Assert.Equal(0, f.World.Stats.ProducedToday.GetValueOrDefault("tools"));
    }

    [Fact]
    public void WorkerTakesToolsAndTheyWearOut()
    {
        var f = Village(settlers: 1);
        f.World.AddToStorages("grain", 200, EconomyFixture.StorePos);
        f.World.AddToStorages("tools", 1, EconomyFixture.StorePos);
        Build(f, "mill", new Vec2(60, 60));
        var s = f.World.Settlers.Single();
        f.RunUntil(() => s.HasTools, 120);
        Assert.Equal(0, f.Stock("tools"));
        var life = s.ToolLife;
        f.RunUntil(() => s.Activity == SettlerActivity.Producing, 120);
        f.Run(3);
        Assert.True(s.ToolLife < life, "tools wear while working");
    }

    [Fact]
    public void ToolsSpeedUpWork()
    {
        double Time(bool tools)
        {
            var f = Village(settlers: 1);
            f.World.AddToStorages("grain", 40, EconomyFixture.StorePos);
            if (tools) f.World.AddToStorages("tools", 1, EconomyFixture.StorePos);
            Build(f, "mill", new Vec2(52, 60));
            return f.RunUntil(() => f.World.Stats.ProducedToday.GetValueOrDefault("flour") >= 16, 900);
        }
        Assert.True(Time(tools: true) < Time(tools: false));
    }

    [Fact]
    public void PausedBuildingReleasesWorkers()
    {
        var f = Village();
        f.World.AddToStorages("grain", 50, EconomyFixture.StorePos);
        var mill = Build(f, "mill", new Vec2(60, 60));
        f.Run(5);
        Assert.NotEmpty(f.World.GetState(mill)!.Workers);

        f.Sim.Enqueue(new SetBuildingPausedCommand(mill, true));
        f.Run(5);
        Assert.Empty(f.World.GetState(mill)!.Workers);
        Assert.Equal(WorkStatus.Paused, f.World.GetState(mill)!.Status);

        f.Sim.Enqueue(new SetBuildingPausedCommand(mill, false));
        f.Run(5);
        Assert.NotEmpty(f.World.GetState(mill)!.Workers);
    }

    [Fact]
    public void WorkerLimitCapsJobs()
    {
        var f = Village(settlers: 4);
        f.World.AddToStorages("grain", 50, EconomyFixture.StorePos);
        var mill = Build(f, "mill", new Vec2(60, 60));
        f.Run(5);
        Assert.Equal(2, f.World.GetState(mill)!.Workers.Count);
        f.Sim.Enqueue(new SetWorkerLimitCommand(mill, 1));
        f.Run(2);
        Assert.Single(f.World.GetState(mill)!.Workers);
        f.Sim.Enqueue(new SetWorkerLimitCommand(mill, 99));
        f.Run(2);
        Assert.Equal(2, f.World.GetState(mill)!.WorkerLimit); // clamped to the building's slots
    }

    [Fact]
    public void HigherPriorityGetsScarceWorkersFirst()
    {
        var f = Village(settlers: 2);
        f.World.AddToStorages("grain", 50, EconomyFixture.StorePos);
        f.World.AddToStorages("wood", 50, EconomyFixture.StorePos);
        var mill = Build(f, "mill", new Vec2(60, 60));
        var shed = Build(f, "woodshed", new Vec2(60, 76));
        f.Sim.Enqueue(new SetBuildingPriorityCommand(shed, 5));
        f.Run(5);
        Assert.Equal(2, f.World.GetState(shed)!.Workers.Count);
        Assert.Empty(f.World.GetState(mill)!.Workers);

        f.Sim.Enqueue(new SetBuildingPriorityCommand(shed, 1));
        f.Run(5);
        Assert.Equal(2, f.World.GetState(mill)!.Workers.Count);
    }

    [Fact]
    public void StockLimitStopsProduction()
    {
        var f = Village();
        f.World.AddToStorages("wood", 50, EconomyFixture.StorePos);
        f.World.AddToStorages("firewood", 10, EconomyFixture.StorePos);
        var shed = Build(f, "woodshed", new Vec2(60, 60));
        f.Sim.Enqueue(new SetStockLimitCommand(shed, 5));
        f.Run(5);
        Assert.Equal(WorkStatus.StockLimitReached, f.World.GetState(shed)!.Status);
        Assert.Empty(f.World.GetState(shed)!.Workers);
    }

    [Fact]
    public void DemolishingProducerReturnsBufferedGoods()
    {
        var f = Village();
        f.World.AddToStorages("grain", 6, EconomyFixture.StorePos);
        var mill = Build(f, "mill", new Vec2(60, 60));
        f.RunUntil(() => f.World.GetState(mill)!.Input!.Amount("grain") > 0, 200);
        f.Sim.Enqueue(new DemolishBuildingCommand(mill));
        f.Run(30);
        Assert.Equal(6, f.Stock("grain") + f.Stock("flour"));
    }

    [Fact]
    public void LabourCommandsRejectUnknownBuildings()
    {
        var f = Village();
        var rejected = 0;
        f.Sim.Events.Subscribe<CommandRejected>(_ => rejected++);
        f.Sim.Enqueue(new SetBuildingPriorityCommand(new BuildingId(999), 5));
        f.Sim.Enqueue(new SetWorkerLimitCommand(new BuildingId(999), 1));
        f.Sim.Enqueue(new SetBuildingPausedCommand(new BuildingId(999), true));
        f.Sim.Enqueue(new SetStockLimitCommand(new BuildingId(999), 1));
        f.Run(1);
        Assert.Equal(4, rejected);
    }
}
