using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3, П5: old age, a death that gives warning, family trees, the story of a family's name, nicknames.</summary>
public class OldAgeTests
{
    private static readonly Vec2 At = new(36, 68);

    private static EconomyFixture Village(Func<PopulationSettings, PopulationSettings>? change = null)
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, defs: TestData.With(s => s with
        {
            Population = (change ?? (p => p))(s.Population with { Nicknames = [], Family = s.Population.Family with { MatchPerDay = 0, ConceivePerDay = 0 } }),
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        }));
        f.World.ThreatsEnabled = false;
        f.World.AddBuilding("well", new Vec2(24, 66), 0, complete: true);
        f.World.AddToStorages("bread", 200, At);
        return f;
    }

    private static Settler Person(EconomyFixture f, int age = 30, Sex sex = Sex.Male) => f.World.AddSettler("human", At, sex, [age, age]);
    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;
    private static OldAgeSettings Rules => TestData.Defs.Population.OldAge;
    private static bool Told(EconomyFixture f, string id, string text) => f.World.EventLog.Any(e => e.EventId == id && e.Text.Contains(text));

    [Fact]
    public void BrokenOldAgeAndNicknamesAreRefused()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with { Population = s.Population with { OldAge = s.Population.OldAge with { Full = 10, Lifespan = [20, 10], Teaching = 0 }, Nicknames = [new NicknameDef { Id = "x" }] } }));
        Assert.Contains(bad.Errors, e => e.Contains("from < full"));
        Assert.Contains(bad.Errors, e => e.Contains("lifespan"));
        Assert.Contains(bad.Errors, e => e.Contains("out of range"));
        Assert.Contains(bad.Errors, e => e.Contains("nickname 'x'"));
    }

    [Fact]
    public void EveryNicknameOfTheGameCanBeEarned() =>
        Assert.All(TestData.Defs.Population.Nicknames, n => Assert.Contains(n.Id, NicknameRules.Known));

    [Fact]
    public void TheOldWalkAndWorkSlowerAndLightWorkSuitsThem()
    {
        var f = Village();
        var w = f.World;
        var (farm, tailor) = (w.AddBuilding("farm", new Vec2(30, 84), 0, complete: true), w.AddBuilding("tailor", new Vec2(48, 84), 0, complete: true));
        var (young, old) = (Person(f), Person(f, Rules.Full));
        Assert.Equal(1, AgeRules.WalkSpeed(w, young));
        Assert.Equal(1, AgeRules.WorkSpeed(w, young, farm.Id));
        Assert.Equal(Rules.WalkSpeed, AgeRules.WalkSpeed(w, old), 6);
        Assert.Equal(Rules.HeavyWork, AgeRules.WorkSpeed(w, old, farm.Id), 6);
        Assert.Equal(Rules.HeavyWork, AgeRules.WorkSpeed(w, old, null), 6); // building
        Assert.Equal(Rules.LightWork, AgeRules.WorkSpeed(w, old, tailor.Id), 6);
        var ageing = Person(f, (Rules.From + Rules.Full) / 2);
        Assert.InRange(AgeRules.WalkSpeed(w, ageing), Rules.WalkSpeed + 0.05, 0.95); // little by little
        Assert.Contains("Старість: хода повільніша на 35%", KinText.OldAge(w, old));
        Assert.StartsWith("Літній чоловік, 75 років", FamilyText.Who(w, old));
    }

    [Fact]
    public void LightWorkGoesToTheOldAndHeavyToTheYoung()
    {
        var f = Village();
        var w = f.World;
        var (young, old) = (Person(f), Person(f, 58));
        var tailor = w.AddBuilding("tailor", new Vec2(48, 84), 0, complete: true);
        w.GetState(tailor.Id)!.WorkerLimit = 1;
        young.Position = new Vec2(48, 80); // nearer, but younger
        f.Run(1);
        Assert.Equal(tailor.Id, old.Workplace);
        Assert.Null(young.Workplace);
    }

    [Fact]
    public void AnOldOneChangesPlacesWithAYoungNoviceButAMasterStays()
    {
        foreach (var master in new[] { false, true })
        {
            var f = Village();
            var w = f.World;
            var (farm, tailor) = (w.AddBuilding("farm", new Vec2(30, 84), 0, complete: true), w.AddBuilding("tailor", new Vec2(48, 84), 0, complete: true));
            var (young, old) = (Person(f), Person(f, 58));
            foreach (var b in new[] { farm, tailor }) w.GetState(b.Id)!.WorkerLimit = 1;
            (old.Workplace, young.Workplace) = (farm.Id, tailor.Id);
            w.GetState(farm.Id)!.Workers.Add(old.Id);
            w.GetState(tailor.Id)!.Workers.Add(young.Id);
            if (master) old.Skills["farming"] = w.Defs.Skills.MasterDays;
            f.Run(1);
            Assert.Equal(master ? farm.Id : tailor.Id, old.Workplace);
            Assert.Equal(master ? tailor.Id : farm.Id, young.Workplace);
            Assert.Equal([old.Id], w.GetState(old.Workplace!.Value)!.Workers);
            Assert.Equal([young.Id], w.GetState(young.Workplace!.Value)!.Workers);
        }
    }

    [Fact]
    public void AnOldMasterTeachesBetterAndAtHomeToo()
    {
        var f = Village();
        var w = f.World;
        var house = w.AddBuilding("house", new Vec2(30, 84), 0, complete: true);
        var farm = w.AddBuilding("farm", new Vec2(48, 84), 0, complete: true);
        var (old, middle, novice) = (Person(f, 58), Person(f, 40), Person(f));
        foreach (var m in new[] { old, middle }) m.Skills["farming"] = w.Defs.Skills.MasterDays;
        w.GetState(farm.Id)!.Workers.AddRange([middle.Id, novice.Id]);
        Assert.Equal(w.Defs.Skills.BesideMaster, SkillRules.LearningPace(w, novice, "farming", farm.Id));
        w.GetState(farm.Id)!.Workers.Add(old.Id);
        Assert.Equal(w.Defs.Skills.BesideMaster * Rules.Teaching, SkillRules.LearningPace(w, novice, "farming", farm.Id));
        (old.Home, middle.Home) = (house.Id, house.Id);
        Assert.Equal(house.Id, SkillRules.LessonPlace(w, old, w.Defs.Skill("farming")!)); // no work any more
        Assert.Null(SkillRules.LessonPlace(w, middle, w.Defs.Skill("farming")!));
    }

    [Fact]
    public void EverybodyHasAnEndOfTheirOwnMostOftenInTheMiddle()
    {
        var f = Village();
        var ends = Enumerable.Range(0, 300).Select(_ => AgeRules.Lifespan(f.World, Person(f))).ToList();
        Assert.All(ends, e => Assert.InRange(e, Rules.Lifespan[0], Rules.Lifespan[1]));
        Assert.True(ends.Distinct().Count() > 250);
        var (from, third) = (Rules.Lifespan[0], (Rules.Lifespan[1] - Rules.Lifespan[0]) / 3.0);
        Assert.True(ends.Count(e => e > from + third && e < from + 2 * third) > 130);
    }

    [Fact]
    public void WhoHasLivedTheirYearsTakesToBedAndDiesDaysLater()
    {
        var f = Village();
        var w = f.World;
        var house = w.AddBuilding("house", new Vec2(30, 84), 0, complete: true);
        var farm = w.AddBuilding("farm", new Vec2(48, 84), 0, complete: true);
        var (old, wife) = (Person(f, 84), Person(f, 50, Sex.Female));
        (old.Spouse, wife.Spouse) = (wife.Id.Value, old.Id.Value);
        old.Skills["farming"] = w.Defs.Skills.MasterDays;
        SettlerDied? died = null;
        f.Sim.Events.Subscribe<SettlerDied>(e => died = e);
        f.Run(Day(f) * 0.5);
        Assert.True(AgeRules.IsFading(old));
        Assert.Null(old.Workplace);
        Assert.False(FamilyRules.CanWork(w, old));
        Assert.True(Told(f, "fading", $"{old.Name}"));
        Assert.True(Told(f, "fading", "Ремесло передати нікому: хлібороб"));
        Assert.Equal(SettlerActivity.Fading, old.Activity);
        Assert.Contains("Доживає останні дні: ще ≈3 дн.", KinText.OldAge(w, old));
        Assert.Null(died);
        f.Run(Day(f) * (Rules.FadingDays - 1));
        Assert.Null(died);
        f.Run(Day(f) * 1);
        Assert.Equal(AgeRules.Cause, died?.Cause);
        Assert.True(Told(f, "died", "старість"));
        Assert.InRange(wife.Grief, 0.01, w.Defs.Threats.Burial.GriefDays * Rules.Grief); // expected, so shorter
        Assert.Equal(wife.Id.Value, w.Ancestors[old.Id.Value].Spouse);
    }

    [Fact]
    public void TheOldLayDownTheirArmsAndAreNotCalledUp()
    {
        var f = Village();
        var w = f.World;
        var (old, young) = (Person(f, 58), Person(f));
        foreach (var (res, n) in w.Defs.Unit(w.Defs.Military.LevyUnit).Equipment) w.AddToStorages(res, n * 5, At);
        Assert.False(FamilyRules.CanFight(w, old));
        Assert.True(FamilyRules.CanLeave(w, old)); // but may go with an embassy
        w.Enlist(old, w.Defs.Military.LevyUnit, w.LevySquad(w.Storages().First().Building.Id));
        f.Run(1);
        Assert.False(old.IsSoldier);
        Assert.Empty(w.Squads);
        Assert.True(Told(f, "retired", old.Name));
        f.Sim.Enqueue(new CallToArmsCommand(true));
        f.Run(1);
        Assert.False(old.IsSoldier);
        Assert.True(young.IsSoldier);
    }

    [Fact]
    public void ThePanelTellsTheFamilyTreeWithTheDead()
    {
        var f = Village();
        var w = f.World;
        var (grandfather, father, mother) = (Person(f, 60), Person(f, 35), Person(f, 33, Sex.Female));
        var (son, daughter) = (Person(f, 9), Person(f, 7, Sex.Female));
        father.Father = grandfather.Id.Value;
        (father.Spouse, mother.Spouse) = (mother.Id.Value, father.Id.Value);
        foreach (var c in new[] { son, daughter }) (c.Father, c.Mother) = (father.Id.Value, mother.Id.Value);
        w.Die(grandfather, AgeRules.Cause, 0);
        w.Die(father, "wolf", 0);
        var text = KinText.Of(w, son);
        Assert.Contains($"Діди й баби: †{grandfather.Name} (60)", text);
        Assert.Contains($"Батько й мати: †{father.Name} (35), {mother.Name} (33)", text);
        Assert.Contains($"Брати й сестри: {daughter.Name} (7)", text);
        Assert.Contains($"Чоловік: †{father.Name} (35)", KinText.Of(w, mother));
        Assert.Contains($"Сини й дочки: {son.Name} (9), {daughter.Name} (7)", KinText.Of(w, mother));
        Assert.Equal("", KinText.Of(w, Person(f)));
    }

    [Fact]
    public void AFamilyKeepsTheStoryOfItsNames()
    {
        var f = Village();
        var w = f.World;
        var smith = Person(f, 40);
        smith.Skills["smithing"] = w.Defs.Skills.MasterDays;
        f.Run(Day(f) * 1.1);
        smith.Deeds["peace"] = 1;
        f.Run(Day(f) * 1.1);
        Assert.Equal(["Ковалі", "Миротворці"], ClanRules.Of(w, smith)!.Story.Select(x => x.Family));
        var text = KinText.Of(w, smith);
        Assert.Contains($"• рік 1: Ковалі, за ремеслом: коваль ({smith.Name})", text);
        Assert.Contains($"• рік 1: Миротворці, за укладений мир ({smith.Name})", text);
    }

    [Fact]
    public void NeighboursGiveNicknamesNoTwoAlike()
    {
        var f = Village(p => p with { Nicknames = [new NicknameDef { Id = "lame", For = "бо кульгає", PerDay = 1, Names = [["Кривий", "Крива"], ["Костур", "Костуриха"]] }] });
        var w = f.World;
        var (a, b, c, sound, child) = (Person(f), Person(f, sex: Sex.Female), Person(f), Person(f), Person(f, 9));
        foreach (var s in new[] { a, b, c, child }) s.Lame = true;
        f.Run(Day(f) * 2.1);
        Assert.Equal("Кривий", NicknameRules.Text(w, a));
        Assert.Equal("Костуриха", NicknameRules.Text(w, b));
        Assert.All([c, sound, child], s => Assert.Null(s.Nickname)); // no name left; nothing to tell of; too young
        Assert.True(Told(f, "nickname", $"{a.Name} — Кривий, бо кульгає"));
        Assert.Equal($"{a.Name} на прізвисько Кривий", ClanRules.KnownAs(w, a));
        w.Die(a, "wolf", 0);
        Assert.Contains("Кривий", w.Ancestors[a.Id.Value].FullName);
        f.Run(Day(f) * 1.1);
        Assert.Equal("Кривий", NicknameRules.Text(w, c)); // free again
    }

    [Fact]
    public void OldAgeAndMemorySurviveSaveAndLoad()
    {
        var defs = TestData.With(s => s with { Population = s.Population with { Nicknames = [new NicknameDef { Id = "lame", PerDay = 1, Names = [["Кривий", "Крива"]] }] } });
        var sim = new GameSimulation(defs, 777);
        var w = sim.World;
        w.ThreatsEnabled = false;
        var people = w.Settlers.Where(s => s.Sex == Sex.Male).ToList();
        var (old, smith, dead) = (people[0], people[1], people[2]);
        old.Born = w.Day - 84 * defs.Population.Life.DaysPerYear;
        smith.Lame = true;
        smith.Father = dead.Id.Value;
        smith.Skills["smithing"] = w.Defs.Skills.MasterDays;
        w.Die(dead, "food", 0);
        for (var i = 0; i < defs.Calendar.SecondsPerDay * 1.2 * sim.Clock.TicksPerSecond; i++) sim.StepOnce();
        var loaded = SaveFile.Load(defs, SaveFile.Write(sim)).World;
        Settler Same(Settler s) => loaded.GetSettler(s.Id)!;
        Assert.NotNull(old.FadesUntil);
        Assert.Equal(old.FadesUntil, Same(old).FadesUntil);
        Assert.Equal((smith.Nickname, smith.Temper), (Same(smith).Nickname, Same(smith).Temper));
        Assert.NotNull(smith.Nickname);
        Assert.Equal(w.Ancestors.Values, loaded.Ancestors.Values);
        Assert.Equal(ClanRules.Of(w, smith)!.Story, ClanRules.Of(loaded, Same(smith))!.Story);
        Assert.Equal(w.LastAgeDay, loaded.LastAgeDay);
    }
}
