using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Research;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Technologies, schools and building levels (stage 4).</summary>
public class ResearchTests
{
    private static BuildingId Build(EconomyFixture f, string defId, Vec2 at) =>
        f.World.AddBuilding(defId, at, 0, complete: true).Id;

    private static List<CommandRejected> Rejections(EconomyFixture f)
    {
        var list = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(list.Add);
        return list;
    }

    [Fact]
    public void LockedBuildingCannotBePlacedBeforeItsTechnology()
    {
        var f = new EconomyFixture(settlers: 0);
        Assert.Equal(PlacementError.Locked, f.World.CheckBuildingPlacement("trading_post", new Vec2(70, 80), 0));
        f.World.CompleteResearch("commerce");
        Assert.Equal(PlacementError.None, f.World.CheckBuildingPlacement("trading_post", new Vec2(70, 80), 0));
    }

    [Fact]
    public void SchoolResearchesTheSelectedTechnology()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        Build(f, "school", new Vec2(60, 80));
        var done = new List<TechResearched>();
        f.Sim.Events.Subscribe<TechResearched>(done.Add);

        f.Run(30);
        Assert.Equal(0, f.World.Research.ProgressOf("masonry"));
        f.Sim.Enqueue(new SetResearchCommand("masonry"));
        var cost = f.World.Defs.Tech("masonry").Cost;
        // Two workers, 1 point per 10 s each: about cost × 5 s plus walking.
        var seconds = f.RunUntil(() => f.World.Research.IsDone("masonry"), cost * 5 * 1.5 + 120);
        Assert.True(seconds >= cost * 5 * 0.9, $"too fast: {seconds}s");
        Assert.Equal(["masonry"], done.Select(d => d.Tech));
        Assert.Null(f.World.Research.Current);
    }

    [Fact]
    public void ResearchNeedsItsPrerequisites()
    {
        var f = new EconomyFixture(settlers: 0);
        var rejected = Rejections(f);
        f.Sim.Enqueue(new SetResearchCommand("guilds"));     // needs masonry
        f.Sim.Enqueue(new SetResearchCommand("alchemy"));    // unknown
        f.Run(0.1);
        Assert.Equal([PlacementError.Locked, PlacementError.UnknownDefinition], rejected.Select(r => r.Reason));
        Assert.Null(f.World.Research.Current);

        f.World.CompleteResearch("masonry");
        f.Sim.Enqueue(new SetResearchCommand("guilds"));
        f.Run(0.1);
        Assert.Equal("guilds", f.World.Research.Current);
        f.Sim.Enqueue(new SetResearchCommand("masonry")); // already done
        f.Run(0.1);
        Assert.Equal(3, rejected.Count);
    }

    [Fact]
    public void SwitchingResearchKeepsProgress()
    {
        var f = new EconomyFixture(settlers: 0);
        f.World.SetResearch("masonry");
        f.World.AddResearchPoints(30);
        f.World.SetResearch("commerce");
        f.World.AddResearchPoints(5);
        Assert.Equal(30, f.World.Research.ProgressOf("masonry"));
        Assert.Equal(5, f.World.Research.ProgressOf("commerce"));
    }

    [Fact]
    public void HouseUpgradeNeedsTheTechnologyMaterialsAndBuilders()
    {
        var f = new EconomyFixture(settlers: 3, wood: 50, stone: 50, forest: false);
        var house = Build(f, "house", new Vec2(70, 80));
        var rejected = Rejections(f);
        var upgraded = new List<BuildingUpgraded>();
        f.Sim.Events.Subscribe<BuildingUpgraded>(upgraded.Add);
        Assert.Equal(4, f.World.BedsOf(house));

        f.Sim.Enqueue(new UpgradeBuildingCommand(house));
        f.Run(0.1);
        Assert.Equal(PlacementError.Locked, Assert.Single(rejected).Reason);
        Assert.Null(f.World.GetState(house)!.Upgrade);

        f.World.CompleteResearch("masonry");
        f.Sim.Enqueue(new UpgradeBuildingCommand(house));
        f.Run(0.1);
        Assert.NotNull(f.World.GetState(house)!.Upgrade);
        Assert.True(f.World.IsComplete(house), "the house stays usable while it is upgraded");

        f.RunUntil(() => upgraded.Count > 0, 600);
        Assert.Equal(2, f.World.GetState(house)!.Level);
        Assert.Equal(8, f.World.BedsOf(house));
        Assert.Equal(50 - 10, f.Stock("wood"));
        Assert.Equal(50 - 20, f.Stock("stone"));

        f.Sim.Enqueue(new UpgradeBuildingCommand(house)); // no level 3
        f.Run(0.1);
        Assert.Equal(PlacementError.NotAvailable, rejected[^1].Reason);
    }

    [Fact]
    public void UpgradeRaisesCapacityWorkersAndSpeed()
    {
        var f = new EconomyFixture(settlers: 0);
        var store = f.World.GetState(f.Store)!;
        Assert.Equal(400, store.Storage!.Capacity);
        f.World.CompleteResearch("masonry");
        f.World.StartUpgrade(f.Store);
        store.Upgrade!.Deliver("wood", 20);
        store.Upgrade.Deliver("stone", 40);
        store.Upgrade.AddWork(1000);
        Assert.True(f.World.CompleteUpgrade(f.Store));
        Assert.Equal(750, store.Storage.Capacity);

        var farm = Build(f, "farm", new Vec2(70, 90));
        f.World.CompleteResearch("crop_rotation");
        Assert.Equal(3, f.World.WorkersOf(farm));
        Assert.Equal(1, f.World.WorkSpeedOf(farm));
        f.World.GetState(farm)!.Upgrade = null;
        f.World.StartUpgrade(farm);
        var site = f.World.GetState(farm)!.Upgrade!;
        foreach (var (res, n) in site.Required) site.Deliver(res, n);
        site.AddWork(1000);
        f.World.CompleteUpgrade(farm);
        Assert.Equal(5, f.World.WorkersOf(farm));
        Assert.Equal(5, f.World.GetState(farm)!.WorkerLimit); // a full limit grows with the level
        Assert.Equal(1.25, f.World.WorkSpeedOf(farm));
    }

    [Fact]
    public void FasterLevelMakesTheMillProduceSooner()
    {
        double FlourTime(bool upgraded)
        {
            var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, forest: false);
            f.World.AddToStorages("grain", 20, EconomyFixture.StorePos);
            var mill = Build(f, "mill", new Vec2(52, 76));
            if (upgraded) f.World.GetState(mill)!.Level = 2;
            return f.RunUntil(() => f.World.Stats.TotalProduced("flour") >= 8, 600);
        }
        Assert.True(FlourTime(upgraded: true) < FlourTime(upgraded: false));
    }

    [Fact]
    public void DemolishingDuringAnUpgradeReturnsItsDeliveredMaterials()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        var house = Build(f, "house", new Vec2(70, 80));
        f.World.CompleteResearch("masonry");
        f.World.StartUpgrade(house);
        var upgrade = f.World.GetState(house)!.Upgrade!;
        upgrade.Deliver("wood", 6);
        upgrade.Deliver("stone", 15);

        f.Sim.Enqueue(new DemolishBuildingCommand(house));
        f.Run(0.1);
        Assert.Null(f.World.GetBuilding(house));
        var cost = f.World.Defs.Building("house").Cost;
        var refund = f.World.Defs.Population.DemolishRefund;
        int Share(string res) => (int)Math.Floor(cost.GetValueOrDefault(res) * refund);
        Assert.Equal(Share("wood") + 6, f.Stock("wood"));
        Assert.Equal(Share("stone") + 15, f.Stock("stone"));
    }
}
