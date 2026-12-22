using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Light;
using Settlement.Simulation.Climate;

namespace Settlement.Presentation.Weather;

/// <summary>
/// What the weather shows at one moment (stage R10d): its light, how thick the rain and snow fall
/// (0..1), strikes of lightning per minute, and the wind (world direction it blows towards ×
/// strength 0..1), the shadows of single clouds and the fog (0..1).
/// </summary>
public readonly record struct WeatherScene(WeatherLight Light, double Rain, double Snow, double Lightning, Vec2 Wind, double Patches, double Fog);

/// <summary>How rain or snow looks: how many fall on a 1600 × 900 screen at full thickness, speed and size in pixels.</summary>
public readonly record struct FallLook(Rgb Colour, double Opacity, int Count, double Speed, double Size, double Slant)
{
    /// <summary>Which way it falls on the screen (y down, not normalised): the wind blows it sideways.</summary>
    public Vec2 Direction(Vec2 screenWind) => new(screenWind.X * Slant, 1);
}

/// <summary>A value in a calm and in the strongest wind.</summary>
public readonly record struct WindRange(double Calm, double Full)
{
    public double At(double wind) => Calm + (Full - Calm) * Math.Clamp(wind, 0, 1);
}

public readonly record struct LightningLook(Rgb Colour, double Flash, double MinGap, double BoltShare);

/// <summary>Clouds and fog: drift in metres per second, darkness of a cloud's shadow, thickness of the fog on the ground and over everything.</summary>
public readonly record struct AirLook(WindRange Drift, double Shadow, Rgb Fog, double Low, double High);

/// <summary>How much darker soaked ground is, and what colour its puddles are.</summary>
public readonly record struct WetLook(double Darken, Rgb Puddle);

/// <summary>
/// How the weather looks (data/visuals/weather.json). The weather itself (which, how strong, the
/// wind, a change under way) is the simulation's (<see cref="ClimateState"/>); this only turns it
/// into light, falling rain and snow, lightning and moving plants.
/// </summary>
public sealed class WeatherLook
{
    public const string FileName = "weather.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    private readonly record struct Kind(double Dim, Rgb Tint, double Shadow, double Cloud, double Rain, double Snow, double Lightning, double Patches, double Fog)
    {
        public static readonly Kind Clear = new(1, Rgb.White, 1, 0, 0, 0, 0, 0, 0);

        public Kind To(Kind o, double t) => new(L(Dim, o.Dim, t), Tint.Lerp(o.Tint, t), L(Shadow, o.Shadow, t), L(Cloud, o.Cloud, t),
            L(Rain, o.Rain, t), L(Snow, o.Snow, t), L(Lightning, o.Lightning, t),
            L(Patches, o.Patches, t), L(Fog, o.Fog, t));

        private static double L(double a, double b, double t) => a + (b - a) * t;
    }

    private readonly Kind[] _kinds;

    private WeatherLook(Kind[] kinds) => _kinds = kinds;

    public FallLook Rain { get; private init; }
    public FallLook Snow { get; private init; }
    public WindRange Sway { get; private init; } = new(1, 1);
    public WindRange Pace { get; private init; } = new(1, 1);
    public WindRange Lean { get; private init; }
    public WindRange Sails { get; private init; } = new(1, 1);
    public LightningLook Lightning { get; private init; }
    public AirLook Air { get; private init; }
    public WetLook Wet { get; private init; }

    /// <summary>No weather.json: every weather looks like a clear day.</summary>
    public static WeatherLook Empty(DefDatabase defs) => new([.. defs.Weather.Select(_ => Kind.Clear)]);

    /// <summary>What the weather shows now: each spell at its own strength, mixed during a change.</summary>
    public WeatherScene At(ClimateState climate)
    {
        var k = Of(climate.From).To(Of(climate.To), Math.Clamp(climate.Blend, 0, 1));
        return new WeatherScene(new WeatherLight(k.Dim, k.Shadow, 0, k.Tint, k.Cloud), k.Rain, k.Snow, k.Lightning, climate.WindVector, k.Patches, k.Fog);
    }

    private Kind Of(WeatherSpell spell) => Kind.Clear.To(_kinds[spell.Weather], Math.Clamp(spell.Intensity, 0, 1));

    /// <summary>
    /// The wind as the screen shows it: x to the right, y towards the viewer (down), length up to its
    /// strength. The two ground axes run diagonally on the screen.
    /// </summary>
    public static Vec2 OnScreen(Vec2 wind) => new Vec2(wind.X - wind.Y, wind.X + wind.Y) * Math.Sqrt(0.5);

    public static WeatherLook Parse(string json, DefDatabase defs)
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
        void Range(double v, double min, double max, string what)
        {
            if (!(v >= min && v <= max)) errors.Add($"{FileName}: {what} must be within {min}..{max}");
        }
        Rgb Colour(string? hex, string what)
        {
            if (Rgb.IsHex(hex)) return Rgb.Parse(hex!);
            errors.Add($"{FileName}: {what} needs a #rrggbb colour");
            return Rgb.White;
        }
        FallLook Fall(FallData? f, string what)
        {
            if (f is null) { errors.Add($"{FileName}: {what} is missing"); return default; }
            Range(f.Opacity, 0, 1, what + " opacity");
            Range(f.Count, 0, 5000, what + " count");
            Range(f.Speed, 1, 5000, what + " speed");
            Range(f.Size, 0.5, 100, what + " size");
            Range(f.Slant, 0, 20, what + " slant");
            return new FallLook(Colour(f.Colour, what), f.Opacity, f.Count, f.Speed, f.Size, f.Slant);
        }
        WindRange Wind(double[]? v, string what)
        {
            if (v is not { Length: 2 }) { errors.Add($"{FileName}: wind {what} needs [calm, strongest]"); return default; }
            foreach (var x in v) Range(x, 0, 5, "wind " + what);
            return new WindRange(v[0], v[1]);
        }

        var weather = file.Weather ?? [];
        foreach (var id in weather.Keys)
            if (defs.Weather.All(w => w.Id != id)) errors.Add($"{FileName}: unknown weather '{id}'");
        var kinds = new List<Kind>();
        foreach (var def in defs.Weather)
        {
            if (!weather.TryGetValue(def.Id, out var d)) { errors.Add($"{FileName}: weather '{def.Id}' is missing"); continue; }
            Range(d.Dim, 0.4, 1.2, $"'{def.Id}' dim");
            Range(d.Shadow, 0, 1, $"'{def.Id}' shadow");
            Range(d.Cloud, 0, 1, $"'{def.Id}' cloud");
            Range(d.Rain, 0, 1, $"'{def.Id}' rain");
            Range(d.Snow, 0, 1, $"'{def.Id}' snow");
            Range(d.Patches, 0, 1, $"'{def.Id}' patches");
            Range(d.Fog, 0, 1, $"'{def.Id}' fog");
            Range(d.Lightning, 0, 15, $"'{def.Id}' lightning");
            kinds.Add(new Kind(d.Dim, d.Tint is null ? Rgb.White : Colour(d.Tint, $"'{def.Id}' tint"), d.Shadow, d.Cloud, d.Rain, d.Snow, d.Lightning, d.Patches, d.Fog));
        }
        var l = file.Lightning ?? new LightningData();
        Range(l.Flash, 0, 1, "lightning flash");
        Range(l.MinGap, 1, 60, "lightning minGap"); // faster flashes can harm people with photosensitive epilepsy
        Range(l.BoltShare, 0, 1, "lightning boltShare");
        var air = file.Air ?? new AirData();
        Range(air.Shadow, 0, 0.8, "air shadow");
        Range(air.Low, 0, 1, "air low");
        Range(air.High, 0, 0.6, "air high"); // the world stays readable through it
        if (air.Drift is not { Length: 2 }) errors.Add($"{FileName}: air drift needs [calm, strongest]");
        else foreach (var x in air.Drift) Range(x, 0, 30, "air drift");
        var wet = file.Wet ?? new WetData();
        Range(wet.Darken, 0, 0.6, "wet darken");
        var look = new WeatherLook([.. kinds])
        {
            Rain = Fall(file.Rain, "rain"),
            Snow = Fall(file.Snow, "snow"),
            Sway = Wind(file.Wind?.Sway, "sway"),
            Pace = Wind(file.Wind?.Pace, "pace"),
            Lean = Wind(file.Wind?.Lean, "lean"),
            Sails = Wind(file.Wind?.Sails, "sails"),
            Air = new AirLook(air.Drift is { Length: 2 } ? new WindRange(air.Drift[0], air.Drift[1]) : default, air.Shadow, Colour(air.FogColour, "air fogColour"), air.Low, air.High),
            Wet = new WetLook(wet.Darken, Colour(wet.Puddle, "wet puddle")),
            Lightning = new LightningLook(Colour(l.Colour, "lightning"), l.Flash, l.MinGap, l.BoltShare),
        };
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return look;
    }

    private sealed class FileData
    {
        public Dictionary<string, KindData>? Weather { get; set; }
        public FallData? Rain { get; set; }
        public FallData? Snow { get; set; }
        public WindData? Wind { get; set; }
        public LightningData? Lightning { get; set; }
        public AirData? Air { get; set; }
        public WetData? Wet { get; set; }
    }

    private sealed class AirData
    {
        public double[]? Drift { get; set; }
        public double Shadow { get; set; }
        public string? FogColour { get; set; }
        public double Low { get; set; }
        public double High { get; set; }
    }

    private sealed class WetData
    {
        public double Darken { get; set; }
        public string? Puddle { get; set; }
    }

    private sealed class KindData
    {
        public double Dim { get; set; } = 1;
        public string? Tint { get; set; }
        public double Shadow { get; set; } = 1;
        public double Cloud { get; set; }
        public double Rain { get; set; }
        public double Snow { get; set; }
        public double Patches { get; set; }
        public double Fog { get; set; }
        public double Lightning { get; set; }
    }

    private sealed class FallData
    {
        public string? Colour { get; set; }
        public double Opacity { get; set; } = 1;
        public int Count { get; set; }
        public double Speed { get; set; }
        public double Size { get; set; }
        public double Slant { get; set; }
    }

    private sealed class WindData
    {
        public double[]? Sway { get; set; }
        public double[]? Pace { get; set; }
        public double[]? Lean { get; set; }
        public double[]? Sails { get; set; }
    }

    private sealed class LightningData
    {
        public string? Colour { get; set; }
        public double Flash { get; set; }
        public double MinGap { get; set; } = 3.5;
        public double BoltShare { get; set; }
    }
}
