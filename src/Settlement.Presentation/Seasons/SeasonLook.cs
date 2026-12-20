using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;

namespace Settlement.Presentation.Seasons;

/// <summary>Curves of one season class over the year (see <see cref="SpeciesSeasons"/>).</summary>
public sealed record ClassCurves(SeasonCurve Leaf, SeasonCurve Turn, SeasonCurve Fresh, SeasonCurve Bloom);

/// <summary>Default colours of one season class: turn dark → light, the fresh tint.</summary>
public sealed record ClassColours(Rgb TurnDark, Rgb TurnLight, Rgb Fresh);

/// <summary>
/// The seasons on the ground: curves of the grass on it (turn: drying to straw; fresh: spring
/// green), fallen leaves under deciduous crowns (litter) and the wet thaw of spring, with their
/// colours; how much of the full turn the ground takes (it stays greener than the grass tufts).
/// </summary>
public sealed record GroundSeasons(SeasonCurve Turn, SeasonCurve Fresh, SeasonCurve Litter, SeasonCurve Wet,
    Rgb TurnDark, Rgb TurnLight, Rgb FreshColour, Rgb LitterDark, Rgb LitterLight, double TurnShare)
{
    public GroundState At(double year) => new(Turn.At(year) * TurnShare, Fresh.At(year), Litter.At(year), Wet.At(year));
}

/// <summary>The ground at one point of the year (0..1 each).</summary>
/// <summary>
/// Ice on the water: a spot freezes once the climate's ice cover passes its depth (0 shallow ..
/// 1 deepest) times <paramref name="Deep"/> plus its current (0 still .. 1 fast) times
/// <paramref name="Current"/>, so shallows and marsh freeze first and the middle of a river last
/// or never. The shaders use the same rule (<see cref="Frozen"/>).
/// </summary>
public sealed record IceLook(Rgb Colour, double Deep, double Current)
{
    /// <summary>How frozen a spot is, 0..1 (as the ground and water shaders draw it, without their noise).</summary>
    public double Frozen(double ice, double depth, double current)
    {
        var x = Math.Clamp((ice * 1.15 - depth * Deep - current * Current - 0.05) / 0.08, 0, 1);
        return x * x * (3 - 2 * x);
    }
}

public readonly record struct GroundState(double Turn, double Fresh, double Litter, double Wet);

/// <summary>
/// How the seasons look (data/visuals/seasons.json; the simulation never reads it): the yearly
/// curves of each plant class, their colours, how far plants of a species are apart in timing,
/// the snow, and a weak overall grade per season. The seasons are drawn by what changes on the
/// land — leaves, grass, snow, ice — not by tinting the whole map: the grade may only shift a
/// colour a little (<see cref="MinGrade"/>).
/// </summary>
public sealed class SeasonLook
{
    public const string FileName = "seasons.json";
    /// <summary>Lowest channel of a season grade: a grade is a hint of colour, never the season itself.</summary>
    public const double MinGrade = 0.9;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ClassCurves[] _curves;
    private readonly ClassColours[] _colours;

    private SeasonLook(ClassCurves[] curves, ClassColours[] colours, double spread, int buckets, Rgb snow, Rgb snowShade,
        Rgb[] grades, double bareSway, GroundSeasons ground, IceLook ice, SeasonCurve cold)
    {
        Ground = ground;
        Cold = cold;
        Ice = ice;
        _curves = curves;
        _colours = colours;
        Spread = spread;
        Buckets = buckets;
        Snow = snow;
        SnowShade = snowShade;
        Grades = grades;
        BareSway = bareSway;
    }

    /// <summary>Plants of a species are spread over ± this share of the year in timing (each plant keeps its own).</summary>
    public double Spread { get; }
    /// <summary>Timing groups per species (the GPU table holds one state per species and group).</summary>
    public int Buckets { get; }
    public Rgb Snow { get; }
    /// <summary>Snow in shade (under crowns, on the far side).</summary>
    public Rgb SnowShade { get; }
    /// <summary>Overall grade per season index (each channel ≥ <see cref="MinGrade"/>).</summary>
    public IReadOnlyList<Rgb> Grades { get; }
    /// <summary>How dark a leafless tree's shadow is compared with a leafy one's (branches and trunk).</summary>
    public double BareShadow { get; private init; } = 0.3;

    /// <summary>Weight of the leafy trees' baked shadow now: the deciduous crowns' leaf, down to <see cref="BareShadow"/>.</summary>
    public double LeafyShadow(double year) => BareShadow + (1 - BareShadow) * Math.Clamp(Curves(SeasonClass.Deciduous).Leaf.At(year), 0, 1);

    /// <summary>How much a leafless tree sways compared with a leafy one.</summary>
    public double BareSway { get; }
    /// <summary>The seasons on the ground.</summary>
    public GroundSeasons Ground { get; }
    /// <summary>How cold the season feels, 0..1 (people's winter clothes; the snow counts too where deeper).</summary>
    public SeasonCurve Cold { get; }
    /// <summary>How water freezes over (by depth and current) and what the ice looks like.</summary>
    public IceLook Ice { get; }

    public ClassCurves Curves(SeasonClass c) => _curves[(int)c];
    public ClassColours Colours(SeasonClass c) => _colours[(int)c];

    /// <summary>Built-in look: plants never change, no grade (no seasons.json).</summary>
    public static SeasonLook Empty(DefDatabase defs) => Parse("{}", defs);

    public static SeasonLook Parse(string json, DefDatabase defs)
    {
        FileData file;
        try
        {
            file = JsonSerializer.Deserialize<FileData>(json, JsonOptions) ?? new FileData();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var errors = new List<string>();
        var classes = Enum.GetValues<SeasonClass>();
        var curves = new ClassCurves[classes.Length];
        var colours = new ClassColours[classes.Length];
        foreach (var key in (file.Classes ?? []).Keys)
            if (!Enum.TryParse<SeasonClass>(key, true, out _)) errors.Add($"{FileName}: unknown season class '{key}'");
        foreach (var c in classes)
        {
            var name = c.ToString().ToLowerInvariant();
            var data = (file.Classes ?? []).FirstOrDefault(k => string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
            SeasonCurve Curve(JsonElement? e, double fallback, string what) =>
                e is { } v ? SeasonCurve.Parse(v, defs, $"{FileName}: class '{name}' {what}", errors) : SeasonCurve.Constant(fallback);
            curves[(int)c] = new ClassCurves(Curve(data?.Leaf, 1, "leaf"), Curve(data?.Turn, 0, "turn"), Curve(data?.Fresh, 0, "fresh"), Curve(data?.Bloom, 0, "bloom"));
            Rgb dark = new(0.35, 0.22, 0.1), light = new(0.8, 0.55, 0.2), fresh = new(0.72, 0.85, 0.42);
            if (data?.Autumn is { } a)
            {
                if (a.Length == 2)
                {
                    dark = Colour(a[0], $"class '{name}'", errors);
                    light = Colour(a[1], $"class '{name}'", errors);
                }
                else errors.Add($"{FileName}: class '{name}' autumn needs two colours: dark, light");
            }
            if (data?.FreshColour is { } f) fresh = Colour(f, $"class '{name}'", errors);
            colours[(int)c] = new ClassColours(dark, light, fresh);
        }

        var spread = file.Spread ?? 0;
        if (spread is < 0 or > 0.1) errors.Add($"{FileName}: spread must be 0..0.1 of the year");
        var buckets = file.Buckets ?? 8;
        if (buckets is < 1 or > 32) errors.Add($"{FileName}: buckets must be 1..32");

        var grades = new Rgb[defs.Seasons.Count];
        for (var i = 0; i < grades.Length; i++)
        {
            grades[i] = Rgb.White;
            if (file.Grade?.GetValueOrDefault(defs.Seasons[i].Id) is { } g)
            {
                grades[i] = Colour(g, $"grade '{defs.Seasons[i].Id}'", errors);
                if (Math.Min(grades[i].R, Math.Min(grades[i].G, grades[i].B)) < MinGrade - 1e-9)
                    errors.Add($"{FileName}: grade '{defs.Seasons[i].Id}' is too strong ({g}): every channel must be ≥ {MinGrade} — " +
                               "seasons are drawn by the plants, ground and snow, not by a tint over the map");
            }
        }
        foreach (var id in (file.Grade ?? []).Keys)
            if (defs.Seasons.All(s => s.Id != id)) errors.Add($"{FileName}: grade names unknown season '{id}'");

        var snow = file.Snow?.Colour is { } sc ? Colour(sc, "snow", errors) : new Rgb(0.93, 0.95, 0.98);
        var shade = file.Snow?.Shade is { } sh ? Colour(sh, "snow", errors) : new Rgb(0.72, 0.78, 0.86);
        var bareSway = file.BareSway ?? 0.5;
        if (bareSway is < 0 or > 1) errors.Add($"{FileName}: bareSway must be 0..1");

        var gd = file.Ground;
        SeasonCurve GroundCurve(JsonElement? e, string what) =>
            e is { } v ? SeasonCurve.Parse(v, defs, $"{FileName}: ground {what}", errors) : SeasonCurve.Constant(0);
        (Rgb, Rgb) Pair(string[]? a, string what, Rgb d, Rgb l)
        {
            if (a is null) return (d, l);
            if (a.Length == 2) return (Colour(a[0], "ground " + what, errors), Colour(a[1], "ground " + what, errors));
            errors.Add($"{FileName}: ground {what} needs two colours: dark, light");
            return (d, l);
        }
        var (gtd, gtl) = Pair(gd?.Autumn, "autumn", new Rgb(0.36, 0.33, 0.2), new Rgb(0.71, 0.64, 0.42));
        var (gld, gll) = Pair(gd?.Litter, "litter", new Rgb(0.43, 0.21, 0.08), new Rgb(0.77, 0.47, 0.16));
        var turnShare = gd?.TurnShare ?? 0.6;
        if (turnShare is < 0 or > 1) errors.Add($"{FileName}: ground turnShare must be 0..1");
        var ground = new GroundSeasons(GroundCurve(gd?.Turn, "turn"), GroundCurve(gd?.Fresh, "fresh"), GroundCurve(gd?.LitterCurve, "litterCurve"),
            GroundCurve(gd?.Wet, "wet"), gtd, gtl, gd?.FreshColour is { } gf ? Colour(gf, "ground", errors) : new Rgb(0.5, 0.75, 0.27),
            gld, gll, turnShare);

        var ice = new IceLook(
            file.Ice?.Colour is { } ic ? Colour(ic, "ice", errors) : new Rgb(0.7, 0.82, 0.88),
            file.Ice?.Deep ?? 0.85, file.Ice?.Current ?? 0.7);
        if (ice.Deep is < 0 or > 2) errors.Add($"{FileName}: ice deep must be 0..2");
        if (ice.Current is < 0 or > 2) errors.Add($"{FileName}: ice current must be 0..2");

        var bareShadow = file.BareShadow ?? 0.3;
        if (bareShadow is < 0 or > 1) errors.Add($"{FileName}: bareShadow must be 0..1");
        var coldCurve = file.Cold is { } cd ? SeasonCurve.Parse(cd, defs, $"{FileName}: cold", errors) : SeasonCurve.Constant(0);
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new SeasonLook(curves, colours, spread, buckets, snow, shade, grades, bareSway, ground, ice, coldCurve) { BareShadow = bareShadow };
    }

    private static Rgb Colour(string hex, string what, List<string> errors)
    {
        if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
        errors.Add($"{FileName}: {what} has a colour that is not #rrggbb ('{hex}')");
        return Rgb.Black;
    }

    private sealed class FileData
    {
        public double? Spread { get; set; }
        public int? Buckets { get; set; }
        public Dictionary<string, ClassData>? Classes { get; set; }
        public Dictionary<string, string>? Grade { get; set; }
        public SnowData? Snow { get; set; }
        public double? BareSway { get; set; }
        public GroundData? Ground { get; set; }
        public IceData? Ice { get; set; }
        public JsonElement? Cold { get; set; }
        public double? BareShadow { get; set; }
    }

    private sealed class IceData
    {
        public string? Colour { get; set; }
        public double? Deep { get; set; }
        public double? Current { get; set; }
    }

    private sealed class GroundData
    {
        public JsonElement? Turn { get; set; }
        public JsonElement? Fresh { get; set; }
        public JsonElement? LitterCurve { get; set; }
        public JsonElement? Wet { get; set; }
        public string[]? Autumn { get; set; }
        public string? FreshColour { get; set; }
        public string[]? Litter { get; set; }
        public double? TurnShare { get; set; }
    }

    private sealed class ClassData
    {
        public JsonElement? Leaf { get; set; }
        public JsonElement? Turn { get; set; }
        public JsonElement? Fresh { get; set; }
        public JsonElement? Bloom { get; set; }
        public string[]? Autumn { get; set; }
        public string? FreshColour { get; set; }
    }

    private sealed class SnowData
    {
        public string? Colour { get; set; }
        public string? Shade { get; set; }
    }
}
