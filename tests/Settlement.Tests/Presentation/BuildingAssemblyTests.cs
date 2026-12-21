using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

public class BuildingAssemblyTests
{
    private static readonly IsoProjection Iso = new();
    private static readonly Lazy<VisualCatalog> Catalog = new(() =>
        VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs));

    private static IEnumerable<(string Id, OrientedRect Rect, ArchitectureVariant Variant)> AllVariants()
    {
        foreach (var def in TestData.Defs.Buildings)
        {
            var look = Catalog.Value.Building(def.Id);
            var variants = look.Variants.Concat(look.Levels.Values.SelectMany(v => v));
            var k = 0;
            foreach (var v in variants)
                yield return (def.Id, new OrientedRect(new Vec2(50, 50), def.Width, def.Depth, 0.4 + 0.9 * k++), v);
        }
    }

    [Fact]
    public void EveryVariantAssemblesInEveryConditionWithOnlyVisibleFinitePolygons()
    {
        foreach (var (id, rect, v) in AllVariants())
        foreach (var condition in Enum.GetValues<BuildingCondition>())
        {
            var faces = BuildingAssembly.Build(rect, v, Catalog.Value.Style, Iso, 1, condition, 0.3, 7);
            if (v.HasMass) Assert.NotEmpty(faces);
            foreach (var f in faces)
            {
                Assert.True(f.Points.Length >= 3, id);
                Assert.Equal(f.Points.Length, f.Uv.Length);
                Assert.All(f.Points, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z), id));
                Assert.InRange(f.Material, 0, Catalog.Value.Style.Materials.Count - 1);
                if (f.Kind != FaceKind.Sail) Assert.True(Iso.FacesViewer(f.Normal), $"{id} {f.Kind}");
            }
        }
    }

    [Fact]
    public void DoorsAreOnTheFrontAndDrawnRightAfterTheirWall()
    {
        var style = Catalog.Value.Style;
        var house = Catalog.Value.Building("house").Variants[0];
        // Turned so the front (+Y local) faces the viewer.
        var checkedAngles = 0;
        for (var step = 0; step < 24; step++)
        {
            var rect = new OrientedRect(new Vec2(0, 0), 6, 5, step * Math.PI / 12);
            var front = new Vec3(rect.ToWorld(new Vec2(0, 1)) - rect.Center, 0).Normalized();
            if (Vec3.Dot(front, Iso.ViewDirection) < 0.2) continue;
            checkedAngles++;
            var faces = BuildingAssembly.Build(rect, house, style, Iso);
            var doors = faces.Select((f, i) => (f, i)).Where(x => x.f.Kind == FaceKind.Door).ToList();
            Assert.Single(doors);
            var (door, at) = doors[0];
            Assert.Equal(style.DoorMaterial, door.Material);
            Assert.Equal(1, Vec3.Dot(door.Normal, front), 6);
            Assert.Equal(0, door.Points.Min(p => p.Z), 6);
            // Its wall comes before it, with nothing of another surface in between but other decals.
            var wall = faces.FindLastIndex(at, f => f.Kind == FaceKind.Wall);
            Assert.True(wall >= 0 && Vec3.Dot(faces[wall].Normal, front) > 0.999);
            Assert.All(faces.Skip(wall + 1).Take(at - wall - 1), f => Assert.True(f.Kind is FaceKind.Window or FaceKind.Door));
        }
        Assert.True(checkedAngles >= 6);
    }

    [Fact]
    public void ARuinHasNoRoofNoOpeningsAndLowerWalls()
    {
        var style = Catalog.Value.Style;
        var house = Catalog.Value.Building("house").Variants[0];
        var rect = new OrientedRect(new Vec2(0, 0), 6, 5, 0.3);
        var whole = BuildingAssembly.Build(rect, house, style, Iso);
        var ruin = BuildingAssembly.Build(rect, house, style, Iso, condition: BuildingCondition.Ruin, seed: 5);
        Assert.Contains(whole, f => f.Kind == FaceKind.Roof);
        Assert.DoesNotContain(ruin, f => f.Kind is FaceKind.Roof or FaceKind.Gable or FaceKind.Door or FaceKind.Window);
        var wallTop = house.Parts[0].WallHeight;
        Assert.All(ruin.Where(f => f.Kind == FaceKind.Wall && f.Material == house.Parts[0].WallMaterial),
            f => Assert.True(f.Points.Max(p => p.Z) < wallTop - 0.1));
        // The same seed breaks the walls the same way.
        Assert.Equal(ruin.SelectMany(f => f.Points), BuildingAssembly.Build(rect, house, style, Iso, condition: BuildingCondition.Ruin, seed: 5).SelectMany(f => f.Points));
    }

    [Fact]
    public void UnfinishedBuildingsHaveNoChimneysSailsOrOpenings()
    {
        var style = Catalog.Value.Style;
        var mill = Catalog.Value.Building("mill").Variants[0];
        var rect = new OrientedRect(new Vec2(0, 0), 6, 6, 0.3);
        Assert.Contains(BuildingAssembly.Build(rect, mill, style, Iso), f => f.Kind == FaceKind.Sail);
        var half = BuildingAssembly.Build(rect, mill, style, Iso, 0.5);
        Assert.DoesNotContain(half, f => f.Kind is FaceKind.Sail or FaceKind.Door or FaceKind.Window or FaceKind.Gable);
        // Walls half up, no roof slopes yet.
        Assert.Equal(mill.Parts[0].Base + mill.Parts[0].WallHeight * 0.5, half.Max(f => f.Points.Max(p => p.Z)), 6);
        Assert.Empty(BuildingAssembly.Build(rect, mill, style, Iso, 0));
    }

    [Fact]
    public void SailsTurnWithTheirAngle()
    {
        var style = Catalog.Value.Style;
        var mill = Catalog.Value.Building("mill").Variants[0];
        var rect = new OrientedRect(new Vec2(0, 0), 6, 6, 0.3);
        IEnumerable<Vec3> Sails(double a) => BuildingAssembly.Build(rect, mill, style, Iso, sailAngle: a).Where(f => f.Kind == FaceKind.Sail).SelectMany(f => f.Points);
        Assert.NotEqual(Sails(0), Sails(0.4));
        // A quarter turn looks the same: four blades.
        Assert.Equal(Sails(0).Select(p => p.Z).Order().ToList(), Sails(Math.PI / 2).Select(p => p.Z).Order().ToList(), new NearComparer());
    }

    [Fact]
    public void WallMaterialCoordinatesAreMetres()
    {
        // A 4 m wide, 3 m tall wall: U spans 4, V spans 3.
        Vec3[] wall = [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)];
        var uv = BuildingAssembly.SurfaceUv(wall, new Vec3(0, -1, 0));
        Assert.Equal(4, uv.Max(p => p.X) - uv.Min(p => p.X), 9);
        Assert.Equal(3, uv.Max(p => p.Y) - uv.Min(p => p.Y), 9);
        Assert.Equal(0, uv.Min(p => p.X), 9);
    }

    [Fact]
    public void VariantPickIsStableAndSpreadsBuildingsOverTheVariants()
    {
        var look = Catalog.Value.Building("house");
        Assert.Equal(DecorPlanner.VariantPick(12, 777), DecorPlanner.VariantPick(12, 777));
        var used = Enumerable.Range(1, 40).Select(i => look.VariantFor(1, DecorPlanner.VariantPick((ulong)i, 777)).Name).Distinct().Count();
        Assert.Equal(look.Variants.Count, used);
        Assert.Contains(look.VariantFor(2, 0), look.Levels[2]);
    }

    [Theory]
    [InlineData(1.0, false, BuildingCondition.New)]
    [InlineData(0.5, false, BuildingCondition.Damaged)]
    [InlineData(0.9, true, BuildingCondition.Damaged)]
    public void ConditionFollowsHitPointsAndFire(double hp, bool burning, BuildingCondition expected) =>
        Assert.Equal(expected, ConditionLook.FromState(hp, burning));

    private sealed class NearComparer : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) < 1e-6;
        public int GetHashCode(double v) => 0;
    }

    [Fact]
    public void SmokeRisesFromTheTopOfEachChimneyButNotFromARuin()
    {
        var withChimney = 0;
        foreach (var (id, rect, v) in AllVariants())
        {
            var tops = BuildingAssembly.ChimneyTops(rect, v);
            Assert.Equal(v.Parts.Count(p => p.Kind == PartKind.Chimney), tops.Count);
            Assert.Empty(BuildingAssembly.ChimneyTops(rect, v, BuildingCondition.Ruin));
            if (tops.Count == 0) continue;
            withChimney++;
            // The top is where the drawn chimney ends: the highest point of its faces, above its footprint.
            var faces = BuildingAssembly.Build(rect, v, Catalog.Value.Style, Iso, 1, BuildingCondition.New, 0, 7);
            var highest = faces.Max(f => f.Points.Max(p => p.Z));
            foreach (var top in tops)
            {
                Assert.True(top.Z <= highest + 1e-6 && top.Z > 2, id);
                Assert.True(rect with { Width = rect.Width + 1, Depth = rect.Depth + 1 } is var grown && grown.Contains(top.Ground), id);
            }
        }
        Assert.True(withChimney > 0, "houses have chimneys");
    }
}
