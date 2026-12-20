using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Flora;

/// <summary>One shadow drawing to bake: an atlas rectangle stretched over a canvas rectangle.</summary>
/// <param name="X">Left edge on the canvas (pixels at zoom 1).</param>
/// <param name="Y">Top edge on the canvas.</param>
/// <param name="Width">Width on the canvas.</param>
/// <param name="Height">Height on the canvas.</param>
/// <param name="Source">Where the drawing lies in the atlas.</param>
public readonly record struct ShadowQuad(double X, double Y, double Width, double Height, AtlasRect Source);

/// <summary>
/// Bakes the soft shadows of standing plants into a map of the ground (world metres, like the
/// baked terrain texture), which the ground shader darkens by: no extra transparent layer is drawn.
/// Stage R4 study: in the software renderer every screen-covering transparent layer costs a fixed
/// slice of the frame, and the per-plant shadow quads cost about a sixth of it; baked into a separate
/// texture per tile they cost the same (the fill stays), sampled by the ground shader they cost a
/// texture read. Overlapping shadows accumulate exactly like the alpha blend of the per-plant quads:
/// a + d·(1 − a). The shadows are static while the sun is; when the sun moves (day and night,
/// stage R8) the map is baked again.
/// </summary>
public static class ShadowBake
{
    /// <summary>
    /// Shadow opacity (0..255) of the ground texels [x0, x0 + width) × [y0, y0 + height) at
    /// <paramref name="texelsPerMetre"/>, row-major. Texel (i, j) covers world
    /// [(x0 + i) / t, (x0 + i + 1) / t) × [(y0 + j) / t, (y0 + j + 1) / t).
    /// </summary>
    /// <param name="quads">Shadow drawings that may reach the area (canvas pixels of <paramref name="projection"/>).</param>
    /// <param name="atlas">Atlas the drawings come from (its alpha channel is the shadow shape).</param>
    /// <param name="opacity">Opacity of one full shadow (0..1).</param>
    public static byte[] BakeGround(IEnumerable<ShadowQuad> quads, FloraAtlas atlas, double opacity, IsoProjection projection,
        int x0, int y0, int width, int height, double texelsPerMetre)
    {
        var acc = new float[width * height];
        var src = atlas.Rgba;
        foreach (var q in quads)
        {
            var r = q.Source;
            if (r.IsEmpty || q.Width <= 0 || q.Height <= 0) continue;
            // The quad is a canvas rectangle: on the ground it is a parallelogram; walk its bounds.
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (cx, cy) in new[] { (q.X, q.Y), (q.X + q.Width, q.Y), (q.X, q.Y + q.Height), (q.X + q.Width, q.Y + q.Height) })
            {
                var g = projection.Unproject(new Vec2(cx, cy));
                minX = Math.Min(minX, g.X);
                minY = Math.Min(minY, g.Y);
                maxX = Math.Max(maxX, g.X);
                maxY = Math.Max(maxY, g.Y);
            }
            var i0 = Math.Max(0, (int)Math.Floor(minX * texelsPerMetre) - x0);
            var j0 = Math.Max(0, (int)Math.Floor(minY * texelsPerMetre) - y0);
            var i1 = Math.Min(width - 1, (int)Math.Ceiling(maxX * texelsPerMetre) - x0);
            var j1 = Math.Min(height - 1, (int)Math.Ceiling(maxY * texelsPerMetre) - y0);
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var c = projection.Project(new Vec2((x0 + i + 0.5) / texelsPerMetre, (y0 + j + 0.5) / texelsPerMetre));
                var u = (c.X - q.X) / q.Width;
                var v = (c.Y - q.Y) / q.Height;
                if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
                var a = Bilinear(src, atlas.Width, r, u * r.Width - 0.5, v * r.Height - 0.5) * opacity;
                if (a <= 0) continue;
                ref var d = ref acc[j * width + i];
                d = (float)(a + d * (1 - a));
            }
        }
        var alpha = new byte[width * height];
        for (var k = 0; k < alpha.Length; k++) alpha[k] = (byte)Math.Round(Math.Clamp(acc[k], 0f, 1f) * 255);
        return alpha;
    }

    /// <summary>Alpha (0..1) of the atlas at a point inside a rectangle, clamped to its edges.</summary>
    private static double Bilinear(byte[] rgba, int atlasWidth, AtlasRect r, double x, double y)
    {
        x = Math.Clamp(x, 0, r.Width - 1);
        y = Math.Clamp(y, 0, r.Height - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, r.Width - 1);
        var y1 = Math.Min(y0 + 1, r.Height - 1);
        var fx = x - x0;
        var fy = y - y0;
        double A(int px, int py) => rgba[((r.Y + py) * atlasWidth + r.X + px) * 4 + 3] / 255.0;
        var top = A(x0, y0) * (1 - fx) + A(x1, y0) * fx;
        var bottom = A(x0, y1) * (1 - fx) + A(x1, y1) * fx;
        return top * (1 - fy) + bottom * fy;
    }
}
