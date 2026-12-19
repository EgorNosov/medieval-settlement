using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

public class BuildingMassingTests
{
    private static readonly IsoProjection Iso = new();
    private static readonly BuildingLook House = new(3, 2, RoofKind.Gable, "#ffffff", null);

    public static TheoryData<RoofKind> Roofs => new() { RoofKind.Gable, RoofKind.Hip, RoofKind.Tent, RoofKind.Flat };

    [Theory]
    [MemberData(nameof(Roofs))]
    public void BodyStandsExactlyOnTheFootprintAtAnyAngle(RoofKind roof)
    {
        for (var step = 0; step < 24; step++)
        foreach (var angle in new[] { step * Math.PI / 12, step * Math.PI / 12 + 0.123 })
        {
            var rect = new OrientedRect(new Vec2(40, 60), 8, 5, angle);
            var faces = BuildingMassing.Build(rect, House with { Roof = roof });
            var ground = faces.SelectMany(f => f.Points).Where(p => p.Z == 0).Select(p => p.Ground).Distinct().ToList();
            Assert.Equal(4, ground.Count);
            foreach (var corner in rect.Corners())
                Assert.Contains(ground, g => g.DistanceTo(corner) < 1e-9);
            // Nothing sticks out of the footprint on the plan.
            Assert.All(faces.SelectMany(f => f.Points), p => Assert.True((rect with { Width = rect.Width + 1e-6, Depth = rect.Depth + 1e-6 }).Contains(p.Ground), p.ToString()));
        }
    }

    [Theory]
    [MemberData(nameof(Roofs))]
    public void NormalsPointOutOfTheBody(RoofKind roof)
    {
        var rect = new OrientedRect(new Vec2(0, 0), 8, 5, 0.7);
        var look = House with { Roof = roof };
        foreach (var f in BuildingMassing.Build(rect, look))
        {
            Assert.Equal(1, f.Normal.Length, 9);
            var centroid = f.Points.Aggregate(new Vec3(0, 0, 0), (a, b) => a + b) * (1.0 / f.Points.Length);
            Assert.True(Vec3.Dot(f.Normal, centroid - new Vec3(0, 0, 1)) > 0, $"{f.Kind} {f.Normal}");
            if (f.Kind == FaceKind.Roof) Assert.True(f.Normal.Z > 0);
            if (f.Kind == FaceKind.Wall) Assert.Equal(0, f.Normal.Z, 9);
        }
    }

    [Fact]
    public void RoofReachesTheFullHeight()
    {
        var rect = new OrientedRect(new Vec2(0, 0), 8, 5, 0);
        foreach (var roof in new[] { RoofKind.Gable, RoofKind.Hip, RoofKind.Tent })
            Assert.Equal(5, BuildingMassing.Build(rect, House with { Roof = roof }).SelectMany(f => f.Points).Max(p => p.Z), 9);
        Assert.Equal(3, BuildingMassing.Build(rect, House with { Roof = RoofKind.Flat }).SelectMany(f => f.Points).Max(p => p.Z), 9);
    }

    [Fact]
    public void GableRidgeRunsAlongTheLongerSide()
    {
        foreach (var (w, d) in new[] { (8.0, 5.0), (5.0, 8.0) })
        {
            var rect = new OrientedRect(new Vec2(0, 0), w, d, 0);
            var ridge = BuildingMassing.Build(rect, House).SelectMany(f => f.Points).Where(p => p.Z == 5).Distinct().ToList();
            Assert.Equal(2, ridge.Count);
            Assert.Equal(Math.Max(w, d), ridge[0].Ground.DistanceTo(ridge[1].Ground), 9);
        }
    }

    [Fact]
    public void ExactlyTheVisibleHalfOfAGableHouseIsDrawn()
    {
        // Seen from the viewer: two walls, one gable end and both roof slopes of a house turned 30°
        // (one slope faces away but still shows from above).
        var rect = new OrientedRect(new Vec2(0, 0), 8, 5, Math.PI / 6);
        var visible = BuildingMassing.Build(rect, House).Where(f => Iso.FacesViewer(f.Normal)).ToList();
        Assert.Equal(2, visible.Count(f => f.Kind == FaceKind.Wall));
        Assert.Equal(1, visible.Count(f => f.Kind == FaceKind.Gable));
        Assert.Equal(2, visible.Count(f => f.Kind == FaceKind.Roof));
    }

    [Fact]
    public void ConstructionGrowsWallsAndAddsTheRoofLast()
    {
        var rect = new OrientedRect(new Vec2(0, 0), 8, 5, 0);
        Assert.Empty(BuildingMassing.Build(rect, House, 0));
        var half = BuildingMassing.Build(rect, House, 0.5);
        Assert.Equal(1.5, half.SelectMany(f => f.Points).Max(p => p.Z), 9);
        Assert.DoesNotContain(half, f => f.Kind == FaceKind.Gable);
        Assert.Contains(BuildingMassing.Build(rect, House, 1), f => f.Kind == FaceKind.Gable);
    }

    [Fact]
    public void GroundOnlyBuildingsHaveNoBodyButAFootprintSilhouette()
    {
        var rect = new OrientedRect(new Vec2(30, 30), 12, 12, 0.3);
        var faces = BuildingMassing.Build(rect, new BuildingLook(0, 0, RoofKind.None, "#ffffff", null));
        Assert.Empty(faces);
        var hull = BuildingMassing.Silhouette(rect, faces, Iso);
        Assert.Equal(4, hull.Length);
        Assert.True(ScreenGeometry.ConvexContains(hull, Iso.Project(rect.Center)));
    }

    [Fact]
    public void SilhouetteCoversTheRoofAboveTheFootprint()
    {
        var rect = new OrientedRect(new Vec2(30, 30), 8, 5, 0.5);
        var faces = BuildingMassing.Build(rect, House);
        var hull = BuildingMassing.Silhouette(rect, faces, Iso);
        Assert.True(ScreenGeometry.ConvexContains(hull, Iso.Project(rect.Center)));
        Assert.True(ScreenGeometry.ConvexContains(hull, Iso.Project(rect.Center, 4.5)));
        Assert.False(ScreenGeometry.ConvexContains(hull, Iso.Project(rect.Center, 12)));
    }
}
