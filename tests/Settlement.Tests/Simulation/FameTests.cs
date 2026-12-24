using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>The settlement's fame: tales of its deeds, how they spread and what they bring (factions stage Ф8).</summary>
public class FameTests
{
    private const string Foe = "chornogor";

    private static DefDatabase Calm(int newcomers = 0) => TestData.With(s => s with
    {
        Threats = s.Threats with { Events = [] },
        Needs = s.Needs with { Immigration = s.Needs.Immigration with { MaxPerArrival = newcomers, MinMood = 0, MaxMissingFood = 1000 } },
        Diplomacy = s.Diplomacy with
        {
            RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0, RelationNoisePerDay = 0, WarFirstRaidDays = 1000,
            Deals = s.Diplomacy.Deals with { GuestChancePerDay = 0, TributeChancePerDay = 0, RefugeesChancePerDay = 0, TheftChancePerDay = 0, HordeMinPeople = 1000 },
            Campaign = s.Diplomacy.Campaign with { Luck = 0 },
        },
    });

    private static EconomyFixture Village(int soldiers = 0, int newcomers = 0)
    {
        var f = new EconomyFixture(settlers: 12, forest: false, defs: Calm(newcomers));
        var w = f.World;
        w.AddBuilding("well", new(36, 76), 0, complete: true);
        w.AddBuilding("storehouse", new(20, 60), 0, complete: true);
        w.AddToStorages("bread", 300, EconomyFixture.StorePos);
        if (soldiers == 0) return f;
        var barracks = w.AddBuilding("barracks", new(50, 80), 0, complete: true).Id;
        foreach (var s in w.Settlers.Take(soldiers).ToList()) w.Enlist(s, "infantry", w.SquadFor(barracks));
        DiplomacyRules.DeclareWar(w, w.Diplomacy.Get(Foe)!, byPlayer: true);
        return f;
    }

    private static Faction F(EconomyFixture f, string id) => f.World.Diplomacy.Get(id)!;
    private static double Day(GameWorld w) => w.Defs.Calendar.SecondsPerDay;

    /// <summary>A name everybody has heard, of this worth today.</summary>
    private static void Known(GameWorld w, double fame)
    {
        w.Diplomacy.Tales.Clear();
        foreach (var f in w.Diplomacy.Factions) f.Capital.Position = WorldMapRules.PlayerPlace(w.Defs);
        w.Diplomacy.Tales.Add(new Tale { Day = w.Day - 10, Kind = fame < 0 ? TaleKind.Plundered : TaleKind.TownSpared, Faction = Foe, Town = "X", Place = WorldMapRules.PlayerPlace(w.Defs), Value = fame / (1 - 10.0 / w.Defs.Diplomacy.Fame.Days) });
    }

    private static BattleReport Storm(EconomyFixture f, bool capital, CampaignAim aim)
    {
        var w = f.World;
        var town = capital ? F(f, Foe).Capital : F(f, Foe).Towns.First(t => !t.Capital);
        f.Sim.Enqueue(new SendCampaignCommand(Foe, town.Name, [.. w.Settlers.Where(s => s.IsSoldier).Select(s => s.Id.Value)], 0, aim, []));
        f.Sim.StepOnce();
        Assert.Single(w.Diplomacy.Embassies);
        f.RunUntil(() => w.Diplomacy.Battles.Count > 0, Day(w) * 20);
        return Assert.Single(w.Diplomacy.Battles);
    }

    [Fact]
    public void ATaleGoesByTheRoadsAndFades()
    {
        var f = Village();
        var w = f.World;
        var lypova = F(f, "lypova");
        lypova.TradeAgreement = true;
        f.Sim.Enqueue(new BreakTreatyCommand("lypova", Treaty.TradeAgreement));
        f.Sim.StepOnce();
        var tale = Assert.Single(w.Diplomacy.Tales);
        Assert.Equal((TaleKind.TreatyBroken, "lypova", w.Defs.Diplomacy.Fame.TreatyBroken), (tale.Kind, tale.Faction, tale.Value));
        Assert.Equal(tale.Value, FameRules.Of(w, lypova), 9); // whom it was done to knows at once
        foreach (var other in w.Diplomacy.Factions.Where(o => o != lypova))
        {
            Assert.Equal(tale.Day + WorldMapRules.DaysToPlayer(w, other.Capital), FameRules.Reaches(w, tale, other));
            Assert.Equal(0, FameRules.Of(w, other));
            Assert.Contains("дійде сюди", Assert.Single(FactionWords.Tales(w, other)).Text);
        }
        // Later all know, it weighs less, and at last it is forgotten.
        w.Diplomacy.Tales[0].Day = w.Day - w.Defs.Diplomacy.Fame.Days / 2;
        Assert.All(w.Diplomacy.Factions, o => Assert.Equal(tale.Value / 2, FameRules.Of(w, o), 6));
        Assert.Equal(tale.Value / 2, FameRules.OnTheRoads(w), 6);
        w.Diplomacy.Tales[0].Day = w.Day - w.Defs.Diplomacy.Fame.Days;
        FameRules.Forget(w);
        Assert.Empty(w.Diplomacy.Tales);
    }

    [Fact]
    public void WarOnAPartnerIsABrokenWordWarOnAStrangerIsNot()
    {
        var f = Village();
        var w = f.World;
        DiplomacyRules.DeclareWar(w, F(f, Foe), byPlayer: true);
        Assert.Empty(w.Diplomacy.Tales);
        F(f, "lypova").TradeAgreement = F(f, "brama").TradeAgreement = true;
        DiplomacyRules.DeclareWar(w, F(f, "brama"), byPlayer: false); // it was they who broke it
        Assert.Empty(w.Diplomacy.Tales);
        DiplomacyRules.DeclareWar(w, F(f, "lypova"), byPlayer: true);
        Assert.Equal(TaleKind.TreatyBroken, Assert.Single(w.Diplomacy.Tales).Kind);
    }

    [Fact]
    public void KindnessToTheSameFactionCountsOnceHarmAddsUp()
    {
        var f = Village();
        var w = f.World;
        var s = w.Defs.Diplomacy.Fame;
        var monks = F(f, "monastyr");
        for (var i = 0; i < 3; i++) FameRules.Tell(w, TaleKind.RefugeesTaken, monks);
        Assert.Equal(s.RefugeesTaken, FameRules.Of(w, monks), 9);
        FameRules.Tell(w, TaleKind.TownSpared, monks, monks.Capital);
        Assert.Equal(s.RefugeesTaken + s.TownSpared, FameRules.Of(w, monks), 9);
        w.Diplomacy.Tales.Clear();
        for (var i = 0; i < 2; i++) FameRules.Tell(w, TaleKind.Plundered, monks, monks.Capital);
        Assert.Equal(2 * s.Plundered, FameRules.Of(w, monks), 9);
        // Whoever harms the brigands is praised.
        w.Diplomacy.Tales.Clear();
        var brigands = w.Diplomacy.Factions.First(x => DiplomacyRules.Def(w, x).Brigands);
        FameRules.Tell(w, TaleKind.Plundered, brigands, brigands.Capital);
        Assert.Equal(-s.Plundered * s.BrigandShare, w.Diplomacy.Tales[0].Value, 9);
    }

    [Fact]
    public void AGoodNameMakesTreatiesEasierABadOneMakesGoodsDearerAndEnemiesAfraid()
    {
        var f = Village();
        var w = f.World;
        var (s, lypova) = (w.Defs.Diplomacy.Fame, F(f, "lypova"));
        Known(w, 0);
        w.Diplomacy.Tales.Clear();
        lypova.Attitude = w.Defs.Diplomacy.TradeAgreementFrom - 5;
        var price = DiplomacyRules.Markup(w, "lypova");
        Assert.False(EmbassyRules.Agrees(w, lypova, Treaty.TradeAgreement, 0));
        Known(w, 40);
        Assert.True(EmbassyRules.Agrees(w, lypova, Treaty.TradeAgreement, 0));
        Assert.Equal(price, DiplomacyRules.Markup(w, "lypova"), 9);
        Assert.Equal(1, FameRules.Fear(w, lypova));
        Known(w, -40);
        lypova.Attitude = w.Defs.Diplomacy.TradeAgreementFrom + 5;
        Assert.False(EmbassyRules.Agrees(w, lypova, Treaty.TradeAgreement, 0));
        Assert.Equal(price * (1 + 40 * s.PriceShare), DiplomacyRules.Markup(w, "lypova"), 6);
        Assert.Equal(1 + 40 * s.FearShare, FameRules.Fear(w, lypova), 6);
        // Just strong enough for a war against a nobody, not against the terrible.
        lypova.Strength = 0;
        while (!DiplomacyRules.Dares(w, lypova, DiplomacyRules.Power(w, lypova, null), DiplomacyRules.PlayerPower(w, lypova))) lypova.Strength += 0.1;
        Assert.False(DiplomacyRules.DaresToAttack(w, lypova, null));
        w.Diplomacy.Tales.Clear();
        Assert.True(DiplomacyRules.DaresToAttack(w, lypova, null));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(40, 3)]
    [InlineData(-40, 1)]
    public void NewcomersFollowTheName(double fame, int expected)
    {
        var f = Village(newcomers: 2);
        var w = f.World;
        for (var i = 0; i < 6; i++) w.AddBuilding("house", new(20 + i * 14, 110), 0, complete: true);
        foreach (var s in w.Settlers) s.Mood = 1;
        if (fame != 0) Known(w, fame);
        w.LastArrivalDay = w.Day - 5;
        f.Run(5);
        Assert.Equal(12 + expected, w.SettlerCount);
    }

    [Fact]
    public void ASparedTownGivesNoLootButAGoodName()
    {
        var f = Village(soldiers: 6);
        var w = f.World;
        var (foe, town) = (F(f, Foe), F(f, Foe).Towns.First(t => !t.Capital));
        var (people, wealth, attitude) = (town.Population, foe.Wealth, foe.Attitude);
        var report = Storm(f, capital: false, CampaignAim.Spare);
        Assert.True(report.Won && report.Spared && !report.Tribute && report.Loot.Count == 0);
        Assert.True(town.Population >= people * 0.99 && foe.Wealth > wealth * 0.9);
        Assert.False(CampaignRules.KeepsWatch(w, town));
        Assert.True(foe.Attitude > attitude);
        Assert.Contains(foe.Deeds, x => x.Kind == DeedKind.Spared);
        Assert.Equal((TaleKind.TownSpared, town.Name), (w.Diplomacy.Tales[^1].Kind, w.Diplomacy.Tales[^1].Town));
        Assert.Equal(Stance.War, foe.Stance);
    }

    [Theory]
    [InlineData(CampaignAim.Spare)]
    [InlineData(CampaignAim.Plunder)]
    public void ASparedCapitalMakesPeaceAPlunderedOneFalls(CampaignAim aim)
    {
        var f = Village(soldiers: 6);
        var w = f.World;
        var foe = F(f, Foe);
        (foe.Strength, foe.Capital.Population) = (2, 10);
        var report = Storm(f, capital: true, aim);
        Assert.True(report.Won);
        Assert.Equal(aim == CampaignAim.Plunder, report.Fell);
        Assert.Equal(aim == CampaignAim.Plunder, w.Diplomacy.Get(Foe) is null);
        Assert.Equal(aim == CampaignAim.Plunder ? TaleKind.CapitalRazed : TaleKind.CapitalSpared, w.Diplomacy.Tales[^1].Kind);
        if (aim == CampaignAim.Plunder) return;
        Assert.Equal((Stance.Peace, 0L), (foe.Stance, foe.RevengeDay));
        f.RunUntil(() => w.Diplomacy.Embassies.Count == 0, Day(w) * 20); // and the soldiers come home
        Assert.Equal(6 - report.Dead.Count, w.Settlers.Count(s => s.IsSoldier));
    }

    [Theory]
    [InlineData(-40, true)]
    [InlineData(0, false)]
    public void ATownOpensItsGatesToTheTerrible(double fame, bool surrenders)
    {
        var f = Village(soldiers: 6);
        var w = f.World;
        var foe = F(f, Foe);
        foe.Strength = 5;
        if (fame != 0) Known(w, fame);
        var strength = foe.Strength;
        var report = Storm(f, capital: false, CampaignAim.Tribute);
        Assert.True(report.Won && report.Tribute);
        Assert.Equal(surrenders, report.Surrendered);
        Assert.Equal(surrenders, w.EventLog.Any(e => e.Text.Contains("без бою")));
        if (surrenders) Assert.Equal(0, report.Dead.Count + report.Wounded.Count);
        Assert.True(foe.Towns.First(t => !t.Capital).TributeUntil > w.Day);
        Assert.Contains(surrenders ? "здалося без бою" : "місто взято", FactionWords.Report(w, report));
    }

    [Fact]
    public void TalesAreSavedAndOlderGamesStartWithACleanName()
    {
        var sim = new GameSimulation(Calm(), 777);
        var (w, foe) = (sim.World, sim.World.Diplomacy.Get(Foe)!);
        FameRules.Tell(w, TaleKind.Plundered, foe, foe.Towns[1]);
        var file = SaveFile.Write(sim);
        var back = SaveFile.Load(w.Defs, file).World;
        Assert.Single(back.Diplomacy.Tales);
        Assert.Equal(JsonSerializer.Serialize(w.Diplomacy.Tales), JsonSerializer.Serialize(back.Diplomacy.Tales));
        Assert.Equal(FameRules.OnTheRoads(w), FameRules.OnTheRoads(back));
        var old = SnowAndIceTests.Downgrade(file, 17, world => world["Diplomacy"]!.AsObject().Remove("Tales"));
        Assert.Empty(SaveFile.Load(w.Defs, old).World.Diplomacy.Tales);
    }
}
