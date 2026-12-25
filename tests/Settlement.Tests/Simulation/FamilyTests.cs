using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3: couples, weddings, births and children.</summary>
public class FamilyTests
{
    private static readonly Vec2 At = new(36, 68);

    private static DefDatabase Rules(Func<FamilySettings, FamilySettings>? change = null) => TestData.With(s =>
    {
        var family = s.Population.Family with
        {
            FromDay = 0, MatchPerDay = 1, BetrothalDays = 0, ConceivePerDay = 1, PregnancyDays = 0.5, MinMood = 0, BirthRisk = 0, BirthRiskHelped = 0, NamesakeChance = 0,
        };
        return s with
        {
            Population = s.Population with { Family = change is null ? family : change(family) },
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        };
    });

    /// <summary>A man and a woman, plenty of bread and water, a house or two.</summary>
    private static (EconomyFixture F, Settler Woman, Settler Man) Pair(DefDatabase? defs = null, int houses = 1, bool married = false)
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, defs: defs ?? Rules());
        f.World.ThreatsEnabled = false;
        for (var i = 0; i < houses; i++) f.World.AddBuilding("house", new Vec2(30 + i * 12, 84), 0, complete: true);
        f.World.AddBuilding("well", new Vec2(24, 66), 0, complete: true);
        f.World.AddBuilding("storehouse", new Vec2(40, 40), 0, complete: true);
        f.World.AddToStorages("bread", 400, At);
        f.World.AddToStorages("firewood", 200, At);
        var woman = f.World.AddSettler("human", At, Sex.Female, [20, 24]);
        var man = f.World.AddSettler("human", At, Sex.Male, [20, 24]);
        if (married) (woman.Spouse, man.Spouse) = (man.Id.Value, woman.Id.Value);
        return (f, woman, man);
    }

    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;

    [Fact]
    public void NeighboursArePromisedThenMarryAndLiveTogether()
    {
        var (f, woman, man) = Pair(Rules(r => r with { BetrothalDays = 2, ConceivePerDay = 0 }));
        var held = new List<WeddingHeld>();
        f.Sim.Events.Subscribe<WeddingHeld>(held.Add);
        f.Run(5);
        Assert.Equal((man.Id.Value, woman.Id.Value), (woman.Betrothed, man.Betrothed));
        Assert.False(DealRules.Married(f.World, woman));
        f.RunUntil(() => held.Count > 0, Day(f) * 3);
        Assert.Equal((man.Id.Value, woman.Id.Value), (woman.Spouse, man.Spouse));
        Assert.Null(woman.Betrothed);
        Assert.True(f.World.Day >= 2);
        f.RunUntil(() => woman.CelebratedDay is not null && man.CelebratedDay is not null, Day(f)); // they really went there
        Assert.True(DealRules.HomeTogether(f.World, woman));
        Assert.True(FamilyRules.Mood(f.World, woman, f.World.Day) > 0);
    }

    [Fact]
    public void KinDoNotMarryNorDoThoseOfVeryDifferentAges()
    {
        var w = TestData.FlatWorld();
        var a = w.AddSettler("human", At, Sex.Female, [20, 20]);
        var brother = w.AddSettler("human", At, Sex.Male, [22, 22]);
        var old = w.AddSettler("human", At, Sex.Male, [40, 40]);
        Assert.True(FamilyRules.Match(w, a, brother));
        Assert.False(FamilyRules.Match(w, a, old));
        a.Mother = brother.Mother = 77;
        Assert.False(FamilyRules.Match(w, a, brother));
        (a.Mother, a.Father) = (null, brother.Id.Value);
        Assert.False(FamilyRules.Match(w, a, brother));
    }

    [Fact]
    public void ADeathEndsThePromise()
    {
        var (f, woman, man) = Pair(Rules(r => r with { BetrothalDays = 30 }));
        f.Run(5);
        f.World.Die(man, "food", 0);
        f.Run(Day(f));
        Assert.Null(woman.Betrothed);
        Assert.Null(woman.Spouse);
    }

    [Fact]
    public void ACoupleHasAChildThatLivesWithThem()
    {
        var (f, woman, man) = Pair(married: true);
        f.RunUntil(() => woman.DueAt is not null, Day(f) * 2);
        f.RunUntil(() => f.World.SettlerCount == 3, Day(f) * 3);
        var child = f.World.Settlers.Last();
        Assert.Equal((woman.Id.Value, man.Id.Value), (child.Mother, child.Father));
        Assert.Equal(0, f.World.AgeOf(child));
        Assert.True(child.Nursed && child.Sheltered);
        Assert.Equal(1, f.World.Stats.TotalBirths);
        // The mother rests, does no work meanwhile.
        Assert.False(FamilyRules.CanWork(f.World, woman));
        Assert.True(FamilyRules.CanWork(f.World, man));
        f.Run(30);
        Assert.Equal(woman.Home, child.Home);
        Assert.Equal(woman.Needs, child.Needs);
        Assert.Contains(f.World.EventLog, e => e.EventId == "born" && e.Text.Contains(child.Name));
    }

    [Fact]
    public void NoChildWithoutABedFoodOrPeace()
    {
        var (f, woman, _) = Pair(married: true);
        f.Run(30);
        Assert.True(FamilyRules.RoomForChild(f.World));
        var beds = f.World.BedsOf(woman.Home!.Value);
        for (var i = 2; i < beds; i++) f.World.AddSettler("human", At, Sex.Male, [40, 40]);
        f.Run(5);
        Assert.Equal(0, FamilyRules.FreeBeds(f.World));
        Assert.False(FamilyRules.RoomForChild(f.World));

        var (g, _, _) = Pair(married: true);
        g.Run(30);
        g.World.TakeFromStorages("bread", 400, At);
        Assert.False(FamilyRules.RoomForChild(g.World));
    }

    [Fact]
    public void ChildrenDoNoWorkAndDoNotFight()
    {
        var (f, woman, man) = Pair(Rules(r => r with { ConceivePerDay = 0 }), married: true);
        var boy = f.World.AddSettler("human", At, Sex.Male, [6, 6]);
        boy.Mother = woman.Id.Value;
        f.World.AddBuilding("quarry", new Vec2(60, 60), 0, complete: true);
        f.World.AddToStorages("spears", 20, At);
        f.Run(60);
        Assert.Null(boy.Workplace);
        Assert.NotNull(man.Workplace ?? woman.Workplace);
        Assert.Equal(woman.Home, boy.Home);
        Assert.False(EmbassyRules.MayGo(f.World, boy));
        f.Sim.Enqueue(new CallToArmsCommand(true));
        f.Run(1);
        Assert.False(boy.IsSoldier);
        // It eats by itself and less than the grown-ups.
        Assert.InRange(f.World.NeedFactor(boy, "food"), 0.4, 0.8);
        Assert.Equal(1, f.World.NeedFactor(man, "food"));
        Assert.Equal(1, f.World.NeedFactor(boy, "water"));
    }

    [Fact]
    public void ABirthCanKillTheMotherAndTheFatherLooksAfterTheChild()
    {
        var (f, woman, man) = Pair(Rules(r => r with { BirthRisk = 1, RiskIsMothers = 1 }), married: true);
        f.RunUntil(() => f.World.GetSettler(woman.Id) is null, Day(f) * 5);
        Assert.Equal(FamilyRules.BirthCause, f.World.GetBody(woman.Id)!.Cause);
        var child = Assert.Single(f.World.Settlers, s => s.Nursed);
        Assert.Equal(man.Id, FamilyRules.CarerOf(f.World, child)!.Id);
        Assert.True(man.Grief > 0);
        f.Run(Day(f));
        Assert.NotNull(f.World.GetSettler(child.Id));
        Assert.Equal("пологи", Settlement.Simulation.Engine.Chronicle.CauseName(f.World, FamilyRules.BirthCause));
    }

    [Fact]
    public void OrTheChild()
    {
        var (f, woman, _) = Pair(Rules(r => r with { BirthRisk = 1, RiskIsMothers = 0 }), married: true);
        var lost = 0;
        f.Sim.Events.Subscribe<ChildLost>(_ => lost++);
        f.RunUntil(() => lost > 0, Day(f) * 5);
        Assert.Equal(2, f.World.SettlerCount);
        Assert.True(woman.Grief > 0);
        Assert.Null(woman.DueAt);
    }

    [Fact]
    public void SomebodyWhoKnowsTheHerbsMakesBirthsSafer()
    {
        var (f, _, man) = Pair();
        Assert.False(FamilyRules.HasMidwife(f.World));
        man.Herbalist = true;
        Assert.True(FamilyRules.HasMidwife(f.World));
        Assert.True(TestData.Defs.Population.Family.BirthRiskHelped < TestData.Defs.Population.Family.BirthRisk / 5);
    }

    [Fact]
    public void AChildMayBeNamedAfterOneOfTheBuried()
    {
        var (f, woman, _) = Pair(Rules(r => r with { NamesakeChance = 1 }), married: true);
        var yard = f.World.AddBuilding("cemetery", new Vec2(80, 90), 0, complete: true);
        var race = f.World.Defs.Race("human");
        var graves = f.World.GetState(yard.Id)!.Graves;
        graves.Add(new Grave(901, "Гордій", 0, "food")); // no name of this people
        var (boys, girls) = (race.MaleNames[^1], race.FemaleNames[^1]);
        graves.Add(new Grave(902, boys, 0, "food"));
        graves.Add(new Grave(903, girls, 0, "food"));
        f.RunUntil(() => f.World.SettlerCount == 3, Day(f) * 5);
        var child = f.World.Settlers.Last();
        Assert.Equal(child.Sex == Sex.Male ? boys : girls, child.Name);
        Assert.Equal(child.Name, child.Namesake);
    }

    [Fact]
    public void AfterTheHarvestEverybodyCelebratesIfThereIsFood()
    {
        var defs = Rules(r => r with { FeastSeason = "spring", ConceivePerDay = 0 }); // the game starts in spring
        var (f, _, _) = Pair(defs);
        var guest = f.World.AddSettler("human", At, Sex.Male, [45, 45]);
        f.RunUntil(() => f.World.Wedding is not null, Day(f) * 2);
        Assert.True(f.World.Wedding!.Feast);
        f.RunUntil(() => guest.CelebratedDay is not null, Day(f));
        Assert.Contains(f.World.EventLog, e => e.Major && e.Text.StartsWith("Усе село гуляє"));
        Assert.False(FamilyRules.FeastNow(f.World)); // not every week

        var (g, _, _) = Pair(defs);
        g.World.TakeFromStorages("bread", 395, At);
        Assert.False(FamilyRules.FeastNow(g.World));
    }

    [Fact]
    public void AQuietWeddingIsForKinAndHouseOnly()
    {
        var (f, woman, man) = Pair(Rules(r => r with { FeastSeason = "", ConceivePerDay = 0 }), houses: 1);
        f.Run(30); // everybody has a bed
        var stranger = f.World.AddSettler("human", At, Sex.Male, [45, 45]);
        f.RunUntil(() => f.World.Wedding is not null, Day(f) * 2);
        stranger.Home = null;
        Assert.False(FamilyRules.Invited(f.World, stranger));
        stranger.CelebratedDay = woman.CelebratedDay = man.CelebratedDay = null;
        Assert.True(FamilyRules.Invited(f.World, woman) || f.World.Wedding!.Day != f.World.Day);
    }

    [Fact]
    public void NewcomersLeaveBedsForTheChildrenOfCouples()
    {
        var (f, woman, man) = Pair(houses: 1);
        Assert.Equal(0, FamilyRules.BedsKept(f.World));
        (woman.Spouse, man.Spouse) = (man.Id.Value, woman.Id.Value);
        Assert.Equal(1, FamilyRules.BedsKept(f.World));
    }

    [Fact]
    public void FamiliesSurviveSaveAndLoad()
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(Rules(), 777);
        var day = sim.World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond;
        var woman = sim.World.Settlers.First(s => s.Sex == Sex.Female);
        (woman.DueAt, woman.ExpectsFrom) = (1.5, sim.World.Settlers.First(s => s.Sex == Sex.Male).Id.Value);
        for (var i = 0; i < day; i++) sim.StepOnce();
        Assert.Contains(sim.World.Settlers, s => s.Betrothed is not null || s.Spouse is not null);
        var loaded = SaveFile.Load(sim.World.Defs, SaveFile.Write(sim));
        for (var i = 0; i < 2 * day; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Contains(sim.World.Settlers, s => s.Mother == woman.Id.Value);
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
    }
}
