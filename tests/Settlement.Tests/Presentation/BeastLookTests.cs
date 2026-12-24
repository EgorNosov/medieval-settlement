using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Beasts;
using Settlement.Presentation.Iso;
using Settlement.Simulation.Military;

namespace Settlement.Tests.Presentation;

/// <summary>Beasts drawn as beasts and monsters as monsters (stages В2, В3).</summary>
public class BeastLookTests
{
    private static readonly DefDatabase D = TestData.Defs;
    private static string BeastFile => Path.Combine(TestData.RepoRoot, "data", "visuals", BeastLooks.FileName);
    private static readonly BeastLooks Looks = BeastLooks.LoadFromFile(BeastFile, D);

    private static readonly Lazy<BeastAtlas> Painted = new(() => BeastAtlas.Paint(Looks, new IsoProjection(4)));

    [Fact]
    public void EveryPoseIsPaintedAndTheWolfIsLongerFromTheSide()
    {
        var atlas = Painted.Value;
        var wolf = Looks.Beast("wolf")!;
        Assert.True(atlas.Width * atlas.Height <= 1280 * 1024);
        for (var a = 0; a < wolf.Animations.Count; a++)
            for (var f = 0; f < wolf.Animations[a].Frames.Count; f++)
                for (var d = 0; d < BeastLooks.Facings; d++)
                    Assert.False(atlas.Sprite(wolf, 0, a, f, d).IsEmpty, $"{wolf.Animations[a].Name}#{f} {d}");
        // Eighths 3 and 7 run across the screen, 1 and 5 along the line of sight.
        Assert.True(atlas.Sprite(wolf, 0, 0, 0, 7).Width > atlas.Sprite(wolf, 0, 0, 0, 1).Width * 2);
    }

    [Fact]
    public void ThePoseFollowsWhatTheSimulationSays()
    {
        var wolf = Looks.Beast("wolf")!;
        var e = new Enemy(1, "wolf", 1, new Vec2(10, 10), 40);
        Assert.Equal("idle", BeastLooks.Action(wolf, e));
        e.TargetSettler = new(4);
        Assert.Equal("strike", BeastLooks.Action(wolf, e));
        e.Position = new Vec2(10.2, 10);
        Assert.Equal("run", BeastLooks.Action(wolf, e));
        e.TargetSettler = null;
        Assert.Equal("walk", BeastLooks.Action(wolf, e));
        e.Leaving = true;
        Assert.Equal("run", BeastLooks.Action(wolf, e));
        // A troll never runs.
        Assert.Equal("walk", BeastLooks.Action(Looks.Beast("troll")!, e));
    }

    [Fact]
    public void ATrollCarriesATreeOrARockAndTowersOverAWolf()
    {
        var troll = Looks.Beast("troll")!;
        Assert.Equal(["tree", "rock"], troll.Weapons);
        Assert.Equal(2, Enumerable.Range(1, 20).Select(i => BeastLooks.Figure(troll, 777, i).Variant).Distinct().Count());
        Assert.All(Enumerable.Range(1, 20), i => Assert.Equal(0, BeastLooks.Figure(Looks.Beast("wolf")!, 777, i).Variant));
        var atlas = Painted.Value;
        for (var v = 0; v < 2; v++)
            for (var a = 0; a < troll.Animations.Count; a++)
                for (var f = 0; f < troll.Animations[a].Frames.Count; f++)
                    for (var d = 0; d < BeastLooks.Facings; d++)
                        Assert.False(atlas.Sprite(troll, v, a, f, d).IsEmpty);
        Assert.True(atlas.Sprite(troll, 0, 0, 0, 1).Height > atlas.Sprite(Looks.Beast("wolf")!, 0, 0, 0, 1).Height * 1.8);
        // The weapon is raised before the blow and comes down with it.
        var strike = troll.AnimationIndex("strike");
        Assert.True(atlas.Sprite(troll, 0, strike, 0, 1).AnchorY > atlas.Sprite(troll, 0, strike, 1, 1).AnchorY * 1.3);
    }

    [Fact]
    public void EyesShineFromTheFrontOnly()
    {
        var wolf = Looks.Beast("wolf")!;
        // Facing 1 looks at the viewer, 5 away.
        Assert.Equal(2, Painted.Value.Eyes(wolf, 0, 0, 0, 1).Count);
        Assert.Empty(Painted.Value.Eyes(wolf, 0, 0, 0, 5));
        Assert.Empty(Painted.Value.Eyes(Looks.Beast("troll")!, 0, 0, 0, 1));
    }

    [Fact]
    public void EveryEnemyHasALook()
    {
        var people = Settlement.Presentation.People.PeopleLook.LoadFromFile(Path.Combine(TestData.RepoRoot, "data", "visuals", "people.json"), D);
        Assert.Empty(Settlement.Presentation.People.EnemyLooks.Undrawn(D, people, Looks));
        var more = TestData.With(s => s with { Threats = s.Threats with { Enemies = [.. s.Threats.Enemies, s.Threats.Enemies[0] with { Id = "dragon" }] } });
        Assert.Equal(["dragon"], Settlement.Presentation.People.EnemyLooks.Undrawn(more, people, Looks));
    }

    [Fact]
    public void ABeastTurnsByEighths()
    {
        Assert.Equal(0, BeastLooks.FacingOf(new Vec2(1, 0), 5));
        Assert.Equal(1, BeastLooks.FacingOf(new Vec2(1, 1), 5));
        Assert.Equal(7, BeastLooks.FacingOf(new Vec2(1, -1), 5));
        Assert.Equal(4, BeastLooks.FacingOf(new Vec2(-1, -0.01), 5));
        Assert.Equal(5, BeastLooks.FacingOf(default, 5));
    }

    [Fact]
    public void WolvesOfAPackDifferAndStayTheSame()
    {
        var wolf = Looks.Beast("wolf")!;
        var pack = Enumerable.Range(1, 12).Select(i => BeastLooks.Figure(wolf, 777, i)).ToList();
        Assert.True(pack.Select(p => p.Coat).Distinct().Count() > 2);
        Assert.True(pack.Select(p => p.Size).Distinct().Count() > 6);
        Assert.Equal(pack, Enumerable.Range(1, 12).Select(i => BeastLooks.Figure(wolf, 777, i)));
        Assert.Equal(3, wolf.Animations[wolf.AnimationIndex("strike")].Frames.Count);
    }

    [Fact]
    public void BrokenBeastsAreRefused()
    {
        string Error(Action<JsonObject> change)
        {
            var root = JsonNode.Parse(File.ReadAllText(BeastFile), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            change(root["beasts"]!.AsObject());
            return Assert.Throws<InvalidDataException>(() => BeastLooks.Parse(root.ToJsonString(), D)).Message;
        }
        Assert.Contains("not in threats.json", Error(b => b["unicorn"] = b["wolf"]!.DeepClone()));
        Assert.Contains("'strike' is required", Error(b => b["wolf"]!["animations"]!.AsObject().Remove("strike")));
        Assert.Contains("needs four legs", Error(b => b["wolf"]!["animations"]!["run"]!["frames"]![0]!["legs"] = new JsonArray(1, 2)));
        Assert.Contains("unknown weapon", Error(b => b["troll"]!["weapons"]![0] = "spoon"));
        Assert.Contains("bad colour", Error(b => b["wolf"]!["fur"] = "grey"));
        Assert.Contains("at least one coat", Error(b => b["wolf"]!["coats"] = new JsonArray()));
        Assert.Contains("impossible size", Error(b => b["wolf"]!["height"] = 0));
    }
}
