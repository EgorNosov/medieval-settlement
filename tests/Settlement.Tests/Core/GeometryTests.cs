using Settlement.Core.Geometry;

namespace Settlement.Tests.Core;

public class GeometryTests
{
    private const double Deg = Math.PI / 180;

    [Fact]
    public void RotatedQuarterTurnMatchesScreenConvention()
    {
        var v = new Vec2(1, 0).Rotated(90 * Deg);
        Assert.Equal(0, v.X, 9);
        Assert.Equal(1, v.Y, 9); // y-down: +90° points "down" on screen
    }

    [Fact]
    public void OverlappingAxisAlignedRectsIntersect()
    {
        var a = new OrientedRect(new Vec2(0, 0), 4, 4, 0);
        var b = new OrientedRect(new Vec2(3, 0), 4, 4, 0);
        Assert.True(a.Intersects(b));
        Assert.True(b.Intersects(a));
    }

    [Fact]
    public void SeparatedRectsDoNotIntersect()
    {
        var a = new OrientedRect(new Vec2(0, 0), 4, 4, 0);
        var b = new OrientedRect(new Vec2(10, 0), 4, 4, 0);
        Assert.False(a.Intersects(b));
    }

    [Fact]
    public void TouchingRectsDoNotIntersect()
    {
        var a = new OrientedRect(new Vec2(0, 0), 4, 4, 0);
        var b = new OrientedRect(new Vec2(4, 0), 4, 4, 0);
        Assert.False(a.Intersects(b));
    }

    [Fact]
    public void RotatedRectWithOverlappingBoundsButSeparatedShapesDoesNotIntersect()
    {
        // Diamond near the corner of a square: AABBs overlap, real shapes do not.
        var square = new OrientedRect(new Vec2(0, 0), 4, 4, 0);
        var diamond = new OrientedRect(new Vec2(4.5, 4.5), 4, 4, 45 * Deg);
        Assert.True(square.Bounds().Overlaps(diamond.Bounds()));
        Assert.False(square.Intersects(diamond));
    }

    [Fact]
    public void RotatedRectOverlapIsDetected()
    {
        var square = new OrientedRect(new Vec2(0, 0), 4, 4, 0);
        var diamond = new OrientedRect(new Vec2(3.5, 0), 4, 4, 45 * Deg);
        Assert.True(square.Intersects(diamond));
    }

    [Fact]
    public void ContainsRespectsRotation()
    {
        var thin = new OrientedRect(new Vec2(0, 0), 10, 1, 90 * Deg); // vertical after rotation
        Assert.True(thin.Contains(new Vec2(0, 4)));
        Assert.False(thin.Contains(new Vec2(4, 0)));
    }

    [Fact]
    public void FromSegmentCoversSegment()
    {
        var r = OrientedRect.FromSegment(new Vec2(0, 0), new Vec2(0, 10), 2);
        Assert.Equal(10, r.Width, 9);
        Assert.Equal(2, r.Depth, 9);
        Assert.True(r.Contains(new Vec2(0, 5)));
        Assert.True(r.Contains(new Vec2(0.9, 9.9)));
        Assert.False(r.Contains(new Vec2(1.5, 5)));
    }

    [Fact]
    public void LocalWorldRoundTrip()
    {
        var r = new OrientedRect(new Vec2(5, 7), 6, 3, 30 * Deg);
        var p = new Vec2(8, 9);
        var back = r.ToWorld(r.ToLocal(p));
        Assert.Equal(p.X, back.X, 9);
        Assert.Equal(p.Y, back.Y, 9);
    }
}
