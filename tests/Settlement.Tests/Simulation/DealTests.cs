using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>What single factions do besides gifts and treaties (factions stage Ф4).</summary>
public class DealTests
{
    /// <summary>Nothing happens by chance unless the test asks for it.</summary>
    private static DefDatabase Calm(Func<DealSettings, DealSettings>? change = null) => TestData.With(s => s with
    {
        Threats = s.Threats with { Events = [] },
        Diplomacy = s.Diplomacy with
        {
            RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0,
            Embassy = s.Diplomacy.Embassy with { RobberyPerDay = 0, StormPerDay = 0, MeetingPerDay = 0 },
            Deals = (change ?? (d => d))(s.Diplomacy.Deals with { GuestChancePerDay = 0, TributeChancePerDay = 0 }),
        },
    });

    private static EconomyFixture Village(DefDatabase? defs = null, int bread = 150, int coins = 100, bool forest = false)
    {
        var f = new EconomyFixture(settlers: 5, forest: forest, defs: defs ?? Calm());
        if (bread > 0) f.World.AddToStorages("bread", bread, EconomyFixture.StorePos);
        if (coins > 0) f.World.AddToStorages("coins", coins, EconomyFixture.StorePos);
        f.World.AddBuilding("well", new(36, 76), 0, complete: true);
        f.World.AddBuilding("storehouse", new(20, 60), 0, complete: true); // room for everything
        return f;
    }

    private static double Day(GameWorld w) => w.Defs.Calendar.SecondsPerDay;

    private static Embassy Send(EconomyFixture f, string to, EmbassyPurpose purpose, string? resource = null, int amount = 0, string? product = null, int wanted = 0)
    {
        f.World.Diplomacy.Get(to)!.Attitude = 50;
        f.Sim.Enqueue(new SendEmbassyCommand(to, purpose, [1], resource, amount, Product: product, Wanted: wanted));
        f.Sim.StepOnce();
        return Assert.Single(f.World.Diplomacy.Embassies);
    }

    private static void UntilHome(EconomyFixture f) => f.RunUntil(() => f.World.Diplomacy.Embassies.Count == 0, Day(f.World) * 18);

    [Fact]
    public void GoodsSoldAtTheFairComeHomeAsCoins()
    {
        var f = Village(coins: 0);
        var w = f.World;
        var lypova = w.Diplomacy.Get("lypova")!;
        var e = Send(f, "lypova", EmbassyPurpose.Fair, "bread", 40);
        f.RunUntil(() => e.Phase == EmbassyPhase.Staying, Day(w) * 10);
        var income = e.Amount;
        Assert.Equal("coins", e.Resource);
        Assert.True(income > 40 * w.Defs.Resource("bread").Price, $"{income}"); // dearer than the base price
        Assert.False(DealRules.Free(w, lypova, EmbassyPurpose.Fair, w.Day)); // the next fair is days away
        UntilHome(f);
        Assert.Equal(income, f.Stock("coins"));
        Assert.Equal(1, w.GetSettler(new SettlerId(1))!.Journeys);
    }

    [Fact]
    public void AFairWithoutMoneySendsTheRestHome()
    {
        var f = Village(coins: 0);
        var e = Send(f, "lypova", EmbassyPurpose.Fair, "bread", 40);
        f.RunUntil(() => e.Phase == EmbassyPhase.Going, Day(f.World) * 3);
        var bread = f.Stock("bread");
        f.RunUntil(() => { f.World.Diplomacy.Get("lypova")!.Wealth = 10; return e.Phase == EmbassyPhase.Staying; }, Day(f.World) * 10);
        Assert.InRange(e.Amount, 1, 10);
        Assert.InRange(e.Unsold, 30, 39);
        var unsold = e.Unsold;
        var before = f.Stock("bread");
        UntilHome(f);
        Assert.True(f.Stock("bread") > before - 25 + unsold - 10, $"{bread} {before} {f.Stock("bread")}");
    }

    [Fact]
    public void ALoanIsPaidBackWithInterest()
    {
        var f = Village(coins: 0);
        var w = f.World;
        var lypova = w.Diplomacy.Get("lypova")!;
        Send(f, "lypova", EmbassyPurpose.Loan, wanted: 50);
        UntilHome(f);
        Assert.Equal(50, f.Stock("coins"));
        Assert.Equal(60, DealRules.Owed(lypova));
        f.Sim.Enqueue(new RepayLoanCommand("lypova"));
        f.Sim.StepOnce();
        Assert.NotNull(lypova.Loan); // not enough: nothing taken
        Assert.Equal(50, f.Stock("coins"));
        w.AddToStorages("coins", 20, EconomyFixture.StorePos);
        var before = lypova.Attitude;
        f.Sim.Enqueue(new RepayLoanCommand("lypova"));
        f.Sim.StepOnce();
        Assert.Null(lypova.Loan);
        Assert.Equal(10, f.Stock("coins"));
        Assert.True(lypova.Attitude > before);
    }

    [Fact]
    public void AnUnpaidLoanGrowsThenStopsTheCaravansThenBringsABand()
    {
        var f = Village(coins: 0);
        var w = f.World;
        w.ThreatsEnabled = true;
        var s = w.Defs.Diplomacy.Deals;
        var lypova = w.Diplomacy.Get("lypova")!;
        lypova.Attitude = 60;
        lypova.Loan = new Loan { Owed = 100, Due = 0 };
        f.RunUntil(() => w.Day == 2, Day(w) * 3);
        f.Sim.StepOnce();
        f.Run(2);
        Assert.InRange(lypova.Loan.Owed, 103, 107);
        Assert.Contains(lypova.Deeds, d => d.Kind == DeedKind.LoanOverdue);
        Assert.False(DealRules.KeepsCaravans(w, lypova));
        f.RunUntil(() => w.Day == s.NoCaravansAfter, Day(w) * 3);
        Assert.True(DealRules.KeepsCaravans(w, lypova));
        Assert.Empty(w.Raids);
        f.RunUntil(() => w.Raids.Count > 0, Day(w) * (s.CollectorsAfter + 1));
        Assert.InRange(w.Day, s.CollectorsAfter, s.CollectorsAfter + 1);
        Assert.Equal(s.Collectors, w.Raids[0].Enemy);
        Assert.Equal(Stance.Peace, lypova.Stance); // hired hands: it is no war
    }

    [Fact]
    public void AProtectorIsPaidRegularlyCountsAsAFriendAndLeavesUnpaid()
    {
        var f = Village(coins: 40);
        var w = f.World;
        var s = w.Defs.Diplomacy.Deals;
        var baron = w.Diplomacy.Get("chornogor")!;
        var alone = DiplomacyRules.PlayerPower(w);
        var foe = w.Diplomacy.Get("lisovyky")!;
        var e = Send(f, "chornogor", EmbassyPurpose.Protection, "coins", s.ProtectionPay);
        f.RunUntil(() => e.Phase == EmbassyPhase.Staying, Day(w) * 10);
        Assert.Same(baron, DealRules.Protector(w));
        Assert.True(DiplomacyRules.PlayerPower(w) > alone);
        Assert.Contains(foe.Deeds, d => d.Kind == DeedKind.ProtectedByFoe && d.Change < 0);
        Assert.False(DealRules.Free(w, baron, EmbassyPurpose.Protection, w.Day)); // one protector at a time
        baron.Attitude = -100;
        f.RunUntil(() => f.Stock("coins") == 40 - 2 * s.ProtectionPay, Day(w) * (s.ProtectionEveryDays + 2));
        Assert.Equal(Stance.Peace, baron.Stance); // whom it protects it does not attack
        baron.Attitude = 0;
        f.RunUntil(() => !baron.Protects, Day(w) * (s.ProtectionEveryDays + 2));
        Assert.Equal(40 - 2 * s.ProtectionPay, f.Stock("coins"));
        Assert.Contains(baron.Deeds, d => d.Kind == DeedKind.ProtectionEnded && d.Change < 0);
    }

    [Fact]
    public void AProtectorSendsWarriorsAgainstARaid()
    {
        var f = Village();
        var w = f.World;
        w.Diplomacy.Get("chornogor")!.Protects = true;
        w.Diplomacy.Get("chornogor")!.NextProtectionPay = 100;
        w.ThreatsEnabled = true;
        w.StartRaid("bandits", "bandit", w.EdgeEntry(w.SettlementHeart())!.Value, 2, 0);
        f.Run(1);
        Assert.Contains(w.Diplomacy.Parties, p => p is { Faction: "chornogor", Kind: PartyKind.Reinforcement });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheStrongerBaronDemandsTribute(bool pay)
    {
        var f = Village(Calm(d => d with { TributeChancePerDay = 1, TributeFromDay = 1 }));
        var w = f.World;
        w.ThreatsEnabled = true;
        var baron = w.Diplomacy.Get("chornogor")!;
        f.RunUntil(() => w.Diplomacy.Requests.Any(r => r.Kind == RequestKind.Tribute), Day(w) * 10);
        var r = Assert.Single(w.Diplomacy.Requests);
        Assert.Equal("chornogor", r.Faction);
        var (coins, before) = (f.Stock("coins"), baron.Attitude);
        f.Sim.Enqueue(new AnswerRequestCommand(r.Id, pay));
        f.Sim.StepOnce();
        Assert.Equal(pay ? coins - r.Amount : coins, f.Stock("coins"));
        Assert.Equal(pay, baron.Attitude > before);
        Assert.Equal(Stance.Peace, baron.Stance); // a refusal is no war yet
    }

    [Fact]
    public void AWeakBaronDemandsNothing()
    {
        var f = Village(Calm(d => d with { TributeChancePerDay = 1, TributeFromDay = 1 }));
        f.World.ThreatsEnabled = true;
        f.RunUntil(() =>
        {
            f.World.Diplomacy.Get("chornogor")!.Strength = 0;
            return f.World.Day >= 4;
        }, Day(f.World) * 5);
        Assert.DoesNotContain(f.World.Diplomacy.Journeys, j => j.Request?.Kind == RequestKind.Tribute);
    }

    [Fact]
    public void ThingsMadeToOrderAreBroughtHome()
    {
        var f = Village();
        var w = f.World;
        var price = DealRules.Price(w, EmbassyPurpose.Order, "spears", 3);
        Send(f, "brama", EmbassyPurpose.Order, "coins", price, "spears", 3);
        Assert.Equal(100 - price, f.Stock("coins"));
        UntilHome(f);
        Assert.Equal(3, f.Stock("spears"));
        Assert.Equal(100 - price, f.Stock("coins"));
    }

    [Fact]
    public void AHerbalistLearntFromTheForestFolkHelpsTheSick()
    {
        var f = Village();
        var w = f.World;
        var price = w.Defs.Diplomacy.Deals.LearnPrice;
        Send(f, "lisovyky", EmbassyPurpose.Learn, "coins", price);
        UntilHome(f);
        var pupil = w.GetSettler(new SettlerId(1))!;
        Assert.True(pupil.Herbalist);
        Assert.True(DealRules.HasHerbalist(w));

        double Left(bool herbs)
        {
            pupil.Herbalist = herbs;
            var s = w.GetSettler(new SettlerId(2))!;
            (s.Disease, s.DiseaseLeft, s.Health) = (w.Defs.Threats.Diseases[0].Id, 5, 1);
            f.Run(Day(w) * 0.1);
            return s.DiseaseLeft;
        }
        var (with, without) = (5 - Left(true), 5 - Left(false));
        Assert.Equal(w.Defs.Diplomacy.Deals.HerbalistCure, with / without, 1);
    }

    [Fact]
    public void DealsAreMadeOnlyWithTheRightFactionAndCargo()
    {
        var f = Village();
        var w = f.World;
        PlacementError Check(string to, EmbassyPurpose purpose, string? resource = null, int amount = 0, string? product = null, int wanted = 0) =>
            EmbassyRules.Check(w, w.Diplomacy.Get(to)!, purpose, [w.Settlers.First()], resource, amount, false, product, wanted);
        Assert.Equal(PlacementError.None, Check("lypova", EmbassyPurpose.Loan, wanted: 50));
        Assert.Equal(PlacementError.NotAvailable, Check("brama", EmbassyPurpose.Loan, wanted: 50));
        Assert.Equal(PlacementError.NotAvailable, Check("lypova", EmbassyPurpose.Loan, wanted: 0));
        Assert.Equal(PlacementError.NotAvailable, Check("lypova", EmbassyPurpose.Loan, wanted: 100000));
        Assert.Equal(PlacementError.NotAvailable, Check("lypova", EmbassyPurpose.Fair, "coins", 10));
        Assert.Equal(PlacementError.NotAvailable, Check("lypova", EmbassyPurpose.Fair, "bread", 1000));
        Assert.Equal(PlacementError.NotAvailable, Check("brama", EmbassyPurpose.Order, "coins", 1, "spears", 3)); // too little
        Assert.Equal(PlacementError.NotAvailable, Check("brama", EmbassyPurpose.Order, "coins", 9, "bread", 3)); // makes no bread
        Assert.Equal(PlacementError.NotAvailable, Check("chornogor", EmbassyPurpose.Protection, "coins", 1));
        w.Diplomacy.Get("lypova")!.Loan = new Loan { Owed = 1, Due = 50 };
        Assert.Equal(PlacementError.NotAvailable, Check("lypova", EmbassyPurpose.Loan, wanted: 50)); // one at a time
    }

    [Fact]
    public void ARefusedDealCostsNothing()
    {
        var f = Village();
        var w = f.World;
        var e = Send(f, "lisovyky", EmbassyPurpose.Learn, "coins", w.Defs.Diplomacy.Deals.LearnPrice);
        f.RunUntil(() => { w.Diplomacy.Get("lisovyky")!.Attitude = -40; return e.Phase == EmbassyPhase.Staying; }, Day(w) * 10);
        UntilHome(f);
        Assert.Equal(100, f.Stock("coins"));
        Assert.False(DealRules.HasHerbalist(w));
    }

    [Fact]
    public void JourneysMakeABetterSpeaker()
    {
        var w = Village().World;
        var s = w.Settlers.First();
        var born = EmbassyRules.Eloquence(w, s);
        s.Journeys = 1;
        Assert.Equal(Math.Min(1, born + w.Defs.Diplomacy.Embassy.PracticePerJourney), EmbassyRules.Eloquence(w, s), 9);
        s.Journeys = 100;
        Assert.Equal(Math.Min(1, born + w.Defs.Diplomacy.Embassy.MaxPractice), EmbassyRules.Eloquence(w, s), 9);
    }

    [Theory]
    [InlineData("lypova")]
    [InlineData("chornogor")]
    [InlineData("lisovyky")]
    [InlineData("brama")]
    public void EveryFriendlyFactionSendsItsSpecialist(string id)
    {
        var f = Village(Calm(d => d with { GuestChancePerDay = 1 }));
        var w = f.World;
        var smithy = w.AddBuilding("smithy", new(60, 76), 0, complete: true).Id;
        w.Diplomacy.Get(id)!.Attitude = 90;
        Party? guest = null;
        f.RunUntil(() => (guest = w.Diplomacy.Parties.FirstOrDefault(p => p is { Kind: PartyKind.Guest, Phase: PartyPhase.Staying })) is not null, Day(w) * 12);
        Assert.Equal(id, guest!.Faction);
        var helps = id switch
        {
            "lypova" => DealRules.ConstructionFactor(w) > 1,
            "chornogor" => DealRules.SoldierAttack(w) > 1,
            "lisovyky" => DealRules.HasHerbalist(w),
            _ => DealRules.WorkFactor(w, smithy) > 1,
        };
        Assert.True(helps);
        Assert.Equal(1, DealRules.WorkFactor(w, f.Store));
        if (id == "brama") f.RunUntil(() => guest.Position.DistanceTo(w.AccessPoint(smithy)!.Value) <= 2, Day(w));
        f.RunUntil(() => w.Diplomacy.Parties.All(p => p.Id != guest.Id), Day(w) * 8);
        Assert.Equal(1, DealRules.ConstructionFactor(w));
        Assert.DoesNotContain(w.Diplomacy.Get(id)!.Deeds, d => d.Kind == DeedKind.GuestHungry);
    }

    [Fact]
    public void AHungryGuestLeavesOffended()
    {
        var f = Village(bread: 0);
        var w = f.World;
        var brama = w.Diplomacy.Get("brama")!;
        var p = PartyRules.Spawn(w, brama, PartyKind.Guest, 1);
        f.RunUntil(() => p.Phase == PartyPhase.Returning, Day(w) * 4);
        Assert.Contains(brama.Deeds, d => d.Kind == DeedKind.GuestHungry && d.Change < 0);
    }

    [Fact]
    public void AGuestGoesHomeWhenItsFactionDeclaresWar()
    {
        var f = Village();
        var w = f.World;
        var brama = w.Diplomacy.Get("brama")!;
        var p = PartyRules.Spawn(w, brama, PartyKind.Guest, 1);
        f.RunUntil(() => p.Phase == PartyPhase.Staying, Day(w) * 2);
        DiplomacyRules.DeclareWar(w, brama, byPlayer: false);
        f.Sim.StepOnce();
        Assert.Equal(PartyPhase.Returning, p.Phase);
        Assert.Empty(w.Raids);
    }

    [Theory]
    [InlineData(20, 0, -1)]
    [InlineData(5, 0, 0)]
    [InlineData(20, 20, 0)]
    [InlineData(2, 12, 1)]
    public void TheForestFolkWeighFelledAgainstPlanted(int felled, int planted, int sign)
    {
        var f = Village();
        var w = f.World;
        (w.Diplomacy.Felled, w.Diplomacy.Planted) = (felled, planted);
        f.RunUntil(() => w.Day == w.Defs.Diplomacy.Deals.ForestDays, Day(w) * 6);
        f.Run(2);
        var change = w.Diplomacy.Get("lisovyky")!.Deeds.Where(d => d.Kind is DeedKind.Felling or DeedKind.Planting).Sum(d => d.Change);
        Assert.Equal(sign, Math.Sign(change));
        Assert.DoesNotContain(w.Diplomacy.Get("lypova")!.Deeds, d => d.Kind is DeedKind.Felling or DeedKind.Planting);
        Assert.Equal((0, 0), (w.Diplomacy.Felled, w.Diplomacy.Planted));
    }

    [Fact]
    public void WoodcuttersPlantWhereTheyFelledAndTheForestGrowsAgain()
    {
        var f = Village(forest: true);
        var w = f.World;
        var hut = w.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true).Id;
        w.GetState(hut)!.StockLimit = null;
        f.Sim.Enqueue(new SetReplantCommand(hut, true));
        f.Sim.Enqueue(new SetReplantCommand(f.Store, true)); // a storehouse fells nothing: refused
        f.RunUntil(() => w.Diplomacy.Planted >= 2, Day(w) * 8);
        Assert.False(w.GetState(f.Store)!.Replant);
        Assert.True(w.Diplomacy.Felled >= w.Diplomacy.Planted);
        var cells = w.Map.Deposits.RawSaplings.Keys.Select(i => (X: i % w.Map.Width, Y: i / w.Map.Width)).ToList();
        Assert.All(cells, x => Assert.Equal("grass", w.Defs.Terrain(w.Map.TerrainAt(x.X, x.Y)).Id));

        // One grows; the other was built on meanwhile.
        w.GetState(hut)!.Paused = true;
        var (free, built) = (cells[0], (X: 50, Y: 58)); // the second one on bare ground, away from the others
        w.Map.Deposits.Plant(built.X, built.Y, 0);
        w.AddRoad("dirt_road", w.Map.CellCenter(built.X, built.Y), w.Map.CellCenter(built.X, built.Y) + new Settlement.Core.Geometry.Vec2(0.5, 0));
        foreach (var i in w.Map.Deposits.RawSaplings.Keys.ToList()) w.Map.Deposits.RawSaplings[i] = 0;
        f.Run(10);
        Assert.Equal("forest", w.Defs.Terrain(w.Map.TerrainAt(free.X, free.Y)).Id);
        Assert.Equal(20, w.Map.Deposits.AmountAt(free.X, free.Y));
        Assert.False(w.Map.Deposits.HasDeposit(built.X, built.Y));
        Assert.Empty(w.Map.Deposits.RawSaplings);
    }

    [Fact]
    public void ASaveKeepsDealsGuestsAndPlantedForest()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        w.AddToStorages("bread", 60, w.Map.StartPosition);
        w.Diplomacy.Get("lypova")!.Loan = new Loan { Owed = 60.5, Due = 9 };
        w.Diplomacy.Get("chornogor")!.Protects = true;
        w.Diplomacy.Get("chornogor")!.NextProtectionPay = 3;
        PartyRules.Spawn(w, w.Diplomacy.Get("brama")!, PartyKind.Guest, 1);
        w.Settlers.First().Herbalist = true;
        w.Settlers.First().Journeys = 2;
        var (x, y) = w.Map.CellOf(w.Map.StartPosition);
        w.Map.Deposits.Plant(x, y, 20.5);
        var hut = w.AddBuilding("woodcutter", w.Map.StartPosition + new Settlement.Core.Geometry.Vec2(40, 0), 0, complete: true).Id;
        w.GetState(hut)!.Replant = true;
        for (var i = 0; i < Day(w) * 10 * 0.5; i++) sim.StepOnce();
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        static string State(GameSimulation s) => JsonSerializer.Serialize(s.World.Diplomacy) + JsonSerializer.Serialize(s.World.Map.Deposits.RawSaplings)
            + string.Join(";", s.World.Settlers.Select(p => (p.Id, p.Herbalist, p.Journeys, p.Position))) + string.Join(";", s.World.Buildings.Select(b => s.World.GetState(b.Id)!.Replant));
        Assert.Contains("20.5", State(sim));
        Assert.Equal(State(sim), State(loaded));
        for (var i = 0; i < Day(w) * 10 * 2; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(State(sim), State(loaded));
    }

    [Fact]
    public void WithoutTheOrderNothingIsPlanted()
    {
        var f = Village(forest: true);
        f.World.GetState(f.World.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true).Id)!.StockLimit = null;
        f.RunUntil(() => f.World.Diplomacy.Felled >= 2, Day(f.World) * 8);
        Assert.Equal(0, f.World.Diplomacy.Planted);
        Assert.Empty(f.World.Map.Deposits.RawSaplings);
    }
}
