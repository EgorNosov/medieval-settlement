using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Enemies, soldiers, squads, towers, walls and gates (stage 5).</summary>
public class CombatTests
{
    private static readonly Vec2 BarracksPos = new(60, 84);

    /// <summary>Enemies of one kind placed directly (no event); they flee to the west edge.</summary>
    internal static Raid Spawn(EconomyFixture f, string enemy, int count, Vec2 at)
    {
        var w = f.World;
        var raid = new Raid(w.NextRaidId++, "test", enemy, new Vec2(1, at.Y), f.Sim.GameSeconds) { InitialCount = count };
        w.Raids.Add(raid);
        for (var i = 0; i < count; i++) raid.Members.Add(w.AddEnemy(enemy, raid.Id, at + new Vec2(0, i * 1.5)).Id);
        return raid;
    }

    private static List<T> Collect<T>(EconomyFixture f) where T : Settlement.Core.Events.IDomainEvent
    {
        var list = new List<T>();
        f.Sim.Events.Subscribe<T>(list.Add);
        return list;
    }

    private static BuildingId Barracks(EconomyFixture f) => f.World.AddBuilding("barracks", BarracksPos, 0, complete: true).Id;

    private static List<Settler> Train(EconomyFixture f, BuildingId barracks, string unit, int count)
    {
        for (var i = 0; i < count; i++) f.Sim.Enqueue(new TrainSoldierCommand(barracks, unit));
        f.Run(0.1);
        return f.World.Settlers.Where(s => s.IsSoldier).ToList();
    }

    [Fact]
    public void DamageIsAttackMinusArmourTimesCover()
    {
        Assert.Equal(8, Combat.Damage(12, 4, 1, 1));
        Assert.Equal(1, Combat.Damage(3, 9, 1, 1));       // never below the minimum
        Assert.Equal(6, Combat.Damage(12, 4, 0.75, 1));   // forest cover
    }

    [Fact]
    public void BanditsStealFromTheStorageAndRunAway()
    {
        var f = new EconomyFixture(settlers: 0, wood: 100, stone: 0, forest: false);
        var ended = Collect<RaidEnded>(f);
        var raid = Spawn(f, "bandit", 2, new Vec2(100, 60));

        f.RunUntil(() => ended.Count > 0, 300);
        var loot = f.World.Defs.Enemy("bandit").Loot;
        Assert.Equal(100 - 2 * loot, f.Stock("wood"));
        Assert.Equal(2 * loot, ended[0].Stolen["wood"]);
        Assert.Equal(0, ended[0].Killed);
        Assert.Empty(f.World.Raids);
        Assert.Equal(0, f.World.EnemyCount);
        Assert.Contains(f.World.EventLog, e => e.EventId == "test" && e.Text.Contains("вкрадено"));
        Assert.Equal(raid.Id, ended[0].Raid);
    }

    [Fact]
    public void SettlersHideFromAWolfThatThenLeaves()
    {
        var f = new EconomyFixture(settlers: 3, wood: 0, stone: 0, forest: false);
        Spawn(f, "wolf", 1, new Vec2(62, 68));
        f.Run(12);
        Assert.All(f.World.Settlers, s => Assert.True(s.Hiding, $"{s.Name}: {s.Activity}"));
        f.RunUntil(() => f.World.EnemyCount == 0, 300);
        Assert.Equal(3, f.World.SettlerCount);
        f.RunUntil(() => f.World.Settlers.All(s => !s.Hiding), 60);
    }

    [Fact]
    public void AWolfKillsASettlerWhoCannotHide()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        f.World.DestroyBuilding(f.Store, "test"); // nowhere to hide
        var victim = f.World.AddSettler("human", new Vec2(50, 90));
        var died = Collect<SettlerDied>(f);
        Spawn(f, "wolf", 2, new Vec2(80, 90));
        f.RunUntil(() => died.Count > 0, 120);
        Assert.Equal(victim.Id, died[0].Id);
        Assert.Equal("wolf", died[0].Cause);
    }

    [Fact]
    public void TrainingTakesEquipmentAndDisbandingReturnsIt()
    {
        var f = new EconomyFixture(settlers: 3, wood: 0, stone: 0, forest: false);
        var barracks = Barracks(f);
        var rejected = Collect<CommandRejected>(f);

        f.Sim.Enqueue(new TrainSoldierCommand(barracks, "infantry"));        // no weapons
        f.Sim.Enqueue(new TrainSoldierCommand(barracks, "heavy_infantry"));  // needs guilds
        f.Run(0.1);
        Assert.Equal([PlacementError.NotEnoughResources, PlacementError.Locked], rejected.Select(r => r.Reason));

        f.World.AddToStorages("weapons", 1, EconomyFixture.StorePos);
        var soldiers = Train(f, barracks, "infantry", 1);
        Train(f, barracks, "militia", 1);
        Assert.Equal(2, f.World.Settlers.Count(s => s.IsSoldier));
        Assert.Equal(0, f.Stock("weapons"));
        var squad = Assert.Single(f.World.Squads.Values);
        Assert.Equal(barracks, squad.Home);
        Assert.Equal(2, squad.Members.Count);

        f.Sim.Enqueue(new DisbandSoldierCommand(soldiers[0].Id));
        f.Run(0.1);
        Assert.False(soldiers[0].IsSoldier);
        Assert.Equal(1, f.Stock("weapons"));
        Assert.Single(squad.Members);
    }

    [Fact]
    public void CavalryNeedsHorsesAndRidesFaster()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        var barracks = Barracks(f);
        var rejected = Collect<CommandRejected>(f);
        f.World.AddToStorages("weapons", 1, EconomyFixture.StorePos);
        f.Sim.Enqueue(new TrainSoldierCommand(barracks, "cavalry")); // no horse
        f.Run(0.1);
        Assert.Equal(PlacementError.NotEnoughResources, Assert.Single(rejected).Reason);

        f.World.AddToStorages("horses", 1, EconomyFixture.StorePos);
        Train(f, barracks, "cavalry", 1);
        Train(f, barracks, "militia", 1);
        var rider = f.World.Settlers.Single(s => s.Soldier?.Unit == "cavalry");
        var foot = f.World.Settlers.Single(s => s.Soldier?.Unit == "militia");
        Assert.Equal(0, f.Stock("horses"));
        foot.Position = foot.PreviousPosition = rider.Position;

        var squad = f.World.Squads.Values.Single();
        f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Move, new Vec2(100, 20)));
        f.Run(10);
        var start = f.World.AccessPoint(barracks)!.Value;
        Assert.True(rider.Position.DistanceTo(new Vec2(100, 20)) < foot.Position.DistanceTo(new Vec2(100, 20)) - 10,
            $"rider {rider.Position}, foot {foot.Position}, start {start}");
    }

    [Fact]
    public void StableRaisesHorsesFromGrain()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        f.World.AddToStorages("grain", 12, EconomyFixture.StorePos);
        f.World.AddBuilding("stable", new Vec2(70, 60), 0, complete: true);
        f.RunUntil(() => f.Stock("horses") > 0, 400);
        Assert.True(f.Stock("grain") <= 6);
    }

    [Fact]
    public void CallToArmsGivesSettlersSpearsAndStandDownReturnsThem()
    {
        var f = new EconomyFixture(settlers: 5, wood: 0, stone: 0, forest: false);
        var w = f.World;
        var rejected = Collect<CommandRejected>(f);
        f.Sim.Enqueue(new CallToArmsCommand(true)); // no spears yet
        f.Run(0.1);
        Assert.Equal(PlacementError.NotEnoughResources, Assert.Single(rejected).Reason);

        w.AddToStorages("spears", 3, EconomyFixture.StorePos);
        w.Settlers.First().Disease = "fever"; // the sick stay home
        f.Sim.Enqueue(new CallToArmsCommand(true));
        f.Run(0.1);
        var levies = w.Settlers.Where(s => s.Soldier?.Unit == "levy").ToList();
        Assert.Equal(3, levies.Count); // as many as there are spears
        Assert.Equal(0, f.Stock("spears"));
        var squad = Assert.Single(w.Squads.Values);
        Assert.True(squad.Levy);
        Assert.Equal(f.Store, squad.Home);

        // They fight like soldiers: a wolf among them dies.
        var died = Collect<EnemyKilled>(f);
        Spawn(f, "wolf", 1, levies[0].Position + new Vec2(4, 0));
        f.RunUntil(() => died.Count > 0, 60);

        f.Sim.Enqueue(new CallToArmsCommand(false));
        f.Run(0.1);
        Assert.DoesNotContain(w.Settlers, s => s.IsSoldier);
        Assert.Equal(3, f.Stock("spears"));
        Assert.Empty(w.Squads);
    }

    [Fact]
    public void SpearmakerMakesSpearsFromWood()
    {
        var f = new EconomyFixture(settlers: 2, wood: 10, stone: 0, forest: false);
        f.World.AddBuilding("spearmaker", new Vec2(70, 60), 0, complete: true);
        f.RunUntil(() => f.Stock("spears") >= 2, 300);
    }

    [Fact]
    public void SoldiersAreNotGivenJobs()
    {
        var f = new EconomyFixture(settlers: 2, wood: 50, stone: 0);
        var barracks = Barracks(f);
        Train(f, barracks, "militia", 2);
        f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Run(30);
        Assert.All(f.World.Settlers, s => Assert.Null(s.Workplace));
    }

    [Fact]
    public void InfantryDefeatsABanditRaid()
    {
        var f = new EconomyFixture(settlers: 6, wood: 100, stone: 0, forest: false);
        var barracks = Barracks(f);
        f.World.AddToStorages("weapons", 6, EconomyFixture.StorePos);
        Train(f, barracks, "infantry", 6);
        var killed = Collect<EnemyKilled>(f);
        var died = Collect<SettlerDied>(f);
        var ended = Collect<RaidEnded>(f);

        Spawn(f, "bandit", 3, new Vec2(100, 60));
        f.RunUntil(() => ended.Count > 0, 400);
        Assert.True(killed.Count >= 2, $"killed {killed.Count}");
        Assert.Empty(died);
        Assert.True(f.Stock("wood") >= 100 - f.World.Defs.Enemy("bandit").Loot, $"wood {f.Stock("wood")}");
    }

    [Fact]
    public void SquadOrdersMoveHoldAndRetreat()
    {
        var f = new EconomyFixture(settlers: 3, wood: 0, stone: 0, forest: false);
        var barracks = Barracks(f);
        var soldiers = Train(f, barracks, "militia", 3);
        var squad = f.World.Squads.Values.Single();

        var point = new Vec2(90, 30);
        f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Move, point));
        f.RunUntil(() => squad.Order.Kind == OrderKind.Guard, 120);
        Assert.All(soldiers, s => Assert.True(s.Position.DistanceTo(point) < 6, $"{s.Position}"));

        f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Hold));
        f.Run(0.1);
        var before = soldiers.Select(s => s.Position).ToList();
        f.Run(20);
        Assert.Equal(before, soldiers.Select(s => s.Position));

        f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Retreat));
        f.RunUntil(() => squad.Order.Kind == OrderKind.None, 120);
        var home = f.World.AccessPoint(barracks)!.Value;
        Assert.All(soldiers, s => Assert.True(s.Position.DistanceTo(home) < 6));
        f.Run(1);
        Assert.All(soldiers, s => Assert.False(s.Soldier!.OnDuty)); // back to everyday life
    }

    [Fact]
    public void AttackOrderChasesTheEnemy()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        var barracks = Barracks(f);
        f.World.AddToStorages("bows", 2, EconomyFixture.StorePos);
        var archers = Train(f, barracks, "archer", 2);
        var squad = f.World.Squads.Values.Single();
        var raid = Spawn(f, "troll", 1, new Vec2(100, 20));
        var troll = f.World.GetEnemy(raid.Members[0])!;
        var full = f.World.Defs.Enemy("troll").Hp;
        // Far beyond the aggro radius: without an order the archers do not notice it.
        Assert.True(archers.Min(a => a.Position.DistanceTo(troll.Position)) > f.World.Defs.Military.AggroRadius);
        f.Run(1);
        Assert.All(archers, a => Assert.Null(a.Soldier!.Target));

        f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Attack, Enemy: troll.Id));
        f.Run(1);
        Assert.All(archers, a => Assert.Equal(troll.Id, a.Soldier!.Target));
        f.RunUntil(() => troll.Hp < full, 120);
        Assert.Equal(OrderKind.Attack, squad.Order.Kind);
    }

    [Fact]
    public void GarrisonedTowerShootsEnemies()
    {
        double TrollHpAfter(bool garrison)
        {
            var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, forest: false);
            var barracks = Barracks(f);
            var tower = f.World.AddBuilding("watchtower", new Vec2(70, 40), 0, complete: true).Id;
            Train(f, barracks, "militia", 1);
            var squad = f.World.Squads.Values.Single();
            if (garrison)
            {
                f.Sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Garrison, Building: tower));
                f.RunUntil(() => f.World.GetState(tower)!.Garrison.Count == 1, 120);
                Assert.True(f.World.Settlers.Single().Sheltered);
            }
            var raid = Spawn(f, "troll", 1, new Vec2(95, 40));
            f.Run(8);
            return f.World.GetEnemy(raid.Members[0])?.Hp ?? 0;
        }
        var full = TestData.Defs.Enemy("troll").Hp;
        Assert.True(TrollHpAfter(garrison: true) < full);
        Assert.Equal(full, TrollHpAfter(garrison: false));
    }

    /// <summary>A closed ring of palisade around the storehouse with a gate on the east side.</summary>
    private static List<BuildingId> Ring(EconomyFixture f, bool gate)
    {
        var w = f.World;
        var ids = new List<BuildingId>();
        Vec2[] corners = [new(27, 47), new(53, 47), new(53, 75), new(27, 75)];
        var cells = new HashSet<(int, int)>();
        for (var i = 0; i < 4; i++)
            foreach (var p in w.WallCells(corners[i], corners[(i + 1) % 4]))
                if (cells.Add(w.Map.CellOf(p)))
                {
                    var isGate = gate && w.Map.CellOf(p) == w.Map.CellOf(new Vec2(53, 61));
                    ids.Add(w.AddBuilding(isGate ? "gate" : "palisade", p, 0, complete: true).Id);
                }
        return ids;
    }

    [Fact]
    public void GatesLetSettlersThroughButNotEnemies()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        Ring(f, gate: true);
        var w = f.World;
        var inside = w.AccessPoint(f.Store)!.Value;
        var outside = new Vec2(100, 100);
        Assert.Equal(w.Nav.RegionOf(outside), w.Nav.RegionOf(inside));
        Assert.NotEqual(w.EnemyNav.RegionOf(outside), w.EnemyNav.RegionOf(inside));
    }

    [Fact]
    public void EnemiesBreakThroughWallsToReachTheirGoal()
    {
        var f = new EconomyFixture(settlers: 0, wood: 100, stone: 0, forest: false);
        var ring = Ring(f, gate: false);
        var destroyed = Collect<BuildingDestroyed>(f);
        var raid = Spawn(f, "bandit", 2, new Vec2(100, 60));

        f.Run(20);
        var bandit = f.World.GetEnemy(raid.Members[0])!;
        Assert.True(bandit.TargetBuilding is { } t && ring.Contains(t), "bandits attack the wall");
        f.RunUntil(() => destroyed.Count > 0, 400);
        Assert.Contains(destroyed[0].Id, ring);
        Assert.Equal("bandit", destroyed[0].Cause);
        f.RunUntil(() => f.Stock("wood") < 100, 300); // then they reach the storehouse
    }

    [Fact]
    public void WreckedStorehouseLosesHalfItsGoods()
    {
        var f = new EconomyFixture(settlers: 0, wood: 100, stone: 0, forest: false);
        f.World.AddBuilding("storehouse", new Vec2(40, 100), 0, complete: true);
        var destroyed = Collect<BuildingDestroyed>(f);
        f.World.GetState(f.Store)!.Hp = 1;
        var raid = Spawn(f, "troll", 1, new Vec2(44, 60));
        f.RunUntil(() => destroyed.Count > 0, 60);
        Assert.Equal(f.Store, destroyed[0].Id);
        Assert.Equal(100 * TestData.Defs.Threats.SalvageShare, f.Stock("wood"));
        Assert.NotNull(f.World.GetEnemy(raid.Members[0]));
    }

    [Fact]
    public void SettlersStrikeBackAndWolvesLeaveWithTheirPrey()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        f.World.DestroyBuilding(f.Store, "test"); // nowhere to hide
        var victim = f.World.AddSettler("human", new Vec2(50, 90));
        var died = Collect<SettlerDied>(f);
        var raid = Spawn(f, "wolf", 1, new Vec2(56, 90));
        var wolf = f.World.GetEnemy(raid.Members[0])!;
        f.RunUntil(() => wolf.Hp < TestData.Defs.Enemy("wolf").Hp, 30);  // the settler hit back
        f.RunUntil(() => died.Count > 0, 120);
        Assert.True(wolf.Leaving, "a wolf that killed leaves");
        Assert.Equal(victim.Id, died[0].Id);
    }

    [Fact]
    public void WallCommandPlacesSegmentsAlongALine()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        var placed = Collect<BuildingPlaced>(f);
        var rejected = Collect<CommandRejected>(f);
        f.Sim.Enqueue(new PlaceWallCommand("palisade", new Vec2(70, 20), new Vec2(90, 30)));
        f.Run(0.1);
        Assert.Equal(11, placed.Count); // 10 cells along x, one per cell
        Assert.All(placed, p => Assert.Equal("palisade", p.Building.DefId));

        f.Sim.Enqueue(new PlaceWallCommand("palisade", new Vec2(70, 20), new Vec2(90, 30))); // all taken
        f.Sim.Enqueue(new PlaceWallCommand("stone_wall", new Vec2(70, 40), new Vec2(90, 40))); // masonry
        f.Sim.Enqueue(new PlaceWallCommand("gate", new Vec2(70, 50), new Vec2(72, 50)));
        f.Run(0.1);
        Assert.Equal([PlacementError.OverlapsBuilding, PlacementError.Locked, PlacementError.NotAvailable], rejected.Select(r => r.Reason));
    }
}
