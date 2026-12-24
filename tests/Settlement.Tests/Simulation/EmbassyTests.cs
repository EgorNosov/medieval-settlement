using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>The player's own people sent to factions (factions stage Ф3).</summary>
public class EmbassyTests
{
    /// <summary>No random events and, unless asked for, nothing on the road.</summary>
    private static DefDatabase Calm(Func<EmbassySettings, EmbassySettings>? change = null) => TestData.With(s => s with
    {
        Threats = s.Threats with { Events = [] },
        Diplomacy = s.Diplomacy with { Embassy = (change ?? (e => e))(s.Diplomacy.Embassy with { RobberyPerDay = 0, StormPerDay = 0, MeetingPerDay = 0 }) },
    });

    private static EconomyFixture Village(DefDatabase? defs = null, int bread = 100)
    {
        var f = new EconomyFixture(settlers: 5, forest: false, defs: defs ?? Calm());
        f.World.AddToStorages("bread", bread, EconomyFixture.StorePos);
        f.World.AddBuilding("well", new(36, 76), 0, complete: true); // nobody dies of thirst in the long tests
        return f;
    }

    private static Faction F(GameWorld w, string id = "lypova") => w.Diplomacy.Get(id)!;
    private static double Day(GameWorld w) => w.Defs.Calendar.SecondsPerDay;

    private static Embassy Send(EconomyFixture f, EmbassyPurpose purpose, int people = 1, string? resource = null, int amount = 0, bool armed = false, string to = "lypova")
    {
        f.Sim.Enqueue(new SendEmbassyCommand(to, purpose, f.World.Settlers.Take(people).Select(s => s.Id.Value).ToList(), resource, amount, armed));
        f.Sim.StepOnce();
        return Assert.Single(f.World.Diplomacy.Embassies);
    }

    private static void Until(EconomyFixture f, Embassy e, EmbassyPhase phase) => f.RunUntil(() => e.Phase == phase, Day(f.World) * 12);
    private static void UntilHome(EconomyFixture f) => f.RunUntil(() => f.World.Diplomacy.Embassies.Count == 0, Day(f.World) * 14);

    [Fact]
    public void AnEmbassyLeavesTheMapGivesItsGiftAndComesHomeWithNews()
    {
        var f = Village();
        var w = f.World;
        var (lypova, bread) = (F(w), f.Stock("bread"));
        var who = w.Settlers.First();
        var departed = new List<SettlerDeparted>();
        f.Sim.Events.Subscribe<SettlerDeparted>(departed.Add);

        var e = Send(f, EmbassyPurpose.Gift, resource: "bread", amount: 20);
        var food = EmbassyRules.Provisions(w, [who], EmbassyRules.DaysAway(w, lypova))!;
        Assert.Equal(bread - 20 - food.Sum(x => x.Amount), f.Stock("bread"));
        Assert.Equal(EmbassyPhase.Gathering, e.Phase);
        Until(f, e, EmbassyPhase.Going);
        Assert.Equal(4, w.SettlerCount);
        Assert.Same(who, w.GetAway(who.Id));
        Assert.Equal(who.Id, Assert.Single(departed).Id);
        Assert.Equal(0, w.Diplomacy.Get("lypova")!.Deeds.Count(x => x.Kind == DeedKind.Gift)); // still on the road

        Until(f, e, EmbassyPhase.Staying);
        var gift = Assert.Single(lypova.Deeds, x => x.Kind == DeedKind.Gift);
        Assert.Equal(DiplomacyRules.GiftAttitude(w, lypova, "bread", 20) * EmbassyRules.GiftFactor(w, EmbassyRules.Tact(w, who)), gift.Change, 6);
        Assert.Null(lypova.News); // nobody at home knows yet

        UntilHome(f);
        Assert.Equal((5, 0), (w.SettlerCount, w.AwayCount));
        Assert.Null(who.Embassy);
        Assert.NotNull(lypova.News);
        Assert.Equal(Knowledge.News, FactionLore.Report(w, lypova).Knowledge);
        Assert.True(who.Needs[w.Defs.NeedIndex("food")] > 0.5);
    }

    [Fact]
    public void WrongEmbassiesAreRefusedAndCostNothing()
    {
        var f = Village(bread: 8);
        var w = f.World;
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        void Refused(PlacementError why, SendEmbassyCommand command)
        {
            rejected.Clear();
            f.Sim.Enqueue(command);
            f.Sim.StepOnce();
            Assert.Equal(why, Assert.Single(rejected).Reason);
        }
        Refused(PlacementError.NotFound, new("nobody", EmbassyPurpose.Gift, [1], "wood", 10));
        Refused(PlacementError.NotFound, new("lypova", EmbassyPurpose.Gift, [99], "wood", 10));
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Gift, [], "wood", 10));
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Gift, [1, 1], "wood", 10));
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Gift, [1, 2, 3, 4], "wood", 10)); // too many
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Gift, [1])); // a gift of nothing
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Gift, [1], "wood", -10));
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Alliance, [1])); // needs a trade agreement
        Refused(PlacementError.NotAvailable, new("lypova", EmbassyPurpose.Peace, [1], "coins", 10)); // no war
        Refused(PlacementError.NotEnoughResources, new("lypova", EmbassyPurpose.Gift, [1], "bread", 8)); // nothing left to eat on the way
        Refused(PlacementError.NotEnoughResources, new("lypova", EmbassyPurpose.Gift, [1], "wood", 10, Armed: true)); // no spears
        Assert.Equal((8, 100), (f.Stock("bread"), f.Stock("wood")));
        Assert.Empty(w.Diplomacy.Embassies);
    }

    [Fact]
    public void ATreatyDependsOnTheAttitudeAndTheSpeaker()
    {
        var f = Village();
        var w = f.World;
        var lypova = F(w);
        var s = w.Settlers.First();
        s.Mood = 1;
        var happy = EmbassyRules.Tact(w, s);
        s.Mood = 0;
        Assert.Equal(0.5, happy - EmbassyRules.Tact(w, s), 6);
        Assert.True(EmbassyRules.TreatyBonus(w, 1) > 0 && EmbassyRules.TreatyBonus(w, 0) < 0);
        Assert.True(EmbassyRules.PeacePrice(w, lypova, 1) < EmbassyRules.PeacePrice(w, lypova, 0));

        lypova.Attitude = 60;
        var e = Send(f, EmbassyPurpose.TradeAgreement);
        Until(f, e, EmbassyPhase.Staying);
        Assert.True(lypova.TradeAgreement);
        UntilHome(f);

        lypova.TradeAgreement = false;
        lypova.Attitude = -30;
        e = Send(f, EmbassyPurpose.TradeAgreement);
        Until(f, e, EmbassyPhase.Staying);
        Assert.False(lypova.TradeAgreement);
    }

    [Fact]
    public void APeaceEmbassyPaysAndBringsBackTheRest()
    {
        var f = Village();
        var w = f.World;
        var lypova = F(w);
        DiplomacyRules.DeclareWar(w, lypova, byPlayer: false);
        lypova.Strength = 0.1; // no war bands meanwhile
        w.ThreatsEnabled = false;
        var price = DiplomacyRules.PeaceTribute(w, lypova) + 20;
        w.AddToStorages("coins", price, EconomyFixture.StorePos);
        var e = Send(f, EmbassyPurpose.Peace, resource: "coins", amount: price);
        Assert.Equal(0, f.Stock("coins"));
        Until(f, e, EmbassyPhase.Staying);
        Assert.Equal(Stance.Peace, lypova.Stance);
        Assert.InRange(e.Amount, 1, price - 1);
        var rest = e.Amount;
        UntilHome(f);
        Assert.Equal(rest, f.Stock("coins"));
    }

    [Fact]
    public void WarriorsLetAPeaceEmbassyToTheirLordPass()
    {
        var f = Village();
        var w = f.World;
        var lypova = F(w);
        DiplomacyRules.DeclareWar(w, lypova, byPlayer: false);
        w.AddToStorages("coins", 120, EconomyFixture.StorePos);
        var e = Send(f, EmbassyPurpose.Peace, resource: "coins", amount: 120);
        var who = w.Settlers.First();
        // Warriors of its faction at the very door, for as long as the journey to the road takes.
        w.StartRaid("war", w.Defs.Diplomacy.WarEnemy, who.Position, 3, f.Sim.GameSeconds, "lypova");
        var warrior = w.Enemies.First();
        Assert.True(EmbassyRules.LetsPass(w, warrior, who));
        Assert.All(w.Settlers.Skip(1), s => Assert.False(EmbassyRules.LetsPass(w, warrior, s)));
        Until(f, e, EmbassyPhase.Going);
        Assert.Equal(1, who.Health, 6);
        var others = w.StartRaid("war", w.Defs.Diplomacy.WarEnemy, w.Map.StartPosition, 1, f.Sim.GameSeconds, "chornogor");
        Assert.False(EmbassyRules.LetsPass(w, w.Enemies.Single(x => x.Raid == others.Id), who));
    }

    [Fact]
    public void WarMakesHostagesOfAnEmbassyAndARansomFreesThem()
    {
        var f = Village();
        var w = f.World;
        w.ThreatsEnabled = false;
        var e = Send(f, EmbassyPurpose.Gift, people: 2, resource: "wood", amount: 10);
        Until(f, e, EmbassyPhase.Staying);
        f.Sim.Enqueue(new DeclareWarCommand("lypova"));
        f.Sim.StepOnce();
        Assert.Equal(EmbassyPhase.Held, e.Phase);
        f.Run(Day(w) * 3);
        Assert.Equal((EmbassyPhase.Held, 2), (e.Phase, w.AwayCount));

        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        f.Sim.Enqueue(new RansomEmbassyCommand(e.Id));
        f.Sim.StepOnce();
        Assert.Equal(PlacementError.NotEnoughResources, Assert.Single(rejected).Reason);
        w.AddToStorages("coins", EmbassyRules.Ransom(w, e), EconomyFixture.StorePos);
        f.Sim.Enqueue(new RansomEmbassyCommand(e.Id));
        f.Run(1.2);
        Assert.Equal(0, f.Stock("coins"));
        Assert.Equal(EmbassyPhase.Returning, e.Phase);
        Assert.Equal(e.RoadDays, e.End - e.Start, 6);
        UntilHome(f);
        Assert.Equal(5, w.SettlerCount);
    }

    [Fact]
    public void PeaceFreesHostagesAndThoseOnTheRoadAreSeizedAtTheGate()
    {
        var f = Village();
        var w = f.World;
        w.ThreatsEnabled = false;
        var e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        Until(f, e, EmbassyPhase.Going);
        DiplomacyRules.DeclareWar(w, F(w), byPlayer: false);
        Assert.Equal(EmbassyPhase.Going, e.Phase);
        Until(f, e, EmbassyPhase.Held);
        DiplomacyRules.MakePeace(w, F(w));
        UntilHome(f);
        Assert.Equal((5, 0), (w.SettlerCount, w.AwayCount));
    }

    [Fact]
    public void AnEmbassyCalledBackBringsItsCargoHome()
    {
        var f = Village();
        var w = f.World;
        var e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        f.Sim.Enqueue(new RecallEmbassyCommand(e.Id)); // at once: they never leave
        f.Run(1.2);
        Assert.Empty(w.Diplomacy.Embassies);
        Assert.Equal((100, 5), (f.Stock("wood"), w.SettlerCount));
        Assert.All(w.Settlers, s => Assert.Null(s.Embassy));

        e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        Until(f, e, EmbassyPhase.Going);
        f.Run(Day(w) * 0.5);
        var reached = EmbassyRules.Reached(e, f.Sim.GameSeconds / Day(w));
        f.Sim.Enqueue(new RecallEmbassyCommand(e.Id));
        f.Run(1.2);
        Assert.Equal(EmbassyPhase.Returning, e.Phase);
        Assert.Equal(reached, EmbassyRules.Reached(e, f.Sim.GameSeconds / Day(w)), 0.02); // from where they were
        UntilHome(f);
        Assert.Equal((100, 5), (f.Stock("wood"), w.SettlerCount));
        Assert.DoesNotContain(F(w).Deeds, x => x.Kind == DeedKind.Gift);
    }

    [Fact]
    public void RobbersTakeCargoAndWoundButArmedPeopleDriveThemOff()
    {
        var defs = Calm(e => e with { RobberyPerDay = 1, ArmedRobbery = 0 });
        var f = Village(defs);
        f.World.ThreatsEnabled = true;
        f.World.AddToStorages("spears", 1, EconomyFixture.StorePos);
        var e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 20, armed: true);
        var who = f.World.Settlers.First();
        Assert.Equal(0, f.Stock("spears"));
        Until(f, e, EmbassyPhase.Staying);
        Assert.Equal(20, F(f.World).Deeds.Single(x => x.Kind == DeedKind.Gift).Amount);
        UntilHome(f);
        Assert.Equal(1, f.Stock("spears"));
        Assert.True(who.Health > 0.9);

        // Unarmed and robbed every day: sooner or later nobody is left.
        f = Village(defs);
        f.World.ThreatsEnabled = true;
        var died = new List<SettlerDied>();
        f.Sim.Events.Subscribe<SettlerDied>(died.Add);
        e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 20);
        Until(f, e, EmbassyPhase.Going);
        f.RunUntil(() => e.Rolls == 1, Day(f.World) * 2);
        Assert.Equal(10, e.Amount);
        Assert.Equal(1 - defs.Diplomacy.Embassy.Wound, EmbassyRules.People(f.World, e).Single().Health, 6);
        UntilHome(f);
        Assert.Equal("bandit", Assert.Single(died).Cause);
        Assert.Equal((4, 0), (f.World.SettlerCount, f.World.AwayCount));
        Assert.Contains(f.World.EventLog, x => x.EventId == LogEntry.Diplomacy && x.Text.Contains("загинуло"));
    }

    [Fact]
    public void StormsDelayAndMeetingsBringNewsOfOthers()
    {
        var f = Village(Calm(e => e with { StormPerDay = 1 }));
        var e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        Until(f, e, EmbassyPhase.Going);
        f.RunUntil(() => e.Rolls == 1, Day(f.World));
        Assert.Equal(e.RoadDays + f.World.Defs.Diplomacy.Embassy.StormDelay, e.End - e.Start, 6);

        f = Village(Calm(x => x with { MeetingPerDay = 1 }));
        e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        Until(f, e, EmbassyPhase.Staying);
        Assert.Contains(f.World.Diplomacy.Factions, x => x.Id != "lypova" && x.News is not null);
    }

    [Fact]
    public void ThoseAwayKeepTheirBedAndNobodyGivesThemWork()
    {
        var f = Village();
        var w = f.World;
        var house = w.AddBuilding("house", new(70, 75), 0, complete: true).Id;
        f.Run(2);
        var who = w.Settlers.First();
        Assert.Equal(house, who.Home);
        var e = Send(f, EmbassyPurpose.Gift, resource: "wood", amount: 10);
        w.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true);
        f.Run(2);
        Assert.Null(who.Workplace);
        Until(f, e, EmbassyPhase.Going);
        Assert.Contains(who.Id, w.GetState(house)!.Residents);
        w.RemoveBuilding(house);
        Assert.Null(who.Home);
        UntilHome(f);
        Assert.Contains(who, w.Settlers);
    }

    [Fact]
    public void ASaveKeepsEmbassiesAndGoesOnTheSameWay()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        w.AddToStorages("bread", 90, w.Map.StartPosition);
        sim.Enqueue(new SendEmbassyCommand("lypova", EmbassyPurpose.Gift, w.Settlers.Take(2).Select(s => s.Id.Value).ToList(), "bread", 10));
        sim.Enqueue(new RecallEmbassyCommand(1));
        sim.Update(0); // on pause: called off, but nobody has turned round yet
        Assert.True(SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World.Diplomacy.Embassies.Single().Recalled);
        for (var i = 0; i < 20; i++) sim.StepOnce();
        Assert.Empty(w.Diplomacy.Embassies);

        sim.Enqueue(new SendEmbassyCommand("lypova", EmbassyPurpose.Gift, w.Settlers.Take(2).Select(s => s.Id.Value).ToList(), "bread", 10));
        for (var i = 0; i < Day(w) * 10 * 3 && w.AwayCount < 2; i++) sim.StepOnce();
        Assert.Equal(2, w.AwayCount);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        static string State(GameSimulation s) => JsonSerializer.Serialize(s.World.Diplomacy) + string.Join(";", s.World.Away.Select(x => (x.Id, x.Name, x.Health, x.Embassy)));
        Assert.Equal(State(sim), State(loaded));
        for (var i = 0; i < Day(w) * 10 * 2; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(State(sim), State(loaded));
    }

    [Fact]
    public void AFactionsCaravanIsOnTheRoadBeforeItComes()
    {
        var f = Village();
        var w = f.World;
        w.CompleteResearch("commerce");
        w.AddBuilding("trading_post", new(70, 80), 0, complete: true);
        ClimateTests.SetClimate(w, "spring");
        w.LastCaravanDay = w.Day;
        f.Run(1);
        var journey = Assert.Single(w.Diplomacy.Journeys, j => j.Kind == PartyKind.Caravan);
        Assert.Equal(w.Day + w.Defs.Trade.IntervalDays, journey.ArrivesDay);
        Assert.Empty(w.Caravans);
        var spawned = new List<CaravanSpawned>();
        f.Sim.Events.Subscribe<CaravanSpawned>(spawned.Add);
        f.RunUntil(() => spawned.Count > 0, Day(w) * (w.Defs.Trade.IntervalDays + 1));
        Assert.Equal((journey.Faction, journey.ArrivesDay), (spawned[0].Caravan.Faction, w.Day));

        // A war turns the merchants back.
        f.RunUntil(() => w.Diplomacy.Journeys.Any(j => j.Kind == PartyKind.Caravan), Day(w) * 3);
        DiplomacyRules.DeclareWar(w, F(w, w.Diplomacy.Journeys.First(j => j.Kind == PartyKind.Caravan).Faction), byPlayer: false);
        Assert.DoesNotContain(w.Diplomacy.Journeys, j => j.Kind == PartyKind.Caravan);
    }
}
