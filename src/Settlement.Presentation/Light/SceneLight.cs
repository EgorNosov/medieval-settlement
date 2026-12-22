using System.Text.Json;
using System.Text.Json.Serialization;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Light;

/// <summary>
/// The light over the scene at one moment (stage R8): the one source every light in the game is
/// drawn from. The world is multiplied by <see cref="Ambient"/> (season grade × time of day ×
/// weather); shaders read the rest — how strong the baked shadows and the sunny/shaded contrast of
/// walls are, how strongly windows, fires and torches glow, the sky around the diorama, the moon.
/// </summary>
public readonly record struct LightState(
    Rgb Ambient,
    double Sun,
    double Shadow,
    double Contrast,
    double Glow,
    Rgb Sky,
    double Stars,
    double Moon)
{
    /// <summary>Full daylight with no grade: the world as painted.</summary>
    public static readonly LightState Noon = new(Rgb.White, 1, 1, 1, 0, Rgb.White, 0, 0);
}

/// <summary>
/// What the weather does to the light (stage R10, Weather.WeatherLook): overcast dims and tints the
/// light, softens the shadows and flattens the contrast, hides the stars and the moon
/// (<paramref name="Cloud"/> 0..1); a flash of lightning brightens everything.
/// It is a factor of the same <see cref="SceneLight"/>, never a light of its own.
/// </summary>
public readonly record struct WeatherLight(double Dim, double ShadowFactor, double Flash, Rgb Tint, double Cloud = 0)
{
    public static readonly WeatherLight Clear = new(1, 1, 0, Rgb.White);
}

/// <summary>What gives light of its own (stage R8). Each is tied to something real in the game.</summary>
public enum LightKind
{
    /// <summary>Windows of a building with people inside or its hearth burning.</summary>
    Window,
    /// <summary>A burning building.</summary>
    Fire,
    /// <summary>A torch carried at night.</summary>
    Torch,
}

/// <summary>
/// How a kind of light looks: its colour, the radius of its pool on the ground (metres), strength,
/// flicker 0..1, and the share of those who could carry it who do (torches: not everybody).
/// </summary>
public readonly record struct LightSourceLook(Rgb Colour, double Radius, double Strength, double Flicker, double Share = 1);

/// <summary>A pool of light on the ground: where, how wide, its colour × strength, and its own flicker phase.</summary>
public readonly record struct LightPool(Settlement.Core.Geometry.Vec2 At, double Radius, Rgb Light, double Flicker, double Phase);

/// <summary>Smoke of a burning hearth (stage R8): its colour, and the warm glow at its foot by night.</summary>
public readonly record struct SmokeLook(Rgb Colour, Rgb Ember, double Height);

/// <summary>
/// The day's light (data/visuals/light.json; the simulation never reads it). Keyframes over the
/// height of the sun: −1 deep night, 0 sunrise or sunset, 1 noon. The sun's height comes from the
/// time of day and the season's sunrise and sunset (the simulation's calendar and climate), so the
/// light is a pure function of the moment: the same after loading, stopped on pause.
/// </summary>
public sealed class SceneLight
{
    public const string FileName = "light.json";
    /// <summary>Lowest brightness of the ambient light, whatever the setting: the world stays readable.</summary>
    public const double MinAmbient = 0.2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Key[] _keys;
    private readonly LightSourceLook[] _sources;

    private SceneLight(Key[] keys, LightSourceLook[] sources, SmokeLook smoke)
    {
        _keys = keys;
        _sources = sources;
        Smoke = smoke;
    }

    /// <summary>How each kind of light looks.</summary>
    public LightSourceLook Source(LightKind kind) => _sources[(int)kind];

    /// <summary>
    /// Whether this one (a person by id) carries a light of the kind: a fixed share of people, the
    /// same ones every night.
    /// </summary>
    public bool Carries(LightKind kind, ulong id) =>
        ((id + 0x51ED27UL) * 0xD6E8FEB86659FD93UL >> 40) / (double)(1UL << 24) < Source(kind).Share;

    /// <summary>Smoke of the hearths.</summary>
    public SmokeLook Smoke { get; }

    /// <summary>
    /// The pool a light leaves on the ground: <paramref name="amount"/> (0..1) scales its strength
    /// and, less, its size (a small fire lights a smaller ring); the phase comes from the source's
    /// id so neighbouring lights do not flicker together. Glow by night is applied by the shader.
    /// </summary>
    public LightPool Pool(LightKind kind, Settlement.Core.Geometry.Vec2 at, double amount, ulong id)
    {
        var look = Source(kind);
        amount = Math.Clamp(amount, 0, 1);
        var phase = (id * 0x9E3779B97F4A7C15UL >> 40) / (double)(1UL << 24);
        return new LightPool(at, look.Radius * (0.6 + 0.4 * amount), look.Colour * (look.Strength * amount), look.Flicker, phase);
    }

    /// <summary>One keyframe (all values eased between neighbouring keys).</summary>
    public readonly record struct Key(double Sun, Rgb Ambient, double Shadow, double Contrast, double Glow, Rgb Sky, double Stars, double Moon);

    public IReadOnlyList<Key> Keys => _keys;

    /// <summary>No light.json: the world is always lit as painted (no night).</summary>
    public static SceneLight Constant { get; } = new([new Key(0, Rgb.White, 1, 1, 0, Rgb.White, 0, 0)],
        [.. Enum.GetValues<LightKind>().Select(_ => new LightSourceLook(Rgb.White, 0, 0, 0))], new SmokeLook(new Rgb(0.6, 0.6, 0.6), Rgb.Black, 0));

    /// <summary>
    /// Height of the sun, −1..1, at a time of day (0..1, 0 = midnight): rises from 0 at sunrise to 1
    /// at the middle of the day and back to 0 at sunset; below 0 by night, −1 at its middle.
    /// </summary>
    public static double SunHeight(double dayPosition, double sunrise, double sunset)
    {
        var t = ((dayPosition % 1.0) + 1.0) % 1.0;
        var day = sunset - sunrise;
        if (t >= sunrise && t <= sunset) return Math.Sin(Math.PI * (t - sunrise) / day);
        var sinceSet = ((t - sunset) % 1.0 + 1.0) % 1.0;
        return -Math.Sin(Math.PI * sinceSet / (1 - day));
    }

    /// <summary>
    /// The light at a sun height. <paramref name="nightDarkness"/> is the player's setting (1 = as
    /// in the data): it scales how much darker than full day the ambient gets, so a darker or lighter
    /// night keeps its colour and the dawn and dusk (barely darker than day) change little; it never
    /// goes below <see cref="MinAmbient"/>. The season's grade and the weather multiply the result.
    /// </summary>
    public LightState At(double sunHeight, Rgb grade, double nightDarkness = 1, WeatherLight weather = default)
    {
        if (weather == default) weather = WeatherLight.Clear;
        var k = Sample(Math.Clamp(sunHeight, -1, 1));
        var ambient = k.Ambient;
        var luma = Math.Max(1e-6, ambient.Luma);
        var target = Math.Max(MinAmbient, 1 - (1 - luma) * Math.Clamp(nightDarkness, 0, 2));
        ambient = (ambient * (Math.Min(1, target) / luma)).Clamped();
        // Clouds take the sun away; by night there is little left to take, so the night stays readable.
        var day = Math.Clamp((sunHeight + 0.3) / 0.6, 0, 1);
        var dim = 1 - (1 - weather.Dim) * (0.35 + 0.65 * day);
        var lit = ambient * grade * weather.Tint * dim;
        if (weather.Dim < 1 && lit.Luma < MinAmbient) lit *= MinAmbient / Math.Max(1e-6, lit.Luma);
        ambient = (lit + Rgb.White * weather.Flash).Clamped();
        return new LightState(ambient, Math.Clamp(sunHeight, 0, 1) * weather.Dim, k.Shadow * weather.ShadowFactor,
            k.Contrast * (1 - 0.6 * weather.Cloud), k.Glow, (k.Sky * weather.Tint * weather.Dim + Rgb.White * (0.4 * weather.Flash)).Clamped(),
            k.Stars * (1 - weather.Cloud), k.Moon * (1 - weather.Cloud));
    }

    private Key Sample(double h)
    {
        if (h <= _keys[0].Sun) return _keys[0];
        if (h >= _keys[^1].Sun) return _keys[^1];
        var i = 0;
        while (_keys[i + 1].Sun < h) i++;
        var a = _keys[i];
        var b = _keys[i + 1];
        var t = (h - a.Sun) / (b.Sun - a.Sun);
        t = t * t * (3 - 2 * t);
        double L(double x, double y) => x + (y - x) * t;
        return new Key(h, a.Ambient.Lerp(b.Ambient, t), L(a.Shadow, b.Shadow), L(a.Contrast, b.Contrast), L(a.Glow, b.Glow),
            a.Sky.Lerp(b.Sky, t), L(a.Stars, b.Stars), L(a.Moon, b.Moon));
    }

    public static SceneLight Parse(string json)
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
        var keys = new List<Key>();
        foreach (var k in file.Keys ?? [])
        {
            var where = $"{FileName}: key at sun {k.Sun}";
            if (k.Sun is < -1 or > 1) errors.Add($"{where}: sun must be within -1..1");
            Rgb Colour(string? hex, string what)
            {
                if (Rgb.IsHex(hex)) return Rgb.Parse(hex!);
                errors.Add($"{where}: {what} needs a #rrggbb colour");
                return Rgb.White;
            }
            var ambient = Colour(k.Ambient, "ambient");
            if (ambient.Luma < MinAmbient) errors.Add($"{where}: ambient is darker than {MinAmbient} (the world would be unreadable)");
            foreach (var (name, v) in new[] { ("shadow", k.Shadow), ("contrast", k.Contrast), ("glow", k.Glow), ("stars", k.Stars), ("moon", k.Moon) })
                if (v is < 0 or > 1) errors.Add($"{where}: {name} must be within 0..1");
            keys.Add(new Key(k.Sun, ambient, k.Shadow, k.Contrast, k.Glow, Colour(k.Sky, "sky"), k.Stars, k.Moon));
        }
        if (keys.Count == 0) errors.Add($"{FileName}: at least one key is required");
        var sources = new LightSourceLook[Enum.GetValues<LightKind>().Length];
        foreach (var key in (file.Sources ?? []).Keys)
            if (!Enum.TryParse<LightKind>(key, true, out _)) errors.Add($"{FileName}: unknown light source '{key}'");
        foreach (var kind in Enum.GetValues<LightKind>())
        {
            var data = (file.Sources ?? []).FirstOrDefault(x => string.Equals(x.Key, kind.ToString(), StringComparison.OrdinalIgnoreCase)).Value;
            if (data is null) { errors.Add($"{FileName}: light source '{kind.ToString().ToLowerInvariant()}' is missing"); continue; }
            var where = $"{FileName}: light source '{kind.ToString().ToLowerInvariant()}'";
            if (!Rgb.IsHex(data.Colour)) errors.Add($"{where}: needs a #rrggbb colour");
            if (data.Radius is <= 0 or > 30) errors.Add($"{where}: radius must be within 0..30 metres");
            if (data.Strength is < 0 or > 4) errors.Add($"{where}: strength must be within 0..4");
            if (data.Flicker is < 0 or > 1) errors.Add($"{where}: flicker must be within 0..1");
            if (data.Share is < 0 or > 1) errors.Add($"{where}: share must be within 0..1");
            sources[(int)kind] = new LightSourceLook(Rgb.IsHex(data.Colour) ? Rgb.Parse(data.Colour!) : Rgb.White, data.Radius, data.Strength, data.Flicker, data.Share);
        }
        var smoke = new SmokeLook(new Rgb(0.6, 0.6, 0.6), Rgb.Black, 0);
        if (file.Smoke is { } sm)
        {
            if (!Rgb.IsHex(sm.Colour) || !Rgb.IsHex(sm.Ember)) errors.Add($"{FileName}: smoke needs #rrggbb colour and ember");
            if (sm.Height is < 0 or > 20) errors.Add($"{FileName}: smoke height must be within 0..20 metres");
            if (Rgb.IsHex(sm.Colour) && Rgb.IsHex(sm.Ember)) smoke = new SmokeLook(Rgb.Parse(sm.Colour!), Rgb.Parse(sm.Ember!), sm.Height);
        }
        else errors.Add($"{FileName}: smoke is missing");
        for (var i = 1; i < keys.Count; i++)
            if (keys[i].Sun <= keys[i - 1].Sun) errors.Add($"{FileName}: keys must go up by sun height");
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new SceneLight([.. keys], sources, smoke);
    }

    private sealed class FileData
    {
        public List<KeyData>? Keys { get; set; }
        public Dictionary<string, SourceData>? Sources { get; set; }
        public SmokeData? Smoke { get; set; }
    }

    private sealed class SourceData
    {
        public string? Colour { get; set; }
        public double Radius { get; set; }
        public double Strength { get; set; } = 1;
        public double Flicker { get; set; }
        public double Share { get; set; } = 1;
    }

    private sealed class SmokeData
    {
        public string? Colour { get; set; }
        public string? Ember { get; set; }
        public double Height { get; set; } = 4;
    }

    private sealed class KeyData
    {
        public double Sun { get; set; }
        public string? Ambient { get; set; }
        public double Shadow { get; set; } = 1;
        public double Contrast { get; set; } = 1;
        public double Glow { get; set; }
        public string? Sky { get; set; }
        public double Stars { get; set; }
        public double Moon { get; set; }
    }
}
