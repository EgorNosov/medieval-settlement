using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

public class WaterBodiesTests
{
    private static int T(string id) => TestData.Defs.TerrainIndexOf(id);

    private static TerrainMap Map(int size, Func<int, int, string> terrain)
    {
        var map = new TerrainMap(size, size, 2);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            map.SetTerrain(x, y, T(terrain(x, y)));
            map.SetElevation(x, y, 0.5f);
        }
        return map;
    }

    [Fact]
    public void PondsLakesAndRiversAreToldApart()
    {
        // A big lake on the left, a 3×3 pond top right, a river from the right edge into the lake.
        var map = Map(64, (x, y) =>
            x < 20 ? "shallow_water"
            : x is >= 50 and < 53 && y is >= 5 and < 8 ? "shallow_water"
            : y is 40 or 41 ? "river"
            : "grass");
        var bodies = new WaterBodies(map, TestData.Defs, T("river"));
        Assert.Equal(WaterKind.Lake, bodies.BodyAt(5, 5)!.Kind);
        Assert.Equal(WaterKind.Pond, bodies.BodyAt(51, 6)!.Kind);
        Assert.Equal(WaterKind.River, bodies.BodyAt(40, 40)!.Kind);
        Assert.Null(bodies.BodyAt(30, 10));
        Assert.Equal(3, bodies.Bodies.Count);
    }

    [Fact]
    public void RiversFlowTowardsTheNearestOutlet()
    {
        // The river touches the lake at its west end and the map edge at its east end: it splits in the middle.
        var map = Map(64, (x, y) => x < 10 ? "deep_water" : y is 30 or 31 ? "river" : "grass");
        var bodies = new WaterBodies(map, TestData.Defs, T("river"));
        Assert.True(bodies.FlowAt(20, 30).X < -0.9, $"near the lake it flows west: {bodies.FlowAt(20, 30)}");
        Assert.True(bodies.FlowAt(58, 31).X > 0.9, $"near the edge it flows east: {bodies.FlowAt(58, 31)}");
        Assert.Equal(Vec2.Zero, bodies.FlowAt(5, 5));
        Assert.Equal(Vec2.Zero, bodies.FlowAt(30, 10));
        var mid = bodies.Flow(new Vec2(40, 61), map.CellSize);
        Assert.InRange(mid.Length, 0, 1.0001);
    }

    [Fact]
    public void TheWaterLayerCoversExactlyTheDrawnWater()
    {
        var map = Map(32, (x, _) => x < 16 ? "shallow_water" : "grass");
        var look = VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs).Terrain;
        var painter = new TerrainPainter(map, TestData.Defs, look, 3);
        var bodies = new WaterBodies(map, TestData.Defs, T("river"));
        var data = WaterSurface.Bake(map, painter, bodies, 2);
        var w = map.Width * 2;
        byte Alpha(int tx, int ty) => data[(ty * w + tx) * 4 + 3];
        Assert.Equal(255, Alpha(4, 30));
        Assert.Equal(0, Alpha(60, 30));
        Assert.True(data[(30 * w + 4) * 4 + 2] > data[(30 * w + 28) * 4 + 2], "deeper away from the shore");
        Assert.Equal(128, data[(30 * w + 4) * 4]); // still water: no flow
    }

    [Fact]
    public void MarshPuddlesAreParsedAndPainted()
    {
        var look = TerrainLook.Parse("""
            { "materials": { "marsh": { "colors": ["#00ff00", "#00ff00", "#00ff00"], "patch": { "scale": 0.1, "amount": 0 },
              "grain": { "scale": 1, "amount": 0 }, "puddles": { "color": "#0000ff", "scale": 0.1, "cover": 0.4 } } }, "relief": { "strength": 0 } }
            """, TestData.Defs);
        Assert.NotNull(look.Materials[T("marsh")].Puddles);
        var map = Map(64, (_, _) => "marsh");
        var painter = new TerrainPainter(map, TestData.Defs, look, 9);
        int blue = 0, green = 0;
        for (var y = 10; y < 118; y += 2)
        for (var x = 10; x < 118; x += 2)
        {
            var c = painter.Sample(new Vec2(x, y));
            if (c.B > 0.6) blue++;
            else if (c.G > 0.6) green++;
        }
        Assert.True(blue > 50 && green > blue, $"puddles cover part of the marsh ({blue} water, {green} ground)");
        Assert.Throws<InvalidDataException>(() => TerrainLook.Parse("""{ "materials": { "marsh": { "puddles": { "cover": 2 } } } }""", TestData.Defs));
    }
}
