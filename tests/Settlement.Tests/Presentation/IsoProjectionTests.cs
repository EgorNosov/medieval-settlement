using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

public class IsoProjectionTests
{
    private static readonly IsoProjection Iso = new();

    public static TheoryData<double, double> Points => new()
    {
        { 0, 0 }, { 1, 0 }, { 0, 1 }, { 256.5, 17.25 }, { 512, 512 }, { -3, 40 },
    };

    [Theory]
    [MemberData(nameof(Points))]
    public void UnprojectInvertsProject(double x, double y)
    {
        var back = Iso.Unproject(Iso.Project(new Vec2(x, y)));
        Assert.Equal(x, back.X, 9);
        Assert.Equal(y, back.Y, 9);
    }

    [Fact]
    public void GroundIsDimetricTwoToOne()
    {
        var x = Iso.Project(new Vec2(1, 0)) - Iso.Project(Vec2.Zero);
        var y = Iso.Project(new Vec2(0, 1)) - Iso.Project(Vec2.Zero);
        Assert.Equal(x, Iso.GroundAxisX);
        Assert.Equal(y, Iso.GroundAxisY);
        Assert.Equal(2, x.X / x.Y, 9);
        Assert.Equal(-2, y.X / y.Y, 9);
    }

    [Fact]
    public void GroundProjectionIsAffineSoRotatedFootprintsStayParallelograms()
    {
        var rect = new OrientedRect(new Vec2(100, 80), 10, 6, Math.PI / 12 * 5);
        var c = rect.Corners().Select(p => Iso.Project(p)).ToArray();
        // Opposite sides of the projected rectangle are equal and parallel.
        Assert.Equal((c[1] - c[0]).X, (c[2] - c[3]).X, 9);
        Assert.Equal((c[1] - c[0]).Y, (c[2] - c[3]).Y, 9);
        // The projected centre is the centre of the projected corners.
        var mid = (c[0] + c[2]) / 2;
        Assert.Equal(Iso.Project(rect.Center).X, mid.X, 9);
        Assert.Equal(Iso.Project(rect.Center).Y, mid.Y, 9);
    }

    [Fact]
    public void HeightLiftsStraightUpOnScreen()
    {
        var ground = Iso.Project(new Vec2(10, 20));
        var top = Iso.Project(new Vec2(10, 20), 3);
        Assert.Equal(ground.X, top.X, 9);
        Assert.Equal(3 * Iso.HeightScale * Iso.PixelsPerMetre, ground.Y - top.Y, 9);
    }

    [Fact]
    public void PointsAlongTheViewDirectionShareAScreenPosition()
    {
        var p = new Vec3(30, 40, 0);
        var q = p + Iso.ViewDirection * 7;
        Assert.Equal(Iso.Project(p).X, Iso.Project(q).X, 9);
        Assert.Equal(Iso.Project(p).Y, Iso.Project(q).Y, 9);
    }

    [Fact]
    public void DepthGrowsDownTheScreen()
    {
        var a = new Vec2(50, 50);
        foreach (var b in new[] { new Vec2(51, 50), new Vec2(50, 52), new Vec2(70, 31) })
        {
            Assert.True(IsoProjection.Depth(b) > IsoProjection.Depth(a));
            Assert.True(Iso.Project(b).Y > Iso.Project(a).Y);
        }
    }

    [Fact]
    public void FlatHeightFieldUnprojectsExactly()
    {
        var p = new Vec2(12.5, 99);
        Assert.Equal(p, Iso.Unproject(Iso.Project(p), FlatHeightField.Instance));
    }

    private sealed class Plateau : IHeightField
    {
        public double HeightAt(Vec2 w) => w.X > 50 ? 2 : 0;
    }

    [Fact]
    public void RaisedGroundIsPickedWhereItIsDrawn()
    {
        var p = new Vec2(60, 20);
        var screen = Iso.Project(p, 2);
        var picked = Iso.Unproject(screen, new Plateau());
        Assert.True(picked.DistanceTo(p) < 1e-6, picked.ToString());
    }

    [Fact]
    public void ClampToMapKeepsGroundInsideTheMap()
    {
        var outside = Iso.Project(new Vec2(-20, 600));
        var clamped = Iso.Unproject(Iso.ClampToMap(outside, 512, 512));
        Assert.Equal(0, clamped.X, 9);
        Assert.Equal(512, clamped.Y, 9);
        var inside = Iso.Project(new Vec2(100, 200));
        Assert.Equal(inside, Iso.ClampToMap(inside, 512, 512));
    }

    [Fact]
    public void FacesTurnedToTheViewerAreVisible()
    {
        Assert.True(Iso.FacesViewer(new Vec3(0, 0, 1)));   // roofs
        Assert.True(Iso.FacesViewer(new Vec3(1, 0, 0)));   // walls facing +X
        Assert.True(Iso.FacesViewer(new Vec3(0, 1, 0)));   // walls facing +Y
        Assert.False(Iso.FacesViewer(new Vec3(-1, 0, 0)));
        Assert.False(Iso.FacesViewer(new Vec3(0, -1, 0)));
        Assert.False(Iso.FacesViewer(new Vec3(0, 0, -1)));
    }

    [Fact]
    public void ConvexHullContainsItsPointsAndNotOutsiders()
    {
        var pts = new[] { new Vec2(0, 0), new Vec2(4, 0), new Vec2(4, 3), new Vec2(0, 3), new Vec2(2, 1) };
        var hull = ScreenGeometry.ConvexHull(pts);
        Assert.Equal(4, hull.Length);
        Assert.All(pts, p => Assert.True(ScreenGeometry.ConvexContains(hull, p)));
        Assert.False(ScreenGeometry.ConvexContains(hull, new Vec2(5, 1)));
        Assert.False(ScreenGeometry.ConvexContains(hull, new Vec2(2, -0.1)));
    }

    [Fact]
    public void SunLightsFacesTowardsItMore()
    {
        var sun = SunLight.Default;
        Assert.Equal(1, sun.Brightness(sun.Direction), 9);
        Assert.Equal(sun.Ambient, sun.Brightness(-sun.Direction), 9);
        Assert.True(sun.Brightness(new Vec3(0, 0, 1)) > sun.Brightness(new Vec3(1, 0, 0)));
    }
}
