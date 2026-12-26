using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3, П6: families among the newcomers, farewells, what the old leave, the council of elders, the warning of an ageing settlement.</summary>
public class GenerationsTests
{
    private static readonly Vec2 At = new(36, 68);
    private static OldAgeSettings Rules => TestData.Defs.Population.OldAge;

    private static EconomyFixture Village(double? families = null)
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, defs: TestData.With(s => s with
        {
            Population = s.Population with { Nicknames = [], Family = s.Population.Family with { MatchPerDay = 0, ConceivePerDay = 0 } },
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = families is null ? 0 : 2, FamilyChance = families ?? 0 } },
        }));
        f.World.ThreatsEnabled = false;
        f.World.AddBuilding("well", new Vec2(24, 66), 0, complete: true);
        f.World.AddToStorages("bread", 200, At);
        return f;
    }

    private static Settler Person(EconomyFixture f, int age = 30, Sex sex = Sex.Male) => f.World.AddSettler("human", At, sex, [age, age]);
    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;
    private static bool Told(GameWorld w, string id, string text) => w.EventLog.Any(e => e.EventId == id && e.Text.Contains(text));

    [Fact]
    public void BrokenNumbersAreRefused()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { FamilyAge = [10, 5] } },
            Population = s.Population with { OldAge = s.Population.OldAge with { FarewellGrief = 2 } },
        }));
        Assert.Contains(bad.Errors, e => e.Contains("about families"));
        Assert.Contains(bad.Errors, e => e.Contains("oldAge number"));
    }

    [Fact]
    public void AFamilyComesTogetherWhenThereAreBedsForAll()
    {
        var f = Village(families: 1);
        var w = f.World;
        w.AddToStorages("grain", 600, At);
        Person(f);
        foreach (var x in new[] { 30, 42, 54 }) w.AddBuilding("house", new Vec2(x, 84), 0, complete: true);
        f.Run(Day(f) * 2.5);
        var couple = w.Settlers.Where(s => s.Spouse is not null).ToList();
        Assert.Equal(2, couple.Count);
        Assert.Equal(couple[0].Id.Value, couple[1].Spouse);
        Assert.Equal(couple[0].Home, couple[1].Home);
        Assert.NotNull(couple[0].Home);
        Assert.True(Told(w, "family_came", $"Оселилася родина: {couple[0].Name} і {couple[1].Name}"));
    }

    [Fact]
    public void ChildrenOfNewcomersAreChildrenOfBoth()
    {
        var w = Village().World;
        for (var i = 0; i < 40; i++)
        {
            var family = NewcomerRules.AddFamily(w, At, 4, new((ulong)i));
            Assert.Equal(4, family.Count);
            Assert.All(family.Skip(2), c =>
            {
                Assert.True(FamilyRules.IsChild(w, c));
                Assert.Equal((family[1].Id.Value, family[0].Id.Value), (c.Mother, c.Father));
                Assert.True(w.AgeOf(family[1]) - w.AgeOf(c) >= w.Defs.Population.Family.BearingAge[0]);
                Assert.Equal(w.AgeOf(c) < w.Defs.Population.Life.NursedAge, c.Nursed);
            });
        }
    }

    [Fact]
    public void WithOneBedLeftASinglePersonComesInstead()
    {
        var f = Village(families: 1);
        var w = f.World;
        w.AddToStorages("grain", 600, At);
        w.AddBuilding("house", new Vec2(30, 84), 0, complete: true);
        var beds = w.Defs.Building("house").Beds;
        for (var i = 0; i < beds - 1; i++) Person(f);
        f.Run(Day(f) * 5);
        Assert.Equal(beds, w.SettlerCount);
        Assert.All(w.Settlers, s => Assert.Null(s.Spouse));
    }

    [Fact]
    public void TheFamilySaysGoodbyeAndMournsLess()
    {
        var f = Village();
        var w = f.World;
        var (one, two) = (w.AddBuilding("house", new Vec2(30, 84), 0, complete: true), w.AddBuilding("house", new Vec2(48, 84), 0, complete: true));
        var (old, son, stranger, grandson) = (Person(f, 84), Person(f, 40), Person(f, 40), Person(f, 10));
        son.Father = old.Id.Value;
        grandson.Father = son.Id.Value;
        (old.Home, son.Home, stranger.Home, grandson.Home) = (one.Id, two.Id, two.Id, two.Id);
        w.GetState(one.Id)!.Residents.Add(old.Id);
        w.GetState(two.Id)!.Residents.AddRange([son.Id, stranger.Id, grandson.Id]);
        f.Run(Day(f) * 1.5);
        Assert.True(AgeRules.IsFading(old));
        Assert.Equal([son.Id.Value, grandson.Id.Value], old.Farewells.Order());
        Assert.Contains("Приходили попрощатися", KinText.OldAge(w, old));
        Assert.Null(ElderRules.ToSee(w, son)); // once is enough
        w.Mourn(old, 1);
        Assert.Equal(w.Defs.Threats.Burial.GriefDays * Rules.FarewellGrief, son.Grief, 6);
        Assert.Equal(0, stranger.Grief);
    }

    [Fact]
    public void ToolsGoToAGrownChildWithoutAnyElseGoodClothes()
    {
        foreach (var hasTools in new[] { true, false })
        {
            var f = Village();
            var w = f.World;
            w.AddBuilding("house", new Vec2(30, 84), 0, complete: true);
            var (old, son, child) = (Person(f, 84), Person(f, 40), Person(f, 10));
            (son.Father, child.Father) = (old.Id.Value, old.Id.Value);
            var clothing = w.Defs.NeedIndex("clothing");
            old.ToolLife = hasTools ? 500 : 0;
            (old.Needs[clothing], son.Needs[clothing]) = (0.9, 0.3);
            var (heir, thing) = ElderRules.Heirloom(w, old)!.Value;
            Assert.Equal(son, heir); // never a child
            Assert.Equal(hasTools ? "tools" : "clothes", thing);
            old.FadesUntil = 0;
            f.Run(3);
            Assert.Null(w.GetSettler(old.Id));
            Assert.Equal(new Heirloom(thing, old.Name), son.Heirloom);
            Assert.Equal(hasTools, son.HasTools);
            if (!hasTools) Assert.InRange(son.Needs[clothing], 0.8, 0.9);
            Assert.Contains($"Спадок від {old.Name}", FamilyText.Lines(w, son));
            Assert.True(Told(w, "heirloom", old.Name));
        }
    }

    [Fact]
    public void NobodyInheritsWhatTheyDoNotNeed()
    {
        var f = Village();
        var (old, son) = (Person(f, 84), Person(f, 40));
        Assert.Null(ElderRules.Heirloom(f.World, old));
        son.Father = old.Id.Value;
        (old.ToolLife, son.ToolLife) = (500, 400);
        Assert.Null(ElderRules.Heirloom(f.World, old));
    }

    [Fact]
    public void ThreeRespectedOldPeopleMakeACouncil()
    {
        var f = Village();
        var w = f.World;
        var old = Enumerable.Range(0, Rules.CouncilSize).Select(_ => Person(f, 57)).ToList();
        f.Run(Day(f) * 1.1);
        Assert.False(w.HasCouncil); // old, but nobody knows them for anything
        foreach (var s in old) s.Deeds["orphan"] = 1;
        f.Run(Day(f));
        Assert.True(w.HasCouncil);
        Assert.Equal(Rules.CouncilMood, ElderRules.Mood(w));
        Assert.True(Told(w, "council", old[0].Name));
        Assert.Contains("У раді старійшин", KinText.OldAge(w, old[0]));
        Assert.StartsWith("Рада старійшин: ", KinText.Council(w));
        w.RemoveSettler(old[0].Id);
        f.Run(Day(f));
        Assert.False(w.HasCouncil);
        Assert.True(Told(w, "council", "більше немає"));
        Assert.Equal("", KinText.Council(w));
    }

    [Fact]
    public void AnAgeingSettlementIsToldWhatKeepsTheYoungAway()
    {
        var f = Village();
        var w = f.World;
        for (var i = 0; i < 6; i++) Person(f, i < 2 ? 57 : 30);
        w.AddToStorages("grain", 600, At);
        f.Run(Day(f) * 1.1);
        Assert.True(Told(w, Chronicle.Ageing, "старих 2 із 6, дітей 0. Збудуйте хати"));
        f.Run(Day(f) * 3);
        Assert.Single(w.EventLog, e => e.EventId == Chronicle.Ageing); // not every day
        Person(f, 5);
        Assert.False(ElderRules.IsAgeing(w)); // there are children
    }

    [Fact]
    public void AHungryAgeingSettlementIsNotToldToBuild()
    {
        var f = Village();
        for (var i = 0; i < 12; i++) Person(f, 57);
        f.World.TakeFromStorages("bread", 190, At);
        f.Run(Day(f) * 1.1);
        Assert.True(Told(f.World, Chronicle.Ageing, "бракує їжі"));
    }

    [Fact]
    public void FarewellsHeirloomsAndTheCouncilAreSaved()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var s = sim.World.Settlers.First();
        s.Farewells.AddRange([2, 3]);
        s.Heirloom = new Heirloom("tools", "Тарас");
        sim.World.HasCouncil = true;
        var again = SaveFile.Load(TestData.Defs, SaveFile.Write(sim, "x")).World;
        Assert.Equal([2, 3], again.GetSettler(s.Id)!.Farewells);
        Assert.Equal(s.Heirloom, again.GetSettler(s.Id)!.Heirloom);
        Assert.True(again.HasCouncil);
    }
}
