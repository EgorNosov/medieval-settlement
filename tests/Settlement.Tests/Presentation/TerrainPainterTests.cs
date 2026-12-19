using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

public class TerrainPainterTests
{
    private static string VisualsDirectory => Path.Combine(TestData.RepoRoot, "data", "visuals");
    private static int T(string id) => TestData.Defs.TerrainIndexOf(id);

    /// <summary>Flat single-colour materials, no relief: colours tell exactly which terrain a texel took.</summary>
    private static TerrainLook PlainLook(double warp = 1.5, double relief = 0) => TerrainLook.Parse($$"""
        {
          "warp": { "scale": 0.06, "amount": {{warp}} },
          "relief": { "heightRange": 40, "strength": {{relief}} },
          "materials": {
            "grass": { "colors": ["#00ff00", "#00ff00", "#00ff00"], "patch": { "scale": 0.1, "amount": 0 }, "grain": { "scale": 1, "amount": 0 } },
            "rock":  { "colors": ["#ff0000", "#ff0000", "#ff0000"], "patch": { "scale": 0.1, "amount": 0 }, "grain": { "scale": 1, "amount": 0 } },
            "sand":  { "colors": ["#808080", "#808080", "#808080"], "patch": { "scale": 0.1, "amount": 0 }, "grain": { "scale": 1, "amount": 0 } }
          }
        }
        """, TestData.Defs);

    private static TerrainMap Map(int size, Func<int, int, string> terrain, Func<int, int, float>? elevation = null)
    {
        var map = new TerrainMap(size, size, 2);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            map.SetTerrain(x, y, T(terrain(x, y)));
            map.SetElevation(x, y, elevation?.Invoke(x, y) ?? 0.5f);
        }
        return map;
    }

    private static TerrainMap GeneratedMap() =>
        Settlement.Simulation.World.Generation.MapGenerator.Generate(TestData.Defs, 777);

    [Fact]
    public void TheRealLookLoadsAndCoversEveryTerrain()
    {
        var catalog = VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs);
        Assert.Equal(TestData.Defs.Terrains.Count, catalog.Terrain.Materials.Count);
        Assert.NotNull(catalog.Terrain.Materials[T("mountain")].Snow);
    }

    [Fact]
    public void ATerrainWithoutItsOwnLookIsPaintedInItsDefColour()
    {
        var look = TerrainLook.Parse("{}", TestData.Defs);
        var grass = TestData.Defs.Terrain(T("grass"));
        Assert.Equal(Rgb.Parse(grass.Color), look.Materials[T("grass")].Base);
    }

    [Theory]
    [InlineData("""{ "materials": { "lava": {} } }""", "unknown terrain 'lava'")]
    [InlineData("""{ "materials": { "grass": { "colors": ["#000000"] } } }""", "three colours")]
    [InlineData("""{ "materials": { "grass": { "colors": ["#000000", "green", "#ffffff"] } } }""", "#rrggbb")]
    [InlineData("""{ "texelsPerCell": 0 }""", "texelsPerCell")]
    [InlineData("""{ "blendSharpness": 0.5 }""", "blendSharpness")]
    [InlineData("""{ "warp": { "scale": 0, "amount": 1 } }""", "warp")]
    public void BrokenTerrainLookIsRejected(string json, string message)
    {
        var ex = Assert.Throws<InvalidDataException>(() => TerrainLook.Parse(json, TestData.Defs));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void TheSameSeedPaintsTheSameGroundAndAnotherSeedADifferentOne()
    {
        var map = GeneratedMap();
        var look = VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs).Terrain;
        byte[] Bake(ulong seed)
        {
            var buffer = new byte[64 * 64 * 3];
            new TerrainPainter(map, TestData.Defs, look, seed).Bake(300, 300, 64, 64, buffer);
            return buffer;
        }
        Assert.Equal(Bake(5), Bake(5));
        Assert.NotEqual(Bake(5), Bake(6));
    }

    [Fact]
    public void APartialBakeMatchesTheSameTexelsOfALargerBake()
    {
        var map = GeneratedMap();
        var painter = new TerrainPainter(map, TestData.Defs, VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs).Terrain, 777);
        var big = new byte[40 * 40 * 3];
        painter.Bake(500, 500, 40, 40, big);
        var small = new byte[10 * 10 * 3];
        painter.Bake(517, 523, 10, 10, small);
        for (var y = 0; y < 10; y++)
            Assert.Equal(big.AsSpan(((23 + y) * 40 + 17) * 3, 30).ToArray(), small.AsSpan(y * 30, 30).ToArray());
    }

    [Fact]
    public void ABorderBetweenBiomesIsNotAStraightCellEdgeButStaysNearIt()
    {
        // Grass on the left 16 cells, hills on the right: the cell border is the line x = 32 m.
        var map = Map(32, (x, _) => x < 16 ? "grass" : "rock");
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(), 42);
        var crossings = new List<double>();
        for (var y = 4.0; y < 60; y += 0.5)
        {
            double? cross = null;
            for (var x = 20.0; x < 44; x += 0.05)
            {
                var c = painter.Sample(new Vec2(x, y));
                if (c.R > c.G) { cross = x; break; }
            }
            Assert.NotNull(cross);
            crossings.Add(cross!.Value);
        }
        Assert.True(crossings.Max() - crossings.Min() > 1.0, $"border is straight: {crossings.Min():0.00}..{crossings.Max():0.00}");
        Assert.All(crossings, x => Assert.InRange(x, 32 - 2.5, 32 + 2.5));
    }

    [Fact]
    public void BiomesBlendOverAShortDistanceInsteadOfSwitching()
    {
        var map = Map(32, (x, _) => x < 16 ? "grass" : "rock");
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(warp: 0), 42);
        var mixed = 0;
        for (var x = 28.0; x < 36; x += 0.05)
        {
            var c = painter.Sample(new Vec2(x, 20));
            if (c.R > 0.1 && c.G > 0.1) mixed++;
        }
        // Some blend, but narrower than a cell (2 m = 40 samples).
        Assert.InRange(mixed, 3, 40);
    }

    [Fact]
    public void UniformGroundShowsNoCellSeams()
    {
        // One terrain on rolling ground: neighbouring texels differ about as much at cell borders as inside cells.
        var map = Map(32, (_, _) => "grass", (x, y) => (float)(0.5 + 0.2 * Math.Sin(x * 0.4) * Math.Cos(y * 0.3)));
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(relief: 1), 3);
        double atBorder = 0, inside = 0;
        for (var y = 8; y < 56; y++)
        for (var tx = 32; tx < 224; tx++)
        {
            var a = painter.Sample(painter.TexelCentre(tx, y * 4));
            var b = painter.Sample(painter.TexelCentre(tx + 1, y * 4));
            var d = Math.Abs(a.Luma - b.Luma);
            if ((tx + 1) % 4 == 0) atBorder = Math.Max(atBorder, d);
            else inside = Math.Max(inside, d);
        }
        Assert.True(atBorder <= inside * 1.5 + 0.005, $"seam: {atBorder:0.0000} at borders vs {inside:0.0000} inside");
    }

    [Fact]
    public void SlopesFacingTheSunAreBrighterThanSlopesFacingAway()
    {
        // The default sun shines from -x, +y: ground that falls towards +y faces it.
        var towards = Map(32, (_, _) => "grass", (_, y) => 0.8f - y * 0.02f);
        var away = Map(32, (_, _) => "grass", (_, y) => 0.2f + y * 0.02f);
        var flat = Map(32, (_, _) => "grass");
        double Luma(TerrainMap m) => new TerrainPainter(m, TestData.Defs, PlainLook(relief: 1), 1).Sample(new Vec2(32, 32)).Luma;
        Assert.True(Luma(towards) > Luma(flat), $"{Luma(towards)} vs flat {Luma(flat)}");
        Assert.True(Luma(away) < Luma(flat), $"{Luma(away)} vs flat {Luma(flat)}");
    }

    [Fact]
    public void SandIsDarkerAtTheWaterLineThanFarFromIt()
    {
        var map = Map(32, (x, _) => x < 8 ? "shallow_water" : "sand");
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(warp: 0), 1);
        var wet = painter.Sample(new Vec2(16.6, 30)).Luma;  // just past the water line at 16 m
        var dry = painter.Sample(new Vec2(40, 30)).Luma;
        Assert.True(wet < dry * 0.92, $"wet {wet:0.000} vs dry {dry:0.000}");
    }

    [Fact]
    public void WaterDarkensAwayFromTheShore()
    {
        var map = Map(32, (x, _) => x < 24 ? "deep_water" : "sand");
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(warp: 0), 1);
        var nearShore = painter.Sample(new Vec2(44, 30)).Luma;
        var open = painter.Sample(new Vec2(8, 30)).Luma;
        Assert.True(open < nearShore, $"open {open:0.000} vs near shore {nearShore:0.000}");
    }

    [Fact]
    public void ACellChangeReportsWhetherTheCoastMoved()
    {
        var map = Map(16, (x, _) => x < 4 ? "shallow_water" : x < 10 ? "grass" : "rock");
        var painter = new TerrainPainter(map, TestData.Defs, PlainLook(), 1);
        map.SetTerrain(12, 5, T("grass"));
        Assert.False(painter.CellChanged(12, 5));
        map.SetTerrain(6, 5, T("shallow_water"));
        Assert.True(painter.CellChanged(6, 5));
        var (x, y, w, h) = painter.TexelRectAround(12, 5);
        Assert.True(x <= 12 * 4 && y <= 5 * 4 && x + w >= 13 * 4 && y + h >= 6 * 4);
    }
}
