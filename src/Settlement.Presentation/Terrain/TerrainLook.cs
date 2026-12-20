using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Terrain;

/// <summary>Noise octave settings: frequency per metre and strength.</summary>
public sealed record NoiseLayer(double Scale, double Amount);

/// <summary>Small marks scattered over a material (flowers, pebbles), on a world grid of <see cref="Size"/> metres.</summary>
public sealed record Speckle(Rgb Color, double Density, double Size, double Strength);

/// <summary>Standing water in patches (marsh puddles): noise frequency per metre and share of the ground covered.</summary>
public sealed record Puddles(Rgb Color, double Scale, double Cover);

/// <summary>Snow cap on high ground: elevation 0..1 above which the colour turns to snow.</summary>
public sealed record SnowCap(double Above, double Softness, Rgb Color);

/// <summary>
/// How one terrain type is painted: a dark–base–light ramp walked by large patches and fine grain,
/// optional contour bands (cliffs), speckles and snow.
/// </summary>
public sealed record TerrainMaterial(
    Rgb Dark,
    Rgb Base,
    Rgb Light,
    NoiseLayer Patch,
    NoiseLayer Grain,
    NoiseLayer? Strata,
    IReadOnlyList<Speckle> Speckles,
    SnowCap? Snow,
    Puddles? Puddles = null)
{
    /// <summary>Colour at ramp position 0 (dark) .. 0.5 (base) .. 1 (light).</summary>
    public Rgb Ramp(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x < 0.5 ? Dark.Lerp(Base, x * 2) : Base.Lerp(Light, (x - 0.5) * 2);
    }

    /// <summary>A plain material made from one colour (terrains without their own look).</summary>
    public static TerrainMaterial FromColour(Rgb c) =>
        new(c * 0.85, c, (c * 1.12).Clamped(), new NoiseLayer(0.04, 0.25), new NoiseLayer(1.2, 0.08), null, [], null);
}

/// <summary>Where water meets land: soft edge, wet ground, foam and how fast water darkens with depth.</summary>
public sealed record ShoreLook(
    double Softness,
    double WetWidth,
    double WetDarken,
    Rgb FoamColor,
    double FoamWidth,
    double FoamStrength,
    double DepthForDarkest);

/// <summary>
/// Visual description of the ground (data/visuals/terrain.json). The simulation never reads it:
/// it only changes how the same cells look.
/// </summary>
public sealed class TerrainLook
{
    public const string FileName = "terrain.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private TerrainLook(int texelsPerCell, NoiseLayer warp, NoiseLayer edgeNoise, double blendSharpness,
        double reliefHeight, double reliefStrength, ShoreLook shore, TerrainMaterial[] materials, DioramaLook diorama)
    {
        Diorama = diorama;
        TexelsPerCell = texelsPerCell;
        Warp = warp;
        EdgeNoise = edgeNoise;
        BlendSharpness = blendSharpness;
        ReliefHeight = reliefHeight;
        ReliefStrength = reliefStrength;
        Shore = shore;
        Materials = materials;
    }

    /// <summary>Texture texels along one side of an internal cell.</summary>
    public int TexelsPerCell { get; }
    /// <summary>Domain warp that bends every border between cells.</summary>
    public NoiseLayer Warp { get; }
    /// <summary>Extra noise on each terrain's share, so borders fray instead of following the warp alone.</summary>
    public NoiseLayer EdgeNoise { get; }
    /// <summary>Exponent on blend weights: 1 = wide soft transitions, higher = narrower ones.</summary>
    public double BlendSharpness { get; }
    /// <summary>Metres of height for map elevation 1 when shading slopes.</summary>
    public double ReliefHeight { get; }
    /// <summary>0 = no slope shading, 1 = full sun shading of slopes.</summary>
    public double ReliefStrength { get; }
    public ShoreLook Shore { get; }
    /// <summary>The cut-away earth along the near map edges.</summary>
    public DioramaLook Diorama { get; }
    /// <summary>Material per terrain index (same order as the terrain defs).</summary>
    public IReadOnlyList<TerrainMaterial> Materials { get; }

    /// <summary>Look made only from the terrain colours in the defs (no terrain.json).</summary>
    public static TerrainLook FromDefs(DefDatabase defs) => Parse("{}", defs);

    public static TerrainLook Parse(string json, DefDatabase defs)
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

        var tpc = file.TexelsPerCell ?? 4;
        if (tpc is < 1 or > 16) errors.Add($"{FileName}: texelsPerCell must be 1..16");
        var warp = Layer(file.Warp, new NoiseLayer(0.06, 1.4), "warp", errors);
        var edge = Layer(file.EdgeNoise, new NoiseLayer(0.4, 0.25), "edgeNoise", errors);
        var sharpness = file.BlendSharpness ?? 2.5;
        if (sharpness < 1) errors.Add($"{FileName}: blendSharpness must be at least 1");
        var relief = file.Relief ?? new ReliefData();
        var reliefHeight = relief.HeightRange ?? 36;
        var reliefStrength = relief.Strength ?? 1;
        if (reliefHeight < 0 || reliefStrength < 0) errors.Add($"{FileName}: relief values must not be negative");

        var s = file.Shore ?? new ShoreData();
        var shore = new ShoreLook(
            s.Softness ?? 0.35, s.WetWidth ?? 2.5, s.WetDarken ?? 0.2,
            Colour(s.FoamColor ?? "#dfe9e4", "shore.foamColor", errors),
            s.FoamWidth ?? 0.7, s.FoamStrength ?? 0.5, s.DepthForDarkest ?? 8);
        if (shore.Softness <= 0 || shore.WetWidth < 0 || shore.FoamWidth < 0 || shore.DepthForDarkest <= 0
            || shore.WetDarken is < 0 or > 1 || shore.FoamStrength is < 0 or > 1)
            errors.Add($"{FileName}: shore values out of range");

        var known = defs.Terrains.Select(t => t.Id).ToHashSet();
        foreach (var id in (file.Materials ?? []).Keys.Order(StringComparer.Ordinal))
            if (!known.Contains(id)) errors.Add($"{FileName}: unknown terrain '{id}'");

        var materials = new TerrainMaterial[defs.Terrains.Count];
        for (var i = 0; i < materials.Length; i++)
        {
            var def = defs.Terrains[i];
            var fallback = TerrainMaterial.FromColour(Rgb.IsHex(def.Color) ? Rgb.Parse(def.Color) : new Rgb(0.5, 0.5, 0.5));
            materials[i] = file.Materials?.GetValueOrDefault(def.Id) is { } m ? Material(def.Id, m, fallback, errors) : fallback;
        }

        var diorama = ParseDiorama(file.Diorama, errors);
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new TerrainLook(tpc, warp, edge, sharpness, reliefHeight, reliefStrength, shore, materials, diorama);
    }

    private static DioramaLook ParseDiorama(DioramaData? d, List<string> errors)
    {
        var def = DioramaLook.Default;
        if (d is null) return def;
        var layers = d.Layers is null
            ? def.Layers
            : d.Layers.Select(l => new SoilLayer(Colour(l.Color ?? "", "diorama layer", errors), l.Thickness ?? 1)).ToList();
        var look = new DioramaLook(
            d.Depth ?? def.Depth, d.Step ?? def.Step, d.Wobble ?? def.Wobble, d.WobbleScale ?? def.WobbleScale,
            d.Turf ?? def.Turf, d.WaterDepth ?? def.WaterDepth, layers,
            d.Background is null ? def.Background : Colour(d.Background, "diorama.background", errors),
            d.Shadow is null ? def.Shadow : Colour(d.Shadow, "diorama.shadow", errors));
        if (look.Depth <= 0 || look.Step <= 0 || look.Wobble < 0 || look.WobbleScale <= 0 || look.Turf < 0 || look.WaterDepth < 0
            || layers.Count == 0 || layers.Any(l => l.Thickness <= 0))
            errors.Add($"{FileName}: diorama values out of range");
        return look;
    }

    private static TerrainMaterial Material(string id, MaterialData m, TerrainMaterial fallback, List<string> errors)
    {
        Rgb dark = fallback.Dark, mid = fallback.Base, light = fallback.Light;
        if (m.Colors is { } colours)
        {
            if (colours.Length != 3) errors.Add($"{FileName}: '{id}' needs three colours: dark, base, light");
            else
            {
                dark = Colour(colours[0], id, errors);
                mid = Colour(colours[1], id, errors);
                light = Colour(colours[2], id, errors);
            }
        }
        var speckles = new List<Speckle>();
        foreach (var sp in m.Speckles ?? [])
        {
            var speckle = new Speckle(Colour(sp.Color ?? "", id + " speckle", errors), sp.Density ?? 0.01, sp.Size ?? 0.5, sp.Strength ?? 0.8);
            if (speckle.Density is < 0 or > 1 || speckle.Size <= 0 || speckle.Strength is < 0 or > 1)
                errors.Add($"{FileName}: '{id}' speckle values out of range");
            speckles.Add(speckle);
        }
        SnowCap? snow = null;
        if (m.Snow is { } sn)
        {
            snow = new SnowCap(sn.Above ?? 0.85, sn.Softness ?? 0.03, Colour(sn.Color ?? "#eef1f3", id + " snow", errors));
            if (snow.Softness <= 0) errors.Add($"{FileName}: '{id}' snow softness must be positive");
        }
        Puddles? puddles = null;
        if (m.Puddles is { } pd)
        {
            puddles = new Puddles(Colour(pd.Color ?? "#4f6f6a", id + " puddles", errors), pd.Scale ?? 0.12, pd.Cover ?? 0.25);
            if (puddles.Scale <= 0 || puddles.Cover is < 0 or > 1) errors.Add($"{FileName}: '{id}' puddles need a positive scale and cover 0..1");
        }
        return new TerrainMaterial(dark, mid, light,
            Layer(m.Patch, fallback.Patch, id + ".patch", errors),
            Layer(m.Grain, fallback.Grain, id + ".grain", errors),
            m.Strata is null ? null : Layer(m.Strata, fallback.Patch, id + ".strata", errors),
            speckles, snow, puddles);
    }

    private static NoiseLayer Layer(LayerData? data, NoiseLayer fallback, string what, List<string> errors)
    {
        var layer = new NoiseLayer(data?.Scale ?? fallback.Scale, data?.Amount ?? fallback.Amount);
        if (layer.Scale <= 0 || layer.Amount < 0) errors.Add($"{FileName}: {what} needs a positive scale and a non-negative amount");
        return layer;
    }

    private static Rgb Colour(string hex, string what, List<string> errors)
    {
        if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
        errors.Add($"{FileName}: {what} has a colour that is not #rrggbb ('{hex}')");
        return Rgb.Black;
    }

    private sealed class FileData
    {
        public int? TexelsPerCell { get; set; }
        public LayerData? Warp { get; set; }
        public LayerData? EdgeNoise { get; set; }
        public double? BlendSharpness { get; set; }
        public ReliefData? Relief { get; set; }
        public ShoreData? Shore { get; set; }
        public Dictionary<string, MaterialData>? Materials { get; set; }
        public DioramaData? Diorama { get; set; }
    }

    private sealed class DioramaData
    {
        public double? Depth { get; set; }
        public double? Step { get; set; }
        public double? Wobble { get; set; }
        public double? WobbleScale { get; set; }
        public double? Turf { get; set; }
        public double? WaterDepth { get; set; }
        public LayerColourData[]? Layers { get; set; }
        public string? Background { get; set; }
        public string? Shadow { get; set; }
    }

    private sealed class LayerColourData
    {
        public string? Color { get; set; }
        public double? Thickness { get; set; }
    }

    private sealed class LayerData
    {
        public double? Scale { get; set; }
        public double? Amount { get; set; }
    }

    private sealed class ReliefData
    {
        public double? HeightRange { get; set; }
        public double? Strength { get; set; }
    }

    private sealed class ShoreData
    {
        public double? Softness { get; set; }
        public double? WetWidth { get; set; }
        public double? WetDarken { get; set; }
        public string? FoamColor { get; set; }
        public double? FoamWidth { get; set; }
        public double? FoamStrength { get; set; }
        public double? DepthForDarkest { get; set; }
    }

    private sealed class MaterialData
    {
        public string[]? Colors { get; set; }
        public LayerData? Patch { get; set; }
        public LayerData? Grain { get; set; }
        public LayerData? Strata { get; set; }
        public SpeckleData[]? Speckles { get; set; }
        public SnowData? Snow { get; set; }
        public PuddleData? Puddles { get; set; }
    }

    private sealed class PuddleData
    {
        public string? Color { get; set; }
        public double? Scale { get; set; }
        public double? Cover { get; set; }
    }

    private sealed class SpeckleData
    {
        public string? Color { get; set; }
        public double? Density { get; set; }
        public double? Size { get; set; }
        public double? Strength { get; set; }
    }

    private sealed class SnowData
    {
        public double? Above { get; set; }
        public double? Softness { get; set; }
        public string? Color { get; set; }
    }
}
