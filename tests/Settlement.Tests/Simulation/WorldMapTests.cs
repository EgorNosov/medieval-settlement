using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Events;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Factions stage Ф1: towns on the world map, the choice of factions, treasuries, and weighing strength before a war.</summary>
public class WorldMapTests
{
    private static Faction F(GameWorld w, string id) => w.Diplomacy.Get(id)!;

    /// <summary>Only wars between factions happen, every day one is possible.</summary>
    private static GameWorld Warlike(double recovery = 0) => TestData.FlatWorld(TestData.With(s => s with
    {
        Diplomacy = s.Diplomacy with { RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 1, RelationNoisePerDay = 0, RelationDriftPerDay = 0, StrengthRecoveryPerDay = recovery },
    }));

    private static void Relate(GameWorld w, string a, string b, double value) => F(w, a).Relations[b] = F(w, b).Relations[a] = value;

    private static void NoHatred(GameWorld w)
    {
        foreach (var f in w.Diplomacy.Factions)
            foreach (var other in f.Relations.Keys.ToList()) f.Relations[other] = 0;
    }

    private static void Days(GameWorld w, int days)
    {
        var system = new DiplomacySystem();
        for (var i = 0; i < days; i++)
        {
            w.Day++;
            system.Tick(new SimContext(w, new EventBus(), w.Day * 3000L, 0.1));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(777)]
    [InlineData(20261224)]
    public void EveryFactionHasACapitalAndTownsInItsOwnPartOfTheWorld(int seed)
    {
        var defs = TestData.Defs;
        var s = defs.Diplomacy.World;
        var towns = WorldMapRules.Settle(defs, (ulong)seed);
        Assert.Equal(defs.Factions.Select(f => f.Id), towns.Keys);
        var me = WorldMapRules.PlayerPlace(defs);
        foreach (var def in defs.Factions)
        {
            var list = towns[def.Id];
            Assert.Equal([def.Settlement, .. def.Towns], list.Select(t => t.Name));
            Assert.Equal([true, .. def.Towns.Select(_ => false)], list.Select(t => t.Capital));
            Assert.Equal(def.Population, list.Sum(t => t.Population), 6);
            Assert.All(list, t => Assert.True(t.Position.X >= s.Margin - 1e-6 && t.Position.Y >= s.Margin - 1e-6
                && t.Position.X <= s.Width - s.Margin + 1e-6 && t.Position.Y <= s.Height - s.Margin + 1e-6, $"{t.Name} at {t.Position}"));
            Assert.All(list, t => Assert.True(t.Position.DistanceTo(me) >= s.PlayerSpacing, $"{t.Name} is too near"));
        }
        var all = towns.Values.SelectMany(x => x).ToList();
        foreach (var a in all)
            foreach (var b in all.Where(b => b != a)) Assert.True(a.Position.DistanceTo(b.Position) > 3, $"{a.Name} and {b.Name} stand on each other");
        // The same seed, the same world.
        Assert.Equal(JsonSerializer.Serialize(towns, SaveFile.Json), JsonSerializer.Serialize(WorldMapRules.Settle(defs, (ulong)seed), SaveFile.Json));
    }

    [Fact]
    public void GuestsComeFromTheSideOfTheirTownAndNoCampStandsOnTheMap()
    {
        var w = TestData.FlatWorld(60);
        var me = WorldMapRules.PlayerPlace(w.Defs);
        var middle = new Settlement.Core.Geometry.Vec2(w.Map.WorldWidth / 2, w.Map.WorldHeight / 2);
        foreach (var f in w.Diplomacy.Factions)
        {
            var (a, b) = ((f.Capital.Position - me).Normalized(), (f.Home - middle).Normalized());
            Assert.True(a.X * b.X + a.Y * b.Y > 0.99, $"{f.Id}: {a} vs {b}");
            Assert.InRange(WorldMapRules.DaysToPlayer(w, f.Capital), 1, 4);
        }
    }

    [Fact]
    public void AGameMayLeaveFactionsOutAndASaveRemembersIt()
    {
        var all = new GameSimulation(TestData.Defs, 777);
        Assert.Equal(TestData.Defs.Factions.Count, all.World.Diplomacy.Factions.Count);
        var two = new GameSimulation(TestData.Defs, 777, factions: ["brama", "lypova"]);
        Assert.Equal(["lypova", "brama"], two.World.Diplomacy.Factions.Select(f => f.Id));
        Assert.Equal(["brama"], F(two.World, "lypova").Relations.Keys);
        // The ones who stayed live where they would live anyway.
        Assert.Equal(F(all.World, "brama").Capital.Position, F(two.World, "brama").Capital.Position);

        Days(two.World, 30);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(two));
        Assert.Equal(JsonSerializer.Serialize(two.World.Diplomacy, SaveFile.Json), JsonSerializer.Serialize(loaded.World.Diplomacy, SaveFile.Json));

        var none = new GameSimulation(TestData.Defs, 777, factions: []);
        Days(none.World, 30);
        Assert.Empty(none.World.Diplomacy.Factions);
        Assert.Throws<KeyNotFoundException>(() => new GameSimulation(TestData.Defs, 777, factions: ["atlantis"]));
    }

    [Fact]
    public void AWeakerFactionDoesNotAttackAStrongerOne()
    {
        var w = Warlike();
        NoHatred(w);
        Relate(w, "chornogor", "lisovyky", -90);
        var (bold, meek) = (F(w, "chornogor"), F(w, "lisovyky"));
        bold.Strength = 5;
        meek.Strength = 7; // too much for the baron; enough even for the careful forest folk
        Assert.False(DiplomacyRules.DaresToAttack(w, bold, meek));
        Assert.True(DiplomacyRules.DaresToAttack(w, meek, bold));
        meek.Strength = 5.7;
        Assert.False(DiplomacyRules.DaresToAttack(w, meek, bold));
        bold.Strength = 4.9;
        meek.Strength = 5.6;
        Days(w, 1);
        Assert.Null(bold.AtWarWith);

        bold.Strength = 20;
        Days(w, 1);
        Assert.Equal("lisovyky", bold.AtWarWith);
        Assert.Contains(w.EventLog, e => e.Text.Contains("Баронство Чорногор проти Лісові общини"));
    }

    [Fact]
    public void StrongFriendsHoldAnAttackerBackAndHelpWhenItComesToWar()
    {
        var w = Warlike();
        NoHatred(w);
        Relate(w, "chornogor", "lisovyky", -90);
        var (bold, meek, friend) = (F(w, "chornogor"), F(w, "lisovyky"), F(w, "brama"));
        (bold.Strength, meek.Strength, friend.Strength) = (20, 10, 60);
        Assert.True(DiplomacyRules.DaresToAttack(w, bold, meek));

        Relate(w, "brama", "lisovyky", 60);
        Assert.Equal([friend], DiplomacyRules.Friends(w, meek, bold));
        Assert.Equal(10 + 60 * w.Defs.Diplomacy.PactShare, DiplomacyRules.Power(w, meek, bold), 6);
        Assert.False(DiplomacyRules.DaresToAttack(w, bold, meek));
        // A friend of both sides, or one busy with its own war, does not count.
        Relate(w, "brama", "chornogor", 60);
        Assert.Empty(DiplomacyRules.Friends(w, meek, bold));
        Relate(w, "brama", "chornogor", 0);
        friend.AtWarWith = "lypova";
        Assert.True(DiplomacyRules.DaresToAttack(w, bold, meek));
        friend.AtWarWith = null;

        // Strong enough even so: the friend sends help and turns against the attacker.
        bold.Strength = 100;
        Days(w, 1);
        Assert.Equal("lisovyky", bold.AtWarWith);
        Assert.True(meek.Strength > 25, $"help came: {meek.Strength}");
        Assert.Equal(w.Defs.Diplomacy.PactAnger, F(w, "brama").Relations["chornogor"], 6);
    }

    [Fact]
    public void AFactionThatHatesThePlayerWaitsWhileTheyAreStronger()
    {
        var w = Warlike();
        var bold = F(w, "chornogor");
        var ally = F(w, "lypova");
        ally.Alliance = true;
        ally.Strength = 200;
        for (var i = 0; i < 10; i++)
        {
            bold.Attitude = -95;
            Days(w, 1);
        }
        Assert.Equal(Stance.Peace, bold.Stance);
        ally.Alliance = false;
        for (var i = 0; i < 10 && bold.Stance == Stance.Peace; i++)
        {
            bold.Attitude = -95;
            Days(w, 1);
        }
        Assert.Equal(Stance.War, bold.Stance);
    }

    [Fact]
    public void ArmiesMarchBeyondTheMapAndPlunderTheNearestTown()
    {
        var w = Warlike();
        NoHatred(w);
        var (a, b) = (F(w, "chornogor"), F(w, "lisovyky"));
        a.AtWarWith = b.Id; b.AtWarWith = a.Id;
        a.WarUntil = b.WarUntil = 1000;
        var town = WorldMapRules.NearestTown(b, a.Capital.Position);
        var people = town.Population;
        var journey = new Journey { Faction = a.Id, Target = b.Id, Kind = PartyKind.Army, Count = 5, ArrivesDay = w.Day + 2 };
        w.Diplomacy.Journeys.Add(journey);
        a.LastArmyDay = b.LastArmyDay = 1000;
        Days(w, 1);
        Assert.Contains(journey, w.Diplomacy.Journeys);
        var before = a.Strength;
        Days(w, 1);
        Assert.DoesNotContain(journey, w.Diplomacy.Journeys);
        Assert.Equal(people * (1 - 5 * w.Defs.Diplomacy.TownLossPerWarrior), town.Population, 6);
        Assert.Equal(0, b.Strength); // fifteen would be lost, but it had less
        Assert.True(a.Strength < before - 1, "the town defended itself");
        Assert.Contains(w.EventLog, e => e.Text.Contains(town.Name));

        // What is carried off goes to the attacker's treasury.
        var (mine, theirs) = (a.Wealth, b.Wealth);
        DiplomacyRules.Strike(w, a, b, 5);
        Assert.Equal(theirs * (1 - 5 * w.Defs.Diplomacy.PlunderPerWarrior), b.Wealth, 6);
        Assert.Equal(mine + theirs - b.Wealth, a.Wealth, 6);
    }

    [Fact]
    public void TheTreasuryPaysForTheArmyAndStaysWithinReason()
    {
        var w = Warlike(recovery: 0.05);
        NoHatred(w);
        var (rich, poor) = (F(w, "lypova"), F(w, "brama"));
        rich.Wealth = 5000;
        poor.Wealth = 0;
        Days(w, 10);
        Assert.True(rich.Strength / DiplomacyRules.PeacetimeStrength(w, rich) > 1.05);
        Assert.True(poor.Strength / DiplomacyRules.PeacetimeStrength(w, poor) < 1);
        Days(w, 400);
        foreach (var f in w.Diplomacy.Factions)
        {
            var def = DiplomacyRules.Def(w, f);
            Assert.InRange(f.Wealth, def.Wealth * 0.5, def.Wealth * 8);
            Assert.InRange(f.Population, def.Population, def.Population * w.Defs.Diplomacy.MaxGrowthFactor);
        }
    }

    [Fact]
    public void AnEnvoyTravelsForDaysBeforeItIsSeen()
    {
        var w = TestData.FlatWorld(TestData.With(s => s with
        {
            Diplomacy = s.Diplomacy with { RequestChancePerDay = 1, OfferChancePerDay = 0, FactionWarChancePerDay = 0 },
        }));
        Days(w, 1);
        var j = Assert.Single(w.Diplomacy.Journeys);
        Assert.Equal(PartyKind.Envoy, j.Kind);
        Assert.Equal(WorldMapRules.DaysToPlayer(w, F(w, j.Faction).Capital), j.ArrivesDay - j.StartDay);
        Assert.Empty(w.Diplomacy.Parties);
        Days(w, (int)(j.ArrivesDay - w.Day));
        var party = w.Diplomacy.Parties.First(p => p.Faction == j.Faction);
        Assert.Same(j.Request, party.Request);
        Assert.Equal(F(w, j.Faction).Home, party.Position);
    }

    [Fact]
    public void ASaveFromBeforeTheWorldMapGetsTownsWithItsPeople()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var model = JsonNode.Parse(SaveFile.ToJson(Snapshot.Capture(sim)))!.AsObject();
        var state = model["World"]!["Diplomacy"]!.AsObject();
        state.Remove("Journeys");
        state.Remove("Absent");
        foreach (var f in state["Factions"]!.AsArray().OfType<JsonObject>())
        {
            f.Remove("Towns");
            f["Population"] = 300.0;
        }
        var w = SaveFile.Load(TestData.Defs, Pack(model, 10)).World;
        foreach (var f in w.Diplomacy.Factions)
        {
            Assert.Equal(300, f.Population, 6);
            Assert.Equal(F(sim.World, f.Id).Towns.Select(t => (t.Name, t.Position)), f.Towns.Select(t => (t.Name, t.Position)));
        }
    }

    private static byte[] Pack(JsonObject model, int version)
    {
        using var gz = new MemoryStream();
        using (var z = new GZipStream(gz, CompressionLevel.Fastest, leaveOpen: true)) z.Write(JsonSerializer.SerializeToUtf8Bytes(model));
        var body = gz.ToArray();
        var header = new SaveHeader { Version = version, Checksum = Convert.ToHexStringLower(SHA256.HashData(body)) };
        return [.. "MSAVE\n"u8, .. JsonSerializer.SerializeToUtf8Bytes(header, SaveFile.Json), (byte)'\n', .. body];
    }
}
