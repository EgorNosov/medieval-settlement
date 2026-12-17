using Settlement.Core.Randomness;

namespace Settlement.Tests.Core;

public class RandomnessTests
{
    private const ulong PinnedFirst = 13720838825685603483UL;
    private const ulong PinnedSecond = 2398916695208396998UL;

    [Fact]
    public void SameSeedGivesSameSequence()
    {
        var a = new DeterministicRng(42);
        var b = new DeterministicRng(42);
        for (var i = 0; i < 1000; i++) Assert.Equal(a.NextULong(), b.NextULong());
    }

    [Fact]
    public void SequenceIsStableAcrossVersions()
    {
        // Pinned value: if this changes, every saved world would regenerate differently.
        var rng = new DeterministicRng(12345);
        Assert.Equal(PinnedFirst, rng.NextULong());
        Assert.Equal(PinnedSecond, rng.NextULong());
    }

    [Fact]
    public void DifferentSeedsDiffer()
    {
        Assert.NotEqual(new DeterministicRng(1).NextULong(), new DeterministicRng(2).NextULong());
    }

    [Fact]
    public void NextIntStaysInRange()
    {
        var rng = new DeterministicRng(7);
        var seen = new HashSet<int>();
        for (var i = 0; i < 10_000; i++)
        {
            var v = rng.NextInt(-3, 4);
            Assert.InRange(v, -3, 3);
            seen.Add(v);
        }
        Assert.Equal(7, seen.Count);
    }

    [Fact]
    public void NextDoubleInUnitInterval()
    {
        var rng = new DeterministicRng(9);
        for (var i = 0; i < 10_000; i++) Assert.InRange(rng.NextDouble(), 0.0, 0.9999999999);
    }

    [Fact]
    public void NoiseIsDeterministicAndBounded()
    {
        var a = new PerlinNoise(5);
        var b = new PerlinNoise(5);
        var min = 1.0;
        var max = 0.0;
        for (var y = 0; y < 50; y++)
        for (var x = 0; x < 50; x++)
        {
            var v = a.Fbm(x * 0.05, y * 0.05, 5);
            Assert.Equal(v, b.Fbm(x * 0.05, y * 0.05, 5));
            Assert.InRange(v, 0.0, 1.0);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        Assert.True(max - min > 0.2, "noise should vary across the field");
    }
}
