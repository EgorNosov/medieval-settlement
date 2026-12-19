namespace Settlement.Presentation.Noise;

/// <summary>
/// Stateless integer hash of lattice points: the same point and seed always give the same value,
/// whatever order or region is evaluated (partial re-bakes match the full bake exactly).
/// </summary>
public static class LatticeHash
{
    public static ulong Hash(long x, long y, ulong seed)
    {
        var z = seed ^ ((ulong)x * 0x9E3779B97F4A7C15UL) ^ ((ulong)y * 0xC2B2AE3D27D4EB4FUL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform value in [0, 1).</summary>
    public static double Unit(long x, long y, ulong seed) => (Hash(x, y, seed) >> 11) * (1.0 / (1UL << 53));
}
