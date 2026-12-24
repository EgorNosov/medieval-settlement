using System.Text.Json;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Stage 8: factions' parties walking the map — envoys, armies, battles, reinforcements.</summary>
public class PartyTests
{
    private static Faction F(GameWorld w, string id) => w.Diplomacy.Get(id)!;

    private static List<T> Collect<T>(EconomyFixture f) where T : IDomainEvent
    {
        var list = new List<T>();
        f.Sim.Events.Subscribe<T>(list.Add);
        return list;
    }

    /// <summary>A quiet world: no random diplomacy, so only the parties a test sends are on the map.</summary>
    private static EconomyFixture Quiet(int settlers = 0) => new(settlers: settlers, defs: TestData.With(s => s with
    {
        Diplomacy = s.Diplomacy with { RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0 },
    }));

    private static void MakeWar(GameWorld w, string a, string b)
    {
        F(w, a).AtWarWith = b;
        F(w, b).AtWarWith = a;
        F(w, a).WarUntil = F(w, b).WarUntil = 1000;
    }

    [Fact]
    public void AnEnvoyWalksToTheSettlementAndOnlyThenTheRequestAppears()
    {
        var f = Quiet();
        var w = f.World;
        var received = Collect<RequestReceived>(f);
        var lypova = F(w, "lypova");
        var envoy = PartyRules.Spawn(w, lypova, PartyKind.Envoy, 1);
        envoy.Request = new DiplomaticRequest { Faction = lypova.Id, Kind = RequestKind.Goods, Resource = "bread", Amount = 10 };
        var start = envoy.Position;
        Assert.Equal(lypova.Home, start);

        f.Run(5);
        Assert.Empty(w.Diplomacy.Requests);
        Assert.True(envoy.Position.DistanceTo(start) > 3, "the envoy walks");

        f.RunUntil(() => w.Diplomacy.Requests.Count > 0, 600);
        Assert.Single(received);
        Assert.True(envoy.Position.DistanceTo(w.SettlementHeart()) <= w.Defs.Diplomacy.EnvoyArrivalRadius + 1);
        var request = w.Diplomacy.Requests.Single();
        Assert.Equal(w.Day + w.Defs.Diplomacy.RequestDays, request.Until);

        // Then it goes home and leaves the map.
        Assert.Equal(PartyPhase.Returning, envoy.Phase);
        f.RunUntil(() => w.Diplomacy.Parties.Count == 0, 600);
    }

    [Fact]
    public void AnEnvoyKilledOnTheWayBringsNothing()
    {
        var f = Quiet();
        var w = f.World;
        MakeWar(w, "lypova", "chornogor");
        var envoy = PartyRules.Spawn(w, F(w, "lypova"), PartyKind.Envoy, 1);
        envoy.Offer = new DiplomaticOffer { Faction = "lypova", Kind = OfferKind.TradeAgreement };
        // An enemy army stands in its way, not far from where it comes onto the map.
        var army = PartyRules.Spawn(w, F(w, "chornogor"), PartyKind.Army, 4, "lypova");
        army.Position = army.PreviousPosition = envoy.Position + (w.SettlementHeart() - envoy.Position).Normalized() * 12;
        var battles = Collect<FactionBattle>(f);

        f.RunUntil(() => battles.Count > 0, 600);
        Assert.DoesNotContain(w.Diplomacy.Parties, p => p.Id == envoy.Id);
        Assert.Equal(new FactionBattle("chornogor", "lypova", 0, 1), battles.Single());
        f.Run(30);
        Assert.Empty(w.Diplomacy.Offers);
    }

    [Fact]
    public void ArmiesOfFactionsAtWarMeetAndFightAndLossesAreStrengthLost()
    {
        var f = Quiet();
        var w = f.World;
        var d = w.Defs.Diplomacy;
        MakeWar(w, "lypova", "chornogor");
        var (lypova, chornogor) = (F(w, "lypova"), F(w, "chornogor"));
        var (sl, sc) = (lypova.Strength, chornogor.Strength);
        var a = PartyRules.Spawn(w, lypova, PartyKind.Army, 3, "chornogor");
        var b = PartyRules.Spawn(w, chornogor, PartyKind.Army, 6, "lypova");
        var battles = Collect<FactionBattle>(f);

        f.RunUntil(() => battles.Count > 0, 1200);
        var battle = battles.Single();
        Assert.Equal("chornogor", battle.Winner); // twice as many
        Assert.Equal(3, battle.LoserLost);
        Assert.Equal(sl - 3 * d.StrengthPerKill, lypova.Strength, 6);
        Assert.Equal(sc - battle.WinnerLost * d.StrengthPerKill, chornogor.Strength, 6);
        Assert.Equal(6 - battle.WinnerLost, b.Members.Count);
        Assert.Contains(w.EventLog, e => e.EventId == "battle" && e.Text.Contains("розбив"));
        Assert.DoesNotContain(a, w.Diplomacy.Parties);
    }

    [Fact]
    public void ArmiesMarchingOnEachOtherOnDifferentRoadsStillMeet()
    {
        // Bug (found by the end-to-end test): the way from A to B and the way from B to A can run
        // farther apart than the engage radius, and the two armies passed each other unseen.
        var f = Quiet();
        var w = f.World;
        var d = w.Defs.Diplomacy;
        MakeWar(w, "lypova", "chornogor");
        var a = PartyRules.Spawn(w, F(w, "lypova"), PartyKind.Army, 4, "chornogor");
        var b = PartyRules.Spawn(w, F(w, "chornogor"), PartyKind.Army, 4, "lypova");
        // B sets out well to the side of A's way, so their roads never come within the engage radius.
        var way = (b.Position - a.Position).Normalized();
        var side = new Vec2(-way.Y, way.X) * (3 * d.EngageRadius);
        var start = new[] { b.Position + side, b.Position - side }
            .First(p => p.X > 4 && p.Y > 4 && p.X < w.Map.WorldWidth - 4 && p.Y < w.Map.WorldHeight - 4 && w.Nav.IsWalkable(p));
        b.Position = b.PreviousPosition = start;
        var battles = Collect<FactionBattle>(f);

        f.RunUntil(() => battles.Count > 0 || (a.Phase == PartyPhase.Returning && b.Phase == PartyPhase.Returning), 3000);
        Assert.Single(battles);
    }

    [Fact]
    public void AnArmyTurnsOnlyOnANearbyMarchingEnemyArmy()
    {
        // No chases across the map: far away or going home, the enemy's army is left alone.
        var f = Quiet();
        var w = f.World;
        var d = w.Defs.Diplomacy;
        MakeWar(w, "lypova", "chornogor");
        var a = PartyRules.Spawn(w, F(w, "lypova"), PartyKind.Army, 4, "chornogor");
        var b = PartyRules.Spawn(w, F(w, "chornogor"), PartyKind.Army, 4, "lypova");
        var camp = F(w, "chornogor").Home;
        Assert.True(a.Position.DistanceTo(b.Position) > d.ArmyInterceptRadius, "the camps are farther apart than the radius");
        b.Position = b.PreviousPosition = a.Position + (b.Position - a.Position).Normalized() * (d.ArmyInterceptRadius + 10);
        f.Run(1);
        Assert.Equal(camp, a.PathGoal);

        b.Phase = PartyPhase.Returning;
        b.Position = b.PreviousPosition = a.Position + (camp - a.Position).Normalized() * (d.EngageRadius + 15);
        f.Run(25);
        Assert.Equal(camp, a.PathGoal);

        b.Phase = PartyPhase.Going;
        f.Run(25);
        Assert.True(a.PathGoal.DistanceTo(b.Position) < 3, $"goal {a.PathGoal}, enemy army at {b.Position}");
    }

    [Fact]
    public void AnArmyThatCrossedTheMapReachesTheEnemyTownAndWearsItDown()
    {
        var f = Quiet();
        var w = f.World;
        MakeWar(w, "lypova", "chornogor");
        var chornogor = F(w, "chornogor");
        var before = chornogor.Strength;
        var army = PartyRules.Spawn(w, F(w, "lypova"), PartyKind.Army, 4, "chornogor");
        f.RunUntil(() => army.Phase == PartyPhase.Returning, 1200);
        Assert.Equal(before - 4 * w.Defs.Diplomacy.CampAttackPerWarrior, chornogor.Strength, 6);
        f.RunUntil(() => !w.Diplomacy.Parties.Contains(army), 1200);
    }

    [Fact]
    public void AWarBetweenFactionsEndsWhenASideIsExhausted()
    {
        var f = Quiet();
        var w = f.World;
        MakeWar(w, "lypova", "chornogor");
        var lypova = F(w, "lypova");
        lypova.Strength = DiplomacyRules.PeacetimeStrength(w, lypova) * w.Defs.Diplomacy.WarExhaustedBelow / 2;
        f.RunUntil(() => w.Day >= 1, 400);
        f.Run(5);
        Assert.Null(lypova.AtWarWith);
        Assert.Null(F(w, "chornogor").AtWarWith);
        Assert.Contains(w.EventLog, e => e.Text.Contains("виснажена"));
    }

    [Fact]
    public void FactionsAtWarSendArmiesDaily()
    {
        var f = Quiet();
        var w = f.World;
        MakeWar(w, "lypova", "chornogor");
        f.RunUntil(() => w.Day >= 1, 400);
        f.Run(5);
        Assert.Contains(w.Diplomacy.Journeys, p => p.Faction == "lypova" && p.Kind == PartyKind.Army && p.Target == "chornogor");
        Assert.Contains(w.Diplomacy.Journeys, p => p.Faction == "chornogor" && p.Kind == PartyKind.Army && p.Target == "lypova");
    }

    [Fact]
    public void AnAllySendsReinforcementsThatFightTheRaidersAndGoHome()
    {
        var f = Quiet();
        var w = f.World;
        var d = w.Defs.Diplomacy;
        var lypova = F(w, "lypova");
        lypova.TradeAgreement = lypova.Alliance = true;
        lypova.Strength = 100;
        // A troll coming for the storehouse: nobody but the reinforcements can stop it.
        var raid = CombatTests.Spawn(f, "troll", 1, new Vec2(95, 20));

        f.Run(0.2);
        var help = Assert.Single(w.Diplomacy.Parties, p => p.Kind == PartyKind.Reinforcement);
        Assert.Equal(Math.Min(d.MaxReinforcement, (int)(100 * d.ReinforcementShare / d.StrengthPerWarrior)), help.Members.Count);
        Assert.Equal(w.Day, lypova.LastReinforcementDay);

        f.RunUntil(() => raid.Members.All(id => w.GetEnemy(id) is null), 900);
        Assert.Equal(1, raid.Killed);
        f.Run(0.2);
        Assert.True(help.Phase == PartyPhase.Returning || !w.Diplomacy.Parties.Contains(help));
        f.RunUntil(() => !w.Diplomacy.Parties.Contains(help), 900);

        // Not again until the cooldown is over.
        CombatTests.Spawn(f, "troll", 1, EconomyFixture.StorePos + new Vec2(-12, 0));
        f.Run(0.2);
        Assert.DoesNotContain(w.Diplomacy.Parties, p => p.Kind == PartyKind.Reinforcement);
    }

    [Fact]
    public void AttackingAPeacefulPartyNeedsConfirmationAndDeclaresWar()
    {
        var f = Quiet(settlers: 2);
        var w = f.World;
        var barracks = w.AddBuilding("barracks", new Vec2(60, 84), 0, complete: true).Id;
        f.Sim.Enqueue(new TrainSoldierCommand(barracks, "militia"));
        f.Run(0.1);
        var squad = Assert.Single(w.Squads.Values);
        var rejected = Collect<CommandRejected>(f);
        var lisovyky = F(w, "lisovyky");
        var envoy = PartyRules.Spawn(w, lisovyky, PartyKind.Envoy, 1);
        envoy.Position = envoy.PreviousPosition = EconomyFixture.StorePos + new Vec2(-15, 0);

        f.Sim.Enqueue(new AttackPartyCommand(squad.Id, envoy.Id));
        f.Run(0.1);
        Assert.Single(rejected);
        Assert.Equal(Stance.Peace, lisovyky.Stance);
        Assert.Contains(envoy, w.Diplomacy.Parties);

        f.Sim.Enqueue(new AttackPartyCommand(squad.Id, envoy.Id, Confirmed: true));
        f.Run(0.2);
        Assert.Equal(Stance.War, lisovyky.Stance);
        Assert.DoesNotContain(envoy, w.Diplomacy.Parties);
        var raid = Assert.Single(w.Raids, r => r.Faction == "lisovyky");
        Assert.Equal(raid.Members[0], squad.Order.Enemy);
        Assert.Equal(OrderKind.Attack, squad.Order.Kind);
        var enemy = w.GetEnemy(raid.Members[0])!;
        Assert.Equal(PartyRules.MaxHp(w, "lisovyky"), enemy.Hp, 6);
        Assert.Equal(w.Defs.Enemy(w.Defs.Diplomacy.WarEnemy).Hp * w.Defs.Race("forestfolk").HpMultiplier, w.EnemyMaxHp(enemy), 6);
    }

    [Fact]
    public void PartiesOfAFactionAtWarWithThePlayerTurnIntoEnemies()
    {
        var f = Quiet();
        var w = f.World;
        var chornogor = F(w, "chornogor");
        MakeWar(w, "lypova", "chornogor");
        var army = PartyRules.Spawn(w, chornogor, PartyKind.Army, 3, "lypova");
        var envoy = PartyRules.Spawn(w, chornogor, PartyKind.Envoy, 1);
        DiplomacyRules.DeclareWar(w, chornogor, byPlayer: false);
        f.Run(0.1);
        Assert.DoesNotContain(army, w.Diplomacy.Parties);
        Assert.Contains(envoy, w.Diplomacy.Parties); // envoys keep their truce
        Assert.Equal(3, w.Raids.Single(r => r.Faction == "chornogor").Members.Count);
    }

    [Fact]
    public void PartiesTakeTheirFactionsRace()
    {
        var w = TestData.FlatWorld(60);
        var brama = F(w, "brama");
        var dwarf = w.Defs.Race("dwarf");
        var unit = PartyRules.Unit(w);
        var party = PartyRules.Spawn(w, brama, PartyKind.Army, 2, "lypova");
        Assert.All(party.Members, m => Assert.Equal(unit.Hp * dwarf.HpMultiplier, m.Hp, 9));
        Assert.Equal(unit.Attack * dwarf.AttackMultiplier, PartyRules.Attack(w, "brama"), 9);
        Assert.Equal(PartyRules.Speed(w, "lypova") * dwarf.SpeedMultiplier, PartyRules.Speed(w, "brama"), 9);
    }

    [Fact]
    public void PartiesOnTheWayAreSavedExactly()
    {
        var sim = new GameSimulation(TestData.With(s => s with
        {
            Diplomacy = s.Diplomacy with { RequestChancePerDay = 0, OfferChancePerDay = 0, FactionWarChancePerDay = 0 },
        }), 777);
        var w = sim.World;
        MakeWar(w, "lypova", "chornogor");
        PartyRules.Spawn(w, F(w, "lypova"), PartyKind.Army, 3, "chornogor");
        PartyRules.Spawn(w, F(w, "chornogor"), PartyKind.Army, 5, "lypova");
        var envoy = PartyRules.Spawn(w, F(w, "lisovyky"), PartyKind.Envoy, 1);
        envoy.Request = new DiplomaticRequest { Faction = "lisovyky", Kind = RequestKind.Goods, Resource = "bread", Amount = 5 };
        for (var i = 0; i < 200; i++) sim.StepOnce();
        Assert.NotEmpty(w.Diplomacy.Parties);

        var loaded = SaveFile.Load(w.Defs, SaveFile.Write(sim));
        for (var i = 0; i < 600; i++)
        {
            sim.StepOnce();
            loaded.StepOnce();
        }
        string Json(GameWorld x) => JsonSerializer.Serialize(x.Diplomacy, SaveFile.Json);
        Assert.Equal(Json(w), Json(loaded.World));
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
    }
}
