using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>The bell, going together, carrying the wounded and the day of memory (ideas after С2).</summary>
public class NeighbourTests
{
    private static EconomyFixture Village(int settlers) => new(settlers, wood: 0, stone: 0, forest: false);
    private static BuildingId Build(EconomyFixture f, string def, Vec2 at) => f.World.AddBuilding(def, at, 0, complete: true).Id;
    private static void Content(EconomyFixture f) { foreach (var s in f.World.Settlers) Array.Fill(s.Needs, 1.0); }

    private static Enemy Enemy(EconomyFixture f, string def, Vec2 at) => f.World.GetEnemy(CombatTests.Spawn(f, def, 1, at).Members[0])!;

    private static Settler Wound(EconomyFixture f, Vec2 at, double health = 0.3)
    {
        var s = f.World.AddSettler("human", at);
        Content(f);
        f.World.HurtSettler(s, (1 - health) * f.World.MaxHpOf(s), "wolf");
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABellSendsPeopleHomeBeforeTheEnemyIsNear(bool bell)
    {
        var f = Village(3);
        if (bell) Build(f, "belfry", new Vec2(50, 70));
        var enemy = Enemy(f, "troll", new Vec2(108, 100)); // slow, and far beyond the alarm radius
        f.Run(1);
        Assert.True(f.World.Settlers.All(s => s.Position.DistanceTo(enemy.Position) > f.World.Defs.Threats.AlarmRadius));
        Assert.Equal(bell, AlarmRules.Tolling(f.World).Count == 1);
        Assert.All(f.World.Settlers, s => Assert.Equal(bell, s.Activity == SettlerActivity.Hiding));
        f.World.RemoveEnemy(enemy.Id);
        f.Run(30);
        Assert.Empty(AlarmRules.Tolling(f.World));
        Assert.All(f.World.Settlers, s => Assert.False(s.Hiding));
    }

    [Fact]
    public void ABellIsSilentForThievesUntilFinishedAndOutOfHearing()
    {
        var f = Village(1);
        var site = f.World.AddBuilding("belfry", new Vec2(50, 70), 0, complete: false).Id;
        var thief = Enemy(f, "thief", new Vec2(70, 70));
        Assert.False(AlarmRules.Tolls(f.World, site));
        var bell = Build(f, "belfry", new Vec2(60, 80));
        Assert.False(AlarmRules.Tolls(f.World, bell));
        f.World.RemoveEnemy(thief.Id);
        Enemy(f, "bandit", new Vec2(100, 80));
        Assert.True(AlarmRules.Tolls(f.World, bell));
        Assert.False(AlarmRules.Tolls(f.World, site));
        var bells = AlarmRules.Tolling(f.World);
        var hearing = f.World.Defs.Building("belfry").Alarm!.Hearing;
        Assert.True(AlarmRules.Hears(f.World, bells, new Vec2(60 + hearing - 1, 80)));
        Assert.False(AlarmRules.Hears(f.World, bells, new Vec2(60 + hearing + 1, 80)));
    }

    [Fact]
    public void AKillingWithoutABellIsAReasonToBuildOne()
    {
        var f = Village(3);
        void Kill() { var s = f.World.Settlers.First(); (s.Health, s.HarmCause) = (0, "wolf"); f.Run(1); }
        Kill();
        Kill();
        Assert.Single(f.World.EventLog, e => e.EventId == Chronicle.NoBell);
    }

    [Fact]
    public void WolvesTakeTheLonelyOneAndShunCompany()
    {
        var f = Village(0);
        var w = f.World;
        var three = Enumerable.Range(0, 3).Select(i => w.AddSettler("human", new Vec2(40 + i * 2, 20))).ToList();
        var lonely = w.AddSettler("human", new Vec2(90, 90));
        Assert.Equal(2, AlarmRules.Companions(w, three[0]));
        Assert.Equal(lonely, AlarmRules.Prey(w, w.Settlers, new Vec2(40, 26)));
        Assert.Null(AlarmRules.Prey(w, three, new Vec2(40, 26)));
        // Two together look farther away than they are, but are not safe.
        var two = three.Take(2).ToList();
        three[2].Position = new Vec2(10, 110);
        Assert.Equal(two[0], AlarmRules.Prey(w, two, new Vec2(40, 26)));
        Assert.Equal(lonely, AlarmRules.Prey(w, [.. two, lonely], new Vec2(63, 53)));
    }

    [Fact]
    public void WoodcuttersSetOutTogetherInTheSeasonOfBeasts()
    {
        double Together(string season)
        {
            var f = new EconomyFixture(2, wood: 0, stone: 0);
            f.World.Creative.Enabled = true;
            f.World.ThreatsEnabled = true;
            f.World.Creative.Season = f.World.Defs.Seasons.ToList().FindIndex(s => s.Id == season);
            Build(f, "woodcutter", EconomyFixture.WoodcutterPos);
            var (near, all) = (0, 0);
            var waited = false;
            for (var i = 0; i < 600; i++)
            {
                Content(f);
                f.Run(0.5);
                waited |= f.World.Settlers.Any(s => s.Activity == SettlerActivity.Gathering);
                if (i < 200 || f.World.EnemyCount > 0) continue;
                all++;
                var both = f.World.Settlers.ToList();
                if (both[0].Position.DistanceTo(both[1].Position) <= f.World.Defs.Threats.Company.Radius) near++;
            }
            Assert.Equal(season == "winter", AlarmRules.BeastSeason(f.World));
            Assert.Equal(season == "winter", waited);
            Assert.True(f.World.StockTotal("wood") > 0);
            return (double)near / all;
        }
        Assert.True(Together("winter") > 0.8);
        Together("summer");
    }

    [Fact]
    public void ANeighbourCarriesTheBadlyWoundedToTheHealer()
    {
        var f = Village(2);
        var healer = Build(f, "healer", new Vec2(30, 60));
        Content(f);
        f.Run(5);
        Assert.Single(f.World.GetState(healer)!.Workers);
        var s = Wound(f, new Vec2(75, 60));
        for (var i = 0; i < 400 && s.Carrier is null; i++) { Content(f); f.Run(0.1); }
        var bearer = f.World.GetSettler(s.Carrier!.Value)!;
        Assert.DoesNotContain(bearer.Id, f.World.GetState(healer)!.Workers);
        f.Run(3);
        Assert.Equal(SettlerActivity.BeingCarried, s.Activity);
        Assert.True(s.Position.DistanceTo(bearer.Position) < 1);
        for (var i = 0; i < 100 && s.Carrier is not null; i++) { Content(f); f.Run(0.5); }
        Assert.Contains(f.World.EventLog, e => e.EventId == "carried");
        for (var i = 0; i < 100 && !s.Wound!.Treated; i++) { Content(f); f.Run(0.5); }
        Assert.True(s.Wound!.Treated);
        Assert.DoesNotContain(bearer.Reservations, r => r.Kind == ReservationKind.Rescue);
    }

    [Fact]
    public void AScaredBearerSetsTheWoundedDownAndLightWoundsWalk()
    {
        var f = Village(2);
        Build(f, "healer", new Vec2(30, 60));
        Content(f);
        f.Run(5);
        var light = Wound(f, new Vec2(75, 80), 0.6);
        var s = Wound(f, new Vec2(75, 60));
        for (var i = 0; i < 400 && s.Carrier is null; i++) { Content(f); f.Run(0.1); }
        Assert.Null(light.Carrier);
        var bearer = f.World.GetSettler(s.Carrier!.Value)!;
        f.World.AbortPlan(bearer);
        Assert.Null(s.Carrier);
        Assert.Empty(bearer.Reservations);
        // Picked up again, it dies in the arms and falls there.
        for (var i = 0; i < 400 && s.Carrier is null; i++) { Content(f); f.Run(0.1); }
        s.Health = 0;
        f.Run(3);
        Assert.Single(f.World.Bodies);
        Assert.All(f.World.Settlers, x => Assert.DoesNotContain(x.Reservations, r => r.Kind == ReservationKind.Rescue));
    }

    [Fact]
    public void OnTheDayOfMemoryEverybodyVisitsTheGravesOnce()
    {
        var f = Village(4);
        var w = f.World;
        var rules = w.Defs.Threats.Memorial;
        var day = w.Defs.Calendar.SecondsPerDay;
        w.ThreatsEnabled = false;
        var yard = Build(f, "cemetery", new Vec2(60, 60));
        var date = w.Defs.SeasonStartDay(w.Defs.Seasons.ToList().FindIndex(s => s.Id == rules.Season)) + rules.Day - 1;
        while (w.Day < date - 1) { Content(f); f.Run(day / 10); }
        Assert.False(MemorialRules.IsDay(w));
        w.GetState(yard)!.Graves.Add(new Grave(500, "Давній", 1, "fever"));
        while (w.Day < date) { Content(f); f.Run(day / 100); }
        Assert.True(MemorialRules.IsDay(w));
        Assert.Contains(w.EventLog, e => e.EventId == Chronicle.Memorial);
        for (var i = 0; i < 80; i++) { Content(f); f.Run(1); }
        Assert.All(w.Settlers, s => Assert.True(MemorialRules.Remembered(w, s)));
        Assert.All(w.Settlers, s => Assert.Equal(rules.Mood, MemorialRules.Mood(w, s, w.Day + 0.5)));
        Assert.All(w.Settlers, s => Assert.NotEqual(SettlerActivity.Remembering, s.Activity));
        Assert.Equal(0, MemorialRules.Mood(w, w.Settlers.First(), w.Day + rules.Days));
    }

    [Fact]
    public void TheCarriedAndTheDayOfMemoryAreSaved()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        w.ThreatsEnabled = false;
        var people = w.Settlers.ToList();
        w.HurtSettler(people[1], 0.7 * w.MaxHpOf(people[1]), "wolf");
        var bearer = people[2];
        w.AbortPlan(bearer);
        bearer.Reservations.Add(new Reservation(ReservationKind.Rescue) { Amount = people[1].Id.Value });
        bearer.Plan.Add(new TaskStep(StepKind.MoveTo) { Point = w.Map.StartPosition, Activity = SettlerActivity.CarryingWounded });
        bearer.Plan.Add(new TaskStep(StepKind.LayWounded) { Amount = people[1].Id.Value, Activity = SettlerActivity.CarryingWounded });
        people[1].Carrier = bearer.Id;
        people[0].MemorialDay = 3;
        var file = SaveFile.Write(sim);
        var back = SaveFile.Load(TestData.Defs, file);
        Assert.Equal(bearer.Id, back.World.GetSettler(people[1].Id)!.Carrier);
        Assert.Equal(3, back.World.GetSettler(people[0].Id)!.MemorialDay);
        for (var i = 0; i < 1000; i++) { sim.StepOnce(); back.StepOnce(); }
        Assert.Equal(w.Settlers.Select(s => s.Position), back.World.Settlers.Select(s => s.Position));
        Assert.Null(people[1].Carrier);

        var old = SaveFile.Load(TestData.Defs, SnowAndIceTests.Downgrade(file, 21, x =>
        {
            foreach (var s in x["Settlers"]!.AsArray()) { s!.AsObject().Remove("Carrier"); s.AsObject().Remove("MemorialDay"); }
        }));
        Assert.All(old.World.Settlers, s => { Assert.Null(s.Carrier); Assert.Null(s.MemorialDay); });
    }

    /// <summary>A starving village once died beside a full granary: the older workshops had taken all the hands.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InAFamineTheMillGetsPeopleBeforeOlderWorkshops(bool grain)
    {
        var f = Village(1);
        var tailor = Build(f, "tailor", new Vec2(60, 60));
        var mill = Build(f, "mill", new Vec2(75, 60));
        f.World.Storages().First().Storage.Add(grain ? "grain" : "stone", 50);
        f.Run(1);
        Assert.Single(f.World.GetState(tailor)!.Workers);
        f.World.Settlers.Single().Needs[f.World.Defs.NeedIndex("food")] = 0;
        f.Run(3);
        Assert.True(f.World.Famine);
        Assert.Equal(grain ? 1 : 0, f.World.GetState(mill)!.Workers.Count);
    }

    [Fact]
    public void TheFoodLineAdvisesAReserveWhereThreatsAreAbout()
    {
        var f = Village(4);
        var w = f.World;
        // Just enough until the harvest, and nothing for thieves.
        for (var i = 0; i < 1000 && FoodOutlookRules.Of(w).Missing > 0; i++) w.Storages().First().Storage.Add("grain", 2);
        var o = FoodOutlookRules.Of(w);
        Assert.Equal(0, o.Missing);
        w.ThreatsEnabled = false;
        Assert.Equal(0, FoodOutlookRules.ShortOfReserve(w, o));
        Assert.Equal("до врожаю вистачить", FoodWatch.Short(w, o));
        w.ThreatsEnabled = true;
        Assert.InRange(FoodOutlookRules.ShortOfReserve(w, o), 0.1, o.UsePerDay * FoodOutlookRules.ThreatReserve(w));
        Assert.Contains("без запасу", FoodWatch.Short(w, o));
        Assert.Contains("грабунки", FoodWatch.Explain(w, o));
        // Advice only: whoever comes does not ask for it.
        Assert.Equal(FoodOutlookRules.AllowsNewcomers(w, 1), Settled(w));

        static bool Settled(GameWorld w)
        {
            w.ThreatsEnabled = false;
            return FoodOutlookRules.AllowsNewcomers(w, 1);
        }
    }
}
