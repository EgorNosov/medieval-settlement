using Settlement.Core.Geometry;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Population;
using Settlement.Simulation.Systems;

namespace Settlement.Tests.Simulation;

/// <summary>Needs, mood, efficiency, health, deaths, immigration, calendar and statistics (stage 3).</summary>
public class NeedsTests
{
    private static int Need(string id) => TestData.Defs.NeedIndex(id);
    private static double SecondsPerDay => TestData.Defs.Calendar.SecondsPerDay;

    private static EconomyFixture Camp(int settlers = 1) => new(settlers, wood: 0, stone: 0, forest: false);

    [Fact]
    public void NeedsDecayAtTheirDailyRate()
    {
        var f = Camp();
        var s = f.World.Settlers.Single();
        f.Run(SecondsPerDay / 10);
        var food = TestData.Defs.Needs[Need("food")];
        Assert.Equal(1 - food.DecayPerDay / 10, s.Needs[Need("food")], 2);
    }

    [Fact]
    public void HungrySettlerEatsWhatGoesBadFirst()
    {
        var f = Camp();
        f.World.AddToStorages("bread", 3, EconomyFixture.StorePos);
        f.World.AddToStorages("berries", 3, EconomyFixture.StorePos);
        var s = f.World.Settlers.Single();
        s.Needs[Need("food")] = 0.1;
        f.RunUntil(() => s.Needs[Need("food")] > 0.5, 60);
        Assert.Equal(3, f.Stock("bread"));
        Assert.Equal(1, f.Stock("berries"));
        Assert.Equal(2, f.World.Stats.ConsumedToday["berries"]);
    }

    [Fact]
    public void ThirstySettlerVisitsTheWell()
    {
        var f = Camp();
        f.World.AddBuilding("well", new Vec2(52, 60), 0, complete: true);
        var s = f.World.Settlers.Single();
        s.Needs[Need("water")] = 0.1;
        f.RunUntil(() => s.Activity == SettlerActivity.Visiting, 30);
        f.RunUntil(() => s.Needs[Need("water")] > 0.9, 60);
    }

    [Fact]
    public void ColdSettlerCarriesFirewoodHome()
    {
        var f = Camp();
        f.World.AddToStorages("firewood", 3, EconomyFixture.StorePos);
        f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        var s = f.World.Settlers.Single();
        f.RunUntil(() => s.Home is not null, 10);
        s.Needs[Need("warmth")] = 0.1;
        f.RunUntil(() => s.HasCargo && s.CargoResource == "firewood", 60);
        f.RunUntil(() => s.Needs[Need("warmth")] > 0.9, 120); // an armful, not a log at a time
        Assert.False(s.HasCargo);
        Assert.Equal(1, f.Stock("firewood"));
    }

    [Fact]
    public void HomelessSettlerLosesHousingAndHomeOwnerRegainsIt()
    {
        var f = Camp(settlers: 2);
        f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        var housing = Need("housing");
        foreach (var s in f.World.Settlers) s.Needs[housing] = 0.5;
        f.Run(SecondsPerDay / 5);
        // one house has room for both of them, so both recover
        Assert.All(f.World.Settlers, s => Assert.True(s.Needs[housing] > 0.5));

        var g = Camp();
        g.World.Settlers.Single().Needs[housing] = 0.5;
        g.Run(SecondsPerDay / 5);
        Assert.True(g.World.Settlers.Single().Needs[housing] < 0.5);
    }

    [Fact]
    public void WatchtowerCoversNearbyHomes()
    {
        var f = Camp();
        f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        f.World.AddBuilding("watchtower", new Vec2(60, 80), 0, complete: true);
        var s = f.World.Settlers.Single();
        var safety = Need("safety");
        s.Needs[safety] = 0.5;
        f.Run(SecondsPerDay / 5);
        Assert.True(s.Needs[safety] > 0.5);
    }

    [Fact]
    public void MoodFollowsNeedsAndDrivesEfficiency()
    {
        var f = Camp();
        var s = f.World.Settlers.Single();
        for (var i = 0; i < s.Needs.Length; i++) s.Needs[i] = 0.2;
        f.Run(1);
        var minEff = TestData.Defs.NeedSettings.Mood.MinEfficiency;
        Assert.InRange(s.Mood, 0.15, 0.25);
        Assert.Equal(minEff + (1 - minEff) * s.Mood, s.Efficiency, 6);
    }

    [Fact]
    public void StarvingSettlerLosesHealthAndDies()
    {
        var f = Camp(settlers: 2);
        f.World.AddBuilding("well", new Vec2(52, 60), 0, complete: true); // thirst would be faster
        var died = new List<SettlerDied>();
        f.Sim.Events.Subscribe<SettlerDied>(died.Add);
        var famine = false;
        f.Sim.Events.Subscribe<FamineChanged>(e => famine |= e.Famine);
        var victim = f.World.Settlers.First();
        victim.Needs[Need("food")] = 0;

        f.Run(SecondsPerDay / 4);
        Assert.True(victim.Health < 1);
        Assert.True(famine, "no food in storage and someone starving = famine");

        var health = TestData.Defs.NeedSettings.Health;
        var damage = TestData.Defs.Needs[Need("food")].DamagePerDay!.Value * (1 - health.DamageSpread);
        f.Run(SecondsPerDay / damage + 10);
        Assert.Contains(died, d => d.Id == victim.Id && d.Cause == "food");
        Assert.Null(f.World.GetSettler(victim.Id));
        Assert.True(f.World.Stats.TotalDeaths >= 1);
    }

    /// <summary>Food balance: hunger is a trouble that grows, not a cliff everybody falls off on the same day.</summary>
    [Fact]
    public void HungerTakesPeopleOneByOneAndSlowsTheirWork()
    {
        var f = Camp(settlers: 12);
        f.World.AddBuilding("well", new Vec2(52, 60), 0, complete: true);
        var died = new List<long>();
        f.Sim.Events.Subscribe<SettlerDied>(_ => died.Add(f.World.Day));
        foreach (var s in f.World.Settlers) s.Needs[Need("food")] = 0;
        var full = f.World.Settlers.First();
        full.Needs[Need("food")] = 1;
        f.Run(1);
        var hungry = f.World.Settlers.Last();
        Assert.True(hungry.Efficiency < full.Efficiency * TestData.Defs.Needs[Need("food")].LackWorkSpeed + 0.01, $"{hungry.Efficiency} {full.Efficiency}");

        f.Run(SecondsPerDay * 3);
        Assert.Empty(died);
        f.Run(SecondsPerDay * 6);
        Assert.True(died.Count >= 10, $"{died.Count} died");
        Assert.True(died.Max() - died.Min() >= 2, string.Join(" ", died));
        // The well is there: thirst, which kills faster, took nobody.
        Assert.Equal(0.5, TestData.Defs.NeedSettings.Health.DamagePerDay);
    }

    [Fact]
    public void FedSettlerRecoversHealth()
    {
        var f = Camp();
        var s = f.World.Settlers.Single();
        s.Health = 0.5;
        f.Run(SecondsPerDay / 4);
        Assert.True(s.Health > 0.5);
    }

    [Fact]
    public void ImmigrantsArriveWhenThereIsRoomFoodAndGoodMood()
    {
        var f = Camp(settlers: 2);
        f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        f.World.AddBuilding("house", new Vec2(52, 80), 0, complete: true);
        f.World.AddToStorages("bread", 60, EconomyFixture.StorePos);
        f.World.AddToStorages("grain", 200, EconomyFixture.StorePos); // enough for all until next year's harvest
        f.World.LastArrivalDay = -10;
        var arrived = 0;
        f.Sim.Events.Subscribe<SettlerArrived>(_ => arrived++);
        f.Run(SecondsPerDay * 2.2);
        Assert.InRange(arrived, 1, TestData.Defs.NeedSettings.Immigration.MaxPerArrival * 2);
        Assert.Equal(2 + arrived, f.World.SettlerCount);
        Assert.Equal(arrived, f.World.Stats.TotalArrivals);
    }

    [Fact]
    public void NoImmigrantsWithoutFreeBeds()
    {
        var f = Camp(settlers: 2);
        f.World.AddToStorages("bread", 60, EconomyFixture.StorePos);
        f.Run(SecondsPerDay * 2.2);
        Assert.Equal(2, f.World.SettlerCount);
    }

    [Fact]
    public void NoImmigrantsWithoutFood()
    {
        var f = Camp(settlers: 2);
        f.World.AddBuilding("house", new Vec2(40, 80), 0, complete: true);
        f.World.AddBuilding("house", new Vec2(52, 80), 0, complete: true);
        f.Run(SecondsPerDay * 2.2);
        Assert.Equal(2, f.World.SettlerCount);
    }

    [Fact]
    public void CalendarClosesDaysIntoHistory()
    {
        var f = Camp();
        var ended = new List<DayRecord>();
        f.Sim.Events.Subscribe<DayEnded>(e => ended.Add(e.Record));
        f.World.AddToStorages("bread", 5, EconomyFixture.StorePos);
        f.World.Settlers.Single().Needs[Need("food")] = 0.1;
        f.Run(SecondsPerDay * 3 + 1);
        Assert.Equal(3, f.World.Day);
        Assert.Equal([0L, 1L, 2L], ended.Select(r => r.Day));
        Assert.True(ended[0].Consumed["bread"] >= 1);
        Assert.Equal(1, ended[0].Population);
        Assert.Empty(f.World.Stats.ConsumedToday);
        Assert.Equal(3, f.World.Stats.History.Count);
        Assert.Equal(3, CalendarSystem.DayAt(SecondsPerDay * 3.5, SecondsPerDay));
    }

    [Fact]
    public void YearIsDeterministic()
    {
        string Run()
        {
            var f = new SettlementFixture(settlers: 20, houses: 6, SettlementYearTests.StartStock);
            f.RunDays(6);
            return string.Join(";", f.World.Settlers.Select(s => $"{s.Id}:{s.Position}:{s.Health:0.0000}:{string.Join(",", s.Needs.Select(n => n.ToString("0.0000")))}"))
                   + "|" + string.Join(",", f.World.Defs.Resources.Select(r => f.World.StockTotal(r.Id)));
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void NewGameHasCalendarAtDayZero()
    {
        var sim = new GameSimulation(TestData.Defs, seed: 7);
        sim.Update(0.1);
        Assert.Equal(0, sim.World.Day);
        Assert.All(sim.World.Settlers, s => Assert.All(s.Needs, n => Assert.Equal(1, n, 2)));
    }
}
