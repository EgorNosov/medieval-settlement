using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Ruins (redesign stage R9d): what leaves one, its identity, ground, slow passage, clearing, restoring, saves.</summary>
public class RuinTests
{
    private static readonly DefDatabase Calm = TestData.With(s => s with { Threats = s.Threats with { Enabled = false } });
    private static ConditionSettings C => Calm.Condition;
    private static readonly Vec2 HousePos = new(70, 80);

    private static EconomyFixture Fixture(int settlers = 3, int wood = 100, int stone = 50) =>
        new(settlers, wood, stone, forest: false, defs: Calm);

    private static List<T> Collect<T>(EconomyFixture f) where T : IDomainEvent
    {
        var list = new List<T>();
        f.Sim.Events.Subscribe<T>(list.Add);
        return list;
    }

    /// <summary>A finished house at <see cref="HousePos"/>, turned a little, then left to decay to a ruin.</summary>
    private static (EconomyFixture F, BuildingId Id) DecayedHouse(int settlers = 3, int level = 1)
    {
        var f = Fixture(settlers);
        var house = f.World.AddBuilding("house", HousePos, 0.3, complete: true).Id;
        var state = f.World.GetState(house)!;
        state.Level = level;
        state.RepairPriority = RepairPriority.Off;
        state.Wear = 1;
        state.Hp = 0.001;
        f.Run(2);
        Assert.Null(f.World.GetBuilding(house));
        return (f, house);
    }

    [Fact]
    public void DecayLeavesARuinThatKeepsTheBuildingsIdentity()
    {
        var f = Fixture();
        var b = f.World.AddBuilding("house", HousePos, 0.3, complete: true);
        var state = f.World.GetState(b.Id)!;
        state.Level = 2;
        state.RepairPriority = RepairPriority.Off;
        state.Wear = 1;
        state.Hp = 0.001;
        var appeared = Collect<RuinAppeared>(f);
        f.Run(2);

        Assert.Null(f.World.GetBuilding(b.Id));
        var ruin = f.World.GetRuin(b.Id)!;
        Assert.Equal((b.DefId, 2, b.Position, b.Rotation, b.Footprint), (ruin.DefId, ruin.Level, ruin.Position, ruin.Rotation, ruin.Footprint));
        Assert.Equal(BuildingDestroyed.Decay, ruin.Cause);
        Assert.Equal(f.World.Day, ruin.Day);
        Assert.Equal(BuildingCondition.Ruin, f.World.ConditionOf(b.Id));
        Assert.Equal(b.Id, Assert.Single(appeared).Id);
    }

    [Fact]
    public void FireAndEnemiesLeaveRuinsTooWithTheirCause()
    {
        var f = Fixture(settlers: 0);
        var burnt = f.World.AddBuilding("house", HousePos, 0, complete: true).Id;
        f.World.GetState(burnt)!.Fire = 1;
        f.World.GetState(burnt)!.Hp = 0.001;
        f.Run(2);
        Assert.Equal(BuildingDestroyed.Fire, f.World.GetRuin(burnt)!.Cause);

        var wrecked = f.World.AddBuilding("house", new Vec2(100, 80), 0, complete: true).Id;
        Assert.NotNull(f.World.WreckBuilding(wrecked, "troll"));
        Assert.Equal("troll", f.World.GetRuin(wrecked)!.Cause);
    }

    [Fact]
    public void DemolitionUnfinishedSitesAndFieldsLeaveNoRuin()
    {
        var f = Fixture(settlers: 0);
        var demolished = f.World.AddBuilding("house", HousePos, 0, complete: true).Id;
        f.Sim.Enqueue(new DemolishBuildingCommand(demolished));
        f.Run(0.2);
        Assert.Null(f.World.GetRuin(demolished));

        var site = f.World.AddBuilding("house", new Vec2(100, 80), 0).Id;
        Assert.Null(f.World.DestroyBuilding(site, BuildingDestroyed.Fire));
        var field = f.World.AddBuilding("field", new Vec2(100, 110), 0, complete: true).Id;
        Assert.Null(f.World.DestroyBuilding(field, BuildingDestroyed.Fire));
        Assert.Equal(0, f.World.RuinCount);
    }

    [Fact]
    public void ReferencesToTheDestroyedBuildingAreCleared()
    {
        var f = Fixture(settlers: 1);
        var house = f.World.AddBuilding("house", HousePos, 0, complete: true).Id;
        var settler = f.World.Settlers.First();
        settler.Home = house;
        f.World.GetState(house)!.Residents.Add(settler.Id);
        f.World.DestroyBuilding(house, BuildingDestroyed.Fire);
        Assert.Null(settler.Home);
        Assert.DoesNotContain(settler.Reservations, r => r.Building == house);
        Assert.Null(f.World.GetState(house));
    }

    [Fact]
    public void ARuinReservesItsGroundButIsWalkedThroughSlowly()
    {
        var (f, id) = DecayedHouse(settlers: 0);
        var w = f.World;
        var ruin = w.GetRuin(id)!;
        Assert.Equal(PlacementError.OverlapsRuin, w.CheckBuildingPlacement("house", ruin.Position, 0));
        Assert.Equal(PlacementError.OverlapsRuin, w.CheckRoadPlacement("dirt_road", ruin.Position - new Vec2(10, 0), ruin.Position + new Vec2(10, 0)));

        var (cx, cy) = w.Nav.CellOf(ruin.Position);
        var terrain = (float)Calm.Terrain(w.Map.TerrainAt(cx, cy)).MoveCost;
        Assert.True(w.Nav.IsWalkable(cx, cy));
        Assert.True(w.EnemyNav.IsWalkable(cx, cy));
        Assert.Equal(terrain * C.RuinMoveCost, w.Nav.Cost(cx, cy), 4);
        Assert.Equal(terrain * C.RuinMoveCost, w.EnemyNav.Cost(cx, cy), 4);

        // Walking: the same budget takes you ruinMoveCost times less far inside the ruin than outside.
        var inside = Walker.Walk(w.Nav, ruin.Position, [ruin.Position + new Vec2(0.5, 0)], 0, 0.25).Position;
        var open = new Vec2(30, 120);
        var outside = Walker.Walk(w.Nav, open, [open + new Vec2(0.5, 0)], 0, 0.25).Position;
        Assert.Equal(open.DistanceTo(outside) / C.RuinMoveCost, ruin.Position.DistanceTo(inside), 6);
    }

    [Fact]
    public void AWreckedWallBecomesAWalkableBreach()
    {
        var f = Fixture(settlers: 0);
        var wall = f.World.AddBuilding("stone_wall", new Vec2(91, 91), 0, complete: true);
        Assert.False(f.World.EnemyNav.IsWalkable(wall.Position));
        f.World.WreckBuilding(wall.Id, "troll");
        Assert.True(f.World.EnemyNav.IsWalkable(wall.Position));
        Assert.True(f.World.Nav.IsWalkable(wall.Position));
    }

    [Fact]
    public void BuildersClearARuinAndBringBackPartOfItsCost()
    {
        var (f, id) = DecayedHouse();
        var ruin = f.World.GetRuin(id)!;
        var wood = f.Stock("wood");
        var cleared = Collect<RuinCleared>(f);
        f.Sim.Enqueue(new ClearRuinCommand(id));
        f.Run(0.5);
        Assert.NotNull(ruin.Clearing);
        Assert.Empty(ruin.Clearing!.Required);
        Assert.Equal(C.ClearWorkShare * Calm.Building("house").BuildWork, ruin.Clearing.WorkRequired, 9);
        Assert.True(f.World.NeedsBuilderReserve());

        f.RunUntil(() => cleared.Count > 0, 120);
        Assert.Null(f.World.GetRuin(id));
        Assert.Equal(wood + (int)Math.Floor(Calm.Building("house").Cost["wood"] * C.ClearSalvageShare), f.Stock("wood"));
        Assert.Equal(PlacementError.None, f.World.CheckBuildingPlacement("house", ruin.Position, 0));
        var (cx, cy) = f.World.Nav.CellOf(ruin.Position);
        Assert.Equal((float)Calm.Terrain(f.World.Map.TerrainAt(cx, cy)).MoveCost, f.World.Nav.Cost(cx, cy), 4);
        Assert.DoesNotContain(f.World.Settlers, s => s.Reservations.Any(r => r.Building == id));
    }

    [Fact]
    public void StoppingTheClearingSendsTheBuildersAway()
    {
        var (f, id) = DecayedHouse();
        f.Sim.Enqueue(new ClearRuinCommand(id));
        f.RunUntil(() => f.World.Settlers.Any(s => s.Reservations.Any(r => r.Building == id)), 30);
        f.Sim.Enqueue(new ClearRuinCommand(id, Clear: false));
        f.Run(0.2);
        Assert.Null(f.World.GetRuin(id)!.Clearing);
        f.Run(10);
        Assert.NotNull(f.World.GetRuin(id));
        Assert.DoesNotContain(f.World.Settlers, s => s.Reservations.Any(r => r.Building == id));
    }

    [Fact]
    public void RestoringGivesTheSameBuildingBackForLessThanBuildingAnew()
    {
        var (f, id) = DecayedHouse(level: 2);
        f.World.AddToStorages("stone", 50, EconomyFixture.StorePos);
        var ruin = f.World.GetRuin(id)!;
        var nextIds = f.World.NextIds;
        var completed = Collect<BuildingCompleted>(f);
        f.Sim.Enqueue(new RestoreRuinCommand(id));
        f.Run(0.2);

        Assert.Null(f.World.GetRuin(id));
        var b = f.World.GetBuilding(id)!;
        Assert.Equal((ruin.DefId, ruin.Position, ruin.Rotation, ruin.Footprint), (b.DefId, b.Position, b.Rotation, b.Footprint));
        var state = f.World.GetState(id)!;
        Assert.Equal(2, state.Level);
        var site = state.Site!;
        var (full, fullWork) = GameWorld.CostUpToLevel(Calm.Building("house"), 2);
        foreach (var (res, n) in full) Assert.Equal((int)Math.Ceiling(n * C.RestoreCostShare - 1e-9), site.Required[res]);
        Assert.True(site.Required.Values.Sum() < Calm.Building("house").Cost.Values.Sum() + Calm.Building("house").Levels[0].Cost.Values.Sum());
        Assert.Equal(C.RestoreWorkShare * fullWork, site.WorkRequired, 9);
        Assert.Equal(nextIds, f.World.NextIds); // no id spent

        f.RunUntil(() => completed.Count > 0, 300);
        Assert.Equal(id, completed[0].Id);
        Assert.Equal(2, f.World.GetState(id)!.Level);
        Assert.Equal(BuildingCondition.Intact, f.World.ConditionOf(id));

        // A new building gets a fresh id, never the ruin's.
        var fresh = f.World.AddBuilding("house", new Vec2(100, 110), 0).Id;
        Assert.NotEqual(id, fresh);
        Assert.True(fresh.Value >= nextIds.Building);
    }

    [Fact]
    public void InCreativeModeClearingAndRestoringAreInstant()
    {
        var (f, id) = DecayedHouse(settlers: 0);
        f.World.Creative.Enabled = true;
        f.Sim.Enqueue(new RestoreRuinCommand(id));
        f.Run(0.2);
        Assert.True(f.World.IsComplete(id));

        f.World.DestroyBuilding(id, BuildingDestroyed.Fire);
        f.Sim.Enqueue(new ClearRuinCommand(id));
        f.Run(0.2);
        Assert.Null(f.World.GetRuin(id));
    }

    [Fact]
    public void RuinsAreSavedWithTheirClearingAndOldSavesHaveNone()
    {
        var sim = new GameSimulation(Calm, 777);
        var b = sim.World.Buildings.First(x => sim.World.IsComplete(x.Id) && !Calm.Building(x.DefId).Field);
        sim.World.GetState(b.Id)!.Level = 1;
        var ruin = sim.World.DestroyBuilding(b.Id, BuildingDestroyed.Fire)!;
        sim.World.StartClearing(b.Id);
        ruin.Clearing!.AddWork(0.5);
        var file = SaveFile.Write(sim);
        var loaded = SaveFile.Load(Calm, file);
        var again = loaded.World.GetRuin(b.Id)!;
        Assert.Equal((ruin.DefId, ruin.Level, ruin.Position, ruin.Rotation, ruin.Footprint, ruin.Day, ruin.Cause),
            (again.DefId, again.Level, again.Position, again.Rotation, again.Footprint, again.Day, again.Cause));
        Assert.Equal(0.5, again.Clearing!.WorkDone, 9);
        Assert.Equal(sim.World.Nav.Cost(sim.World.Nav.CellOf(ruin.Position).X, sim.World.Nav.CellOf(ruin.Position).Y),
            loaded.World.Nav.Cost(loaded.World.Nav.CellOf(ruin.Position).X, loaded.World.Nav.CellOf(ruin.Position).Y));
        Assert.Equal(file, SaveFile.Write(loaded));

        // Saves from before stage R9d have no ruins.
        var old = SnowAndIceTests.Downgrade(file, SaveFile.FormatVersion, w => w.Remove("Ruins"));
        Assert.Equal(0, SaveFile.Load(Calm, old).World.RuinCount);

        // A ruin with the id of a standing building is rejected.
        var clash = SnowAndIceTests.Downgrade(file, SaveFile.FormatVersion, w =>
            w["Ruins"]![0]!["Id"] = (int)w["Buildings"]![0]!["Id"]!);
        Assert.ThrowsAny<Exception>(() => SaveFile.Load(Calm, clash));
    }

    [Fact]
    public void RuinDataIsValidated()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Condition = s.Condition with { RuinMoveCost = 0.5, ClearWorkShare = 0, ClearSalvageShare = 2, RestoreCostShare = -1, RestoreWorkShare = 0 },
        }));
        foreach (var key in new[] { "ruinMoveCost", "clearWorkShare", "clearSalvageShare", "restoreCostShare", "restoreWorkShare" })
            Assert.Contains(bad.Errors, e => e.Contains(key));
    }
}
