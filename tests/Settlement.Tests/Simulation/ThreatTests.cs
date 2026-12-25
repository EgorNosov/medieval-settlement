using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Systems;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Random events, disease and fire (stage 5).</summary>
public class ThreatTests
{
    private static readonly Vec2 HousePos = new(60, 80);

    private static List<T> Collect<T>(EconomyFixture f) where T : IDomainEvent
    {
        var list = new List<T>();
        f.Sim.Events.Subscribe<T>(list.Add);
        return list;
    }

    private static void Satisfy(GameWorld w)
    {
        foreach (var s in w.Settlers) Array.Fill(s.Needs, 1.0);
    }

    private static EventDef Event(string id) => TestData.Defs.Threats.Events.Single(e => e.Id == id);

    private static double SecondsPerDay => TestData.Defs.Calendar.SecondsPerDay;

    // ----- Events -----

    [Fact]
    public void EventConditionsFollowDayCooldownSeasonWeatherAndPopulation()
    {
        var f = new EconomyFixture(settlers: 12, wood: 100, stone: 0, forest: false);
        var w = f.World;
        ClimateTests.SetClimate(w, "summer");
        var bandits = Event("bandits"); // minDay 14, minPopulation 10, spring..autumn, cooldown 10

        w.Day = bandits.MinDay - 1;
        Assert.False(EventSystem.CanHappen(w, bandits));
        w.Day = bandits.MinDay;
        Assert.True(EventSystem.CanHappen(w, bandits));

        w.EventLastDay[bandits.Id] = w.Day - (long)bandits.CooldownDays + 1;
        Assert.False(EventSystem.CanHappen(w, bandits));
        w.EventLastDay.Remove(bandits.Id);

        ClimateTests.SetClimate(w, "winter");
        Assert.False(EventSystem.CanHappen(w, bandits));
        ClimateTests.SetClimate(w, "summer");

        foreach (var s in w.Settlers.Take(3).ToList()) w.RemoveSettler(s.Id);
        Assert.False(EventSystem.CanHappen(w, bandits)); // 9 < 10

        var lightning = Event("lightning");
        w.Day = 20;
        Assert.False(EventSystem.CanHappen(w, lightning)); // clear sky
        ClimateTests.SetClimate(w, "summer", "thunder");
        Assert.True(EventSystem.CanHappen(w, lightning));
    }

    /// <summary>Runs only the event roll for each day of a fresh world, returning the log.</summary>
    private static List<string> EventDays(ulong seed, int days)
    {
        var defs = TestData.Defs;
        var map = TestData.FlatWorld(60).Map;
        var w = new GameWorld(defs, map, seed) { ThreatsEnabled = true };
        w.AddBuilding("storehouse", EconomyFixture.StorePos, 0, complete: true);
        w.AddBuilding("house", HousePos, 0, complete: true);
        for (var i = 0; i < 12; i++) w.AddSettler("human", new Vec2(36 + i, 68));
        var bus = new EventBus();
        var system = new EventSystem();
        var log = new List<string>();
        bus.Subscribe<ThreatStarted>(e => log.Add($"{w.Day}:{e.EventId}"));
        for (var d = 1; d <= days; d++)
        {
            w.Day = d;
            ClimateTests.SetClimate(w, "autumn", d % 3 == 0 ? "thunder" : "rain");
            system.Tick(new SimContext(w, bus, d * 1000L, 0.1));
            bus.Flush();
            // Nobody stays sick or burning: only the roll is under test.
            foreach (var s in w.Settlers) { s.Disease = null; s.ImmuneUntilDay = 0; }
            foreach (var b in w.Buildings) w.GetState(b.Id)!.Fire = 0;
            foreach (var e in w.Enemies.ToList()) w.RemoveEnemy(e.Id);
            w.Raids.Clear();
        }
        return log;
    }

    [Fact]
    public void EventRollDependsOnlyOnSeedAndDayAndKeepsQuietDaysAndCooldowns()
    {
        var a = EventDays(seed: 7, days: 60);
        Assert.Equal(a, EventDays(seed: 7, days: 60));
        Assert.NotEqual(a, EventDays(seed: 8, days: 60));
        Assert.NotEmpty(a);

        var threats = TestData.Defs.Threats;
        var parsed = a.Select(x => x.Split(':')).Select(p => (Day: long.Parse(p[0]), Id: p[1])).ToList();
        for (var i = 1; i < parsed.Count; i++)
            Assert.True(parsed[i].Day - parsed[i - 1].Day > threats.MinDaysBetween, string.Join(", ", a));
        foreach (var g in parsed.GroupBy(p => p.Id))
        {
            var days = g.Select(p => p.Day).ToList();
            for (var i = 1; i < days.Count; i++)
                Assert.True(days[i] - days[i - 1] >= Event(g.Key).CooldownDays, string.Join(", ", a));
        }
    }

    [Fact]
    public void NoEventsWhenThreatsAreOff()
    {
        var f = new EconomyFixture(settlers: 12, wood: 100, stone: 0, forest: false);
        var started = Collect<ThreatStarted>(f);
        f.World.Day = 40;
        f.Run(SecondsPerDay * 3);
        Assert.Empty(started);
    }

    [Fact]
    public void RaidEventSpawnsEnemiesScaledByPopulationAtTheMapEdge()
    {
        var f = new EconomyFixture(settlers: 16, wood: 100, stone: 0, forest: false);
        var arrived = Collect<RaidArrived>(f);
        var e = Event("bandits");
        f.Sim.Enqueue(new TriggerEventCommand(e.Id));
        f.Run(1);
        var raid = Assert.Single(arrived);
        Assert.Equal(e.Count + 16 / e.CountPerSettlers, raid.Count);
        Assert.Equal(raid.Count, f.World.EnemyCount);
        var size = f.World.Map.WorldWidth;
        Assert.All(f.World.Enemies, en =>
            Assert.True(Math.Min(Math.Min(en.Position.X, en.Position.Y), Math.Min(size - en.Position.X, size - en.Position.Y)) < 6, $"{en.Position}"));
        Assert.Contains(f.World.EventLog, l => l.EventId == e.Id);
    }

    [Fact]
    public void HailDamagesGrowingFieldsAndMigrantsNeedFreeBeds()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        var w = f.World;
        var field = w.AddBuilding("field", new Vec2(80, 30), 0, complete: true).Id;
        var state = w.GetState(field)!.Field!;
        state.Stage = FieldStage.Growing;
        state.Growing = "grain";
        f.Sim.Enqueue(new TriggerEventCommand("hail"));
        f.Run(1);
        Assert.Equal(1 - Event("hail").Amount, state.Health, 3);

        var impossible = Collect<ThreatImpossible>(f);
        f.Sim.Enqueue(new TriggerEventCommand("migrants")); // no house
        f.Run(1);
        Assert.Equal("migrants", Assert.Single(impossible).EventId);
        Assert.Equal(2, w.SettlerCount);

        w.AddBuilding("house", HousePos, 0, complete: true);
        f.Sim.Enqueue(new TriggerEventCommand("migrants"));
        f.Run(1);
        Assert.Equal(2 + Event("migrants").Count, w.SettlerCount);
    }

    // ----- Disease -----

    [Fact]
    public void DiseaseHurtsSpreadsToHousematesThenPassesWithImmunity()
    {
        // Spreading every day on average (the most the data allows); the seed is fixed, so the result is too.
        var defs = TestData.With(d => d with
        {
            Threats = d.Threats with { Diseases = d.Threats.Diseases.Select(x => x with { SpreadChancePerDay = 1 }).ToList() },
        });
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false, defs: defs);
        var w = f.World;
        var house = w.AddBuilding("house", HousePos, 0, complete: true).Id;
        var a = w.AddSettler("human", new Vec2(30, 90));
        var b = w.AddSettler("human", new Vec2(100, 20)); // far away, but shares the house
        a.Home = b.Home = house;
        w.GetState(house)!.Residents.AddRange([a.Id, b.Id]);
        var sick = Collect<SettlerFellSick>(f);
        var recovered = Collect<SettlerRecovered>(f);
        var fever = w.Defs.Disease("fever");

        a.Disease = fever.Id;
        a.DiseaseLeft = fever.DurationDays;
        f.RunUntil(() => { Satisfy(w); return false; }, SecondsPerDay, fail: false);
        Assert.True(a.Health < 1 - fever.HealthLossPerDay * 0.9, $"health {a.Health}");
        // Fed and warm meanwhile: only the fever may hurt them.
        f.RunUntil(() => { Satisfy(w); return recovered.Any(r => r.Id == a.Id); }, SecondsPerDay * (fever.DurationDays + 1));
        Assert.False(recovered.First(r => r.Id == a.Id).Treated);
        Assert.Null(a.Disease);
        Assert.True(a.ImmuneUntilDay > w.Day);
        Assert.Contains(sick, s => s.Id == b.Id);
    }

    [Fact]
    public void SickWorkSlowerAndAreCuredAtTheHealer()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        var w = f.World;
        var healer = w.AddBuilding("healer", new Vec2(60, 60), 0, complete: true).Id;
        var recovered = Collect<SettlerRecovered>(f);
        f.RunUntil(() => w.GetState(healer)!.Workers.Count == 1, 60);
        var patient = w.Settlers.Single(s => !w.GetState(healer)!.Workers.Contains(s.Id));
        var fever = w.Defs.Disease("fever");
        patient.Disease = fever.Id;
        patient.DiseaseLeft = fever.DurationDays;

        f.Run(5);
        Assert.True(patient.Efficiency <= fever.WorkSpeed + 1e-9, $"efficiency {patient.Efficiency}");
        f.RunUntil(() => recovered.Count > 0, 120);
        Assert.True(recovered[0].Treated);
        Assert.Equal(patient.Id, recovered[0].Id);
        Assert.Null(patient.Disease);
    }

    [Fact]
    public void DiseaseKillsWhenHealthRunsOut()
    {
        var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, forest: false);
        var s = f.World.Settlers.Single();
        var died = Collect<SettlerDied>(f);
        s.Health = 0.05;
        s.Disease = "fever";
        s.DiseaseLeft = 4;
        f.RunUntil(() => died.Count > 0, SecondsPerDay);
        Assert.Equal("fever", died[0].Cause);
    }

    // ----- Fire -----

    [Fact]
    public void UnattendedFireBurnsTheBuildingDown()
    {
        var f = new EconomyFixture(settlers: 0, wood: 50, stone: 0, forest: false);
        var destroyed = Collect<BuildingDestroyed>(f);
        f.Run(0.1);
        ClimateTests.SetClimate(f.World, "summer"); // dry: rain would put it out
        Assert.True(f.World.Ignite(f.Store));
        f.RunUntil(() => destroyed.Count > 0, 600);
        Assert.Equal(f.Store, destroyed[0].Id);
        Assert.Equal("fire", destroyed[0].Cause);
        Assert.Equal(0, f.Stock("wood")); // goods burnt with it
    }

    [Fact]
    public void FireSpreadsToNearbyFlammableBuildings()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        var w = f.World;
        var neighbour = w.AddBuilding("house", new Vec2(40, 70), 0, complete: true).Id;
        var well = w.AddBuilding("well", new Vec2(48, 60), 0, complete: true).Id;
        var started = Collect<FireStarted>(f);
        w.Ignite(f.Store);
        w.GetState(f.Store)!.Fire = 1;
        f.RunUntil(() => started.Count > 0, 600);
        Assert.Equal(neighbour, started[0].Id);
        Assert.False(w.Ignite(well)); // stone does not burn
    }

    [Fact]
    public void SettlersPutTheFireOutWithWaterFromAWell()
    {
        var f = new EconomyFixture(settlers: 4, wood: 0, stone: 0, forest: false);
        var w = f.World;
        w.AddBuilding("well", new Vec2(60, 60), 0, complete: true);
        var house = w.AddBuilding("house", HousePos, 0, complete: true).Id;
        var outs = Collect<FireOut>(f);
        var destroyed = Collect<BuildingDestroyed>(f);
        w.Ignite(house);
        f.RunUntil(() => outs.Any(o => o.Id == house), 300);
        Assert.Empty(destroyed);
        Assert.NotNull(w.GetBuilding(house));
        Assert.False(w.GetState(house)!.Burning);
    }

    [Fact]
    public void RainDampsFires()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        ClimateTests.SetClimate(f.World, "spring", "rain"); // damp 0.02 > growth 0.01
        var outs = Collect<FireOut>(f);
        f.World.Ignite(f.Store);
        f.RunUntil(() => outs.Count > 0, 60);
        Assert.NotNull(f.World.GetBuilding(f.Store));
    }

    [Fact]
    public void DamagedBuildingsDoNotHealThemselvesButCallForBuilders()
    {
        // Stage R9c: lost hit points come back only by repair (RepairTests); with nobody to build, none.
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        var state = f.World.GetState(f.Store)!;
        var full = state.Hp;
        state.Hp = full / 2;
        f.Run(SecondsPerDay / 2);
        Assert.Equal(full / 2, state.Hp, 9);
        Assert.NotNull(state.Repair);
    }

    /// <summary>It used to turn back halfway: the slow way from the edge of the map ate all the time of its visit.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(18)]
    public void TrollReachesTheSettlementAndLeavesInTime(ulong seed)
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(TestData.Defs, seed, creative: true);
        var w = sim.World;
        sim.Enqueue(new SetThreatsCommand(true));
        sim.Enqueue(new TriggerEventCommand("troll"));
        for (var i = 0; i < 100 && w.EnemyCount == 0; i++) sim.StepOnce();
        var troll = Assert.Single(w.Enemies);
        var def = w.Defs.Enemy("troll");
        double Nearest() => w.Buildings.Where(b => !w.Defs.Building(b.DefId).Walkable).Select(b => w.DistanceToBuilding(b, troll.Position)).DefaultIfEmpty(0).Min();

        var ticks = 0;
        while (Nearest() > def.AggroRadius && !troll.Leaving && ticks++ < 6000) sim.StepOnce();
        Assert.False(troll.Leaving, $"turned back {Nearest():0} m away");
        Assert.True(Nearest() <= def.AggroRadius);

        // Among the houses it stays no longer than its data allows.
        for (ticks = 0; !troll.Leaving && w.GetEnemy(troll.Id) is not null && ticks < 6000; ticks++) sim.StepOnce();
        Assert.InRange(ticks * sim.Clock.TickDuration, 0, def.MaxStaySeconds * 1.5);
    }
}
