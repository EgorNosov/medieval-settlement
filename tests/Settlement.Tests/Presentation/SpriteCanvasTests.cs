using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

public class SpriteCanvasTests
{
    private static SpriteCanvas Canvas() => new(64, 64, new Vec2(32, 48), new IsoProjection(), 4, SunLight.Default);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FacetFillsItsInsideWhicheverWayItIsWound(bool reversed)
    {
        var c = Canvas();
        // A wall 2 m wide and 2 m tall, facing the viewer's side.
        Vec3[] pts = [new(-1, 1, 0), new(1, 1, 0), new(1, 1, 2), new(-1, 1, 2)];
        if (reversed) Array.Reverse(pts);
        c.Facet(pts, (_, _, _) => Rgb.White);
        var centre = c.Project(new Vec3(0, 1, 1));
        Assert.True(c.A[(int)centre.Y * c.Width + (int)centre.X] > 0.99f);
        // Far outside stays empty, and the edges are soft (partly covered pixels exist).
        Assert.Equal(0f, c.A[2 * c.Width + 2]);
        Assert.Contains(c.A, a => a is > 0.05f and < 0.95f);
    }

    [Fact]
    public void FacetPaintsMaterialCoordinatesInMetres()
    {
        var c = Canvas();
        Vec3[] pts = [new(-1, 1, 0), new(1, 1, 0), new(1, 1, 2), new(-1, 1, 2)];
        var maxV = 0.0;
        c.Facet(pts, (_, v, _) => { maxV = Math.Max(maxV, v); return Rgb.White; });
        Assert.InRange(maxV, 1.7, 2.2);
    }
}
