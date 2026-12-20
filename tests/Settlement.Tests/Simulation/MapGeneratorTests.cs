using Settlement.Simulation.World;
using Settlement.Simulation.World.Generation;

namespace Settlement.Tests.Simulation;

public class MapGeneratorTests
{
    [Fact]
    public void SameSeedProducesIdenticalMap()
    {
        var a = MapGenerator.Generate(TestData.Defs, 777);
        var b = MapGenerator.Generate(TestData.Defs, 777);
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
        {
            Assert.Equal(a.TerrainAt(x, y), b.TerrainAt(x, y));
            Assert.Equal(a.ElevationAt(x, y), b.ElevationAt(x, y));
        }
        Assert.Equal(a.StartPosition, b.StartPosition);
    }

    [Fact]
    public void DifferentSeedsProduceDifferentMaps()
    {
        var a = MapGenerator.Generate(TestData.Defs, 1);
        var b = MapGenerator.Generate(TestData.Defs, 2);
        var differences = 0;
        for (var y = 0; y < a.Height; y++)
        for (var x = 0; x < a.Width; x++)
            if (a.TerrainAt(x, y) != b.TerrainAt(x, y)) differences++;
        Assert.True(differences > a.Width * a.Height / 10);
    }

    [Fact]
    public void MapSizeFollowsConfiguration()
    {
        var s = TestData.Defs.WorldGen;
        var map = MapGenerator.Generate(TestData.Defs, 3);
        Assert.Equal(s.Width, map.Width);
        Assert.Equal(s.Height, map.Height);
        Assert.Equal(s.Width * s.CellSize, map.WorldWidth);
    }

    [Theory]
    [InlineData(11UL)]
    [InlineData(2024UL)]
    [InlineData(987654321UL)]
    public void MapHasVariedLandscape(ulong seed)
    {
        var defs = TestData.Defs;
        var map = MapGenerator.Generate(defs, seed);
        var counts = Histogram(map);
        var total = (double)(map.Width * map.Height);

        var water = defs.Terrains.Select((t, i) => (t, i)).Where(x => x.t.Water).Sum(x => counts[x.i]);
        var buildable = defs.Terrains.Select((t, i) => (t, i)).Where(x => x.t.Buildable).Sum(x => counts[x.i]);
        Assert.True(buildable / total > 0.35, $"buildable share {buildable / total:P0} too low");
        Assert.True(water > 0, "map should contain some water");
        Assert.True(counts[defs.TerrainIndexOf("forest")] > 0, "map should contain forest");
        Assert.True(counts.Count(c => c > 0) >= 5, "at least five terrain types expected");
    }

    [Fact]
    public void MarshFormsOnlyInWetLowlandAboveTheBeach()
    {
        var defs = TestData.Defs;
        var marsh = defs.TerrainIndexOf("marsh");
        var levels = defs.WorldGen.Levels;
        var found = 0;
        foreach (var seed in new ulong[] { 777, 1, 2 })
        {
            var map = MapGenerator.Generate(defs, seed);
            for (var y = 0; y < map.Height; y++)
            for (var x = 0; x < map.Width; x++)
            {
                if (map.TerrainAt(x, y) != marsh) continue;
                found++;
                var e = map.ElevationAt(x, y);
                Assert.InRange(e, levels.Beach, defs.WorldGen.Marsh!.MaxElevation);
            }
        }
        Assert.True(found > 300, $"only {found} marsh cells on three maps");
        // Without marsh settings the generator makes none.
        var dry = new Settlement.Core.Defs.DefDatabase(defs.Set with { WorldGen = defs.WorldGen with { Marsh = null } });
        var plain = MapGenerator.Generate(dry, 777);
        Assert.DoesNotContain(Enumerable.Range(0, plain.Width * plain.Height), i => plain.TerrainAt(i % plain.Width, i / plain.Width) == marsh);
    }

    [Fact]
    public void RiversAreTheirOwnWaterTerrain()
    {
        var defs = TestData.Defs;
        var river = defs.TerrainIndexOf("river");
        var map = MapGenerator.Generate(defs, 777);
        var cells = Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerrainAt(i % map.Width, i / map.Width) == river);
        Assert.True(cells > 100, $"{cells} river cells");
        Assert.True(defs.Terrain(river).Water && defs.Terrain(river).Walkable);
    }

    [Fact]
    public void RiversAreCarvedOnMostMaps()
    {
        // Rivers are 2-cell wide water strips; compare to a run with rivers disabled.
        var defs = TestData.Defs;
        var withRivers = 0;
        foreach (var seed in new ulong[] { 1, 2, 3, 4, 5 })
        {
            var map = MapGenerator.Generate(defs, seed);
            var noRiverDefs = new Settlement.Core.Defs.DefDatabase(defs.Set with { WorldGen =
                defs.WorldGen with { Rivers = defs.WorldGen.Rivers with { Count = 0 } } });
            var dry = MapGenerator.Generate(noRiverDefs, seed);
            if (WaterCells(map, defs) > WaterCells(dry, defs)) withRivers++;
        }
        Assert.True(withRivers >= 3, $"only {withRivers}/5 maps got a river");
    }

    [Theory]
    [InlineData(5UL)]
    [InlineData(99UL)]
    public void StartPositionIsOnBuildableArea(ulong seed)
    {
        var defs = TestData.Defs;
        var map = MapGenerator.Generate(defs, seed);
        var half = defs.WorldGen.StartAreaSize / 2 - map.CellSize;
        foreach (var (dx, dy) in new[] { (0.0, 0.0), (-half, -half), (half, half), (-half, half), (half, -half) })
        {
            var t = map.TerrainAtWorld(new(map.StartPosition.X + dx, map.StartPosition.Y + dy));
            Assert.True(t >= 0 && defs.Terrain(t).Buildable);
        }
    }

    private static int[] Histogram(TerrainMap map)
    {
        var counts = new int[256];
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
            counts[map.TerrainAt(x, y)]++;
        return counts;
    }

    private static int WaterCells(TerrainMap map, Settlement.Core.Defs.DefDatabase defs)
    {
        var n = 0;
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
            if (defs.Terrain(map.TerrainAt(x, y)).Water) n++;
        return n;
    }
}
