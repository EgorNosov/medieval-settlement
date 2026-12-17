namespace Settlement.Core.Randomness;

/// <summary>Seeded 2D gradient (Perlin) noise with fractal Brownian motion.</summary>
public sealed class PerlinNoise
{
    private readonly int[] _perm = new int[512];

    public PerlinNoise(ulong seed)
    {
        var rng = new DeterministicRng(seed);
        var p = new int[256];
        for (var i = 0; i < 256; i++) p[i] = i;
        for (var i = 255; i > 0; i--)
        {
            var j = rng.NextInt(0, i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }
        for (var i = 0; i < 512; i++) _perm[i] = p[i & 255];
    }

    /// <summary>Single octave, roughly in [-1, 1].</summary>
    public double Sample(double x, double y)
    {
        var xi = (int)Math.Floor(x);
        var yi = (int)Math.Floor(y);
        var xf = x - xi;
        var yf = y - yi;
        xi &= 255;
        yi &= 255;

        var u = Fade(xf);
        var v = Fade(yf);

        var aa = _perm[_perm[xi] + yi];
        var ab = _perm[_perm[xi] + yi + 1];
        var ba = _perm[_perm[xi + 1] + yi];
        var bb = _perm[_perm[xi + 1] + yi + 1];

        var x1 = Lerp(Grad(aa, xf, yf), Grad(ba, xf - 1, yf), u);
        var x2 = Lerp(Grad(ab, xf, yf - 1), Grad(bb, xf - 1, yf - 1), u);
        return Lerp(x1, x2, v);
    }

    /// <summary>Fractal sum of octaves, normalised to roughly [0, 1].</summary>
    public double Fbm(double x, double y, int octaves, double persistence = 0.5, double lacunarity = 2.0)
    {
        double sum = 0, amp = 1, freq = 1, norm = 0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Sample(x * freq, y * freq) * amp;
            norm += amp;
            amp *= persistence;
            freq *= lacunarity;
        }
        var value = sum / norm; // ~[-1, 1], in practice ~[-0.7, 0.7]
        return Math.Clamp(value * 0.75 + 0.5, 0, 1);
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
    private static double Lerp(double a, double b, double t) => a + t * (b - a);

    private static double Grad(int hash, double x, double y) => (hash & 7) switch
    {
        0 => x + y,
        1 => -x + y,
        2 => x - y,
        3 => -x - y,
        4 => x,
        5 => -x,
        6 => y,
        _ => -y,
    };
}
