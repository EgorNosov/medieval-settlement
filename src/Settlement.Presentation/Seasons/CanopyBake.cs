using Settlement.Presentation.Flora;

namespace Settlement.Presentation.Seasons;

/// <summary>
/// What stands over the ground, for the seasons on it: R = crowns of deciduous trees and bushes
/// (their fallen leaves lie there in autumn), G = any crown (less snow gets under it). Soft discs
/// of the crown's width around each plant's foot, baked over the whole map like the plant shadows.
/// </summary>
public static class CanopyBake
{
    /// <summary>
    /// Two bytes per texel (R, G) of [x0, x0 + width) × [y0, y0 + height) texels at
    /// <paramref name="texelsPerMetre"/>, row-major.
    /// </summary>
    public static byte[] Bake(IEnumerable<FloraInstance> plants, FloraLook look, int x0, int y0, int width, int height,
        double texelsPerMetre, double reach = 0.75)
    {
        var leaves = new float[width * height];
        var crowns = new float[width * height];
        foreach (var p in plants)
        {
            var sp = look.Species[p.Species];
            if (sp.Prop || sp.Layer != FloraLayer.Standing || sp.Season is SeasonClass.None or SeasonClass.Herb) continue;
            var radius = (sp.Width.Min + sp.Width.Max) / 4 * p.Scale * reach;
            var deciduous = sp.Season == SeasonClass.Deciduous;
            var cx = p.X * texelsPerMetre - x0;
            var cy = p.Y * texelsPerMetre - y0;
            var r = radius * texelsPerMetre;
            var ix0 = Math.Max(0, (int)Math.Floor(cx - r));
            var iy0 = Math.Max(0, (int)Math.Floor(cy - r));
            var ix1 = Math.Min(width - 1, (int)Math.Ceiling(cx + r));
            var iy1 = Math.Min(height - 1, (int)Math.Ceiling(cy + r));
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                var dx = (x + 0.5 - cx) / r;
                var dy = (y + 0.5 - cy) / r;
                var d = dx * dx + dy * dy;
                if (d >= 1) continue;
                var a = (float)((1 - d) * (1 - d) * 0.8);
                var i = y * width + x;
                crowns[i] = a + crowns[i] * (1 - a);
                if (deciduous) leaves[i] = a + leaves[i] * (1 - a);
            }
        }
        var bytes = new byte[width * height * 2];
        for (var i = 0; i < leaves.Length; i++)
        {
            bytes[i * 2] = (byte)Math.Round(Math.Clamp(leaves[i], 0, 1) * 255);
            bytes[i * 2 + 1] = (byte)Math.Round(Math.Clamp(crowns[i], 0, 1) * 255);
        }
        return bytes;
    }
}
