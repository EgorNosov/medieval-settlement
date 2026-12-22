using Settlement.Core.Geometry;

namespace Settlement.Presentation.Weather;

/// <summary>
/// The shape and timing of lightning (stage R10d), from hashes of the strike's number: no random
/// generator, and nothing of it is known to the simulation (whose own strikes set buildings on fire).
/// </summary>
public static class LightningShape
{
    /// <summary>Seconds a strike's light lasts.</summary>
    public const double Duration = 0.55;

    /// <summary>
    /// Brightness 0..1 of a strike at its age in seconds: up at once, down, a second weaker
    /// flicker, gone. Zero before and after.
    /// </summary>
    public static double Flash(double age)
    {
        if (age < 0 || age >= Duration) return 0;
        var first = Math.Min(age / 0.03, 1) * Math.Exp(-age / 0.09);
        var second = age < 0.17 ? 0 : 0.5 * Math.Min((age - 0.17) / 0.03, 1) * Math.Exp(-(age - 0.17) / 0.1);
        return Math.Min(1, first / 0.72 + second) * (1 - Math.Clamp((age - 0.4) / (Duration - 0.4), 0, 1));
    }

    /// <summary>Seconds from strike number <paramref name="n"/> to the next at this many strikes per minute on average, never under the gap.</summary>
    public static double Gap(ulong seed, int n, double perMinute, double minGap)
    {
        if (perMinute <= 0) return double.PositiveInfinity;
        var spare = Math.Max(0, 60 / perMinute - minGap);
        return minGap + spare * Math.Min(4, -Math.Log(1 - 0.999 * Hash(seed, n, 1)));
    }

    /// <summary>
    /// How much of the wait for strike number <paramref name="n"/> goes by in this time at the storm's
    /// strength now (1 = all of it). Added up frame by frame, so that a storm coming in slowly does not
    /// keep the long wait of its weak beginning.
    /// </summary>
    public static double Share(ulong seed, int n, double perMinute, double minGap, double passed) =>
        perMinute <= 0 ? 0 : passed / Gap(seed, n, perMinute, minGap);

    /// <summary>A number 0..1 for a strike, one per salt.</summary>
    public static double Hash(ulong seed, int n, int salt)
    {
        var x = seed ^ ((ulong)(uint)n * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)salt * 0xD6E8FEB86659FD93UL);
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (x >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>
    /// The bolt as polylines on the screen, relative to where it strikes (0, 0), y down: the first is
    /// the stem from the top (<paramref name="height"/> above) to the ground, the others its branches.
    /// </summary>
    public static List<Vec2[]> Bolt(ulong seed, int n, double height)
    {
        const int steps = 30;
        var stem = new Vec2[steps + 1];
        var lean = (Hash(seed, n, 10) - 0.5) * 0.5 * height;
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps; // 0 = top, 1 = ground
            var jag = i is 0 or steps ? 0 : (Hash(seed, n, 200 + i) - 0.5) * height * 0.05;
            stem[i] = new Vec2(lean * (1 - t) + jag, -height * (1 - t));
        }
        var lines = new List<Vec2[]> { stem };
        for (var b = 0; b < 3; b++)
        {
            var from = 6 + (int)(Hash(seed, n, 50 + b) * 16);
            var side = Hash(seed, n, 60 + b) < 0.5 ? -1 : 1;
            var branch = new Vec2[5];
            branch[0] = stem[from];
            for (var i = 1; i < branch.Length; i++)
                branch[i] = branch[i - 1] + new Vec2(side * height * (0.02 + 0.04 * Hash(seed, n, 70 + b * 8 + i)), height * (0.02 + 0.035 * Hash(seed, n, 100 + b * 8 + i)));
            lines.Add(branch);
        }
        return lines;
    }
}
