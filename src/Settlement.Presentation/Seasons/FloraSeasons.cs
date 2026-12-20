using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;

namespace Settlement.Presentation.Seasons;

/// <summary>
/// Where a plant is in its year: leaf (foliage on a tree or bush, 0 = bare; for other plants how
/// many of the species show), turn (autumn colour, drying, winter dulling), fresh (light new
/// growth) and bloom, each 0..1.
/// </summary>
public readonly record struct PlantSeason(double Leaf, double Turn, double Fresh, double Bloom);

/// <summary>Colours a species turns to over the year.</summary>
public sealed record SpeciesColours(Rgb TurnDark, Rgb TurnLight, Rgb TurnAlt, Rgb Fresh, Rgb Blossom);

/// <summary>
/// Phenology of the flora: a pure function of the species, the plant's own timing (from its
/// random bits) and the position in the year, so the same plant looks the same on every run and
/// after loading. Plants of a species are spread into <see cref="SeasonLook.Buckets"/> timing
/// groups across ± <see cref="SeasonLook.Spread"/> of the year: neighbouring trees do not turn
/// on the same day, and a few early ones show what is coming.
/// </summary>
public sealed class FloraSeasons
{
    private readonly FloraLook _flora;
    private readonly ClassCurves[] _curves;
    private readonly SpeciesColours[] _colours;

    public FloraSeasons(FloraLook flora, SeasonLook look)
    {
        _flora = flora;
        Look = look;
        _curves = new ClassCurves[flora.Species.Count];
        _colours = new SpeciesColours[flora.Species.Count];
        foreach (var sp in flora.Species)
        {
            var c = look.Curves(sp.Season);
            var o = sp.Seasons;
            _curves[sp.Index] = new ClassCurves(o.Leaf ?? c.Leaf, o.Turn ?? c.Turn, o.Fresh ?? c.Fresh, o.Bloom ?? c.Bloom);
            var k = look.Colours(sp.Season);
            var light = o.TurnLight ?? k.TurnLight;
            _colours[sp.Index] = new SpeciesColours(o.TurnDark ?? k.TurnDark, light, o.TurnAlt ?? light, o.FreshColour ?? k.Fresh,
                o.Blossom ?? Rgb.White);
        }
    }

    public SeasonLook Look { get; }
    public int Buckets => Look.Buckets;

    public SpeciesColours Colours(int species) => _colours[species];

    /// <summary>
    /// A plant's own timing group and threshold (0..1: the order in which plants of a species
    /// appear, and how deep a snow hides it), from its random bits.
    /// </summary>
    public static (int Bucket, double Threshold) Timing(uint bits, int buckets)
    {
        var h = (ulong)bits * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;
        h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
        h ^= h >> 31;
        return ((int)(h % (ulong)buckets), (h >> 40) / (double)(1UL << 24));
    }

    /// <summary>Shift of a timing group in the year (early groups negative).</summary>
    public double Offset(int bucket) => Buckets <= 1 ? 0 : ((bucket + 0.5) / Buckets - 0.5) * 2 * Look.Spread;

    public PlantSeason State(int species, int bucket, double year)
    {
        var c = _curves[species];
        var y = year - Offset(bucket);
        return new PlantSeason(c.Leaf.At(y), c.Turn.At(y), c.Fresh.At(y), c.Bloom.At(y));
    }

    public PlantSeason StateOf(FloraInstance p, double year) => State(p.Species, Timing(p.Bits, Buckets).Bucket, year);

    /// <summary>Whether a whole plant goes away under deep snow (low ground plants; not yard props).</summary>
    public bool HidesUnderSnow(int species) => _flora.Species[species] is { Layer: FloraLayer.Ground, Prop: false };

    /// <summary>
    /// Whether a plant is drawn at all: plants without a leafless drawing come and go with their
    /// leaf curve (flowers in spring, mushrooms in autumn), and low ones disappear under snow, the
    /// shortest first. The shader applies the same rule (flora.gdshader).
    /// </summary>
    public bool Shows(FloraInstance p, double year, double snow)
    {
        var sp = _flora.Species[p.Species];
        var (bucket, threshold) = Timing(p.Bits, Buckets);
        // As the GPU sees it: the leaf value goes there as a byte.
        if (!sp.HasBare && threshold >= Math.Round(Math.Clamp(State(p.Species, bucket, year).Leaf, 0, 1) * 255) / 255) return false;
        return !HidesUnderSnow(p.Species) || !SnowHides(threshold, snow);
    }

    /// <summary>Snow of this depth hides a low plant with this threshold (deeper snow hides more).</summary>
    public static bool SnowHides(double threshold, double snow) => threshold * 0.8 + 0.25 <= snow;

    /// <summary>
    /// States for the GPU: one RGBA8 texel per species (row) and timing group (column) — leaf,
    /// turn, fresh, bloom.
    /// </summary>
    public void Fill(double year, byte[] rgba)
    {
        for (var s = 0; s < _curves.Length; s++)
        for (var b = 0; b < Buckets; b++)
        {
            var st = State(s, b, year);
            var o = (s * Buckets + b) * 4;
            rgba[o] = Byte(st.Leaf);
            rgba[o + 1] = Byte(st.Turn);
            rgba[o + 2] = Byte(st.Fresh);
            rgba[o + 3] = Byte(st.Bloom);
        }
    }

    private static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
}
