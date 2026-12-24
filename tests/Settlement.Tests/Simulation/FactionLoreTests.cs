using System.Text.Json;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Factions stage Ф2: what factions remember, what is known of them, war bands on the road.</summary>
public class FactionLoreTests
{
    private static Faction F(GameWorld w, string id) => w.Diplomacy.Get(id)!;
    private static double Explained(GameWorld w, Faction f) => DiplomacyRules.Def(w, f).BaseAttitude + f.Deeds.Sum(d => d.Weight);

    [Fact]
    public void TemperAndRememberedDeedsExplainTheAttitude()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        w.AddToStorages("bread", 60, w.Map.StartPosition);
        var lypova = F(w, "lypova");
        f.Sim.Enqueue(new SendGiftCommand("lypova", "bread", 10));
        f.Sim.Enqueue(new SendGiftCommand("lypova", "bread", 10));
        f.Sim.StepOnce();
        var gift = Assert.Single(lypova.Deeds);
        Assert.Equal((DeedKind.Gift, "bread", 20, 2), (gift.Kind, gift.Subject, gift.Amount, gift.Count));
        Assert.Equal(Explained(w, lypova), lypova.Attitude, 6);

        // The memory of it fades with the attitude itself.
        f.Run(w.Defs.Calendar.SecondsPerDay * 5);
        Assert.True(gift.Weight < gift.Change * 0.9);
        Assert.Equal(Explained(w, lypova), lypova.Attitude, 6);

        f.Sim.Enqueue(new DeclareWarCommand("chornogor"));
        f.Sim.StepOnce();
        foreach (var x in w.Diplomacy.Factions) Assert.Equal(Explained(w, x), x.Attitude, 6);
        Assert.Contains(F(w, "chornogor").Deeds, d => d.Kind == DeedKind.WarByPlayer && d.Change < 0);
        Assert.Contains(F(w, "lisovyky").Deeds, d => d is { Kind: DeedKind.WarOnFoe, Subject: "chornogor", Change: > 0 });
    }

    [Fact]
    public void ASaveKeepsDeedsAndNews()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        FactionLore.Remember(sim.World, F(sim.World, "lypova"), DeedKind.Gift, 5, "bread", 10);
        FactionLore.Learn(sim.World, F(sim.World, "brama"));
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World;
        Assert.Single(F(loaded, "lypova").Deeds);
        Assert.NotNull(F(loaded, "brama").News);
        Assert.Equal(JsonSerializer.Serialize(sim.World.Diplomacy, SaveFile.Json), JsonSerializer.Serialize(loaded.Diplomacy, SaveFile.Json));
    }

    [Fact]
    public void AFactionRemembersOnlySoManyDeedsAndTheAttitudeStays()
    {
        var w = TestData.FlatWorld(TestData.With(s => s with { Diplomacy = s.Diplomacy with { DeedsKept = 2 } }));
        var f = F(w, "lypova");
        FactionLore.Remember(w, f, DeedKind.Gift, 5, "bread");
        FactionLore.Remember(w, f, DeedKind.Trade, 2);
        FactionLore.Remember(w, f, DeedKind.RequestRefused, -8);
        Assert.Equal([DeedKind.Trade, DeedKind.RequestRefused], f.Deeds.Select(d => d.Kind));
        Assert.Equal(5, FactionLore.Forgotten(w, f), 6);
        // What the scale cut off does not count.
        FactionLore.Remember(w, f, DeedKind.Gift, 500, "coins");
        Assert.Equal(100, f.Attitude);
        Assert.Equal(7, FactionLore.Forgotten(w, f), 6); // the trade is forgotten too
    }

    [Theory]
    [InlineData(0, 0, 5)]
    [InlineData(4.9, 0, 5)]
    [InlineData(5, 5, 10)]
    [InlineData(12, 10, 20)]
    [InlineData(49, 20, 50)]
    [InlineData(120, 100, 200)]
    [InlineData(435, 200, 500)]
    [InlineData(1200, 1000, 2000)]
    public void RumoursNameRoundNumbers(double value, double low, double high) =>
        Assert.Equal(new Estimate(low, high), FactionLore.Rough(value));

    [Fact]
    public void MerchantsNewsAreExactForSomeDaysAndAnAllyHidesNothing()
    {
        var w = TestData.FlatWorld(40);
        var f = F(w, "lypova");
        var before = FactionLore.Report(w, f);
        Assert.Equal((Knowledge.Rumour, -1L, false), (before.Knowledge, before.Age, before.Strength.Exact));

        FactionLore.Learn(w, f);
        var known = Math.Round(f.Strength);
        f.Strength += 50; // happens far away: the news are of that day
        w.Day += w.Defs.Diplomacy.NewsDays;
        var news = FactionLore.Report(w, f);
        Assert.Equal((Knowledge.News, (long)w.Defs.Diplomacy.NewsDays), (news.Knowledge, news.Age));
        Assert.Equal(new Estimate(known, known), news.Strength);
        Assert.Equal(f.Towns.Count, news.Towns.Count);

        w.Day++;
        Assert.Equal(Knowledge.Rumour, FactionLore.Report(w, f).Knowledge);
        f.Alliance = true;
        Assert.Equal(new Estimate(Math.Round(f.Strength), Math.Round(f.Strength)), FactionLore.Report(w, f).Strength);
    }

    [Fact]
    public void AWarBandIsOnTheRoadForDaysAndTurnsBackWhenPeaceIsMade()
    {
        var f = new EconomyFixture(settlers: 0);
        var w = f.World;
        var d = w.Defs.Diplomacy;
        w.ThreatsEnabled = true;
        foreach (var e in w.Defs.Threats.Events) w.EventLastDay[e.Id] = 10_000;
        var foe = F(w, "chornogor");
        foe.Strength = 200;
        f.Sim.Enqueue(new DeclareWarCommand(foe.Id));
        var day = w.Defs.Calendar.SecondsPerDay;
        Journey? Band() => w.Diplomacy.Journeys.FirstOrDefault(j => j.AgainstPlayer);
        f.RunUntil(() => Band() is not null, day * 4);
        var band = Band()!;
        Assert.Equal(WorldMapRules.DaysToPlayer(w, WorldMapRules.NearestToPlayer(w, foe)), band.ArrivesDay - band.StartDay);
        Assert.True(band.ArrivesDay - foe.StanceSince >= d.WarFirstRaidDays);
        Assert.Empty(w.Raids);
        Assert.Contains(w.EventLog, e => e.Bad && e.Text.StartsWith("Чутки: загін"));
        f.RunUntil(() => w.Raids.Any(), day * 4);
        Assert.Equal(band.ArrivesDay, w.Day);
        Assert.Equal(band.Count, w.Raids.Single().InitialCount);

        // The next one is called back by a peace.
        foreach (var id in w.Raids.Single().Members.ToList())
            Settlement.Simulation.Systems.EnemyDeaths.Kill(new Settlement.Simulation.Systems.SimContext(w, f.Sim.Events, 0, 0.1), w.GetEnemy(id)!);
        foe.Strength = 200;
        f.RunUntil(() => Band() is not null, day * (d.WarRaidEveryDays + 2));
        Assert.Equal(band.ArrivesDay + d.WarRaidEveryDays, Band()!.ArrivesDay);
        DiplomacyRules.MakePeace(w, foe);
        Assert.Null(Band());
    }
}
