using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>End-to-end economy behaviour on a small hand-made world (see EconomyFixture).</summary>
public class EconomyTests
{
    /// <summary>
    /// Bug (stage 6 start-camp test): a building placed on top of idle settlers left them on a blocked
    /// cell; every target counted as unreachable from there, so they waited until they starved.
    /// </summary>
    [Fact]
    public void SettlersWalkOutOfABuildingPlacedOnThem()
    {
        var f = new EconomyFixture(settlers: 2, forest: false);
        f.World.AddToStorages("bread", 40, EconomyFixture.StorePos);
        var s = f.World.Settlers.First();
        f.Run(1);
        var spot = s.Position;
        f.Sim.Enqueue(new PlaceBuildingCommand("storehouse", spot, 0));
        f.Run(0.1);
        Assert.False(f.World.Nav.IsWalkable(s.Position), "test needs the settler inside the new building");

        f.Run(30);
        Assert.True(f.World.Nav.IsWalkable(s.Position), $"settler still inside at {s.Position}");

        // And it lives normally afterwards: hungry, it walks to the storehouse and eats.
        s.Needs[f.World.Defs.NeedIndex(f.World.Defs.NeedSettings.FoodNeed)] = 0.1;
        f.RunUntil(() => s.Needs[f.World.Defs.NeedIndex(f.World.Defs.NeedSettings.FoodNeed)] > 0.5, 120);
    }

    [Fact]
    public void SiteIsBuiltFromDeliveredMaterials()
    {
        var f = new EconomyFixture(settlers: 3, wood: 100);
        var completed = new List<BuildingCompleted>();
        f.Sim.Events.Subscribe<BuildingCompleted>(completed.Add);

        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 80), 0));
        f.Sim.StepOnce();
        var house = f.World.Buildings.Single(b => b.DefId == "house");
        Assert.False(f.World.IsComplete(house.Id));

        var took = f.RunUntil(() => f.World.IsComplete(house.Id), maxSeconds: 180);
        Assert.Equal(80, f.Stock("wood")); // 20 wood carried out of the storehouse
        Assert.Single(completed, e => e.Id == house.Id);
        Assert.True(took >= f.World.Defs.Building("house").BuildWork, "construction cannot be faster than its work time");
    }

    [Fact]
    public void SiteWaitsWhileMaterialsAreMissing()
    {
        var f = new EconomyFixture(settlers: 3, wood: 0, stone: 0);
        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 80), 0));
        f.Run(60);
        var house = f.World.Buildings.Single(b => b.DefId == "house");
        Assert.False(f.World.IsComplete(house.Id));
        Assert.Equal(0, f.World.GetState(house.Id)!.Site!.WorkDone);

        f.World.AddToStorages("wood", 20, EconomyFixture.StorePos); // goods arrive
        f.RunUntil(() => f.World.IsComplete(house.Id), 180);
    }

    [Fact]
    public void WoodcutterBringsWoodToStorehouse()
    {
        var f = new EconomyFixture(settlers: 3, wood: 0);
        var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);

        f.Run(1);
        Assert.Equal(2, f.World.GetState(cutter.Id)!.Workers.Count);
        Assert.All(f.World.GetState(cutter.Id)!.Workers, id => Assert.Equal(cutter.Id, f.World.GetSettler(id)!.Workplace));

        f.RunUntil(() => f.Stock("wood") >= 20, maxSeconds: 240);
        Assert.Equal(WorkStatus.Ok, f.World.GetState(cutter.Id)!.Status);
    }

    [Fact]
    public void ExhaustedForestBecomesBuildableGround()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0);
        f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        var changed = new List<CellChanged>();
        f.Sim.Events.Subscribe<CellChanged>(changed.Add);

        f.RunUntil(() => changed.Count > 0, maxSeconds: 400);
        var cell = changed[0];
        Assert.False(f.World.Map.Deposits.HasDeposit(cell.X, cell.Y));
        Assert.Equal("grass", f.World.Defs.Terrain(f.World.Map.TerrainAt(cell.X, cell.Y)).Id);
        Assert.Equal(1f, f.World.Nav.Cost(cell.X, cell.Y)); // grass, no longer slow forest
    }

    [Fact]
    public void FullLoopFromPlacingWoodcutterToWoodInStorage()
    {
        // Stage 2 acceptance criterion: place a woodcutter → it is built from delivered wood →
        // a settler starts working there → wood appears in the storehouse.
        var f = new EconomyFixture(settlers: 4, wood: 30);
        f.Sim.Enqueue(new PlaceBuildingCommand("woodcutter", EconomyFixture.WoodcutterPos, 0));
        f.Sim.StepOnce();
        var cutter = f.World.Buildings.Single(b => b.DefId == "woodcutter").Id;

        f.RunUntil(() => f.World.IsComplete(cutter), 240);
        var afterBuild = f.Stock("wood");
        Assert.Equal(15, afterBuild); // 30 - cost 15

        f.RunUntil(() => f.World.GetState(cutter)!.Workers.Count > 0, 10);
        f.RunUntil(() => f.Stock("wood") > afterBuild, 240);
    }

    [Fact]
    public void BuildersAreKeptFreeWhileSitesExist()
    {
        var f = new EconomyFixture(settlers: 3, wood: 100);
        var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 80), 0));
        f.Sim.StepOnce();
        var house = f.World.Buildings.Single(b => b.DefId == "house").Id;

        // 3 settlers, minBuilders = 2 → never more than one worker while the house is a site.
        var maxWorkers = 0;
        f.RunUntil(() =>
        {
            maxWorkers = Math.Max(maxWorkers, f.World.GetState(cutter.Id)!.Workers.Count);
            return f.World.IsComplete(house);
        }, 240);
        Assert.Equal(1, maxWorkers);
        f.Run(1);
        Assert.Equal(2, f.World.GetState(cutter.Id)!.Workers.Count);
    }

    [Fact]
    public void WorkersAreReleasedWhenSitesAppear()
    {
        var f = new EconomyFixture(settlers: 3, wood: 100);
        var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Run(5);
        Assert.Equal(2, f.World.GetState(cutter.Id)!.Workers.Count);

        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 80), 0));
        f.Run(1);
        Assert.Equal(2, f.World.Settlers.Count(s => s.Workplace is null));
    }

    [Fact]
    public void SettlersMoveIntoFinishedHouses()
    {
        var f = new EconomyFixture(settlers: 5);
        var house = f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        f.Run(2);
        var beds = f.World.Defs.Building("house").Beds;
        Assert.Equal(beds, f.World.GetState(house.Id)!.Residents.Count);
        Assert.Equal(beds, f.World.Settlers.Count(s => s.Home == house.Id));
    }

    [Fact]
    public void FullStorageStopsHarvesting()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0);
        var store = f.World.GetState(f.Store)!.Storage!;
        store.Add("stone", store.Capacity);
        var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Run(30);
        Assert.Equal(WorkStatus.StorageFull, f.World.GetState(cutter.Id)!.Status);
        Assert.Equal(0, f.Stock("wood"));
        Assert.All(f.World.Settlers, s => Assert.False(s.HasCargo));
    }

    [Fact]
    public void DemolishingSiteRefundsDeliveredMaterialsAndReleasesClaims()
    {
        var f = new EconomyFixture(settlers: 3, wood: 100);
        f.Sim.Enqueue(new PlaceBuildingCommand("storehouse", new Vec2(40, 85), 0));
        f.Sim.StepOnce();
        var site = f.World.Buildings.Last().Id;
        f.RunUntil(() => f.World.GetState(site)!.Site!.DeliveredAmount("wood") >= 10, 120);

        f.Sim.Enqueue(new DemolishBuildingCommand(site));
        f.Run(30); // let carriers drop what they had in hand

        var store = f.World.GetState(f.Store)!.Storage!;
        Assert.Equal(100, store.Amount("wood"));     // nothing lost: refund + carried goods returned
        Assert.Equal(store.Amount("wood"), store.Available("wood"));
        Assert.Equal(0, store.ReservedIn);
        Assert.All(f.World.Settlers, s => Assert.DoesNotContain(s.Reservations, r => r.Building == site));
    }

    [Fact]
    public void DemolishingFinishedBuildingRefundsPartOfCost()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0);
        var house = f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        f.Sim.Enqueue(new DemolishBuildingCommand(house.Id));
        f.Sim.StepOnce();
        Assert.Equal(10, f.Stock("wood")); // 50 % of 20
    }

    [Fact]
    public void DemolishingWorkplaceFreesItsWorkers()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0);
        var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Run(20);
        f.Sim.Enqueue(new DemolishBuildingCommand(cutter.Id));
        f.Run(1);
        Assert.All(f.World.Settlers, s => Assert.NotEqual(SettlerActivity.Harvesting, s.Activity)); // stopped at once
        f.Run(60);
        Assert.All(f.World.Settlers, s => Assert.Null(s.Workplace));
        Assert.All(f.World.Settlers, s => Assert.DoesNotContain(s.Reservations, r => r.Kind == ReservationKind.Deposit));
        Assert.All(f.World.Settlers, s => Assert.False(s.HasCargo)); // whatever they carried was stored
    }

    [Fact]
    public void FinishedBuildingCannotBeMoved()
    {
        var f = new EconomyFixture(settlers: 0);
        Assert.Equal(PlacementError.CannotMoveCompleted, f.World.CheckMove(f.Store, new Vec2(40, 90), 0));
    }

    [Fact]
    public void UnreachableSiteDoesNotLoseGoodsOrTrapSettlers()
    {
        var f = new EconomyFixture(settlers: 2, wood: 100, forest: false);
        // Island in a lake far from the storehouse.
        TestData.Paint(f.World, "deep_water", 5, 5, 25, 25);
        TestData.Paint(f.World, "grass", 12, 12, 18, 18);
        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(30, 30), 0));
        f.Run(60);

        var store = f.World.GetState(f.Store)!.Storage!;
        var site = f.World.Buildings.Single(b => b.DefId == "house").Id;
        Assert.Equal(100, store.Amount("wood"));                 // nobody even picked up wood for it
        Assert.Equal(store.Amount("wood"), store.Available("wood"));
        Assert.True(f.World.GetState(site)!.Unreachable);        // and the player can be told why
        Assert.All(f.World.Settlers, s => Assert.False(s.HasCargo));
    }

    [Fact]
    public void BuildingsBlockAndFreeNavigation()
    {
        var f = new EconomyFixture(settlers: 0, forest: false);
        var (x, y) = f.World.Nav.CellOf(new Vec2(60, 30));
        Assert.True(f.World.Nav.IsWalkable(x, y));
        var b = f.World.AddBuilding("storehouse", new Vec2(60, 30), 0);
        Assert.False(f.World.Nav.IsWalkable(x, y));
        f.World.RemoveBuilding(b.Id);
        Assert.True(f.World.Nav.IsWalkable(x, y));
    }

    [Fact]
    public void RoadsMakeWalkingCheaper()
    {
        var f = new EconomyFixture(settlers: 0, forest: false);
        var (x, y) = f.World.Nav.CellOf(new Vec2(60, 31));
        var before = f.World.Nav.Cost(x, y);
        f.World.AddRoad("dirt_road", new Vec2(40, 31), new Vec2(80, 31));
        Assert.True(f.World.Nav.Cost(x, y) < before);
    }

    [Fact]
    public void SettlersDoNotMoveWhilePaused()
    {
        var f = new EconomyFixture(settlers: 3, wood: 100);
        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 80), 0));
        f.Run(3);
        f.Sim.Clock.Pause();
        var positions = f.World.Settlers.Select(s => s.Position).ToList();
        for (var i = 0; i < 30; i++) f.Sim.Update(0.1);
        Assert.Equal(positions, f.World.Settlers.Select(s => s.Position).ToList());
    }

    [Fact]
    public void SameSeedAndCommandsGiveSameEconomy()
    {
        static GameSimulation Play()
        {
            var sim = new GameSimulation(TestData.Defs, seed: 31337);
            var p = sim.World.Map.StartPosition;
            sim.Enqueue(new PlaceBuildingCommand("house", p with { Y = p.Y + 12 }, 0));
            sim.Enqueue(new PlaceBuildingCommand("gatherer", p with { X = p.X + 12, Y = p.Y + 12 }, 0));
            for (var i = 0; i < 1200; i++) sim.StepOnce();
            return sim;
        }

        var a = Play();
        var b = Play();
        Assert.Equal(a.World.Settlers.Select(s => (s.Position, s.Activity, s.CargoAmount)),
                     b.World.Settlers.Select(s => (s.Position, s.Activity, s.CargoAmount)));
        Assert.Equal(a.World.Defs.Resources.Select(r => a.World.StockTotal(r.Id)),
                     b.World.Defs.Resources.Select(r => b.World.StockTotal(r.Id)));
    }

    [Fact]
    public void NewGameStartsWithCampFromStartJson()
    {
        var defs = TestData.Defs;
        var sim = new GameSimulation(defs, seed: 5);
        Assert.Equal(defs.Start.Settlers, sim.World.SettlerCount);
        Assert.All(defs.Start.Resources, kv => Assert.Equal(kv.Value, sim.World.StockTotal(kv.Key)));
        Assert.All(sim.World.Buildings, b => Assert.True(sim.World.IsComplete(b.Id)));
        Assert.All(sim.World.Settlers, s => Assert.True(sim.World.Nav.IsWalkable(s.Position)));
        Assert.Equal(sim.World.Settlers.Count(), sim.World.Settlers.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void PathsOnRealMapsAvoidWaterAndMountains()
    {
        var sim = new GameSimulation(TestData.Defs, seed: 2024);
        var w = sim.World;
        var start = w.Map.StartPosition;
        var target = new Vec2(start.X + 60, start.Y + 40);
        var path = Pathfinder.FindPath(w.Nav, start, target);
        if (path is null) return; // target may be on a blocked cell on this map; covered elsewhere
        Assert.All(path, p => Assert.True(w.Nav.IsWalkable(p)));
    }
}
