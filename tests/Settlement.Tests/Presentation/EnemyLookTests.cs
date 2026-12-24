using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Persistence;
using Xunit.Abstractions;

namespace Settlement.Tests.Presentation;

/// <summary>Enemies that are people (stage В1): their look, their pose and what the atlas holds for them.</summary>
public class EnemyLookTests(ITestOutputHelper output)
{
    private static readonly DefDatabase D = TestData.Defs;
    private static string PeopleFile => Path.Combine(TestData.RepoRoot, "data", "visuals", "people.json");
    private static readonly Lazy<PeopleLook> RealLook = new(() => PeopleLook.LoadFromFile(PeopleFile, D));
    private static PeopleLook Look => RealLook.Value;

    private static GameSimulation Raid(string eventId)
    {
        var sim = new GameSimulation(D, 777, difficulty: "hard");
        sim.Enqueue(new TriggerEventCommand(eventId));
        for (var i = 0; i < 20; i++) sim.StepOnce();
        Assert.NotEmpty(sim.World.Enemies);
        return sim;
    }

    [Fact]
    public void ABandOfBanditsShowsEveryWeaponAndNoBows()
    {
        var w = Raid("bandits").World;
        var people = w.Enemies.Select(e => EnemyLooks.For(Look, w, e)!).ToList();
        Assert.True(people.Count >= 5);
        Assert.Equal(4, people.Select(p => p.Weapon!.Id).Distinct().Count());
        Assert.All(people, p => Assert.Equal("human", p.Race.Id));
        Assert.True(people.Select(p => p.Tint(TintKey.Cloth)).Distinct().Count() > 1);
        // They all fight at arm's length: a bow would tell a lie.
        Assert.All(Look.Enemies.SelectMany(e => e.Gear), g => Assert.NotEqual("bow", g.Weapon));
    }

    [Fact]
    public void EveryBandHasOneChiefWhoeverDiesAndAfterLoading()
    {
        var sim = Raid("bandits");
        var w = sim.World;
        var chief = Assert.Single(w.Enemies, e => EnemyLooks.IsChief(w, e));
        Assert.Equal("Отаман", EnemyLooks.NameOf(Look, w, chief));
        var tallest = w.Enemies.MaxBy(e => EnemyLooks.For(Look, w, e)!.HeightScale)!;
        Assert.Equal(chief.Id, tallest.Id);
        // Same strength: the look promises nothing the fight does not have.
        Assert.All(w.Enemies, e => Assert.Equal(w.EnemyAttack(chief), w.EnemyAttack(e)));
        // The others do not take over when he falls.
        w.RemoveEnemy(chief.Id);
        var back = SaveFile.Load(D, SaveFile.Write(sim)).World;
        Assert.All(w.Enemies, e => Assert.False(EnemyLooks.IsChief(w, e)));
        Assert.All(back.Enemies, e => Assert.False(EnemyLooks.IsChief(back, e)));
        Assert.Equal("Бандит", EnemyLooks.NameOf(Look, w, w.Enemies.First()));
    }

    [Fact]
    public void TheLookIsTheSameAfterLoading()
    {
        var sim = Raid("bandits");
        var back = SaveFile.Load(D, SaveFile.Write(sim)).World;
        foreach (var e in sim.World.Enemies)
        {
            var (a, b) = (EnemyLooks.For(Look, sim.World, e)!, EnemyLooks.For(Look, back, back.GetEnemy(e.Id)!)!);
            Assert.Equal(a.Tints, b.Tints);
            Assert.Equal(a.Parts, b.Parts);
            Assert.Equal((a.Weapon, a.Shield, a.HeightScale), (b.Weapon, b.Shield, b.HeightScale));
        }
    }

    [Fact]
    public void WarriorsAreOfTheRaceAndColoursOfTheirFaction()
    {
        var w = new GameSimulation(D, 777).World;
        foreach (var f in D.Factions)
        {
            var raid = w.StartRaid("war_" + f.Id, D.Diplomacy.WarEnemy, w.Map.StartPosition, 3, 0, f.Id);
            foreach (var id in raid.Members)
            {
                var p = EnemyLooks.For(Look, w, w.GetEnemy(id)!)!;
                Assert.Equal(f.Race, p.Race.Id);
                Assert.Equal(Rgb.Parse(f.Color), p.Tint(TintKey.Faction));
                Assert.NotNull(p.Weapon);
            }
        }
    }

    [Fact]
    public void ThePoseFollowsWhatTheSimulationSays()
    {
        string Pose(Enemy e) => Look.AnimationNames[EnemyLooks.Action(Look, e).Anim];
        var e = new Enemy(1, "bandit", 1, new Vec2(10, 10), 70);
        Assert.Equal("idle", Pose(e));
        e.TargetBuilding = new(3);
        Assert.Equal("fight", Pose(e));
        e.Stealing = 1;
        Assert.Equal("handle", Pose(e));
        e.Stealing = 0;
        e.Position = new Vec2(10.1, 10);
        Assert.Equal("walk", Pose(e));
        (e.LootResource, e.LootAmount) = ("bread", 15);
        Assert.Equal("carry", Pose(e));
        Assert.Equal(Look.CargoProp("bread"), EnemyLooks.Action(Look, e).Cargo!.Id);
    }

    [Fact]
    public void TheStrikeIsSeenWhenTheDamageIsDealt()
    {
        Assert.Equal(1, EnemyLooks.StrikeFrame(3, 1.3, 1.3)); // the pause was set this very tick
        Assert.Equal(2, EnemyLooks.StrikeFrame(3, 0.75, 1.3));
        Assert.Equal(0, EnemyLooks.StrikeFrame(3, 0.2, 1.3));
        Assert.Equal(0, EnemyLooks.StrikeFrame(3, 0, 1.3));
        Assert.Equal(0, EnemyLooks.StrikeFrame(1, 1.3, 1.3));
    }

    [Fact]
    public void TheAtlasHoldsTheirWeaponsAndStaysWithinItsSize()
    {
        var atlas = PeopleAtlas.Paint(Look, new IsoProjection(4));
        output.WriteLine($"{atlas.Width}x{atlas.Height}, used {atlas.UsedHeight}, {atlas.SpriteCount} sprites, {atlas.PaintMilliseconds:0} ms");
        Assert.True(atlas.Width * atlas.Height <= 2048 * 4096, $"{atlas.Width}x{atlas.Height}");
        foreach (var race in Look.Races)
        foreach (var kind in Look.Enemies.Where(k => k.Race is null || k.Race == race.Id))
        foreach (var a in kind.Appearances)
        foreach (var g in kind.Gear)
        foreach (var anim in new[] { "idle", "walk", "fight" })
        {
            var b = PeopleAtlas.BuildIndex(race, a);
            var weapon = Look.Prop(g.Weapon)!;
            // From some sides the body hides a weapon; never from all.
            Assert.Contains(Enum.GetValues<Facing>(), f => !atlas.Prop(b, weapon, false, Look.AnimationIndex(anim), 0, f).IsEmpty);
        }
    }

    [Fact]
    public void BrokenEnemyLooksAreRefused()
    {
        string Error(Action<JsonObject> change)
        {
            var root = JsonNode.Parse(File.ReadAllText(PeopleFile), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            change(root["enemies"]!.AsObject());
            return Assert.Throws<InvalidDataException>(() => PeopleLook.Parse(root.ToJsonString(), D)).Message;
        }
        Assert.Contains("not in threats.json", Error(e => e["ghost"] = e["bandit"]!.DeepClone()));
        Assert.Contains("unknown race", Error(e => e["bandit"]!["race"] = "elf"));
        Assert.Contains("unknown prop", Error(e => e["bandit"]!["gear"]![0]!["weapon"] = "gun"));
        Assert.Contains("unknown clothes", Error(e => e["warrior"]!["gear"]![0]!["over"] = "wings"));
        Assert.Contains("chief's size", Error(e => e["bandit"]!["chief"]!["size"] = 3));
        Assert.Contains("unknown prop", Error(e => e["bandit"]!["chief"]!["weapon"] = "gun"));
        Assert.Contains("at least one set of gear", Error(e => e["bandit"]!["gear"] = new JsonArray()));
    }
}
