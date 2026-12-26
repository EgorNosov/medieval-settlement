using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3, П3: children play, help, run to their own in danger; orphans; the parents' blessing.</summary>
public class ChildhoodTests
{
    private static readonly Vec2 At = new(36, 68);

    private static DefDatabase Rules(Func<ChildhoodSettings, ChildhoodSettings>? change = null, double conceive = 0) => TestData.With(s =>
    {
        var kid = s.Population.Childhood with { IndoorWeather = [] };
        return s with
        {
            Population = s.Population with
            {
                Childhood = change is null ? kid : change(kid),
                Family = s.Population.Family with { FromDay = 0, MatchPerDay = 0, ConceivePerDay = conceive, BetrothalDays = 0 },
            },
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        };
    });

    /// <summary>A couple with a home, bread and water by it, and a child of the given age.</summary>
    private static (EconomyFixture F, Settler Woman, Settler Man, Settler Child) Family(int age, DefDatabase? defs = null)
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, defs: defs ?? Rules());
        f.World.ThreatsEnabled = false;
        f.World.AddBuilding("house", new Vec2(30, 84), 0, complete: true);
        f.World.AddBuilding("well", new Vec2(24, 66), 0, complete: true);
        f.World.AddToStorages("bread", 300, At);
        f.World.AddToStorages("firewood", 100, At);
        var woman = f.World.AddSettler("human", At, Sex.Female, [30, 30]);
        var man = f.World.AddSettler("human", At, Sex.Male, [30, 30]);
        (woman.Spouse, man.Spouse) = (man.Id.Value, woman.Id.Value);
        return (f, woman, man, Child(f, age, woman, man));
    }

    private static Settler Child(EconomyFixture f, int age, Settler? mother, Settler? father)
    {
        var child = f.World.AddSettler("human", At, Sex.Male, [age, age]);
        (child.Mother, child.Father) = (mother?.Id.Value, father?.Id.Value);
        return child;
    }

    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;

    /// <summary>Until noon, when children are out.</summary>
    private static void ToNoon(EconomyFixture f) => f.RunUntil(() => f.World.DayPosition(f.Sim.GameSeconds) is > 0.45 and < 0.5, Day(f) * 1.1);

    [Fact]
    public void ChildrenPlayAboutTheHouseByDayAndSleepAtNight()
    {
        var (f, _, _, child) = Family(5);
        ToNoon(f);
        child.Needs[f.World.Defs.NeedIndex("leisure")] = 0.2;
        f.RunUntil(() => child.CurrentStep?.Kind == StepKind.Play, 60);
        var door = f.World.AccessPoint(child.Home!.Value)!.Value;
        Assert.True(child.Position.DistanceTo(door) <= f.World.Defs.Population.Childhood.PlayRadius + 0.5);
        f.Run(40);
        Assert.True(child.Needs[f.World.Defs.NeedIndex("leisure")] > 0.3); // play is their leisure
        f.RunUntil(() => f.World.DayPosition(f.Sim.GameSeconds) > 0.93, Day(f));
        Assert.NotEqual(SettlerActivity.Playing, child.Activity);
    }

    [Fact]
    public void NeighboursPlayTogether()
    {
        var (f, _, _, child) = Family(5);
        f.World.AddBuilding("house", new Vec2(46, 84), 0, complete: true);
        var other = Child(f, 6, null, null);
        var (first, second) = (f.World.Buildings.First(b => b.DefId == "house"), f.World.Buildings.Last(b => b.DefId == "house"));
        (child.Home, other.Home) = (first.Id, second.Id);
        Assert.Equal(f.World.AccessPoint(first.Id), ChildhoodRules.PlayGround(f.World, child));
        Assert.Equal(f.World.AccessPoint(first.Id), ChildhoodRules.PlayGround(f.World, other));
    }

    [Fact]
    public void BadWeatherSicknessAndMourningKeepThemIn()
    {
        var (f, _, _, child) = Family(5);
        var noon = Day(f) * 0.2; // the game starts in the morning
        Assert.True(ChildhoodRules.MayBeOut(f.World, child, noon));
        child.Grief = 1;
        Assert.False(ChildhoodRules.MayBeOut(f.World, child, noon));
        (child.Grief, child.Disease) = (0, "flu");
        Assert.False(ChildhoodRules.MayBeOut(f.World, child, noon));
        child.Disease = null;
        Assert.False(ChildhoodRules.MayBeOut(f.World, child, Day(f) * 0.7));
        var (g, _, _, kept) = Family(5, Rules(k => k with { IndoorWeather = [.. TestData.Defs.Weather.Select(x => x.Id)] }));
        Assert.False(ChildhoodRules.MayBeOut(g.World, kept, noon));
    }

    [Fact]
    public void FromEightTheyBringWaterForTheWholeHouse()
    {
        var (f, woman, _, child) = Family(9);
        ToNoon(f);
        var water = f.World.Defs.NeedIndex("water");
        (woman.Needs[water], child.NextChoreAt) = (0.6, 0);
        child.Needs[water] = 1;
        f.RunUntil(() => child.CurrentStep?.Kind == StepKind.FetchWater, 60);
        f.RunUntil(() => child.CurrentStep?.Kind != StepKind.FetchWater, 20);
        var before = f.World.Settlers.Select(s => s.Needs[water]).ToList();
        f.RunUntil(() => child.Activity != SettlerActivity.CarryingWater, 60);
        Assert.True(woman.Needs[water] > before[0] + 0.15);
        Assert.True(child.NextChoreAt > 0);
    }

    [Fact]
    public void FromEightTheyPickBerriesNearHomeOnly()
    {
        var (f, _, _, child) = Family(9);
        var w = f.World;
        var berries = w.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "berries").i;
        var (x, y) = w.Map.CellOf(new Vec2(44, 90));
        w.Map.Deposits.Set(x, y, berries, 15);
        ToNoon(f);
        foreach (var s in w.Settlers) s.Needs[w.Defs.NeedIndex("water")] = 1;
        child.NextChoreAt = 0;
        f.RunUntil(() => w.StockTotal("berries") > 0, 120);
        Assert.Equal(w.Defs.Population.Childhood.ForageAmount, w.StockTotal("berries"));
        Assert.Empty(child.Reservations);

        // A small one does not, and nobody goes far.
        var (g, _, _, small) = Family(5);
        g.World.Map.Deposits.Set(x, y, berries, 15);
        g.Run(Day(g));
        Assert.Equal(0, g.World.StockTotal("berries"));
        Assert.Null(small.Workplace);
    }

    [Fact]
    public void InDangerTheyRunToTheShelterOfTheirMother()
    {
        var (f, woman, man, child) = Family(6);
        ToNoon(f);
        var w = f.World;
        var refuge = w.AddBuilding("house", new Vec2(52, 84), 0, complete: true);
        man.Position = woman.Position = new Vec2(50, 78);
        child.Position = new Vec2(34, 78);
        foreach (var s in w.Settlers) w.AbortPlan(s);
        woman.Plan.Add(new TaskStep(StepKind.Hide) { Building = refuge.Id, Duration = 30, Activity = SettlerActivity.Hiding });
        w.AddEnemy("wolf", 1, new Vec2(34, 62));
        f.Run(0.2);
        Assert.Equal(refuge.Id, ChildhoodRules.ShelterOf(child));
        f.Run(15);
        Assert.True(child.Hiding);
    }

    [Fact]
    public void WithoutARoofTheyRunToAGrownUp()
    {
        var w = TestData.FlatWorld(Rules());
        var sim = new Settlement.Simulation.Engine.GameSimulation(w);
        var grown = w.AddSettler("human", new Vec2(50, 50), Sex.Male, [30, 30]);
        var child = w.AddSettler("human", new Vec2(65, 50), Sex.Male, [6, 6]);
        w.AddEnemy("wolf", 1, new Vec2(75, 50));
        sim.StepOnce();
        Assert.Equal(grown.Position, child.CurrentStep!.Point);
        Assert.Equal(SettlerActivity.Hiding, child.Activity);
    }

    [Fact]
    public void NoEnemyGoesForAChildWhileThereIsAGrownUp()
    {
        var w = TestData.FlatWorld();
        var child = w.AddSettler("human", new Vec2(50, 50), Sex.Male, [6, 6]);
        var grown = w.AddSettler("human", new Vec2(60, 50), Sex.Male, [30, 30]);
        Assert.Equal(grown, AlarmRules.Prey(w, w.Settlers, new Vec2(48, 50)));
        Assert.Equal(child, AlarmRules.Prey(w, [child], new Vec2(48, 50)));
    }

    [Fact]
    public void AnOrphanIsTakenInByACoupleWithABed()
    {
        var (f, woman, man, own) = Family(4);
        var orphan = Child(f, 5, null, null);
        orphan.Mother = 900;
        f.Run(Day(f) * 1.1);
        Assert.NotNull(orphan.Guardian);
        Assert.Contains(orphan.Guardian!.Value, new[] { woman.Id.Value, man.Id.Value });
        Assert.Equal(woman.Home, orphan.Home);
        Assert.Contains(orphan, ChildhoodRules.WardsOf(f.World, woman));
        Assert.Contains(orphan, ChildhoodRules.WardsOf(f.World, man));
        Assert.False(FamilyRules.Match(f.World, orphan, f.World.GetSettler(new SettlerId(orphan.Guardian.Value))!));
        Assert.Contains(f.World.EventLog, e => e.EventId == "taken_in" && e.Text.Contains(orphan.Name));
        Assert.Null(own.Guardian); // has parents
        // When both of them die, both children look for somebody again.
        f.World.Die(woman, "food", 0);
        f.World.Die(man, "food", 0);
        Assert.True(orphan.Grief > 0);
        Assert.False(ChildhoodRules.HasGuardian(f.World, orphan));
        Assert.True(ChildhoodRules.IsOrphan(f.World, own));
    }

    [Fact]
    public void WithNobodyToTakeItInAnOrphanKeepsMourning()
    {
        var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, defs: Rules());
        f.World.ThreatsEnabled = false;
        f.World.AddToStorages("bread", 100, At);
        var orphan = Child(f, 6, null, null);
        for (var i = 0; i < 4; i++) { f.Run(Day(f)); Assert.True(orphan.Grief > 0); }
        Assert.Null(orphan.Guardian);
    }

    [Fact]
    public void LivingParentsGiveTheNewlyWedSomethingUseful()
    {
        var (f, woman, man, bride) = Family(20);
        var groom = f.World.AddSettler("human", At, Sex.Female, [20, 20]);
        f.World.TakeFromStorages("bread", 150, At); // room for the gifts
        f.World.AddToStorages("tools", 1, At);
        f.World.AddToStorages("clothes", 5, At);
        (bride.Betrothed, groom.Betrothed) = (groom.Id.Value, bride.Id.Value);
        Assert.Equal("tools", ChildhoodRules.BlessingFor(f.World, bride));
        Assert.Null(ChildhoodRules.BlessingFor(f.World, groom)); // her parents are not here
        f.RunUntil(() => bride.Spouse is not null, Day(f) * 2);
        Assert.True(bride.HasTools);
        Assert.Contains(f.World.EventLog, e => e.EventId == "blessing" && e.Text.Contains(bride.Name));
        Assert.Null(ChildhoodRules.BlessingFor(f.World, bride)); // well clothed and equipped by now
        bride.Needs[f.World.Defs.NeedIndex("clothing")] = 0.3;
        Assert.Equal("clothes", ChildhoodRules.BlessingFor(f.World, bride));
    }

    [Fact]
    public void TheDeathOfAChildIsToldQuietly()
    {
        var (f, _, _, child) = Family(5);
        child.Health = 0;
        f.Run(5);
        Assert.Contains(f.World.EventLog, e => e.EventId == "died" && e.Text.StartsWith("Не стало дитини"));
    }

    [Fact]
    public void ChildhoodSurvivesSaveAndLoad()
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(TestData.Defs, 777);
        var grown = sim.World.Settlers.First();
        for (var i = 0; i < 3; i++)
        {
            var child = sim.World.AddSettler(grown.RaceId, grown.Position, null, [5 + i * 2, 5 + i * 2]);
            (child.Guardian, child.NextChoreAt) = (grown.Id.Value, 0.1);
        }
        var ticks = (int)(sim.World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        for (var i = 0; i < ticks / 2; i++) sim.StepOnce();
        var loaded = SaveFile.Load(sim.World.Defs, SaveFile.Write(sim));
        Assert.Contains(loaded.World.Settlers, s => s.Guardian == grown.Id.Value && s.NextChoreAt > 0);
        for (var i = 0; i < ticks; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
    }
}
