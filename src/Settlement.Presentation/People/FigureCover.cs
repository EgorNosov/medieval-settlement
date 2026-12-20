using Settlement.Core.Geometry;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.People;

/// <summary>
/// How much of a standing figure is hidden by what is drawn in front of it (buildings, trees),
/// for its silhouette. The figure is sampled at a 3×3 grid (head, chest, legs × left, middle,
/// right); a silhouette is shown only when about half of it is covered, so a thin trunk across a
/// person or the edge of a crown does not put pale specks on a figure that is plainly visible.
/// </summary>
public static class FigureCover
{
    /// <summary>Sample points: (share of the half width, share of the height above the feet).</summary>
    public static readonly (double Across, double Up)[] Samples =
    [
        (-0.55, 0.88), (0, 0.9), (0.55, 0.88),
        (-0.7, 0.62), (0, 0.62), (0.7, 0.62),
        (-0.45, 0.3), (0, 0.3), (0.45, 0.3),
    ];

    /// <summary>
    /// Covered samples needed for a silhouette (four of nine: a figure about half hidden). The
    /// silhouette is clipped to what covers the person, so it only ever shows the hidden part.
    /// </summary>
    public const int Needed = 4;

    /// <summary>Canvas point of sample <paramref name="i"/> of a figure standing at <paramref name="foot"/>.</summary>
    public static Vec2 Sample(int i, Vec2 foot, double halfWidth, double height) =>
        new(foot.X + Samples[i].Across * halfWidth, foot.Y - Samples[i].Up * height);

    /// <summary>How many samples <paramref name="covered"/> reports as hidden.</summary>
    public static int Count(Vec2 foot, double halfWidth, double height, Func<Vec2, bool> covered)
    {
        var n = 0;
        for (var i = 0; i < Samples.Length; i++)
            if (covered(Sample(i, foot, halfWidth, height))) n++;
        return n;
    }

    /// <summary>
    /// Opacity (0..1) of a plant's sprite at a canvas point, as the flora view draws it (foot at
    /// the projected position, scaled, mirrored when flipped), with <paramref name="leaf"/> of its
    /// foliage on (stage R7: 1 = full crown, 0 = bare branches). Leafy pixels go in the order of
    /// their rank, as flora.gdshader blends the full and the leafless drawing. Wind sway is not included.
    /// </summary>
    public static double PlantAlphaAt(FloraAtlas atlas, FloraInstance p, IsoProjection iso, Vec2 canvas, double leaf = 1)
    {
        var sprite = atlas.Sprite(p.Species, p.Variant);
        var rect = sprite.Body;
        if (rect.IsEmpty) return 0;
        var s = p.Scale / rect.PixelsPerScreenPixel;
        var foot = iso.Project(p.Position);
        var u = p.Flip ? (foot.X + rect.AnchorX * s - canvas.X) / s : (canvas.X - foot.X + rect.AnchorX * s) / s;
        var v = (canvas.Y - foot.Y + rect.AnchorY * s) / s;
        if (u < 0 || v < 0 || u >= rect.Width || v >= rect.Height) return 0;
        var i = (rect.Y + (int)v) * atlas.Width + rect.X + (int)u;
        var full = atlas.Rgba[i * 4 + 3] / 255.0;
        if (leaf >= 0.999 || !sprite.HasBare) return full;
        var b = (sprite.Bare.Y + (int)v) * atlas.Width + sprite.Bare.X + (int)u;
        var bare = atlas.Rgba[b * 4 + 3] / 255.0;
        var foliage = atlas.Mask[i * 4] / 255.0;
        var rank = atlas.Mask[i * 4 + 2] / 255.0;
        var keep = SmoothStep(rank - 0.04, rank + 0.04, leaf);
        var w = 1 - foliage * (1 - keep);
        return bare + (full - bare) * w;
    }

    private static double SmoothStep(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Canvas box a plant's sprite covers (for quick rejection).</summary>
    public static (double MinX, double MinY, double MaxX, double MaxY) PlantBox(FloraAtlas atlas, FloraInstance p, IsoProjection iso)
    {
        var rect = atlas.Sprite(p.Species, p.Variant).Body;
        var s = p.Scale / rect.PixelsPerScreenPixel;
        var foot = iso.Project(p.Position);
        var left = p.Flip ? foot.X + rect.AnchorX * s - rect.Width * s : foot.X - rect.AnchorX * s;
        return (left, foot.Y - rect.AnchorY * s, left + rect.Width * s, foot.Y - rect.AnchorY * s + rect.Height * s);
    }
}
