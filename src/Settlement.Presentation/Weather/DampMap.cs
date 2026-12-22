using Settlement.Core.Defs;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Weather;

/// <summary>
/// Where fog gathers (stage R10e): a small square map of how much water and marsh lies around each
/// place, 0..255, blurred so the fog thickens towards a lake instead of stopping at its shore.
/// </summary>
public static class DampMap
{
    public const int Size = 64;

    public static byte[] Bake(TerrainMap map, DefDatabase defs)
    {
        var sum = new double[Size * Size];
        var count = new int[Size * Size];
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            var i = y * Size / map.Height * Size + x * Size / map.Width;
            var t = defs.Terrain(map.TerrainAt(x, y));
            sum[i] += t.Water || t.Id == "marsh" ? 1 : 0;
            count[i]++;
        }
        for (var i = 0; i < sum.Length; i++) if (count[i] > 0) sum[i] /= count[i];
        for (var pass = 0; pass < 2; pass++)
        {
            sum = Blur(sum, 1, 0);
            sum = Blur(sum, 0, 1);
        }
        return [.. sum.Select(v => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255))];
    }

    private static double[] Blur(double[] from, int dx, int dy)
    {
        var to = new double[from.Length];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            double v = 0;
            for (var k = -2; k <= 2; k++)
                v += from[Math.Clamp(y + k * dy, 0, Size - 1) * Size + Math.Clamp(x + k * dx, 0, Size - 1)];
            to[y * Size + x] = v / 5;
        }
        return to;
    }
}
