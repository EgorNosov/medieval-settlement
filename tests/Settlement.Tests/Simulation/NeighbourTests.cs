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

/// <summary>The monastery, the horde, the brotherhood, marriages, invited guests and groves (factions stage Ф5).</summary>
public class NeighbourTests
{
    /// <summary>Nothing happens by chance unless the test asks for it.</summary>
    private static DefDatabase Calm(Func<DealSettings, DealSettings>? change = null, bool events = false) => TestData.With(s => s with
    {
        Threats = events ? s.Threats : s.Threats with { Events = [] },
        Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = 0 } },
        Diplomacy = s.Diplomacy with
        {
            RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0,
            Embassy = s.Diplomacy.Embassy with { RobberyPerDay = 0, StormPerDay = 0, MeetingPerDay = 0 },
            Deals = (change ?? (d => d))(s.Diplomacy.Deals with { GuestChancePerDay = 0, TributeChancePerDay = 0, RefugeesChancePerDay = 0, TheftChancePerDay = 0, HordeMinPeople = 1000 }),
        },
    });

    private static EconomyFixture Village(DefDatabase? defs = null, int settlers = 5, int bread = 150, int coins = 100, bool forest = false)
    {
        var f = new EconomyFixture(settlers: settlers, forest: forest, defs: defs ?? Calm());
        f.World.ThreatsEnabled = true;
        if (bread > 0) f.World.AddToStorages("bread", bread, EconomyFixture.StorePos);
        if (coins > 0) f.World.AddToStorages("coins", coins, EconomyFixture.StorePos);
        f.World.AddBuilding("well", new(36, 76), 0, complete: true);
        f.World.AddBuilding("storehouse", new(20, 60), 0, complete: true);
        f.World.AddBuilding("storehouse", new(20, 40), 0, complete: true);
        return f;
    }

    private static double Day(GameWorld w) => w.Defs.Calendar.SecondsPerDay;
    private static Faction F(EconomyFixture f, string id) => f.World.Diplomacy.Get(id)!;
    private static DealSettings Deals(EconomyFixture f) => f.World.Defs.Diplomacy.Deals;

    private static void Send(EconomyFixture f, string to, EmbassyPurpose purpose, int coins)
    {
        f.Sim.Enqueue(new SendEmbassyCommand(to, purpose, [1], "coins", coins));
        f.Sim.StepOnce();
        Assert.Single(f.World.Diplomacy.Embassies);
    }

    private static void UntilHome(EconomyFixture f) => f.RunUntil(() => f.World.Diplomacy.Embassies.Count == 0, Day(f.World) * 18);

    /// <summary>Days pass for the factions alone: the daily systems, no walking.</summary>
    private static void UntilDay(EconomyFixture f, long day) => f.RunUntil(() => f.World.Day >= day, Day(f.World) * (day + 1));

    [Fact]
    public void TheMonasterySendsAHealerToTheSickUnasked()
    {
        var f = Village();
        var w = f.World;
        F(f, "monastyr").Attitude = 5; // no friend yet
        var id = w.Defs.Threats.Diseases[0].Id;
        foreach (var s in w.Settlers) (s.Disease, s.DiseaseLeft) = (id, 1000);
        f.RunUntil(() => DealRules.Guests(w).Any(g => g.Treats > 0), Day(w) * 8);
        f.RunUntil(() => w.Settlers.Count(s => s.Disease is null) >= 2, Day(w) * 2);
        Assert.True(DealRules.HasHerbalist(w));
    }

    [Fact]
    public void AMonasteryThatDislikesThePlayerSendsNobody()
    {
        var f = Village();
        F(f, "monastyr").Attitude = -60;
        foreach (var s in f.World.Settlers) (s.Disease, s.DiseaseLeft) = (f.World.Defs.Threats.Diseases[0].Id, 1000);
        UntilDay(f, 3);
        Assert.False(DealRules.GuestUnderway(f.World, F(f, "monastyr")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefugeesAreTakenInOrTurnedAway(bool accept)
    {
        var f = Village(Calm(d => d with { RefugeesChancePerDay = 1, RefugeesFromDay = 1 }));
        var w = f.World;
        f.RunUntil(() => w.Diplomacy.Requests.Count > 0, Day(w) * 8);
        var request = w.Diplomacy.Requests.Single();
        Assert.Equal(RequestKind.Refugees, request.Kind);
        Assert.InRange(request.Amount, 2, 4);
        var (people, before) = (w.SettlerCount, F(f, "monastyr").Attitude);
        f.Sim.Enqueue(new AnswerRequestCommand(request.Id, accept));
        f.Sim.StepOnce();
        Assert.Equal(accept ? people + request.Amount : people, w.SettlerCount);
        Assert.Equal(accept, F(f, "monastyr").Attitude > before);
        if (accept) Assert.True(w.Settlers.Last().Health < 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheHordeWarnsInSummerDemandsInAutumnAndKeepsItsWord(bool pay)
    {
        var defs = Calm(d => d with { HordeMinPeople = 1 });
        var f = Village(TestData.With(_ => defs.Set with { Calendar = defs.Calendar with { SecondsPerDay = 60 } }), bread: 400);
        var w = f.World;
        var orda = F(f, "orda");
        var autumn = w.Defs.SeasonStartDay(2);
        w.AddToStorages("grain", 60, EconomyFixture.StorePos);
        UntilDay(f, autumn - 1);
        Assert.Contains(w.EventLog, e => e.Text.StartsWith("Чутки: восени"));
        Assert.Empty(w.Diplomacy.Requests);
        f.RunUntil(() => w.Diplomacy.Requests.Count > 0, Day(w) * 8);
        var request = w.Diplomacy.Requests.Single();
        Assert.Equal((RequestKind.Tribute, "grain", DealRules.HordeDemand(w)), (request.Kind, request.Resource, request.Amount));
        var grain = f.Stock("grain");
        f.Sim.Enqueue(new AnswerRequestCommand(request.Id, pay));
        f.Sim.StepOnce();
        if (pay)
        {
            Assert.Equal(grain - request.Amount, f.Stock("grain"));
            Assert.Equal(w.Day + w.Defs.Calendar.DaysPerYear, orda.TributeUntil);
            UntilDay(f, w.Day + 9);
            Assert.Empty(w.Raids);
            Assert.DoesNotContain(w.Diplomacy.Journeys, j => j.Faction == "orda");
            // Whoever paid is helped against others.
            var raid = w.StartRaid("bandits", "bandit", new Vec2(60, 90), 2, f.Sim.GameSeconds);
            f.RunUntil(() => w.Diplomacy.Parties.Any(p => p is { Faction: "orda", Kind: PartyKind.Reinforcement }), 60);
        }
        else
        {
            var band = Assert.Single(w.Diplomacy.Journeys, j => j.Kind == PartyKind.Band);
            Assert.True(band.AgainstPlayer);
            Assert.Equal(Stance.Peace, orda.Stance); // a raid, not a war
            f.RunUntil(() => w.Raids.Any(r => r.Faction == "orda"), Day(w) * 8);
            Assert.Equal(band.Count, w.Raids.First(r => r.Faction == "orda").InitialCount);
        }
    }

    [Fact]
    public void AnUnansweredDemandIsARefusal()
    {
        var f = Village();
        var w = f.World;
        w.Diplomacy.Requests.Add(new DiplomaticRequest { Id = w.Diplomacy.NextId++, Faction = "orda", Kind = RequestKind.Tribute, Resource = "grain", Amount = 10, Until = 0 });
        UntilDay(f, 2);
        Assert.Empty(w.Diplomacy.Requests);
        Assert.Contains(F(f, "orda").Deeds, d => d.Kind == DeedKind.TributeRefused);
        Assert.Contains(w.Diplomacy.Journeys, j => j.Kind == PartyKind.Band);
    }

    private static DefDatabase Thieving() => Calm(d => d with { TheftChancePerDay = 1, TheftFromDay = 1, TheftMinPeople = 1, TheftEveryDays = 1 });

    [Fact]
    public void AThiefComesByNightAfterAWarningAndTakesALittle()
    {
        var f = Village(Thieving(), coins: 0);
        var w = f.World;
        UntilDay(f, 1);
        f.RunUntil(() => w.EventLog.Any(e => e.Text.Contains("чужих людей")), Day(w) * 2);
        var day = w.Day;
        Assert.Equal(day + 1, F(f, "kaptur").TheftDay);
        f.RunUntil(() => w.Raids.Count > 0, Day(w) * 3);
        Assert.False(w.DayPosition(f.Sim.GameSeconds) is > 0.1 and < 0.9, "it is dark");
        var thief = Assert.Single(w.Enemies);
        Assert.InRange(thief.Position.DistanceTo(w.SettlementHeart()), 5, Deals(f).ThiefFrom + 2); // out of the dark, not from the far edge
        var wealth = F(f, "kaptur").Wealth;
        // It scares nobody and hurts nobody, although it walks into the middle of the village.
        while (w.Raids.Count > 0)
        {
            f.Sim.StepOnce();
            Assert.DoesNotContain(w.Settlers, s => s.Hiding);
        }
        Assert.Contains(w.EventLog, e => e.Text.Contains("Обікрали склад"));
        Assert.Equal(5, w.SettlerCount);
        Assert.All(w.Settlers, s => Assert.Equal(1, s.Health, 6));
        Assert.True(F(f, "kaptur").Wealth > wealth);
        Assert.InRange(f.Stock("wood") + f.Stock("bread"), 170, 250);
        Assert.Equal("thief", thief.DefId);
    }

    [Fact]
    public void OneIdleSoldierCatchesAThiefWithoutOrders()
    {
        var f = Village(Thieving());
        var w = f.World;
        Soldiers(f, 1, "militia");
        f.RunUntil(() => w.EventLog.Any(e => e.Text.Contains("Злодія спіймано")), Day(w) * 6);
        Assert.DoesNotContain(w.EventLog, e => e.Text.Contains("Обікрали"));
        Assert.Contains(F(f, "kaptur").Deeds, d => d.Kind == DeedKind.ThievesCaught);
    }

    /// <summary>Trains the first settlers in a barracks at once.</summary>
    private static void Soldiers(EconomyFixture f, int count, string unit)
    {
        var barracks = f.World.AddBuilding("barracks", new(50, 80), 0, complete: true).Id;
        foreach (var s in f.World.Settlers.Take(count).ToList()) f.World.Enlist(s, unit, f.World.SquadFor(barracks));
    }

    [Fact]
    public void ACoupleMovesTogetherAndIsHappier()
    {
        var f = Village(settlers: 4);
        var w = f.World;
        var (one, two) = (w.AddBuilding("house", new(60, 76), 0, complete: true).Id, w.AddBuilding("house", new(70, 76), 0, complete: true).Id);
        f.RunUntil(() => w.Settlers.All(s => s.Home is not null), 60);
        var a = w.Settlers.First(s => s.Home == w.Settlers.First().Home);
        var b = w.Settlers.FirstOrDefault(s => s.Home != a.Home);
        if (b is null)
        {
            // All in one house: part them by hand.
            b = w.Settlers.Last();
            w.GetState(b.Home!.Value)!.Residents.Remove(b.Id);
            b.Home = b.Home == one ? two : one;
            w.GetState(b.Home!.Value)!.Residents.Add(b.Id);
        }
        Assert.False(DealRules.HomeTogether(w, a));
        (a.Spouse, b.Spouse) = (b.Id.Value, a.Id.Value);
        f.RunUntil(() => DealRules.HomeTogether(w, a), Day(w));
        Assert.True(DealRules.HomeTogether(w, b));
        foreach (var s in w.Settlers) Assert.Contains(s.Id, w.GetState(s.Home!.Value)!.Residents);
        foreach (var h in new[] { one, two }) Assert.True(w.GetState(h)!.Residents.Count <= w.BedsOf(h));
        for (var i = 0; i < a.Needs.Length; i++) a.Needs[i] = 0.5;
        f.Run(1);
        Assert.InRange(a.Mood, 0.5 + Deals(f).CoupleMood - 0.02, 0.7);
    }

    [Theory]
    [InlineData("weapons")]
    [InlineData("coins")]
    public void TheHordeTakesOtherGoodsForTheGrain(string goods)
    {
        var f = Village(coins: 200);
        var w = f.World;
        w.AddToStorages("weapons", 20, EconomyFixture.StorePos);
        var r = new DiplomaticRequest { Id = w.Diplomacy.NextId++, Faction = "orda", Kind = RequestKind.Tribute, Resource = "grain", Amount = 40, Until = 9 };
        w.Diplomacy.Requests.Add(r);
        var (_, amount) = DealRules.TributeChoices(w, r).Single(x => x.Resource == goods);
        Assert.Equal(goods == "coins" ? 75 : 8, amount); // 40 × 1.5 × 1.25
        var had = f.Stock(goods);
        f.Sim.Enqueue(new AnswerRequestCommand(r.Id, true, "wood"));
        f.Sim.StepOnce();
        Assert.Single(w.Diplomacy.Requests); // wood is not wanted
        f.Sim.Enqueue(new AnswerRequestCommand(r.Id, true, goods));
        f.Sim.StepOnce();
        Assert.Equal(had - amount, f.Stock(goods));
        Assert.Empty(w.Diplomacy.Requests);
        Assert.True(F(f, "orda").TributeUntil > 0);
    }

    [Fact]
    public void ABoughtTruceEndsTheftsAndRaidsForItsDays()
    {
        var f = Village(Thieving());
        var w = f.World;
        var kaptur = F(f, "kaptur");
        Send(f, "kaptur", EmbassyPurpose.Truce, Deals(f).TrucePrice);
        f.RunUntil(() => kaptur.TruceUntil > 0, Day(w) * 10);
        Assert.False(DealRules.Prowls(w, kaptur));
        Assert.Equal(PlacementError.NotAvailable, EmbassyRules.Check(w, kaptur, EmbassyPurpose.Truce, w.Settlers.Skip(1).Take(1).ToList(), "coins", Deals(f).TrucePrice, false));
        var stolen = w.EventLog.Count(e => e.Text.Contains("Обікрали"));
        UntilDay(f, w.Day + 4);
        Assert.Equal(stolen, w.EventLog.Count(e => e.Text.Contains("Обікрали")));
        kaptur.TruceUntil = w.Day - 1;
        Assert.True(DealRules.Prowls(w, kaptur));
    }

    [Fact]
    public void BanditsBelongToTheBrotherhoodAndABeatenOneStaysHome()
    {
        var f = Village(Calm(events: true), settlers: 12, bread: 300);
        var w = f.World;
        var kaptur = F(f, "kaptur");
        f.Sim.Enqueue(new TriggerEventCommand("bandits"));
        f.Run(1);
        Assert.Equal("kaptur", Assert.Single(w.Raids).Faction);
        Assert.Equal(Stance.Peace, kaptur.Stance);
        kaptur.Strength = 0;
        Assert.True(DealRules.Beaten(w, kaptur));
        Assert.False(DealRules.Prowls(w, kaptur));
    }

    [Fact]
    public void TheBrotherhoodNeitherTradesNorSignsTreaties()
    {
        var f = Village();
        var w = f.World;
        var kaptur = F(f, "kaptur");
        kaptur.Attitude = 100;
        var one = w.Settlers.Take(1).ToList();
        Assert.Equal(PlacementError.NotAvailable, EmbassyRules.Check(w, kaptur, EmbassyPurpose.TradeAgreement, one, null, 0, false));
        Assert.Equal(PlacementError.NotAvailable, EmbassyRules.Check(w, kaptur, EmbassyPurpose.Marriage, one, "coins", Deals(f).MarriagePrice, false));
        Assert.Equal(PlacementError.None, EmbassyRules.Check(w, kaptur, EmbassyPurpose.Gift, one, "wood", 10, false));
        foreach (var x in w.Diplomacy.Factions.Where(x => x != kaptur)) x.Stance = Stance.War;
        UntilDay(f, 6);
        Assert.DoesNotContain(w.Diplomacy.Journeys, j => j.Kind == PartyKind.Caravan);
    }

    [Fact]
    public void AWeddingBringsAPersonAndABondThatLastsWhileTheyLive()
    {
        var f = Village();
        var w = f.World;
        var brama = F(f, "brama");
        brama.Attitude = 60;
        Send(f, "brama", EmbassyPurpose.Marriage, Deals(f).MarriagePrice);
        UntilHome(f);
        Assert.Equal(6, w.SettlerCount);
        var (one, kin) = (w.GetSettler(new SettlerId(1))!, w.GetSettler(new SettlerId(brama.Kin!.Value))!);
        Assert.Equal("dwarf", kin.RaceId);
        Assert.Equal((kin.Id.Value, one.Id.Value), (one.Spouse!.Value, kin.Spouse!.Value));
        Assert.True(DealRules.Married(w, one));
        Assert.Equal(Deals(f).KinAttitude, DiplomacyRules.Temper(w, brama));
        // The reasons still add up to the attitude.
        Assert.Equal(brama.Attitude, Settlement.Presentation.Interface.FactionWords.Reasons(w, brama).Sum(r => r.Now), 1);
        // One wedding with a faction, one spouse for a settler.
        Assert.False(DealRules.Free(w, brama, EmbassyPurpose.Marriage, w.Day));
        F(f, "lypova").Attitude = 90;
        Assert.Equal(PlacementError.NotAvailable, EmbassyRules.Check(w, F(f, "lypova"), EmbassyPurpose.Marriage, [one], "coins", Deals(f).MarriagePrice, false));

        w.RemoveSettler(kin.Id);
        UntilDay(f, w.Day + 1);
        f.Run(2);
        Assert.Null(brama.Kin);
        Assert.False(DealRules.Married(w, one));
        Assert.Equal(0, DiplomacyRules.Temper(w, brama));
    }

    [Fact]
    public void AnInvitedSpecialistComes()
    {
        var f = Village();
        var w = f.World;
        F(f, "brama").Attitude = 20; // below what they send one themselves at
        Send(f, "brama", EmbassyPurpose.Invite, Deals(f).InvitePrice);
        f.RunUntil(() => w.Diplomacy.Parties.Any(p => p is { Faction: "brama", Kind: PartyKind.Guest, Phase: PartyPhase.Staying }), Day(w) * 14);
        Assert.Equal(100 - Deals(f).InvitePrice, f.Stock("coins"));
        Assert.False(DealRules.Free(w, F(f, "brama"), EmbassyPurpose.Invite, w.Day)); // one at a time
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void AWellFedGuestTeachesOrLeavesAPresent(double teaches)
    {
        var f = Village(Calm(d => d with { GuestTeaches = teaches }));
        var w = f.World;
        var smithy = w.AddBuilding("smithy", new(60, 76), 0, complete: true).Id;
        var p = PartyRules.Spawn(w, F(f, "brama"), PartyKind.Guest, 1);
        f.RunUntil(() => p.Phase == PartyPhase.Returning, Day(w) * 8);
        var pupil = w.Settlers.FirstOrDefault(s => s.Craft == "brama");
        Assert.Equal(teaches > 0, pupil is not null);
        Assert.Equal(teaches > 0 ? 0 : 4, f.Stock("tools"));
        if (pupil is null) return;
        Assert.Equal(1.15, DealRules.CraftFactor(w, pupil, smithy), 9); // half of the smith's 30 %
        Assert.Equal(1, DealRules.CraftFactor(w, pupil, f.Store), 9);
        Assert.Equal(1, DealRules.CraftFactor(w, pupil, null), 9);
    }

    [Fact]
    public void AScoutKeepsThievesAwayAndTellsTheNews()
    {
        var f = Village(Thieving());
        var w = f.World;
        var p = PartyRules.Spawn(w, F(f, "kaptur"), PartyKind.Guest, 1);
        f.RunUntil(() => p.Phase == PartyPhase.Staying, Day(w));
        Assert.All(w.Diplomacy.Factions, x => Assert.NotNull(x.News));
        UntilDay(f, w.Day + 3);
        Assert.DoesNotContain(w.EventLog, e => e.Text.Contains("Обікрали"));
    }

    [Fact]
    public void WoodcuttersPlantAMarkedGrove()
    {
        var f = Village(forest: true);
        var w = f.World;
        var hut = w.AddBuilding("woodcutter", EconomyFixture.WoodcutterPos, 0, complete: true).Id;
        w.GetState(hut)!.StockLimit = null;
        var (from, to) = (new Vec2(60, 80), new Vec2(65, 83)); // bare ground within its reach
        f.Sim.Enqueue(new MarkGroveCommand(from, to, true));
        f.Sim.StepOnce();
        var cells = w.Map.Deposits.Grove.ToList();
        Assert.Equal(6, cells.Count);
        f.RunUntil(() => cells.All(i => w.Map.Deposits.RawSaplings.ContainsKey(i)), Day(w) * 6);
        foreach (var i in cells) w.Map.Deposits.RawSaplings[i] = 0;
        f.Run(10);
        Assert.All(cells, i => Assert.Equal("forest", w.Defs.Terrain(w.Map.TerrainAt(i % w.Map.Width, i / w.Map.Width)).Id));
        // Taking the mark off; ground with a building on it cannot be marked.
        f.Sim.Enqueue(new MarkGroveCommand(from, to, false));
        f.Sim.StepOnce();
        Assert.Empty(w.Map.Deposits.Grove);
        var (x, y) = w.Map.CellOf(EconomyFixture.StorePos);
        Assert.False(w.CanBeGrove(x, y));
        Assert.True(w.GroveCells(new Vec2(1, 1), new Vec2(119, 119)).Count() <= w.Defs.WorldGen.GroveSide * w.Defs.WorldGen.GroveSide);
    }

    [Fact]
    public void ASaveKeepsKinCraftsGrovesAndTerms()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        w.AddToStorages("bread", 60, w.Map.StartPosition);
        var people = w.Settlers.Take(2).ToList();
        (people[0].Spouse, people[1].Spouse, people[0].Craft) = (people[1].Id.Value, people[0].Id.Value, "lypova");
        w.Diplomacy.Get("lypova")!.Kin = people[1].Id.Value;
        w.Diplomacy.Get("kaptur")!.TruceUntil = 5;
        w.Diplomacy.Get("orda")!.TributeUntil = 50;
        sim.Enqueue(new MarkGroveCommand(w.Map.StartPosition, w.Map.StartPosition + new Vec2(10, 10), true));
        for (var i = 0; i < 100; i++) sim.StepOnce();
        Assert.NotEmpty(w.Map.Deposits.Grove);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        static string State(GameSimulation s) => JsonSerializer.Serialize(s.World.Diplomacy) + string.Join(",", s.World.Map.Deposits.Grove)
            + string.Join(";", s.World.Settlers.Select(p => (p.Id, p.Craft, p.Spouse, p.Position)));
        Assert.Equal(State(sim), State(loaded));
        for (var i = 0; i < Day(w) * 10; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(State(sim), State(loaded));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(777)]
    [InlineData(4242)]
    public void NewFactionsFindRoomInAnOldGame(int seed)
    {
        // The game was started with the four factions of the time.
        var old = TestData.With(s => s with { Diplomacy = s.Diplomacy with { Factions = [.. s.Diplomacy.Factions.Take(4).Select(x => x with { Relations = x.Relations.Where(r => s.Diplomacy.Factions.Take(4).Any(o => o.Id == r.Key)).ToDictionary() })] } });
        var sim = new GameSimulation(old, (ulong)seed);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World;
        Assert.Equal(7, loaded.Diplomacy.Factions.Count);
        foreach (var f in sim.World.Diplomacy.Factions)
            Assert.Equal(f.Towns.Select(t => t.Position), loaded.Diplomacy.Get(f.Id)!.Towns.Select(t => t.Position));
        var towns = loaded.Diplomacy.Factions.SelectMany(f => f.Towns).Select(t => t.Position).ToList();
        for (var i = 0; i < towns.Count; i++)
            for (var j = 0; j < i; j++) Assert.True(towns[i].DistanceTo(towns[j]) > 3, $"{towns[i]} and {towns[j]}");
        Assert.All(towns, t => Assert.True(t.DistanceTo(WorldMapRules.PlayerPlace(loaded.Defs)) > 6));
    }
}
