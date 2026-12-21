using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Repair by builders (redesign stage R9c): sites, materials, priorities, the builder reserve, no endless cycles.</summary>
public class RepairTests
{
    private static readonly DefDatabase Calm = TestData.With(s => s with { Threats = s.Threats with { Enabled = false } });
    private static ConditionSettings C => Calm.Condition;
    private static double SecondsPerDay => Calm.Calendar.SecondsPerDay;

    private static EconomyFixture Fixture(int settlers = 3, int wood = 100, int stone = 50, bool forest = false) =>
        new(settlers, wood, stone, forest, defs: Calm);

    private static List<T> Collect<T>(EconomyFixture f) where T : IDomainEvent
    {
        var list = new List<T>();
        f.Sim.Events.Subscribe<T>(list.Add);
        return list;
    }

    /// <summary>Enough ticks for ConditionSystem (every 10 ticks) to look at every building.</summary>
    private static void Settle(EconomyFixture f) => f.Run(2);

    private static int Total(EconomyFixture f, string resource) =>
        f.Stock(resource)
        + f.World.Settlers.Where(s => s.CargoResource == resource).Sum(s => s.CargoAmount)
        + f.World.Buildings.Select(b => f.World.GetState(b.Id)!.ActiveSite).Sum(site => site?.DeliveredAmount(resource) ?? 0);

    [Theory]
    [InlineData(0.49, 1.0, false)]
    [InlineData(0.5, 1.0, true)]
    [InlineData(0.0, 0.91, false)]
    [InlineData(0.0, 0.89, true)]
    public void ARepairSiteOpensWhenTheBuildingIsWornOrLowOnHitPoints(double wear, double hpShare, bool opens)
    {
        var f = Fixture(settlers: 0);
        var state = f.World.GetState(f.Store)!;
        state.Wear = wear;
        state.Hp = Calm.Building("storehouse").Hp * hpShare;
        var started = Collect<RepairStarted>(f);
        Settle(f);
        Assert.Equal(opens, state.Repair is not null);
        Assert.Equal(opens ? 1 : 0, started.Count);
    }

    [Fact]
    public void NoRepairOpensWhenSwitchedOffBurningOrDuringAnUpgrade()
    {
        var f = Fixture(settlers: 0);
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.7;

        state.RepairPriority = RepairPriority.Off;
        Settle(f);
        Assert.Null(state.Repair);

        state.RepairPriority = RepairPriority.Normal;
        state.Upgrade = new Settlement.Simulation.Construction.ConstructionSite(new Dictionary<string, int> { ["wood"] = 1 }, 1);
        Settle(f);
        Assert.Null(state.Repair);
        state.Upgrade = null;

        state.Fire = 0.01;
        Assert.False(BuildingConditionRules.CallsForRepair(Calm.Building("storehouse"), state, C));
        state.Fire = 0;
        Assert.True(BuildingConditionRules.CallsForRepair(Calm.Building("storehouse"), state, C));
    }

    [Fact]
    public void RepairCostFollowsTheDataTheNeedAndTheLevel()
    {
        var f = Fixture(settlers: 0);
        var def = Calm.Building("storehouse");
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.5;
        state.Hp = def.Hp * 0.6; // need = max(0.5, 0.4) = 0.5
        var (cost, work) = f.World.RepairCostOf(f.Store);
        foreach (var (res, n) in def.Cost)
            Assert.Equal((int)Math.Ceiling(n * C.RepairCostShare * 0.5 - 1e-9), cost[res]);
        Assert.Equal(C.RepairWorkShare * 0.5 * def.BuildWork, work, 9);

        // A level-2 building cost more, so its repair does too.
        state.Level = 2;
        var (cost2, work2) = f.World.RepairCostOf(f.Store);
        foreach (var (res, n) in def.Cost)
            Assert.Equal((int)Math.Ceiling((n + def.Levels[0].Cost.GetValueOrDefault(res)) * C.RepairCostShare * 0.5 - 1e-9), cost2[res]);
        Assert.Equal(C.RepairWorkShare * 0.5 * (def.BuildWork + def.Levels[0].BuildWork), work2, 9);

        // The more it needs, the more it costs; a repair of a building in perfect shape costs nothing.
        state.Level = 1;
        state.Wear = 1;
        Assert.True(f.World.RepairCostOf(f.Store).Cost.Values.Sum() > cost.Values.Sum());
        state.Wear = 0;
        state.Hp = def.Hp;
        Assert.Empty(f.World.RepairCostOf(f.Store).Cost);
    }

    [Fact]
    public void BuildersBringTheMaterialsAndRenewTheBuilding()
    {
        var f = Fixture();
        var def = Calm.Building("storehouse");
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.6;
        state.Scorch = 0.4;
        state.Hp = def.Hp * 0.5;
        var wood = Total(f, "wood");
        var stone = Total(f, "stone");
        var repaired = Collect<BuildingRepaired>(f);
        Settle(f);
        var site = state.Repair!;
        var cost = site.Required.ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.NotEmpty(cost);

        // Builders walk, carry and work: it takes time, and the building is seen being repaired.
        f.Run(1);
        Assert.Contains(f.World.Settlers, s => s.Reservations.Any(r => r.Building == f.Store && r.Kind is ReservationKind.SiteDelivery or ReservationKind.SiteBuilder));
        Assert.Empty(repaired);

        f.RunUntil(() => repaired.Count > 0, 120);
        Assert.Null(state.Repair);
        Assert.True(state.Wear < 0.01);
        Assert.Equal(def.Hp, state.Hp);
        Assert.Equal(0, state.Scorch);
        Assert.Equal(BuildingCondition.Intact, f.World.ConditionOf(f.Store));
        Assert.Equal(wood - cost.GetValueOrDefault("wood"), Total(f, "wood"));
        Assert.Equal(stone - cost.GetValueOrDefault("stone"), Total(f, "stone"));
    }

    [Fact]
    public void WithoutMaterialsTheSiteWaitsAndNothingIsSpent()
    {
        var f = Fixture(wood: 0, stone: 0);
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.6;
        var started = Collect<RepairStarted>(f);
        f.Run(SecondsPerDay / 4);
        Assert.Single(started);
        Assert.NotNull(state.Repair);
        Assert.Empty(state.Repair!.Delivered);
        Assert.Equal(0, Total(f, "wood"));
        Assert.DoesNotContain(f.World.Settlers, s => s.Reservations.Any(r => r.Building == f.Store));

        // Materials arrive: the same site is finished, no second one opened.
        var repaired = Collect<BuildingRepaired>(f);
        f.World.AddToStorages("wood", 50, EconomyFixture.StorePos);
        f.World.AddToStorages("stone", 50, EconomyFixture.StorePos);
        f.RunUntil(() => repaired.Count > 0, 120);
        Assert.Single(started);
    }

    [Fact]
    public void ARepairedBuildingIsNotRepairedAgainUntilItWearsAgain()
    {
        var f = Fixture(wood: 500, stone: 500);
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.5;
        var started = Collect<RepairStarted>(f);
        var repaired = Collect<BuildingRepaired>(f);
        var wood = Total(f, "wood");
        f.Run(SecondsPerDay * 30);
        // Storehouse: 96 days to wear out at most 15 % (spread) × 1.2 (winter) faster, so the next
        // repair is at least ~25 days away; within 30 days one repair at most follows the first.
        Assert.InRange(started.Count, 1, 2);
        Assert.InRange(repaired.Count, started.Count - 1, started.Count);
        Assert.True(wood - Total(f, "wood") <= started.Count * 30 * C.RepairCostShare + started.Count);
    }

    [Fact]
    public void UrgentRepairsGoBeforeNearerSites()
    {
        foreach (var (priority, repairFirst) in new[] { (RepairPriority.Normal, false), (RepairPriority.Urgent, true) })
        {
            var f = Fixture(settlers: 1, wood: 200, stone: 100);
            var far = f.World.AddBuilding("house", new Vec2(100, 100), 0, complete: true).Id;
            var near = f.World.AddBuilding("house", new Vec2(36, 76), 0).Id; // a new building next to the settler
            var state = f.World.GetState(far)!;
            state.Wear = 0.6;
            state.RepairPriority = priority;
            f.World.StartRepair(far); // open before the settler picks a job
            f.RunUntil(() => f.World.Settlers.First().Reservations.Any(r => r.Kind == ReservationKind.SiteDelivery), 30);
            var target = f.World.Settlers.First().Reservations.First(r => r.Kind == ReservationKind.SiteDelivery).Building;
            Assert.Equal(repairFirst ? far : near, target);
        }
    }

    [Fact]
    public void OnlyHighAndUrgentRepairsHoldTheBuilderReserve()
    {
        foreach (var (priority, reserve) in new[] { (RepairPriority.Normal, false), (RepairPriority.High, true), (RepairPriority.Urgent, true) })
        {
            var f = Fixture(settlers: 2, wood: 0, stone: 0, forest: true); // no materials: the site stays open
            var cutter = f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true).Id;
            var state = f.World.GetState(f.Store)!;
            state.Wear = 0.6;
            state.RepairPriority = priority;
            f.Run(5);
            Assert.NotNull(state.Repair);
            Assert.Equal(reserve, f.World.NeedsBuilderReserve());
            var workers = f.World.GetState(cutter)!.Workers.Count;
            Assert.Equal(reserve ? 2 - Calm.Population.MinBuilders : 2, workers);
        }
    }

    [Fact]
    public void SwitchingRepairsOffReturnsWhatWasDeliveredAndStopsTheBuilders()
    {
        var f = Fixture();
        var state = f.World.GetState(f.Store)!;
        var other = f.World.AddBuilding("house", new Vec2(70, 80), 0, complete: true).Id; // where the goods were taken from does not matter
        state.Wear = 0.9;
        var wood = Total(f, "wood");
        var stone = Total(f, "stone");
        Settle(f);
        f.RunUntil(() => state.Repair!.Delivered.Count > 0, 60);

        f.Sim.Enqueue(new SetRepairPriorityCommand(f.Store, RepairPriority.Off));
        f.Run(0.2);
        Assert.Null(state.Repair);
        Assert.Equal(RepairPriority.Off, state.RepairPriority);
        Assert.DoesNotContain(f.World.Settlers, s => s.Reservations.Any(r => r.Building == f.Store && r.Kind is ReservationKind.SiteDelivery or ReservationKind.SiteBuilder));
        f.RunUntil(() => f.World.Settlers.All(s => !s.HasCargo), 60);
        Assert.Equal(wood, Total(f, "wood"));
        Assert.Equal(stone, Total(f, "stone"));

        // It stays off: the building wears on with no new site.
        f.Run(SecondsPerDay / 10);
        Assert.Null(state.Repair);
        Assert.Null(f.World.GetState(other)!.Repair);

        // Switched back on, it is repaired again.
        f.Sim.Enqueue(new SetRepairPriorityCommand(f.Store, RepairPriority.High));
        Settle(f);
        Assert.NotNull(state.Repair);
    }

    [Fact]
    public void RemovingABuildingUnderRepairRefundsWhatWasDelivered()
    {
        var f = Fixture(wood: 100, stone: 50);
        var store2 = f.World.AddBuilding("storehouse", new Vec2(80, 60), 0, complete: true).Id;
        var state = f.World.GetState(store2)!;
        state.Wear = 0.9;
        Settle(f);
        f.RunUntil(() => state.Repair!.Delivered.Count > 0 && f.World.Settlers.All(s => !s.HasCargo), 120);
        var delivered = state.Repair!.Delivered.ToDictionary(kv => kv.Key, kv => kv.Value);
        var wood = f.Stock("wood");
        var refund = (int)Math.Floor(Calm.Building("storehouse").Cost["wood"] * Calm.Population.DemolishRefund);
        Assert.True(f.World.RemoveBuilding(store2));
        Assert.Equal(wood + refund + delivered.GetValueOrDefault("wood"), f.Stock("wood"));
    }

    [Fact]
    public void AnUpgradeWaitsForTheRepair()
    {
        var f = Fixture(settlers: 0);
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.6;
        Settle(f);
        Assert.NotNull(state.Repair);
        Assert.Equal(UpgradeError.Repairing, f.World.CheckUpgrade(f.Store));
    }

    [Fact]
    public void BuildersLeaveARepairWhileTheBuildingBurns()
    {
        var f = Fixture(settlers: 2);
        var state = f.World.GetState(f.Store)!;
        state.Wear = 0.6;
        Settle(f);
        Assert.NotNull(state.Repair);
        state.Fire = 0.2;
        f.Run(3);
        Assert.DoesNotContain(f.World.Settlers, s => s.Reservations.Any(r => r.Building == f.Store && r.Kind is ReservationKind.SiteDelivery or ReservationKind.SiteBuilder));
    }

    [Fact]
    public void RepairSitesAndPrioritiesAreSavedAndOldSavesRepairAsNormal()
    {
        var sim = new GameSimulation(Calm, 777);
        var b = sim.World.Buildings.First(x => sim.World.IsComplete(x.Id) && Calm.Building(x.DefId).Hp > 0);
        var state = sim.World.GetState(b.Id)!;
        state.Wear = 0.8;
        sim.World.StartRepair(b.Id);
        state.Repair!.Deliver(state.Repair.Required.Keys.First(), 1);
        state.RepairPriority = RepairPriority.Urgent;
        var file = SaveFile.Write(sim);
        var loaded = SaveFile.Load(Calm, file);
        var again = loaded.World.GetState(b.Id)!;
        Assert.Equal(RepairPriority.Urgent, again.RepairPriority);
        Assert.NotNull(again.Repair);
        Assert.Equal(state.Repair.Required, again.Repair!.Required);
        Assert.Equal(state.Repair.Delivered, again.Repair.Delivered);
        Assert.Equal(state.Repair.WorkRequired, again.Repair.WorkRequired);
        Assert.Equal(file, SaveFile.Write(loaded));

        // Saves from before stage R9c have neither field: no repair under way, priority normal.
        var old = SnowAndIceTests.Downgrade(file, SaveFile.FormatVersion, w =>
        {
            foreach (var x in w["Buildings"]!.AsArray()) { x!.AsObject().Remove("Repair"); x.AsObject().Remove("RepairPriority"); }
        });
        var migrated = SaveFile.Load(Calm, old);
        Assert.Equal(RepairPriority.Normal, migrated.World.GetState(b.Id)!.RepairPriority);
        Assert.Null(migrated.World.GetState(b.Id)!.Repair);

        // One building, two sites at once: rejected.
        var twoSites = SnowAndIceTests.Downgrade(file, SaveFile.FormatVersion, w =>
        {
            var x = w["Buildings"]!.AsArray().First(n => (int)n!["Id"]! == b.Id.Value)!.AsObject();
            x["Upgrade"] = x["Repair"]!.DeepClone();
        });
        Assert.ThrowsAny<Exception>(() => SaveFile.Load(Calm, twoSites));
    }

    [Fact]
    public void RepairDataIsValidated()
    {
        var bad = Assert.Throws<DefValidationException>(() =>
            TestData.With(s => s with { Condition = s.Condition with { RepairAtWear = 0, RepairBelowHp = 1.5, RepairCostShare = -0.1, RepairWorkShare = 0 } }));
        Assert.Contains(bad.Errors, e => e.Contains("repairAtWear"));
        Assert.Contains(bad.Errors, e => e.Contains("repairBelowHp"));
        Assert.Contains(bad.Errors, e => e.Contains("repairCostShare"));
        Assert.Contains(bad.Errors, e => e.Contains("repairWorkShare"));
    }
}
