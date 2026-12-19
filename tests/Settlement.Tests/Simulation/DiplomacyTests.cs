using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Events;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Stage 7: factions, their life without the player, and the player's diplomacy (GDD §9).</summary>
public class DiplomacyTests
{
    private static Faction F(GameWorld w, string id) => w.Diplomacy.Get(id)!;

    /// <summary>Runs only the diplomacy system over the given days (fast: no settlers, no other systems).</summary>
    private static List<IDomainEvent> LiveDays(GameWorld w, int days, bool threats = false)
    {
        var bus = new EventBus();
        var seen = new List<IDomainEvent>();
        bus.Subscribe<RequestReceived>(seen.Add);
        bus.Subscribe<OfferReceived>(seen.Add);
        bus.Subscribe<WarDeclared>(seen.Add);
        var system = new DiplomacySystem();
        var parties = new PartySystem();
        w.ThreatsEnabled = threats;
        for (var i = 0; i < days; i++)
        {
            w.Day++;
            system.Tick(new SimContext(w, bus, w.Day * 3000L, 0.1));
            // Envoys are quick here: they reach the settlement the day they set out.
            foreach (var p in w.Diplomacy.Parties.Where(p => p.Kind == PartyKind.Envoy && p.Phase == PartyPhase.Going)) p.Position = w.SettlementHeart();
            parties.Tick(new SimContext(w, bus, w.Day * 3000L, 0.1));
            bus.Flush();
        }
        return seen;
    }

    private static string Json(DiplomacyState s) => JsonSerializer.Serialize(s, SaveFile.Json);

    [Fact]
    public void FactionsStartFromTheDataOnTheirMapEdges()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        Assert.Equal(TestData.Defs.Factions.Select(f => f.Id), w.Diplomacy.Factions.Select(f => f.Id));
        var region = w.Nav.RegionOf(w.SettlementHeart());
        foreach (var def in TestData.Defs.Factions)
        {
            var f = F(w, def.Id);
            Assert.Equal(def.BaseAttitude, f.Attitude);
            Assert.Equal(Stance.Peace, f.Stance);
            Assert.Equal(def.Population * def.MilitaryShare, f.Strength, 6);
            Assert.Equal(region, w.Nav.RegionOf(f.Home));
            var (x, y) = w.Map.CellOf(f.Home);
            var onEdge = x == 0 || y == 0 || x == w.Map.Width - 1 || y == w.Map.Height - 1;
            Assert.True(onEdge, $"{def.Id} home {f.Home} is not on the map edge");
        }
        Assert.Equal(-40, F(w, "lypova").Relations["chornogor"]);
        Assert.Equal(-40, F(w, "chornogor").Relations["lypova"]);
    }

    [Fact]
    public void BrokenFactionDataIsReportedOnLoad()
    {
        var ex = Assert.Throws<Settlement.Core.Defs.DefValidationException>(() => TestData.With(set => set with
        {
            Diplomacy = set.Diplomacy with
            {
                WarEnemy = "dragon",
                Factions = [.. set.Diplomacy.Factions.Select((f, i) => i == 0 ? f with { Side = "up", Race = "elf", Wants = ["gold"], Relations = new() { ["nobody"] = 5 } } : f)],
            },
        }));
        foreach (var part in new[] { "warEnemy 'dragon'", "side must be", "unknown race 'elf'", "wanted 'gold'", "unknown faction 'nobody'" })
            Assert.Contains(ex.Errors, e => e.Contains(part));
    }

    [Fact]
    public void FactionsLiveAndFightEachOtherWithoutThePlayerDeterministically()
    {
        var a = TestData.FlatWorld();
        var b = TestData.FlatWorld();
        var lypovaPeople = F(a, "lypova").Population;
        var events = LiveDays(a, 40);
        LiveDays(b, 40);

        Assert.Equal(Json(a.Diplomacy), Json(b.Diplomacy));
        Assert.True(F(a, "lypova").Population > lypovaPeople);
        Assert.Contains(a.EventLog, e => e.Text.StartsWith("Війна між фракціями"));
        Assert.Contains(a.EventLog, e => e.Text.Contains("уклали мир"));
        Assert.Contains(events, e => e is RequestReceived);
        // Relations stay symmetric.
        foreach (var f in a.Diplomacy.Factions)
            foreach (var (other, value) in f.Relations)
                Assert.Equal(value, F(a, other).Relations[f.Id], 9);
    }

    [Fact]
    public void FactionWarWearsBothSidesDown()
    {
        var w = TestData.FlatWorld();
        var (x, y) = (F(w, "chornogor"), F(w, "lisovyky"));
        x.AtWarWith = y.Id; y.AtWarWith = x.Id;
        x.WarUntil = y.WarUntil = 1000;
        var (sx, sy) = (x.Strength, y.Strength);
        LiveDays(w, 5);
        var loss = Math.Pow(1 - w.Defs.Diplomacy.FactionWarLossPerDay, 5);
        Assert.Equal(sx * loss, x.Strength, 6);
        Assert.Equal(sy * loss, y.Strength, 6);
    }

    [Fact]
    public void GiftsRaiseAttitudeAndWantedGoodsCountDouble()
    {
        var f = new EconomyFixture(settlers: 0, wood: 100);
        f.World.AddToStorages("bread", 40, EconomyFixture.StorePos);
        var lypova = F(f.World, "lypova");
        var start = lypova.Attitude;
        var d = f.World.Defs.Diplomacy;

        f.Sim.Enqueue(new SendGiftCommand("lypova", "wood", 20)); // not wanted
        f.Sim.StepOnce();
        var woodGain = f.World.Defs.Resource("wood").Price * 20 / d.GiftValuePerPoint;
        Assert.Equal(start + woodGain, lypova.Attitude, 6);
        Assert.Equal(80, f.Stock("wood"));

        var before = lypova.Attitude;
        f.Sim.Enqueue(new SendGiftCommand("lypova", "bread", 10)); // wanted: double
        f.Sim.StepOnce();
        Assert.Equal(before + f.World.Defs.Resource("bread").Price * 10 * 2 / d.GiftValuePerPoint, lypova.Attitude, 6);

        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        f.Sim.Enqueue(new SendGiftCommand("lypova", "bread", 999));
        f.Sim.Enqueue(new SendGiftCommand("nobody", "bread", 1));
        f.Sim.StepOnce();
        Assert.Equal([PlacementError.NotEnoughResources, PlacementError.NotFound], rejected.Select(r => r.Reason));
    }

    [Fact]
    public void TreatiesNeedTrustAndAllianceNeedsTrade()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        var lisovyky = F(w, "lisovyky");
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);

        lisovyky.Attitude = 5;
        f.Sim.Enqueue(new ProposeTreatyCommand("lisovyky", Treaty.TradeAgreement));
        f.Sim.StepOnce();
        Assert.False(lisovyky.TradeAgreement);

        lisovyky.Attitude = 70;
        f.Sim.Enqueue(new ProposeTreatyCommand("lisovyky", Treaty.Alliance)); // no trade agreement yet
        f.Sim.Enqueue(new ProposeTreatyCommand("lisovyky", Treaty.TradeAgreement));
        f.Sim.Enqueue(new ProposeTreatyCommand("lisovyky", Treaty.Alliance));
        f.Sim.StepOnce();
        Assert.True(lisovyky.TradeAgreement && lisovyky.Alliance);
        Assert.Equal(2, rejected.Count);

        f.Sim.Enqueue(new BreakTreatyCommand("lisovyky", Treaty.TradeAgreement));
        f.Sim.StepOnce();
        Assert.False(lisovyky.TradeAgreement || lisovyky.Alliance);
        Assert.Equal(70 + w.Defs.Diplomacy.BreakTreatyAttitude, lisovyky.Attitude, 6);
    }

    [Fact]
    public void AnsweringRequestsChangesAttitude()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        var d = w.Defs.Diplomacy;
        w.AddToStorages("bread", 50, EconomyFixture.StorePos);
        var lypova = F(w, "lypova");
        var start = lypova.Attitude;
        w.Diplomacy.Requests.Add(new DiplomaticRequest { Id = 1, Faction = "lypova", Kind = RequestKind.Goods, Resource = "bread", Amount = 20, Until = 5 });
        w.Diplomacy.Requests.Add(new DiplomaticRequest { Id = 2, Faction = "lypova", Kind = RequestKind.Goods, Resource = "bread", Amount = 20, Until = 5 });
        w.Diplomacy.Requests.Add(new DiplomaticRequest { Id = 3, Faction = "lisovyky", Kind = RequestKind.Support, Against = "chornogor", Until = 5 });

        f.Sim.Enqueue(new AnswerRequestCommand(1, Accept: true));
        f.Sim.StepOnce();
        Assert.Equal(30, f.Stock("bread"));
        Assert.Equal((int)Math.Floor(w.Defs.Resource("bread").Price * 20 * d.RequestPayShare), f.Stock("coins"));
        Assert.Equal(start + d.RequestDoneAttitude, lypova.Attitude, 6);

        f.Sim.Enqueue(new AnswerRequestCommand(2, Accept: false));
        f.Sim.Enqueue(new AnswerRequestCommand(3, Accept: true));
        var chornogor = F(w, "chornogor").Attitude;
        var lisovyky = F(w, "lisovyky").Attitude;
        f.Sim.StepOnce();
        Assert.Equal(start + d.RequestDoneAttitude + d.RequestRefusedAttitude, lypova.Attitude, 6);
        Assert.Equal(lisovyky + d.SupportAttitude, F(w, "lisovyky").Attitude, 6);
        Assert.Equal(chornogor + d.OpposeAttitude, F(w, "chornogor").Attitude, 6);
        Assert.Empty(w.Diplomacy.Requests);

        // An unanswered request runs out and costs attitude.
        w.Diplomacy.Requests.Add(new DiplomaticRequest { Id = 9, Faction = "lypova", Kind = RequestKind.Goods, Resource = "bread", Amount = 5, Until = 0 });
        var beforeExpiry = lypova.Attitude;
        f.Run(w.Defs.Calendar.SecondsPerDay + 2);
        Assert.Empty(w.Diplomacy.Requests.Where(r => r.Id == 9));
        // Expired first, then the day's drift toward the faction's temper.
        var expired = beforeExpiry + d.RequestExpiredAttitude;
        var expected = expired + (w.Defs.Factions.First(x => x.Id == "lypova").BaseAttitude - expired) * d.AttitudeDriftPerDay;
        Assert.Equal(expected, lypova.Attitude, 6);
    }

    [Fact]
    public void HostileFactionDeclaresWarSendsWarBandsAndLosesStrengthPerKill()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        var d = w.Defs.Diplomacy;
        var chornogor = F(w, "chornogor");
        // Hatred keeps attitude low every day; the faction declares war sooner or later.
        var declared = new List<WarDeclared>();
        var raids = new List<RaidArrived>();
        f.Sim.Events.Subscribe<WarDeclared>(declared.Add);
        f.Sim.Events.Subscribe<RaidArrived>(raids.Add);
        w.ThreatsEnabled = true;
        // Only diplomacy may bring enemies in this test.
        foreach (var e in w.Defs.Threats.Events) w.EventLastDay[e.Id] = 10_000;
        for (var day = 0; day < 15 && declared.Count == 0; day++)
        {
            chornogor.Attitude = -90;
            f.Run(w.Defs.Calendar.SecondsPerDay);
        }
        Assert.Single(declared);
        Assert.False(declared[0].ByPlayer);
        Assert.Equal(Stance.War, chornogor.Stance);

        f.RunUntil(() => raids.Count > 0, w.Defs.Calendar.SecondsPerDay * (d.WarFirstRaidDays + 1));
        var raid = w.Raids.Single();
        Assert.Equal("chornogor", raid.Faction);
        Assert.Equal(d.WarEnemy, raid.Enemy);
        Assert.Equal(Math.Min(d.MaxWarBand, (int)(chornogor.Strength / d.StrengthPerWarrior)), raid.InitialCount);

        var strength = chornogor.Strength;
        EnemyDeaths.Kill(new SimContext(w, f.Sim.Events, 0, 0.1), w.GetEnemy(raid.Members[0])!);
        Assert.Equal(strength - d.StrengthPerKill, chornogor.Strength, 6);
    }

    [Fact]
    public void PeaceCostsATributeAndThePlayersWarAngersTheVictimsFriends()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        var d = w.Defs.Diplomacy;
        var lypova = F(w, "lypova");
        var chornogor = F(w, "chornogor");
        var lisovyky = F(w, "lisovyky");
        var (cBefore, lBefore) = (chornogor.Attitude, lisovyky.Attitude);

        f.Sim.Enqueue(new DeclareWarCommand("lypova"));
        f.Sim.StepOnce();
        Assert.Equal(Stance.War, lypova.Stance);
        Assert.Equal(d.WarAttitude, lypova.Attitude);
        // Chornogor hates Lypova (-40): pleased. Lisovyky likes it (10): offended.
        Assert.Equal(cBefore + d.WarDeclaredReaction * 0.4, chornogor.Attitude, 6);
        Assert.Equal(lBefore - d.WarDeclaredReaction * 0.1, lisovyky.Attitude, 6);

        var tribute = DiplomacyRules.PeaceTribute(w, lypova);
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        f.Sim.Enqueue(new ProposePeaceCommand("lypova"));
        f.Sim.StepOnce();
        Assert.Equal(PlacementError.NotEnoughResources, Assert.Single(rejected).Reason);

        w.AddToStorages("coins", tribute + 5, EconomyFixture.StorePos);
        f.Sim.Enqueue(new ProposePeaceCommand("lypova"));
        f.Sim.StepOnce();
        Assert.Equal(Stance.Peace, lypova.Stance);
        Assert.Equal(5, f.Stock("coins"));
        Assert.Equal(d.PeaceAttitude, lypova.Attitude);
    }

    [Fact]
    public void FactionAtWarOffersPeaceWhenTiredAndAcceptingEndsTheWar()
    {
        var w = TestData.FlatWorld();
        var chornogor = F(w, "chornogor");
        DiplomacyRules.DeclareWar(w, chornogor, byPlayer: false);
        chornogor.Strength = 0.1; // beaten
        DiplomaticOffer? offer = null;
        for (var day = 0; day < 40 && offer is null; day++)
        {
            LiveDays(w, 1);
            offer = w.Diplomacy.Offers.FirstOrDefault(o => o.Faction == "chornogor");
        }
        Assert.NotNull(offer);
        Assert.Equal(OfferKind.Peace, offer.Kind);
        Assert.Equal(0, offer.Tribute);
        var sim = new GameSimulation(w);
        sim.Enqueue(new AnswerOfferCommand(offer.Id, Accept: true));
        sim.StepOnce();
        Assert.Equal(Stance.Peace, chornogor.Stance);
    }

    [Fact]
    public void AllySendsAidWithACooldown()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0);
        var w = f.World;
        var d = w.Defs.Diplomacy;
        var lypova = F(w, "lypova");
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);

        lypova.Attitude = 80;
        f.Sim.Enqueue(new AskAidCommand("lypova")); // not an ally
        f.Sim.StepOnce();
        Assert.Single(rejected);

        lypova.TradeAgreement = lypova.Alliance = true;
        f.Sim.Enqueue(new AskAidCommand("lypova"));
        f.Sim.Enqueue(new AskAidCommand("lypova")); // cooldown
        f.Sim.StepOnce();
        foreach (var (res, n) in d.AidGoods) Assert.Equal(n, f.Stock(res));
        Assert.Equal(80 - d.AidAttitudeCost, lypova.Attitude, 6);
        Assert.Equal(2, rejected.Count);
    }

    [Fact]
    public void CaravansComeFromFactionsAtPeaceAndTradePartnersSellCheaper()
    {
        var f = new EconomyFixture(settlers: 0, wood: 0, stone: 0, forest: false);
        var w = f.World;
        w.CompleteResearch("commerce");
        w.AddBuilding("trading_post", new Settlement.Core.Geometry.Vec2(70, 60), 0, complete: true);
        ClimateTests.SetClimate(w, "summer");
        w.AddToStorages("coins", 200, EconomyFixture.StorePos);
        foreach (var x in w.Diplomacy.Factions.Where(x => x.Id != "chornogor")) DiplomacyRules.DeclareWar(w, x, byPlayer: false);
        var chornogor = F(w, "chornogor");
        chornogor.Attitude = 30;
        chornogor.TradeAgreement = true;
        f.Sim.Enqueue(new SetTradeOrderCommand("iron", TradeMode.Buy, 5));
        w.LastCaravanDay = -100;

        var traded = new List<CaravanTraded>();
        f.Sim.Events.Subscribe<CaravanTraded>(traded.Add);
        f.RunUntil(() => traded.Count > 0, 250);
        var caravan = w.Caravans.Single();
        Assert.Equal("chornogor", caravan.Faction);
        Assert.Equal(w.Defs.Factions.First(x => x.Id == "chornogor").Goods["iron"] - 5, caravan.Goods["iron"]);
        // Five units at the partner's lower markup.
        var markup = 1 + (w.Defs.Trade.Markup - 1) * (1 - w.Defs.Diplomacy.TradeAgreementDiscount);
        var cost = Enumerable.Range(0, 5).Sum(i => w.Defs.Resource("iron").Price * markup * Math.Pow(1 + w.Defs.Trade.PriceStep, i));
        Assert.Equal(200 - (int)Math.Ceiling(cost), f.Stock("coins"));
        Assert.Equal(30 + w.Defs.Diplomacy.TradeVisitAttitude, chornogor.Attitude, 6);

        // At war with everyone: no merchants come.
        DiplomacyRules.DeclareWar(w, chornogor, byPlayer: false);
        f.RunUntil(() => w.Caravans.Count == 0, 600);
        w.LastCaravanDay = -100;
        f.Run(w.Defs.Calendar.SecondsPerDay * 2);
        Assert.Empty(w.Caravans);
    }

    [Fact]
    public void DiplomacyIsSavedAndOldSavesAreMigrated()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        LiveDays(sim.World, 20);
        var lypova = F(sim.World, "lypova");
        lypova.TradeAgreement = true;
        sim.World.Diplomacy.Offers.Add(new DiplomaticOffer { Id = 50, Faction = "lisovyky", Kind = OfferKind.Alliance, Until = 99 });

        var file = SaveFile.Write(sim);
        var loaded = SaveFile.Load(TestData.Defs, file);
        Assert.Equal(Json(sim.World.Diplomacy), Json(loaded.World.Diplomacy));

        // A format-1 file has no diplomacy: it loads with the factions at their starting values.
        var v1 = DowngradeToV1(file);
        Assert.Equal(1, SaveFile.ReadHeader(v1).Version);
        var migrated = SaveFile.Load(TestData.Defs, v1);
        Assert.Equal(sim.World.Day, migrated.World.Day);
        Assert.Equal(TestData.Defs.Factions.First(x => x.Id == "lypova").BaseAttitude, F(migrated.World, "lypova").Attitude);
        Assert.False(F(migrated.World, "lypova").TradeAgreement);
        Assert.Empty(migrated.World.Diplomacy.Offers);
    }

    [Fact]
    public void FactionOutpostsStandOnTheirEdgesAndBlockBuilding()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var w = sim.World;
        var d = TestData.Defs.Diplomacy;
        Assert.Equal(w.Diplomacy.Factions.Select(f => f.Id).Order(StringComparer.Ordinal), w.Outposts.Keys);
        foreach (var f in w.Diplomacy.Factions)
        {
            var camp = w.Outposts[f.Id];
            Assert.Equal(d.OutpostSize, camp.Width);
            Assert.All(camp.Corners(), c => Assert.True(w.Map.InWorldBounds(c)));
            Assert.True(camp.Center.DistanceTo(f.Home) <= d.OutpostInset + 1e-9, $"{f.Id}: camp {camp.Center}, home {f.Home}");
            Assert.Equal(f.Id, w.FindOutpostAt(camp.Center));
            Assert.Equal(PlacementError.FactionOutpost, w.CheckBuildingPlacement("storehouse", camp.Center, 0) switch
            {
                PlacementError.BlockedTerrain or PlacementError.BlockedByResource => PlacementError.FactionOutpost, // terrain is checked first
                var e => e,
            });
        }
        Assert.Null(w.FindOutpostAt(w.Map.StartPosition));
        // The starting camp is clear of every outpost.
        Assert.All(w.Buildings, b => Assert.DoesNotContain(w.Outposts.Values, o => o.Intersects(b.Footprint)));

        // On flat ground the camp is what stops a building or a road.
        var flat = TestData.FlatWorld(TestData.Defs, 60);
        var at = flat.Outposts.Values.First().Center;
        Assert.Equal(PlacementError.FactionOutpost, flat.CheckBuildingPlacement("storehouse", at, 0));
        Assert.Equal(PlacementError.FactionOutpost, flat.CheckRoadPlacement("dirt_road", at, at + new Settlement.Core.Geometry.Vec2(6, 0)));
    }

    /// <summary>Rewrites a save as format 1 would have it: no diplomacy, no faction fields.</summary>
    private static byte[] DowngradeToV1(byte[] file)
    {
        var header = SaveFile.ReadHeader(file);
        var model = JsonNode.Parse(SaveFile.ToJson(SaveFile.ReadModel(file)))!.AsObject();
        var world = model["World"]!.AsObject();
        world.Remove("Diplomacy");
        foreach (var c in world["Caravans"]!.AsArray()) c!.AsObject().Remove("Faction");
        foreach (var r in world["Raids"]!.AsArray()) r!.AsObject().Remove("Faction");

        using var gz = new MemoryStream();
        using (var z = new GZipStream(gz, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(model.ToJsonString()));
        var body = gz.ToArray();
        var v1Header = header with { Version = 1, Checksum = Convert.ToHexStringLower(SHA256.HashData(body)) };
        using var ms = new MemoryStream();
        ms.Write("MSAVE\n"u8);
        ms.Write(JsonSerializer.SerializeToUtf8Bytes(v1Header, SaveFile.Json));
        ms.WriteByte((byte)'\n');
        ms.Write(body);
        return ms.ToArray();
    }
}
