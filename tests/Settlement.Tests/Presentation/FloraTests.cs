using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;
using Settlement.Simulation.World.Generation;

namespace Settlement.Tests.Presentation;

public class FloraTests
{
    private static string VisualsDirectory => Path.Combine(TestData.RepoRoot, "data", "visuals");
    private static int T(string id) => TestData.Defs.TerrainIndexOf(id);
    private static readonly Lazy<VisualCatalog> Catalog = new(() => VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs));
    private static FloraLook Look => Catalog.Value.Flora;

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

    private static (FloraScatter Scatter, TerrainPainter Painter) For(TerrainMap map, ulong seed = 777)
    {
        var painter = new TerrainPainter(map, TestData.Defs, Catalog.Value.Terrain, seed);
        return (new FloraScatter(map, TestData.Defs, Look, painter, seed), painter);
    }

    private static int Species(string id) => Look.Find(id)!.Index;

    private static bool IsTree(FloraInstance i) =>
        Look.Species[i.Species].Shape is FloraShape.Broadleaf or FloraShape.Birch or FloraShape.Conifer or FloraShape.Pine
            or FloraShape.Poplar or FloraShape.Willow;

    // ----- Data -----

    [Fact]
    public void TheRealFloraLoadsWithEveryKindOfPlant()
    {
        var shapes = Look.Species.Select(s => s.Shape).ToHashSet();
        foreach (var shape in new[] { FloraShape.Broadleaf, FloraShape.Conifer, FloraShape.Bush, FloraShape.Fern, FloraShape.Grass,
                     FloraShape.Flowers, FloraShape.Mushroom, FloraShape.Moss, FloraShape.Reed, FloraShape.Lily, FloraShape.Boulder })
            Assert.Contains(shape, shapes);
        Assert.NotEmpty(Look.Biomes[T("forest")]);
        Assert.NotEmpty(Look.Biomes[T("marsh")]);
        Assert.Empty(Look.Biomes[T("deep_water")]);
        var stone = TestData.Defs.Resources.Select((r, i) => (r, i)).First(p => p.r.Id == "stone").i;
        Assert.Equal(Species("boulder"), Look.Deposits[stone]);
        Assert.Equal(T("river"), Look.RiverTerrain);
    }

    [Fact]
    public void NoFloraFileMeansNoPlants()
    {
        var empty = FloraLook.Empty(TestData.Defs);
        Assert.Empty(empty.Species);
        var map = Map(16, (_, _) => "forest");
        var painter = new TerrainPainter(map, TestData.Defs, Catalog.Value.Terrain, 1);
        Assert.Empty(new FloraScatter(map, TestData.Defs, empty, painter, 1).ScatterAll());
    }

    [Theory]
    [InlineData("""{ "species": { "x": { "shape": "cactus", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000", "#000000"] } } }""", "unknown shape 'cactus'")]
    [InlineData("""{ "species": { "x": { "shape": "bush", "height": [2, 1], "width": [1, 2], "colors": ["#000000", "#000000", "#000000"] } } }""", "height")]
    [InlineData("""{ "species": { "x": { "shape": "bush", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000"] } } }""", "three colours")]
    [InlineData("""{ "species": { "x": { "shape": "bush", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000", "red"] } } }""", "#rrggbb")]
    [InlineData("""{ "species": { "x": { "shape": "flowers", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000", "#000000"] } } }""", "accent")]
    [InlineData("""{ "biomes": { "lava": [] } }""", "unknown terrain 'lava'")]
    [InlineData("""{ "biomes": { "grass": [ { "species": "oak" } ] } }""", "unknown species 'oak'")]
    [InlineData("""{ "species": { "x": { "shape": "bush", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000", "#000000"] } }, "biomes": { "grass": [ { "species": "x", "density": 2 } ] } }""", "density")]
    [InlineData("""{ "species": { "x": { "shape": "bush", "height": [1, 2], "width": [1, 2], "colors": ["#000000", "#000000", "#000000"] } }, "shore": [ { "species": "x", "from": 1, "to": -1 } ] }""", "from < to")]
    [InlineData("""{ "deposits": { "gold": "x" } }""", "unknown resource 'gold'")]
    [InlineData("""{ "riverTerrain": "grass" }""", "not a water terrain")]
    public void BrokenFloraDataIsRejectedWithAReason(string json, string reason)
    {
        var e = Assert.Throws<InvalidDataException>(() => FloraLook.Parse(json, TestData.Defs));
        Assert.Contains(reason, e.Message);
    }

    // ----- Painter probe -----

    [Fact]
    public void TheShareOfATerrainFollowsWhatIsPainted()
    {
        var map = Map(32, (x, _) => x < 16 ? "grass" : "rock");
        var painter = new TerrainPainter(map, TestData.Defs, Catalog.Value.Terrain, 5);
        Assert.Equal(1, painter.ShareOf(new Vec2(8, 32), T("grass"), out var shore), 6);
        Assert.True(shore > 10, "far from any water");
        Assert.Equal(0, painter.ShareOf(new Vec2(8, 32), T("rock"), out _), 6);
        Assert.Equal(1, painter.ShareOf(new Vec2(56, 32), T("rock"), out _), 6);
        var border = painter.ShareOf(new Vec2(32, 32), T("grass"), out _);
        Assert.InRange(border, 0.0001, 0.9999);
    }

    // ----- Scatter -----

    [Fact]
    public void AShareOfThePlantsIsThatShare()
    {
        var map = MapGenerator.Generate(TestData.Defs, 777);
        var (scatter, _) = For(map);
        var plants = scatter.ScatterAll();
        foreach (var share in new[] { 0.15, 0.5, 0.8 })
            Assert.InRange(plants.Count(p => p.KeptAt(share)) / (double)plants.Count, share - 0.02, share + 0.02);
        Assert.All(plants, p => Assert.True(p.KeptAt(1) && !p.KeptAt(0) && (!p.KeptAt(0.15) || p.KeptAt(0.5))));
    }

    [Fact]
    public void TheSameSeedGivesTheSamePlantsAndAnotherSeedOthers()
    {
        var map = MapGenerator.Generate(TestData.Defs, 777);
        var a = For(map, 777).Scatter.ScatterAll();
        var b = For(map, 777).Scatter.ScatterAll();
        var c = For(map, 778).Scatter.ScatterAll();
        Assert.True(a.Count > 10_000, $"a generated map is richly planted ({a.Count})");
        Assert.Equal(a, b);
        Assert.NotEqual(a.Take(500), c.Take(500));
    }

    [Fact]
    public void ScatteringTileByTileGivesExactlyTheWholeMap()
    {
        var map = MapGenerator.Generate(TestData.Defs, 11);
        var (scatter, _) = For(map, 11);
        var whole = scatter.ScatterAll();
        var tiles = new List<FloraInstance>();
        const double Tile = 37; // deliberately not a multiple of any grid spacing
        for (var y = 0.0; y < map.WorldHeight; y += Tile)
        for (var x = 0.0; x < map.WorldWidth; x += Tile)
            scatter.Scatter(x, y, x + Tile, y + Tile, tiles);
        static IEnumerable<FloraInstance> Sorted(IEnumerable<FloraInstance> l) =>
            l.OrderBy(i => i.Species).ThenBy(i => i.X).ThenBy(i => i.Y);
        Assert.Equal(Sorted(whole), Sorted(tiles));
    }

    [Fact]
    public void ForestIsDenseMeadowSparseAndSandHasNoTrees()
    {
        var map = Map(96, (x, _) => x < 32 ? "forest" : x < 64 ? "grass" : "sand");
        var (scatter, _) = For(map);
        int Trees(double x0, double x1)
        {
            var list = new List<FloraInstance>();
            scatter.Scatter(x0, 0, x1, map.WorldHeight, list);
            return list.Count(IsTree);
        }
        // Inner parts of each band, away from the borders.
        var forest = Trees(8, 52);
        var meadow = Trees(72, 116);
        var sand = Trees(140, 184);
        Assert.True(forest > 8 * meadow, $"forest {forest} trees vs meadow {meadow}");
        Assert.True(meadow > 0, "a meadow has the odd lone tree");
        Assert.Equal(0, sand);
        var all = scatter.ScatterAll();
        Assert.Contains(all, i => i.Species == Species("flowers") && i.X is > 64 and < 128);
        Assert.Contains(all, i => i.Species == Species("fern") && i.X < 64);
    }

    [Fact]
    public void LandPlantsStayOffTheWaterAndShorePlantsKeepToTheirBand()
    {
        var map = MapGenerator.Generate(TestData.Defs, 777);
        var (scatter, painter) = For(map);
        var all = scatter.ScatterAll();
        var reed = Species("reed");
        var lily = Species("lily");
        foreach (var i in all)
        {
            painter.ShareOf(i.Position, 0, out var shore);
            if (i.Species == lily) Assert.True(shore < -1.2, $"lily at {i.Position} is on open water ({shore:0.00})");
            else if (i.Species == reed) Assert.True(shore > -1.5, $"reed at {i.Position} stands in the shallows ({shore:0.00})");
            else if (Look.Deposits.Contains(i.Species))
                Assert.True(shore > -1, $"{Look.Species[i.Species].Id} deposit at {i.Position} is at the water's edge at worst ({shore:0.00})");
            else Assert.True(shore > 0.2, $"{Look.Species[i.Species].Id} at {i.Position} is on land ({shore:0.00})");
        }
        Assert.Contains(all, i => i.Species == lily);
    }

    [Fact]
    public void LiliesGrowOnStillWaterButNotOnRivers()
    {
        var lake = Map(64, (x, y) => (x - 32) * (x - 32) + (y - 32) * (y - 32) < 15 * 15 ? "shallow_water" : "grass");
        var river = Map(64, (x, _) => x is >= 26 and < 38 ? "river" : "grass");
        var lily = Species("lily");
        Assert.Contains(For(lake).Scatter.ScatterAll(), i => i.Species == lily);
        Assert.DoesNotContain(For(river).Scatter.ScatterAll(), i => i.Species == lily);
        Assert.Contains(For(river).Scatter.ScatterAll(), i => i.Species == Species("willow"));
    }

    [Fact]
    public void ClearingAForestTakesItsTreesAway()
    {
        var map = Map(48, (_, _) => "forest");
        var (scatter, painter) = For(map);
        var before = new List<FloraInstance>();
        scatter.Scatter(30, 30, 66, 66, before);
        Assert.Contains(before, IsTree);

        for (var y = 10; y < 38; y++)
        for (var x = 10; x < 38; x++)
        {
            map.SetTerrain(x, y, T("grass"));
            painter.CellChanged(x, y);
            scatter.CellChanged(x, y);
        }
        var after = new List<FloraInstance>();
        scatter.Scatter(30, 30, 66, 66, after);
        Assert.DoesNotContain(after, i => i.Species is var s && (s == Species("oak") || s == Species("spruce")));
        Assert.True(after.Count(IsTree) * 10 < before.Count(IsTree), "only the meadow's lone trees remain");
    }

    [Fact]
    public void DepositsShowAsObjectsUntilTheyRunOut()
    {
        var map = Map(16, (_, _) => "rock");
        var stone = TestData.Defs.Resources.Select((r, i) => (r, i)).First(p => p.r.Id == "stone").i;
        map.Deposits.Set(5, 6, stone, 40);
        var (scatter, _) = For(map);
        var boulders = scatter.ScatterAll().Where(i => i.Species == Species("boulder")).ToList();
        var mine = Assert.Single(boulders, b => map.CellOf(b.Position) == (5, 6));
        Assert.Equal(mine, scatter.ScatterAll().Single(b => b.Species == Species("boulder") && map.CellOf(b.Position) == (5, 6)));

        map.Deposits.Take(5, 6, 40);
        Assert.DoesNotContain(scatter.ScatterAll(), b => b.Species == Species("boulder") && map.CellOf(b.Position) == (5, 6));
    }

    [Fact]
    public void NothingGrowsUnderBuildingsOrOnRoads()
    {
        var map = Map(48, (_, _) => "forest");
        var (scatter, _) = For(map);
        var house = new OrientedRect(new Vec2(40, 40), 10, 8, 0.4);
        var roads = Settlement.Presentation.Roads.RoadNetworkShape.Build(
            [new Settlement.Presentation.Roads.RoadSegment(1, new Vec2(4, 70), new Vec2(90, 70), 3)],
            Settlement.Presentation.Roads.RoadLook.Default);
        var obstacles = new FloraObstacles([house], roads);
        var plants = scatter.ScatterAll(obstacles);
        Assert.NotEmpty(plants);
        foreach (var i in plants)
        {
            Assert.True(Settlement.Presentation.Roads.RoadPaving.Distance(house, i.Position) > 0.29, $"plant under the house at {i.Position}");
            Assert.False(Math.Abs(i.Y - 70) < 1.5 + 0.29 && i.X is > 4 and < 90, $"plant on the road at {i.Position}");
        }
        Assert.True(plants.Count < scatter.ScatterAll().Count);
    }

    // ----- Sprites -----

    private static readonly Lazy<FloraAtlas> Atlas = new(() => FloraSprites.Paint(Look, new IsoProjection(), 777));

    // ----- What a tree hides (people's silhouettes, R6) -----

    [Fact]
    public void ATreeIsOpaqueWhereItsSpriteIsDrawnAndMirroredWhenFlipped()
    {
        var atlas = Atlas.Value;
        var iso = new IsoProjection();
        var oak = Look.Species.Select((sp, i) => (sp, i)).First(x => x.sp.Id == "oak").i;
        var tree = new FloraInstance(50, 50, (ushort)oak, 0, false, 1f, 0, 0);
        var box = Settlement.Presentation.People.FigureCover.PlantBox(atlas, tree, iso);
        var foot = iso.Project(tree.Position);
        // The crown (a third of the way down the sprite, over the foot) is opaque; beside the sprite nothing is.
        var crown = new Vec2(foot.X, box.MinY + (box.MaxY - box.MinY) * 0.33);
        Assert.True(Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, tree, iso, crown) > 0.5);
        Assert.Equal(0, Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, tree, iso, new Vec2(box.MaxX + 2, crown.Y)));
        Assert.Equal(0, Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, tree, iso, new Vec2(foot.X, box.MinY - 2)));
        // Flipped: the same pixels, mirrored about the foot.
        var flipped = tree with { Flip = true };
        for (var dx = -12.0; dx <= 12; dx += 1.5)
        for (var y = box.MinY + 1; y < box.MaxY; y += 3)
            Assert.Equal(Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, tree, iso, new Vec2(foot.X + dx + 0.25, y)),
                Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, flipped, iso, new Vec2(foot.X - dx - 0.25, y)), 3);
    }

    [Fact]
    public void ACrownHidesAPersonButATrunkInFrontDoesNot()
    {
        var atlas = Atlas.Value;
        var iso = new IsoProjection();
        var oak = Look.Species.Select((sp, i) => (sp, i)).First(x => x.sp.Id == "oak").i;
        var person = new Vec2(40, 40);
        var foot = iso.Project(person);
        var height = 1.74 * 1.3 * iso.HeightScale * iso.PixelsPerMetre; // a man at figureScale 1.3
        var half = 0.4 * 1.3 * iso.PixelsPerMetre * 0.8;
        int Covered(FloraInstance t) => Settlement.Presentation.People.FigureCover.Count(foot, half, height,
            at => Settlement.Presentation.People.FigureCover.PlantAlphaAt(atlas, t, iso, at) > 0.5);

        // Just in front and a little aside: the trunk hides one side of the figure, no silhouette.
        var trunk = new FloraInstance(40.6f, 40f, (ushort)oak, 0, false, 1f, 0, 0);
        var t0 = Covered(trunk);
        Assert.True(t0 >= 1 && t0 < Settlement.Presentation.People.FigureCover.Needed, $"trunk {t0}");
        // Further in front the crown comes down over the person: a silhouette.
        var best = Enumerable.Range(1, 40).Select(k => Covered(new FloraInstance(40 + k * 0.25f, 40 + k * 0.25f, (ushort)oak, 0, false, 1f, 0, 0))).Max();
        Assert.True(best >= Settlement.Presentation.People.FigureCover.Needed, $"best {best}");
        // A narrow strip (a trunk) never covers enough on its own; a wide upper band (a crown) does.
        Assert.True(Settlement.Presentation.People.FigureCover.Count(foot, half, height, at => Math.Abs(at.X - foot.X) < half * 0.3)
            < Settlement.Presentation.People.FigureCover.Needed);
        Assert.True(Settlement.Presentation.People.FigureCover.Count(foot, half, height, at => at.Y < foot.Y - height * 0.45)
            >= Settlement.Presentation.People.FigureCover.Needed - 1);
    }

    [Fact]
    public void EveryVariantIsPaintedInsideTheAtlas()
    {
        var atlas = Atlas.Value;
        Assert.Equal(Look.Species.Sum(s => s.Variants), atlas.Sprites.Count);
        foreach (var sprite in atlas.Sprites)
        {
            var r = sprite.Body;
            Assert.InRange(r.X, 0, atlas.Width - r.Width);
            Assert.InRange(r.Y, 0, atlas.Height - r.Height);
            var opaque = 0;
            for (var y = r.Y; y < r.Y + r.Height; y++)
            for (var x = r.X; x < r.X + r.Width; x++)
                if (atlas.Rgba[(y * atlas.Width + x) * 4 + 3] > 128) opaque++;
            Assert.True(opaque > 4, $"{Look.Species[sprite.Species].Id}/{sprite.Variant} is drawn");
            var standing = Look.Species[sprite.Species].Layer == FloraLayer.Standing;
            Assert.Equal(standing, !sprite.Shadow.IsEmpty);
        }
    }

    [Fact]
    public void TreesAreTallerThanBushesAndVariantsDiffer()
    {
        var atlas = Atlas.Value;
        double Tallest(string id) => Enumerable.Range(0, Look.Find(id)!.Variants).Max(v => atlas.Sprite(Species(id), v).Body.Height);
        Assert.True(Tallest("spruce") > 3 * Tallest("bush"));
        Assert.True(Tallest("bush") > Tallest("grass"));
        var a = atlas.Sprite(Species("oak"), 0).Body;
        var b = atlas.Sprite(Species("oak"), 1).Body;
        Assert.NotEqual((a.Width, a.Height, a.AnchorX), (b.Width, b.Height, b.AnchorX));
        // Leaves are marked as foliage for the seasons; rocks are not.
        Assert.True(MaskMean(atlas, atlas.Sprite(Species("oak"), 0).Body) > 0.5);
        Assert.True(MaskMean(atlas, atlas.Sprite(Species("boulder"), 0).Body) < 0.05);
    }

    [Fact]
    public void TheAtlasIsAPureFunctionOfTheSeed()
    {
        var again = FloraSprites.Paint(Look, new IsoProjection(), 777);
        Assert.Equal(Atlas.Value.Rgba, again.Rgba);
        Assert.Equal(Atlas.Value.Mask, again.Mask);
    }

    private static double MaskMean(FloraAtlas atlas, AtlasRect r)
    {
        double sum = 0;
        var n = 0;
        for (var y = r.Y; y < r.Y + r.Height; y++)
        for (var x = r.X; x < r.X + r.Width; x++)
        {
            var o = y * atlas.Width + x;
            if (atlas.Rgba[o * 4 + 3] < 200) continue;
            sum += atlas.Mask[o * 4] / 255.0; // RGBA8: foliage, up, rank, bloom
            n++;
        }
        return n == 0 ? 0 : sum / n;
    }

    [Fact]
    public void BakedShadowsAccumulateLikeTheBlendedQuads()
    {
        var iso = new IsoProjection(); // the projection the test atlas is painted for
        var oak = Atlas.Value.Sprite(Species("oak"), 0).Shadow;
        Assert.False(oak.IsEmpty);
        var foot = iso.Project(new Vec2(20, 20));
        var s = 1 / oak.PixelsPerScreenPixel;
        var quad = new ShadowQuad(foot.X - oak.AnchorX * s, foot.Y - oak.AnchorY * s, oak.Width * s, oak.Height * s, oak);
        const int T = 4; // texels per metre
        var one = ShadowBake.BakeGround([quad], Atlas.Value, 0.32, iso, 0, 0, 40 * T, 40 * T, T);
        var two = ShadowBake.BakeGround([quad, quad], Atlas.Value, 0.32, iso, 0, 0, 40 * T, 40 * T, T);
        var a = one.Max() / 255.0;
        // One shadow reaches its opacity in the middle; two on top of each other: a + a(1 - a).
        Assert.InRange(a, 0.25, 0.33);
        Assert.InRange(two.Max() / 255.0, a + a * (1 - a) - 0.02, a + a * (1 - a) + 0.02);
        // The shadow lies at the foot of the tree, not somewhere else on the ground.
        var darkest = Array.IndexOf(one, one.Max());
        var at = new Vec2((darkest % (40 * T) + 0.5) / T, (darkest / (40 * T) + 0.5) / T);
        Assert.True(at.DistanceTo(new Vec2(20, 20)) < 8, at.ToString());
        // A part of the map baked alone matches the same texels baked whole.
        var part = ShadowBake.BakeGround([quad], Atlas.Value, 0.32, iso, 60, 60, 40, 40, T);
        for (var j = 0; j < 40; j++)
        for (var i = 0; i < 40; i++)
            Assert.Equal(one[(60 + j) * 40 * T + 60 + i], part[j * 40 + i]);
    }
}
