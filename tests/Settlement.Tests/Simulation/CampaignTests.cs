using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>The player's campaigns against towns, allies in them, tribute and the fall of a faction (factions stage Ф6).</summary>
public class CampaignTests
{
    private const string Foe = "chornogor";

    /// <summary>Nothing happens by chance; no luck in battle unless asked for.</summary>
    private static DefDatabase Calm(Func<CampaignSettings, CampaignSettings>? change = null) => TestData.With(s => s with
    {
        Threats = s.Threats with { Events = [] },
        Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        Diplomacy = s.Diplomacy with
        {
            RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0, RelationNoisePerDay = 0, WarFirstRaidDays = 1000,
            Deals = s.Diplomacy.Deals with { GuestChancePerDay = 0, TributeChancePerDay = 0, RefugeesChancePerDay = 0, TheftChancePerDay = 0, HordeMinPeople = 1000 },
            Campaign = (change ?? (c => c))(s.Diplomacy.Campaign with { Luck = 0 }),
        },
    });

    private static EconomyFixture Village(int soldiers = 6, DefDatabase? defs = null, string unit = "infantry", bool war = true)
    {
        var f = new EconomyFixture(settlers: 12, forest: false, defs: defs ?? Calm());
        var w = f.World;
        w.ThreatsEnabled = true;
        w.AddBuilding("well", new(36, 76), 0, complete: true);
        w.AddBuilding("storehouse", new(20, 60), 0, complete: true);
        w.AddBuilding("storehouse", new(20, 40), 0, complete: true);
        w.AddToStorages("bread", 400, EconomyFixture.StorePos);
        var barracks = w.AddBuilding("barracks", new(50, 80), 0, complete: true).Id;
        foreach (var s in w.Settlers.Take(soldiers).ToList()) w.Enlist(s, unit, w.SquadFor(barracks));
        if (war) DiplomacyRules.DeclareWar(w, w.Diplomacy.Get(Foe)!, byPlayer: true);
        return f;
    }

    private static double Day(GameWorld w) => w.Defs.Calendar.SecondsPerDay;
    private static Faction F(EconomyFixture f, string id) => f.World.Diplomacy.Get(id)!;
    private static Town Small(Faction f) => f.Towns.First(t => !t.Capital);
    private static List<int> Men(EconomyFixture f) => [.. f.World.Settlers.Where(s => s.IsSoldier).Select(s => s.Id.Value)];

    private static Embassy March(EconomyFixture f, Town town, int siege = 0, CampaignAim aim = CampaignAim.Plunder, params string[] allies)
    {
        f.Sim.Enqueue(new SendCampaignCommand(Foe, town.Name, Men(f), siege, aim, allies));
        f.Sim.StepOnce();
        return Assert.Single(f.World.Diplomacy.Embassies);
    }

    private static void UntilHome(EconomyFixture f) => f.RunUntil(() => f.World.Diplomacy.Embassies.Count == 0, Day(f.World) * 20);

    private static void Befriend(Faction ally, double relation)
    {
        (ally.TradeAgreement, ally.Alliance, ally.Attitude, ally.Relations[Foe]) = (true, true, 80, relation);
    }

    [Fact]
    public void ATownIsPlunderedAndTheLootComesHome()
    {
        var f = Village();
        var w = f.World;
        var (foe, town) = (F(f, Foe), Small(F(f, Foe)));
        var (people, strength, wealth) = (town.Population, foe.Strength, foe.Wealth);
        var e = March(f, town);
        f.RunUntil(() => e.Phase == EmbassyPhase.Going, Day(w) * 3);
        Assert.Equal(6, w.AwayCount);
        Assert.DoesNotContain(w.Settlers, s => s.IsSoldier); // the village is without its soldiers
        UntilHome(f);
        var report = Assert.Single(w.Diplomacy.Battles);
        Assert.True(report.Won && !report.Fell && !report.Tribute);
        Assert.Equal(6, report.Sent);
        Assert.Equal(6 - report.Dead.Count, w.Settlers.Count(s => s.IsSoldier));
        Assert.True(report.Loot["coins"] > 0);
        Assert.Equal(report.Loot["coins"], f.Stock("coins"));
        Assert.True(town.Population < people && foe.Strength < strength && foe.Wealth < wealth);
        Assert.Contains(foe, w.Diplomacy.Factions);
    }

    [Fact]
    public void ATownPaysEverySeasonWhileThereAreSoldiers()
    {
        var f = Village();
        var w = f.World;
        var town = Small(F(f, Foe));
        March(f, town, aim: CampaignAim.Tribute);
        UntilHome(f);
        Assert.True(town.TributeUntil > w.Day);
        Assert.True(w.Diplomacy.Battles[0].Tribute);
        var coins = f.Stock("coins");
        Assert.True(coins > 0);
        var paid = w.EventLog.Count(e => e.Text.Contains("платить данину"));
        f.RunUntil(() => w.EventLog.Count(e => e.Text.Contains("платить данину")) > paid, Day(w) * 13);
        Assert.True(f.Stock("coins") > coins);
        foreach (var s in w.Settlers.Where(s => s.IsSoldier).ToList()) w.Discharge(s);
        f.RunUntil(() => town.TributeUntil < 0, Day(w) * 13);
        Assert.Contains(w.EventLog, e => e.Text.Contains("відмовляється платити"));
    }

    [Fact]
    public void AWeakForceIsBeatenOffAndLosesMen()
    {
        var f = Village(soldiers: 2, unit: "militia");
        var w = f.World;
        var foe = F(f, Foe);
        March(f, foe.Capital);
        UntilHome(f);
        var report = Assert.Single(w.Diplomacy.Battles);
        Assert.False(report.Won);
        Assert.Empty(report.Loot);
        Assert.Equal(12 - report.Dead.Count, w.SettlerCount);
        Assert.Contains(foe, w.Diplomacy.Factions);
    }

    [Fact]
    public void WhenEverybodyFallsNothingIsLeftBehind()
    {
        // Everybody is hit and too hurt to live through a second blow.
        var f = Village(soldiers: 2, defs: Calm(c => c with { LostLoss = 1, Wound = 1 }), unit: "militia");
        var w = f.World;
        March(f, F(f, Foe).Capital);
        UntilHome(f);
        Assert.Equal(2, w.Diplomacy.Battles[0].Dead.Count);
        Assert.Equal((10, 0), (w.SettlerCount, w.AwayCount));
        Assert.Empty(w.Squads);
        Assert.Contains(w.EventLog, e => e.Text.Contains("ніхто не повернеться"));
    }

    [Fact]
    public void ASiegeWeakensTheDefenceAndTheCapitalIsHeldByAll()
    {
        var f = Village();
        var w = f.World;
        var foe = F(f, Foe);
        Assert.True(CampaignRules.Defence(w, foe, Small(foe), 3) < CampaignRules.Defence(w, foe, Small(foe), 0) * 0.7);
        Assert.Equal(foe.Strength * w.Defs.Diplomacy.Campaign.CapitalWalls, CampaignRules.Defence(w, foe, foe.Capital, 0), 9);
        var e = March(f, Small(foe), siege: 2);
        f.RunUntil(() => e.Phase == EmbassyPhase.Staying, Day(w) * 8);
        Assert.Equal(2 + w.Defs.Diplomacy.Campaign.StormDays, e.End - e.Start, 9);
        Assert.Empty(w.Diplomacy.Battles);
        // The siege can be raised.
        f.Sim.Enqueue(new RecallEmbassyCommand(e.Id));
        UntilHome(f);
        Assert.Empty(w.Diplomacy.Battles);
        Assert.Equal(6, w.Settlers.Count(s => s.IsSoldier));
    }

    [Fact]
    public void AnAllyJoinsOnlyAgainstThoseItIsOnBadTermsWith()
    {
        var f = Village();
        var w = f.World;
        var (ally, foe) = (F(f, "brama"), F(f, Foe));
        AllyRefusal Why(double others = 1000) => CampaignRules.Refuses(w, ally, foe, others, 20);
        Assert.Equal(AllyRefusal.NoAlliance, Why());
        Befriend(ally, 0);
        Assert.Equal(AllyRefusal.GoodTerms, Why());
        ally.Relations[Foe] = -30;
        Assert.Equal(AllyRefusal.None, Why());
        Assert.Equal(AllyRefusal.Afraid, CampaignRules.Refuses(w, ally, foe, 0, 1000));
        ally.AtWarWith = "lypova";
        Assert.Equal(AllyRefusal.OtherWar, Why());
        (ally.AtWarWith, ally.Relations[Foe]) = (Foe, 0); // at war already: terms do not matter
        Assert.Equal(AllyRefusal.None, Why());
        ally.Strength = 0;
        Assert.Equal(AllyRefusal.NoWarriors, Why());
    }

    [Fact]
    public void AnAllyFightsAlongSharesTheLootAndRemembersTheVictory()
    {
        double Coins(bool together)
        {
            var f = Village();
            var w = f.World;
            var ally = F(f, "brama");
            Befriend(ally, -40);
            foreach (var x in new[] { ally }) x.Strength = 40;
            var e = March(f, Small(F(f, Foe)), 0, CampaignAim.Plunder, together ? ["brama", "lypova"] : []);
            Assert.Equal(together ? 1 : 0, e.Allies.Count); // the other is no ally
            Assert.Equal(together ? -55 : -40, ally.Relations[Foe], 6);
            UntilHome(f);
            var report = Assert.Single(w.Diplomacy.Battles);
            Assert.True(report.Won);
            Assert.Equal(together, report.Allied > 0);
            Assert.Equal(together, ally.Deeds.Any(d => d.Kind == DeedKind.FoughtTogether));
            return report.Loot["coins"];
        }
        Assert.InRange(Coins(true), 1, Coins(false) - 1);
    }

    [Fact]
    public void AnAllyWhoBrokeWithThePlayerDoesNotCome()
    {
        var f = Village();
        var ally = F(f, "brama");
        Befriend(ally, -40);
        var e = March(f, Small(F(f, Foe)), 0, CampaignAim.Plunder, "brama");
        Assert.Single(e.Allies);
        ally.Alliance = false;
        UntilHome(f);
        Assert.Equal(0, f.World.Diplomacy.Battles[0].Allied);
        Assert.Contains(f.World.EventLog, x => x.Text.Contains("не прийшли"));
    }

    [Fact]
    public void WithItsCapitalAFactionIsNoMore()
    {
        var f = Village(soldiers: 9);
        var w = f.World;
        var foe = F(f, Foe);
        foe.Strength = 15;
        var (lypova, orda) = (F(f, "lypova"), F(f, "orda"));
        lypova.AtWarWith = Foe;
        w.Diplomacy.Journeys.Add(new Journey { Faction = Foe, Kind = PartyKind.Army, Count = 2, StartDay = 0, ArrivesDay = 90, ToPlayer = true });
        foe.Relations["orda"] = orda.Relations[Foe] = 60;
        March(f, foe.Capital);
        f.RunUntil(() => w.Diplomacy.Fallen.Count > 0, Day(w) * 12);
        Assert.Null(w.Diplomacy.Get(Foe));
        Assert.Same(foe, w.Diplomacy.Find(Foe));
        Assert.Empty(w.Diplomacy.Journeys);
        Assert.Null(lypova.AtWarWith);
        Assert.DoesNotContain(w.Diplomacy.Factions, x => x.Relations.ContainsKey(Foe));
        Assert.Contains(lypova.Deeds, d => d.Kind == DeedKind.FoeFell && d.Change > 0);
        Assert.Contains(orda.Deeds, d => d.Kind == DeedKind.FriendFell && d.Change < 0);

        // The game goes on without it; its people may be taken in.
        UntilHome(f);
        var request = Assert.Single(w.Diplomacy.Requests, r => r.Kind == RequestKind.Refugees);
        var people = w.SettlerCount;
        f.Sim.Enqueue(new AnswerRequestCommand(request.Id, true));
        f.Sim.StepOnce();
        Assert.Equal(people + request.Amount, w.SettlerCount);
        f.Run(Day(w) * 3);
    }

    [Fact]
    public void WithTheBrotherhoodGoneNoBanditsCome()
    {
        var f = Village();
        var w = f.World;
        CampaignRules.Fall(w, F(f, "kaptur"), 0);
        f.Sim.Enqueue(new TriggerEventCommand("bandits"));
        f.Run(2);
        Assert.Empty(w.Raids);
    }

    [Fact]
    public void PeaceTurnsTheArmyBack()
    {
        var f = Village();
        var w = f.World;
        var e = March(f, Small(F(f, Foe)));
        f.RunUntil(() => e.Phase == EmbassyPhase.Going, Day(w) * 3);
        DiplomacyRules.MakePeace(w, F(f, Foe));
        UntilHome(f);
        Assert.Empty(w.Diplomacy.Battles);
        Assert.Equal(12, w.SettlerCount);
    }

    [Fact]
    public void WhoMayNotMarch()
    {
        var f = Village(soldiers: 3);
        var w = f.World;
        var (foe, men) = (F(f, Foe), w.Settlers.Where(s => s.IsSoldier).ToList());
        var town = Small(foe);
        PlacementError Check(IReadOnlyList<Settler> people, int siege = 0) => CampaignRules.Check(w, foe, town, people, siege, CampaignAim.Plunder);
        Assert.Equal(PlacementError.None, Check(men));
        Assert.Equal(PlacementError.NotAvailable, Check([]));
        Assert.Equal(PlacementError.NotAvailable, Check([w.Settlers.First(s => !s.IsSoldier)]));
        Assert.Equal(PlacementError.NotAvailable, Check(men, w.Defs.Diplomacy.Campaign.MaxSiegeDays + 1));
        men[0].Health = 0.3;
        Assert.Equal(PlacementError.NotAvailable, Check(men));
        men[0].Health = 1;
        w.TakeFromStorages("bread", 400, EconomyFixture.StorePos);
        Assert.Equal(PlacementError.NotEnoughResources, Check(men));
        DiplomacyRules.MakePeace(w, foe);
        Assert.Equal(PlacementError.NotAvailable, Check(men));
        // A campaign cannot be passed off as an embassy.
        Assert.Equal(PlacementError.NotAvailable, EmbassyRules.Check(w, foe, EmbassyPurpose.Assault, [w.Settlers.Last()], null, 0, false));
    }

    [Theory]
    [InlineData(EmbassyPhase.Gathering)]
    [InlineData(EmbassyPhase.Going)]
    [InlineData(EmbassyPhase.Staying)]
    public void ACampaignGoesOnTheSameAfterLoading(EmbassyPhase phase)
    {
        var sim = new GameSimulation(Calm(), 777);
        var w = sim.World;
        for (var i = 0; i < 6; i++) w.AddSettler(w.PlayerRace, w.Map.StartPosition);
        w.AddToStorages("bread", 60, w.Map.StartPosition);
        foreach (var s in w.Settlers.Take(5).ToList()) w.Enlist(s, "infantry", w.SquadFor(w.Storages().First().Building.Id));
        CampaignRules.Fall(w, w.Diplomacy.Get("kaptur")!, 2); // stays fallen
        var foe = w.Diplomacy.Get(Foe)!;
        Befriend(w.Diplomacy.Get("brama")!, -40);
        DiplomacyRules.DeclareWar(w, foe, byPlayer: true);
        sim.Enqueue(new SendCampaignCommand(Foe, Small(foe).Name, [.. w.Settlers.Take(5).Select(s => s.Id.Value)], 1, CampaignAim.Plunder, ["brama"]));
        sim.StepOnce();
        var e = Assert.Single(w.Diplomacy.Embassies);
        for (var i = 0; i < Day(w) * 90 && e.Phase != phase; i++) sim.StepOnce();
        Assert.Equal(phase, e.Phase);
        var loaded = SaveFile.Load(w.Defs, SaveFile.Write(sim));
        Assert.Null(loaded.World.Diplomacy.Get("kaptur"));
        static string State(GameSimulation s) => JsonSerializer.Serialize(s.World.Diplomacy) + string.Join(";", s.World.Settlers.Concat(s.World.Away).Select(p => (p.Id, p.Health, p.Position, p.IsSoldier)));
        Assert.Equal(State(sim), State(loaded));
        for (var i = 0; i < Day(w) * 10 * 8; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(State(sim), State(loaded));
        Assert.Single(w.Diplomacy.Battles);
    }
}
