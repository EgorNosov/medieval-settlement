using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3, П4: skill from work, masters and pupils, lost crafts, families named after their trade.</summary>
public class SkillTests
{
    private static readonly Vec2 At = new(36, 68);

    private static EconomyFixture Village(Func<SkillsSettings, SkillsSettings>? change = null)
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, defs: TestData.With(s => s with
        {
            Skills = change is null ? s.Skills : change(s.Skills),
            Population = s.Population with { Family = s.Population.Family with { MatchPerDay = 0, ConceivePerDay = 0 }, Childhood = s.Population.Childhood with { IndoorWeather = [] } },
            Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        }));
        f.World.ThreatsEnabled = false;
        f.World.AddBuilding("well", new Vec2(24, 66), 0, complete: true);
        f.World.AddToStorages("bread", 200, At);
        return f;
    }

    private static Settler Person(EconomyFixture f, int age = 30, Sex sex = Sex.Male, params (string Skill, double Days)[] skills)
    {
        var s = f.World.AddSettler("human", At, sex, [age, age]);
        foreach (var (skill, days) in skills) s.Skills[skill] = days;
        return s;
    }

    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;
    private static double Master(EconomyFixture f) => f.World.Defs.Skills.MasterDays;
    private static double Journeyman(EconomyFixture f) => f.World.Defs.Skills.JourneymanDays;
    private static bool Told(EconomyFixture f, string id, string text) => f.World.EventLog.Any(e => e.EventId == id && e.Text.Contains(text));

    [Fact]
    public void EveryTradeOfTheGameIsSomeonesSkill()
    {
        foreach (var b in TestData.Defs.Buildings.Where(b => b.Workers > 0)) Assert.NotNull(TestData.Defs.SkillOf(b.Id));
        Assert.NotNull(TestData.Defs.ConstructionSkill);
    }

    [Fact]
    public void BrokenSkillsAreRefused()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with { Skills = s.Skills with { MasterDays = 0.1, Skills = [.. s.Skills.Skills, new SkillDef { Id = "x", Buildings = ["farm", "nowhere"] }] } }));
        Assert.Contains(bad.Errors, e => e.Contains("masterDays"));
        Assert.Contains(bad.Errors, e => e.Contains("'nowhere'"));
        Assert.Contains(bad.Errors, e => e.Contains("several trades"));
        Assert.Contains(bad.Errors, e => e.Contains("needs master"));
    }

    [Fact]
    public void SkillGrowsWithTheWorkAndMakesItFaster()
    {
        var f = Village();
        var shed = f.World.AddBuilding("woodshed", new Vec2(30, 84), 0, complete: true);
        f.World.AddToStorages("wood", 60, At);
        var s = Person(f);
        f.Run(Day(f) * 0.6);
        Assert.Equal(shed.Id, s.Workplace);
        Assert.True(SkillRules.Practice(s, "woodcutting") > 0);
        Assert.Equal(["woodcutting"], s.Skills.Keys);
        Assert.Equal(1, SkillRules.SpeedFactor(f.World, s, shed.Id));
        s.Skills["woodcutting"] = Master(f);
        Assert.Equal(f.World.Defs.Skills.MasterSpeed, SkillRules.SpeedFactor(f.World, s, shed.Id));
        Assert.Equal(1, SkillRules.SpeedFactor(f.World, s, null)); // a builder's skill is another
    }

    [Fact]
    public void OneLearnsFasterBesideAMasterAndSlowlyWhenNoneIsLeft()
    {
        var f = Village();
        var farm = f.World.AddBuilding("farm", new Vec2(30, 84), 0, complete: true);
        var (novice, old) = (Person(f), Person(f, 50));
        var rules = f.World.Defs.Skills;
        Assert.Equal(1, SkillRules.LearningPace(f.World, novice, "farming", farm.Id));
        novice.Skills["farming"] = Journeyman(f);
        Assert.Equal(rules.WithoutMaster, SkillRules.LearningPace(f.World, novice, "farming", farm.Id));
        old.Skills["farming"] = Master(f);
        f.Run(2);
        Assert.Equal(rules.BesideMaster, SkillRules.LearningPace(f.World, novice, "farming", farm.Id)); // both work there by now
        f.World.GetState(farm.Id)!.Workers.Remove(old.Id);
        Assert.Equal(1, SkillRules.LearningPace(f.World, novice, "farming", farm.Id));
    }

    [Fact]
    public void AFreePlaceGoesToTheSkilledAndTheUnskilledLeaveFirst()
    {
        var f = Village();
        var smithy = f.World.AddBuilding("smithy", new Vec2(30, 84), 0, complete: true);
        var near = Person(f);
        var smith = Person(f, skills: ("smithing", Journeyman(f)));
        near.Position = new Vec2(30, 80);
        f.Run(1);
        Assert.Equal(smithy.Id, smith.Workplace);
        Assert.Null(near.Workplace);

        var g = Village();
        var farm = g.World.AddBuilding("farm", new Vec2(30, 84), 0, complete: true);
        var a = Person(g);
        var b = Person(g);
        b.Skills["farming"] = Master(g);
        var state = g.World.GetState(farm.Id)!;
        state.Workers.AddRange([a.Id, b.Id]); // the master is the newest, who used to be the first to go
        a.Workplace = b.Workplace = farm.Id;
        state.WorkerLimit = 1;
        g.Run(1);
        Assert.Equal((null, farm.Id), (a.Workplace, b.Workplace));
    }

    [Fact]
    public void AChildLearnsFromItsOwnParentAndIsAJourneymanWhenGrown()
    {
        var f = Village();
        var home = f.World.AddBuilding("house", new Vec2(46, 84), 0, complete: true);
        f.World.AddBuilding("smithy", new Vec2(30, 84), 0, complete: true);
        var stranger = Person(f, 40, Sex.Male, ("farming", Master(f)));
        f.World.AddBuilding("farm", new Vec2(52, 66), 0, complete: true);
        var father = Person(f, 40, Sex.Male, ("smithing", Master(f)));
        var child = Person(f, 10);
        var small = Person(f, 8);
        child.Father = small.Father = father.Id.Value;
        f.Run(Day(f) * 1.05);
        Assert.Equal(father.Id.Value, child.Teacher);
        Assert.Null(small.Teacher);
        Assert.True(Told(f, "pupil", child.Name));
        Assert.Contains($"Вчиться ремесла: {father.Name}, коваль", SkillText.Lines(f.World, child));
        Assert.Contains($"Учні: {child.Name}", SkillText.Lines(f.World, father));

        // Four years of lessons.
        for (var i = 0; i < 24; i++)
        {
            foreach (var s in f.World.Settlers) { Array.Fill(s.Needs, 1); (s.Disease, s.Grief) = (null, 0); }
            f.Run(Day(f));
        }
        Assert.False(FamilyRules.IsChild(f.World, child));
        Assert.Equal(SkillLevel.Journeyman, SkillRules.Level(f.World, child, "smithing"));
        Assert.Equal(home.Id, child.Home);
        Assert.NotEqual(stranger.Id.Value, small.Teacher);
    }

    [Fact]
    public void WithAMasterWhoLeavesNoPupilTheSkillIsLost()
    {
        var f = Village();
        var (smith, miller) = (Person(f, 60, Sex.Male, ("smithing", Master(f))), Person(f, 60, Sex.Female, ("milling", Master(f))));
        var heir = Person(f, 20, Sex.Male, ("milling", Journeyman(f)));
        f.Run(1.5);
        Assert.Equal(2, f.World.Masters.Count);
        f.World.Die(smith, "wolf", 0);
        f.World.Die(miller, "wolf", 0);
        f.Run(1.5);
        Assert.Empty(f.World.Masters);
        Assert.True(Told(f, "craft_lost", smith.Name));
        Assert.False(Told(f, "craft_lost", miller.Name));
        Assert.True(Told(f, "heir", heir.Name));
    }

    [Fact]
    public void AFamilyIsCalledAfterItsFirstMaster()
    {
        var f = Village();
        var smith = Person(f, 45, Sex.Male, ("smithing", Master(f)));
        var wife = Person(f, 40, Sex.Female);
        var (son, daughter) = (Person(f, 16), Person(f, 5, Sex.Female));
        (smith.Spouse, wife.Spouse) = (wife.Id.Value, smith.Id.Value);
        (son.Father, daughter.Father) = (smith.Id.Value, smith.Id.Value);
        var other = Person(f, 30, Sex.Male, ("smithing", Master(f)));
        f.Run(1.5);
        foreach (var s in new[] { smith, wife, son, daughter }) Assert.Equal($"{s.Name} Коваль", ClanRules.FullName(f.World, s));
        Assert.Equal($"{other.Name} Ковальчук", ClanRules.FullName(f.World, other)); // another family takes another name
        Assert.True(Told(f, "clan", "Ковалі"));
        Assert.Contains("Рід: Ковалі, людей: 4", SkillText.Lines(f.World, daughter));
    }

    [Fact]
    public void WhenMostOfTheFamilyFarmsItIsRenamed()
    {
        var f = Village();
        var smith = Person(f, 60, Sex.Male, ("smithing", Master(f)));
        var (son, daughter) = (Person(f, 30, Sex.Male, ("farming", 0.5)), Person(f, 28, Sex.Female, ("farming", 0.4), ("smithing", 0.1)));
        son.Father = daughter.Father = smith.Id.Value;
        f.Run(Day(f) * 8);
        Assert.Equal($"{son.Name} Коваль", ClanRules.FullName(f.World, son)); // the old smith still lives
        f.World.Die(smith, "wolf", 0);
        f.Run(Day(f) * 3);
        Assert.Equal($"{son.Name} Коваль", ClanRules.FullName(f.World, son)); // not at once
        f.Run(Day(f) * (f.World.Defs.Skills.RenameAfterDays + 1));
        Assert.Equal($"{son.Name} Польовий", ClanRules.FullName(f.World, son));
        Assert.Equal($"{daughter.Name} Польова", ClanRules.FullName(f.World, daughter));
        Assert.True(Told(f, "clan", "Рід Ковалі"));
    }

    [Fact]
    public void ACoupleBearsTheNameThatOneOfThemHas()
    {
        var f = Village();
        var smithess = Person(f, 30, Sex.Female, ("smithing", Master(f)));
        var man = Person(f, 30);
        f.Run(1.5);
        (smithess.Spouse, man.Spouse) = (man.Id.Value, smithess.Id.Value);
        f.Run(Day(f) * 1.05);
        Assert.Equal($"{man.Name} Коваль", ClanRules.FullName(f.World, man));
        f.World.RemoveSettler(man.Id);
        f.World.RemoveSettler(smithess.Id);
        Person(f);
        f.Run(Day(f) * 1.05);
        Assert.Empty(f.World.Clans); // the line has died out
    }

    [Fact]
    public void TradesSurviveSaveAndLoad()
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        var people = w.Settlers.ToList();
        people[0].Skills["smithing"] = w.Defs.Skills.MasterDays;
        people[1].Skills["farming"] = 0.3;
        var child = w.AddSettler(people[0].RaceId, people[0].Position, null, [11, 11]);
        child.Father = people[0].Id.Value;
        var ticks = (int)(w.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        for (var i = 0; i < ticks / 2; i++) sim.StepOnce();
        Assert.NotEmpty(w.Clans);
        var loaded = SaveFile.Load(w.Defs, SaveFile.Write(sim));
        Assert.Equal(w.Masters, loaded.World.Masters);
        for (var i = 0; i < ticks; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
    }
}
