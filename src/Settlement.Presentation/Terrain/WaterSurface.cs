using Settlement.Core.Geometry;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Terrain;

/// <summary>
/// Data for the animated water layer, one RGBA8 texel per <c>1 / texelsPerCell</c> of a cell:
/// R, G = river flow direction (0.5 = still), B = depth 0 (shore) .. 1 (darkest), A = how much of
/// the texel is water, following the coast exactly as the ground painter draws it.
/// </summary>
public static class WaterSurface
{
    public static byte[] Bake(TerrainMap map, TerrainPainter painter, WaterBodies bodies, int texelsPerCell)
    {
        var w = map.Width * texelsPerCell;
        var h = map.Height * texelsPerCell;
        var data = new byte[w * h * 4];
        var texel = map.CellSize / texelsPerCell;
        var shore = painter.Look.Shore;
        Parallel.For(0, h, ty =>
        {
            for (var tx = 0; tx < w; tx++)
            {
                var p = new Vec2((tx + 0.5) * texel, (ty + 0.5) * texel);
                var (cx, cy) = map.CellOf(p);
                painter.ShareOf(p, map.TerrainAt(cx, cy), out var s);
                var water = 1 - SmoothStep(-shore.Softness * 2, shore.Softness, s);
                var o = (ty * w + tx) * 4;
                if (water <= 0)
                {
                    data[o] = data[o + 1] = 128;
                    continue;
                }
                var flow = bodies.Flow(p, map.CellSize);
                data[o] = (byte)Math.Round(Math.Clamp(flow.X * 0.5 + 0.5, 0, 1) * 255);
                data[o + 1] = (byte)Math.Round(Math.Clamp(flow.Y * 0.5 + 0.5, 0, 1) * 255);
                data[o + 2] = (byte)Math.Round(Math.Clamp(-s / shore.DepthForDarkest, 0, 1) * 255);
                data[o + 3] = (byte)Math.Round(water * 255);
            }
        });
        return data;
    }

    private static double SmoothStep(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
