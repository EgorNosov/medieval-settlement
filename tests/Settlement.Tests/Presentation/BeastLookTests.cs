using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Beasts;
using Settlement.Presentation.Iso;
using Settlement.Simulation.Military;

namespace Settlement.Tests.Presentation;

/// <summary>Beasts drawn as beasts (stage В2).</summary>
public class BeastLookTests
{
    private static readonly DefDatabase D = TestData.Defs;
    private static string BeastFile => Path.Combine(TestData.RepoRoot, "data", "visuals", BeastLooks.FileName);
    private static readonly BeastLooks Looks = BeastLooks.LoadFromFile(BeastFile, D);

    [Fact]
    public void EveryPoseIsPaintedAndTheWolfIsLongerFromTheSide()
    {
        var atlas = BeastAtlas.Paint(Looks, new IsoProjection(4));
        var wolf = Looks.Beast("wolf")!;
        Assert.True(atlas.Width * atlas.Height <= 1024 * 1024);
        for (var a = 0; a < wolf.Animations.Count; a++)
            for (var f = 0; f < wolf.Animations[a].Frames.Count; f++)
                for (var d = 0; d < BeastLooks.Facings; d++)
                    Assert.False(atlas.Sprite(wolf, a, f, d).IsEmpty, $"{wolf.Animations[a].Name}#{f} {d}");
        // Eighths 3 and 7 run across the screen, 1 and 5 along the line of sight.
        Assert.True(atlas.Sprite(wolf, 0, 0, 7).Width > atlas.Sprite(wolf, 0, 0, 1).Width * 2);
    }

    [Fact]
    public void ThePoseFollowsWhatTheSimulationSays()
    {
        var e = new Enemy(1, "wolf", 1, new Vec2(10, 10), 40);
        Assert.Equal("idle", BeastLooks.Action(e));
        e.TargetSettler = new(4);
        Assert.Equal("bite", BeastLooks.Action(e));
        e.Position = new Vec2(10.2, 10);
        Assert.Equal("run", BeastLooks.Action(e));
        e.TargetSettler = null;
        Assert.Equal("walk", BeastLooks.Action(e));
        e.Leaving = true;
        Assert.Equal("run", BeastLooks.Action(e));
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
        Assert.Equal(3, wolf.Animations[wolf.AnimationIndex("bite")].Frames.Count);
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
        Assert.Contains("'bite' is required", Error(b => b["wolf"]!["animations"]!.AsObject().Remove("bite")));
        Assert.Contains("needs four legs", Error(b => b["wolf"]!["animations"]!["run"]!["frames"]![0]!["legs"] = new JsonArray(1, 2)));
        Assert.Contains("bad colour", Error(b => b["wolf"]!["fur"] = "grey"));
        Assert.Contains("at least one coat", Error(b => b["wolf"]!["coats"] = new JsonArray()));
        Assert.Contains("impossible size", Error(b => b["wolf"]!["height"] = 0));
    }
}
