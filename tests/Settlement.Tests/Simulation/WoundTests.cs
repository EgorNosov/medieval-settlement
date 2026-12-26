using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Wounds, limps, the dead, their graves and mourning (realism stage С2).</summary>
public class WoundTests
{
    private static EconomyFixture Village(int settlers) => new(settlers, wood: 0, stone: 0, forest: false);
    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;
    private static double Now(EconomyFixture f) => f.Sim.Clock.CurrentTick * f.Sim.Clock.TickDuration / Day(f);
    private static BuildingId Build(EconomyFixture f, string def, Vec2 at) => f.World.AddBuilding(def, at, 0, complete: true).Id;

    /// <summary>Everybody fed, warm and watered, so only wounds matter.</summary>
    private static void Content(EconomyFixture f) { foreach (var s in f.World.Settlers) Array.Fill(s.Needs, 1.0); }

    private static void Live(EconomyFixture f, double days)
    {
        for (var d = 0.0; d < days; d += 0.1) { Content(f); f.Run(Day(f) * 0.1); }
    }

    private static Settler Hurt(EconomyFixture f, double healthLeft)
    {
        var s = f.World.Settlers.First();
        f.World.HurtSettler(s, (s.Health - healthLeft) * f.World.MaxHpOf(s), "wolf");
        return s;
    }

    [Fact]
    public void WhomAnEnemyKilledDidNotStarve()
    {
        var w = TestData.FlatWorld();
        var sim = new Settlement.Simulation.Engine.GameSimulation(w);
        var causes = new List<string>();
        sim.Events.Subscribe<SettlerDied>(e => causes.Add(e.Cause));
        foreach (var bitten in new[] { true, false })
        {
            var s = w.AddSettler("human", new Settlement.Core.Geometry.Vec2(50, 50));
            s.Needs[w.Defs.NeedIndex(w.Defs.NeedSettings.FoodNeed)] = 0;
            s.HarmCause = "wolf";
            s.Health = bitten ? 0 : 1e-9; // hungry too, but the bite was the end of it
            for (var i = 0; i < 20; i++) sim.StepOnce();
        }
        Assert.Equal(["wolf", "food"], causes);
    }

    [Fact]
    public void AScratchIsNoWoundButADeepBlowIs()
    {
        var f = Village(1);
        Assert.Null(Hurt(f, 0.9).Wound);
        var s = Hurt(f, 0.5);
        Assert.Equal(0.5, s.Wound!.Worst, 6);
        s.Wound.Treated = true;
        Assert.False(f.World.HurtSettler(s, 0.1 * f.World.MaxHpOf(s), "wolf")); // no news, but the wound is open again
        Assert.False(s.Wound.Treated);
        Assert.Equal(0.4, s.Wound.Worst, 6);
    }

    [Fact]
    public void TheWoundedLieAndDoNoWork()
    {
        var f = Village(1);
        Build(f, "house", new Vec2(70, 70));
        f.World.AddBuilding("well", new Vec2(40, 70), 0);
        var s = Hurt(f, 0.5);
        Content(f);
        f.Run(60);
        Assert.Equal(SettlerActivity.Recovering, s.Activity);
        Assert.Empty(s.Reservations);
        Assert.DoesNotContain(s.Id, IdleWatch.People(f.World));
        Assert.True(WoundRules.WalkSpeed(f.World, s) < 1);
        s.Activity = SettlerActivity.Hiding;
        Assert.Equal(1, WoundRules.WalkSpeed(f.World, s)); // runs for its life
        Assert.False(EmbassyRules.MayGo(f.World, s));
    }

    [Fact]
    public void AHealerDressesTheWoundAndItClosesSooner()
    {
        var f = Village(3);
        Build(f, "healer", new Vec2(70, 70));
        var s = Hurt(f, 0.5);
        for (var i = 0; i < 40 && s.Wound is { Treated: false }; i++) { Content(f); f.Run(10); }
        Assert.True(s.Wound!.Treated);
        var rules = f.World.Defs.Threats.Wounds;
        Live(f, rules.TreatedHealDays + 0.3);
        Assert.Null(s.Wound);
        Assert.False(s.Lame); // it was not deep
        Assert.True(s.Health > 0.5);
        Assert.Contains(f.World.EventLog, e => e.EventId == "healed");
    }

    [Fact]
    public void FesteringTakesHealthUntilItIsDressed()
    {
        var f = Village(1);
        var s = Hurt(f, 0.6);
        (s.Wound!.Festering, s.Wound.DaysLeft) = (true, 4);
        Live(f, 1);
        Assert.InRange(s.Health, 0.6 - 1.2 * f.World.Defs.Threats.Wounds.FesterLossPerDay, 0.5);
        Assert.Contains("загноїлась", WoundText.Of(f.World, s));
        Assert.True(f.World.DressWound(s));
        Assert.False(f.World.DressWound(s));
        var before = s.Health;
        Live(f, 0.5);
        Assert.True(s.Health > before);
    }

    [Fact]
    public void ManyLeftAloneFesterAndSomeAreLame()
    {
        var f = Village(40);
        foreach (var s in f.World.Settlers) { s.Health = 1; f.World.HurtSettler(s, 0.7 * f.World.MaxHpOf(s), "wolf"); }
        var festered = 0;
        f.Sim.Events.Subscribe<WoundFestered>(_ => festered++);
        Live(f, 10);
        Assert.InRange(festered, 5, 32);
        Assert.Contains(f.World.Settlers, s => s.Lame);
        Assert.Contains(f.World.Settlers, s => s.Scar == "wolf");
        Assert.All(f.World.Settlers.Where(s => s.Lame), s => Assert.True(WoundRules.WalkSpeed(f.World, s) < 1));
    }

    [Fact]
    public void TheDeadLieUntilTheyAreBuriedAndTheHouseMourns()
    {
        var f = Village(3);
        var house = Build(f, "house", new Vec2(70, 70));
        Content(f);
        f.Run(30);
        Assert.All(f.World.Settlers, s => Assert.Equal(house, s.Home));
        var dead = f.World.Settlers.First();
        dead.Health = 0;
        f.Run(2);
        var body = Assert.Single(f.World.Bodies);
        Assert.Equal((dead.Id, dead.Name, dead.RaceId), (body.Id, body.Name, body.RaceId));
        Assert.All(f.World.Settlers, s => Assert.True(s.Grief > 2));
        f.Run(Day(f));
        Assert.Contains(f.World.EventLog, e => e.EventId == Chronicle.NoGraves);

        var cemetery = Build(f, "cemetery", new Vec2(40, 40));
        for (var i = 0; i < 60 && f.World.BodyCount > 0; i++) { Content(f); f.Run(5); }
        Assert.Equal("виснаження", Chronicle.CauseName(f.World, body.Cause));
        Assert.Equal(0, f.World.BodyCount);
        Assert.Equal(dead.Name, Assert.Single(f.World.GetState(cemetery)!.Graves).Name);
        Assert.All(f.World.Settlers, s => Assert.True(s.Grief <= f.World.Defs.Threats.Burial.BuriedGriefDays));
        Assert.All(f.World.Settlers, s => Assert.DoesNotContain(s.Reservations, r => r.Kind == ReservationKind.Burial));
        Live(f, 1.2);
        Assert.All(f.World.Settlers, s => Assert.Null(s.GriefFor));
    }

    [Fact]
    public void WhoeverDropsABodyLaysItDownAndAnotherComes()
    {
        var f = Village(2);
        var cemetery = Build(f, "cemetery", new Vec2(30, 30));
        f.World.Die(f.World.Settlers.First(), "wolf", Now(f));
        var body = f.World.Bodies.Single();
        for (var i = 0; i < 400 && !body.Carried; i++) { Content(f); f.Run(0.5); }
        Assert.True(body.Carried);
        var bearer = f.World.GetSettler(body.Bearer!.Value)!;
        Assert.Equal(f.World.Defs.Building("cemetery").Graves - 1, BurialRules.FreePlaces(f.World, cemetery));
        f.Run(2);
        f.World.AbortPlan(bearer);
        Assert.False(body.Carried);
        Assert.Null(body.Bearer);
        Assert.Equal(bearer.Position, body.Position);
        for (var i = 0; i < 60 && f.World.BodyCount > 0; i++) { Content(f); f.Run(5); }
        Assert.Single(f.World.GetState(cemetery)!.Graves);
    }

    [Fact]
    public void ABodyNobodyBuriesWeighsOnAllAndIsGoneAtLast()
    {
        var f = Village(2);
        f.World.Die(f.World.Settlers.First(), "wolf", Now(f));
        Assert.Equal(0, BurialRules.MoodLoss(f.World, Now(f)));
        Live(f, 1);
        Assert.True(BurialRules.MoodLoss(f.World, Now(f)) > 0);
        Live(f, f.World.Defs.Threats.Burial.LieDays);
        Assert.Equal(0, f.World.BodyCount);
        Assert.Contains(f.World.EventLog, e => e.EventId == "unburied" && e.Bad);
    }

    [Fact]
    public void AFullCemeteryTakesNobodyAndGravesDoNotOverlap()
    {
        var f = Village(0);
        var id = Build(f, "cemetery", new Vec2(40, 40));
        var def = f.World.Defs.Building("cemetery");
        var plot = f.World.GetBuilding(id)!.Footprint;
        var spots = Enumerable.Range(0, def.Graves).Select(i => BurialRules.GraveSpot(def, plot, i)).ToList();
        Assert.All(spots, p => Assert.True(plot.Contains(p)));
        for (var i = 0; i < spots.Count; i++) for (var j = 0; j < i; j++) Assert.True(spots[i].DistanceTo(spots[j]) > 1.9);
        for (var i = 0; i < def.Graves; i++) f.World.GetState(id)!.Graves.Add(new Grave(i + 1, "x", 1, "wolf"));
        Assert.Equal(0, BurialRules.FreePlaces(f.World, id));
        Assert.False(BurialRules.HasRoom(f.World));
    }

    [Fact]
    public void AllOfItIsSaved()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        w.ThreatsEnabled = false;
        var id = w.AddBuilding("cemetery", w.Map.StartPosition + new Vec2(24, 24), 0, complete: true).Id;
        w.GetState(id)!.Graves.Add(new Grave(500, "Давній", 1, "fever"));
        var people = w.Settlers.ToList();
        w.Die(people[0], "wolf", 0);
        w.HurtSettler(people[1], 0.6 * w.MaxHpOf(people[1]), "wolf");
        (people[2].Lame, people[2].Scar, people[2].Grief, people[2].GriefFor) = (true, "troll", 2, people[0].Id.Value);
        for (var i = 0; i < 400 && !w.Bodies.Any(b => b.Carried); i++) sim.StepOnce();
        Assert.True(w.Bodies.Single().Carried);
        var file = SaveFile.Write(sim);
        var back = SaveFile.Load(TestData.Defs, file);
        var body = back.World.Bodies.Single();
        Assert.Equal((people[0].Id, people[0].Name, true, w.Bodies.Single().Bearer), (body.Id, body.Name, body.Carried, body.Bearer));
        Assert.Equal(people[1].Wound!.DaysLeft, back.World.GetSettler(people[1].Id)!.Wound!.DaysLeft);
        var lame = back.World.GetSettler(people[2].Id)!;
        Assert.Equal((true, "troll", people[2].Grief, people[2].GriefFor), (lame.Lame, lame.Scar, lame.Grief, lame.GriefFor));
        for (var i = 0; i < 2000; i++) { sim.StepOnce(); back.StepOnce(); }
        Assert.Equal(2, w.GetState(id)!.Graves.Count);
        Assert.Equal(w.GetState(id)!.Graves, back.World.GetState(id)!.Graves);

        var old = SaveFile.Load(TestData.Defs, SnowAndIceTests.Downgrade(file, 20, x =>
        {
            x.AsObject().Remove("Bodies");
            foreach (var s in x["Settlers"]!.AsArray())
            {
                foreach (var key in new[] { "Wound", "Lame", "Scar", "Grief", "GriefFor" }) s!.AsObject().Remove(key);
                s!["Plan"]!.AsArray().Clear();
                s["Reservations"]!.AsArray().Clear();
                s["StepIndex"] = 0;
            }
        }));
        Assert.Equal(0, old.World.BodyCount);
        Assert.All(old.World.Settlers, s => Assert.Null(s.Wound));
    }
}
