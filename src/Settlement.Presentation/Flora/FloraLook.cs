using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Flora;

/// <summary>Silhouette a species is painted with (<see cref="FloraSprites"/> has one painter per shape).</summary>
public enum FloraShape
{
    Broadleaf, Birch, Conifer, Pine, Poplar, Willow, Snag,
    Bush, BerryBush, Juniper, Reed, Fern, Grass, Flowers, Mushroom, Moss, Lily, Boulder, Stones, LeafPile,
    // Placed objects (props) that decorate the yards of buildings.
    Woodpile, LogPile, Barrel, Crate, Sacks, HayBale, Haystack, Anvil, Cart, LogCart, HayCart, Stump,
    StoneBlocks, OrePile, Basket, Trough, Bench, Sign, Target, WeaponRack, Garden, Flowerbed, Rubble,
    Oven, Beehive, Dummy, Banner, Millstones, Fence, Debris, Grave,
}

/// <summary>Standing objects sort in depth with buildings and people; ground ones lie flat under them.</summary>
public enum FloraLayer { Standing, Ground }

/// <summary>
/// How a species lives through the year (stage R7): the default curves of its class come from
/// seasons.json, the species may override them (<see cref="SpeciesSeasons"/>).
/// </summary>
public enum SeasonClass { None, Evergreen, Deciduous, Herb }

/// <summary>
/// A species' own seasonal look, each part optional (null = its class's from seasons.json):
/// curves over the year — leaf (how much foliage; for herbs: how many plants show), turn (autumn
/// colouring; for herbs drying, for evergreens winter dulling), fresh (light new growth), bloom
/// (blossom) — and colours: turn dark → light (by the baked brightness), a second light colour
/// some plants turn to instead, the fresh tint and the blossom colour.
/// </summary>
public sealed record SpeciesSeasons(
    Seasons.SeasonCurve? Leaf, Seasons.SeasonCurve? Turn, Seasons.SeasonCurve? Fresh, Seasons.SeasonCurve? Bloom,
    Rgb? TurnDark, Rgb? TurnLight, Rgb? TurnAlt, Rgb? FreshColour, Rgb? Blossom)
{
    public static readonly SpeciesSeasons None = new(null, null, null, null, null, null, null, null, null);
}

/// <summary>Closed range [Min, Max].</summary>
public readonly record struct Span1(double Min, double Max)
{
    public double At(double t) => Min + (Max - Min) * t;
}

public sealed record FloraSpecies(
    string Id,
    int Index,
    FloraShape Shape,
    Span1 Height,
    Span1 Width,
    Rgb Trunk,
    Rgb Dark,
    Rgb Base,
    Rgb Light,
    IReadOnlyList<Rgb> Accents,
    int Variants,
    FloraLayer Layer,
    SeasonClass Season,
    double Sway,
    bool Prop = false,
    SpeciesSeasons? Seasonal = null)
{
    /// <summary>Its seasonal overrides (never null).</summary>
    public SpeciesSeasons Seasons => Seasonal ?? SpeciesSeasons.None;

    /// <summary>Whether it is painted a second time without leaves (deciduous trees and bushes).</summary>
    public bool HasBare => Season == SeasonClass.Deciduous && Layer == FloraLayer.Standing && !Prop;

    /// <summary>
    /// A prop's variants are painted turned by π/variants each (half a turn in all: they look the
    /// same turned by π), so a yard can pick the one lined up with its building.
    /// </summary>
    public double VariantYaw(int variant) => Prop ? variant * Math.PI / Variants : 0;

    /// <summary>The variant of a prop lined up best with a building turned by <paramref name="rotation"/> radians.</summary>
    public int VariantFacing(double rotation)
    {
        var step = Math.PI / Variants;
        var turn = ((rotation % Math.PI) + Math.PI) % Math.PI;
        return (int)Math.Round(turn / step) % Variants;
    }
}

/// <summary>Clumping mask: noise frequency per metre, 0 = even cover .. 1 = only in clumps.</summary>
public sealed record ClusterMask(double Scale, double Amount, int Field, bool Invert);

/// <summary>One species scattered over one terrain on a jittered grid of <see cref="Spacing"/> metres.</summary>
public sealed record ScatterRule(int Species, double Spacing, double Density, ClusterMask Cluster, double? MaxElevation);

/// <summary>A species along water lines, between signed shore distances From..To (m, negative = in water).</summary>
public sealed record ShoreRule(int Species, double Spacing, double Density, double From, double To, bool StillOnly, bool RiverOnly, ClusterMask Cluster);

/// <summary>
/// Natural objects drawn over the ground (data/visuals/flora.json): species, how densely each
/// terrain is planted, what grows along water and which deposits show as objects. The simulation
/// never reads it.
/// </summary>
public sealed class FloraLook
{
    public const string FileName = "flora.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private FloraLook(FloraSpecies[] species, ScatterRule[][] biomes, ShoreRule[] shore, int[] deposits, int sapling,
        double standingClearance, double groundClearance, int spriteScale, int riverTerrain)
    {
        RiverTerrain = riverTerrain;
        Species = species;
        Biomes = biomes;
        Shore = shore;
        Deposits = deposits;
        Sapling = sapling;
        StandingClearance = standingClearance;
        GroundClearance = groundClearance;
        SpriteScale = spriteScale;
    }

    /// <summary>Species in file order; <see cref="FloraSpecies.Index"/> is the position here.</summary>
    public IReadOnlyList<FloraSpecies> Species { get; }
    /// <summary>Scatter rules per terrain index (same order as the terrain defs); empty = bare.</summary>
    public IReadOnlyList<IReadOnlyList<ScatterRule>> Biomes { get; }
    public IReadOnlyList<ShoreRule> Shore { get; }
    /// <summary>Species shown on a deposit cell, per resource index (-1 = none).</summary>
    public IReadOnlyList<int> Deposits { get; }
    /// <summary>Species drawn on planted cells until they are forest again.</summary>
    public int Sapling { get; }
    /// <summary>Metres standing plants keep from buildings and roads.</summary>
    public double StandingClearance { get; }
    public double GroundClearance { get; }
    /// <summary>Sprite pixels per screen pixel at zoom 1 (sharpness when zoomed in).</summary>
    public int SpriteScale { get; }

    /// <summary>Terrain index of flowing water (shore rules tell rivers from still water by it), or -1.</summary>
    public int RiverTerrain { get; }

    public FloraSpecies? Find(string id) => Species.FirstOrDefault(s => s.Id == id);

    /// <summary>Placed objects (yard decorations) among <see cref="Species"/>.</summary>
    public IEnumerable<FloraSpecies> Props => Species.Where(s => s.Prop);

    /// <summary>No flora at all (no flora.json).</summary>
    public static FloraLook Empty(DefDatabase defs) => Parse("{}", defs);

    public static FloraLook Parse(string json, DefDatabase defs)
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

        var species = new List<FloraSpecies>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        // JSON object order is file order: the index of a species is stable for a given file.
        foreach (var (id, s) in file.Species ?? [])
        {
            index[id] = species.Count;
            species.Add(ParseSpecies(id, species.Count, s, errors, defs));
        }
        // Props come after the plants; they are never scattered by the biome rules.
        foreach (var (id, s) in file.Props ?? [])
        {
            if (index.ContainsKey(id)) errors.Add($"{FileName}: prop '{id}' has the name of a species");
            index[id] = species.Count;
            species.Add(ParseSpecies(id, species.Count, s, errors, defs) with { Prop = true });
        }

        int SpeciesIndex(string? id, string where)
        {
            if (id is not null && index.TryGetValue(id, out var i)) return i;
            errors.Add($"{FileName}: {where} names unknown species '{id}'");
            return 0;
        }

        var biomes = new ScatterRule[defs.Terrains.Count][];
        var knownTerrain = defs.Terrains.Select(t => t.Id).ToHashSet();
        foreach (var id in (file.Biomes ?? []).Keys.Order(StringComparer.Ordinal))
            if (!knownTerrain.Contains(id)) errors.Add($"{FileName}: unknown terrain '{id}'");
        var nextField = 1000;
        for (var t = 0; t < biomes.Length; t++)
        {
            var rules = file.Biomes?.GetValueOrDefault(defs.Terrains[t].Id) ?? [];
            biomes[t] = rules.Select(r =>
            {
                var where = $"biome '{defs.Terrains[t].Id}'";
                var rule = new ScatterRule(SpeciesIndex(r.Species, where), r.Spacing ?? 2, r.Density ?? 0.5,
                    Cluster(r.Cluster, nextField++, where, errors), r.MaxElevation);
                Check(rule.Spacing, rule.Density, where, errors);
                return rule;
            }).ToArray();
        }

        var shore = (file.Shore ?? []).Select(r =>
        {
            var rule = new ShoreRule(SpeciesIndex(r.Species, "shore"), r.Spacing ?? 2, r.Density ?? 0.5,
                r.From ?? -1, r.To ?? 1, r.Still ?? false, r.River ?? false, Cluster(r.Cluster, nextField++, "shore", errors));
            Check(rule.Spacing, rule.Density, "shore", errors);
            if (rule.From >= rule.To) errors.Add($"{FileName}: shore rule needs from < to");
            if (rule.StillOnly && rule.RiverOnly) errors.Add($"{FileName}: a shore rule cannot be both still and river");
            return rule;
        }).ToArray();

        var deposits = Enumerable.Repeat(-1, defs.Resources.Count).ToArray();
        foreach (var (resource, sp) in (file.Deposits ?? []).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var r = -1;
            for (var i = 0; i < defs.Resources.Count; i++) if (defs.Resources[i].Id == resource) r = i;
            if (r < 0) errors.Add($"{FileName}: deposits name unknown resource '{resource}'");
            else deposits[r] = SpeciesIndex(sp, "deposits");
        }

        var sapling = file.Sapling is { } young ? SpeciesIndex(young, "sapling") : -1;

        var clear = file.Clearance ?? new ClearanceData();
        var standing = clear.Standing ?? 1;
        var ground = clear.Ground ?? 0.3;
        if (standing < 0 || ground < 0) errors.Add($"{FileName}: clearance must not be negative");
        var spriteScale = file.SpriteScale ?? 3;
        if (spriteScale is < 1 or > 8) errors.Add($"{FileName}: spriteScale must be 1..8");

        var riverId = file.RiverTerrain ?? "river";
        var river = -1;
        for (var t = 0; t < defs.Terrains.Count; t++) if (defs.Terrains[t].Id == riverId) river = t;
        if (file.RiverTerrain is not null && (river < 0 || !defs.Terrains[river].Water))
            errors.Add($"{FileName}: riverTerrain '{riverId}' is not a water terrain");

        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new FloraLook(species.ToArray(), biomes, shore, deposits, sapling, standing, ground, spriteScale, river);
    }

    private static void Check(double spacing, double density, string where, List<string> errors)
    {
        if (spacing <= 0.2) errors.Add($"{FileName}: {where} spacing must be above 0.2 m");
        if (density is < 0 or > 1) errors.Add($"{FileName}: {where} density must be 0..1");
    }

    private static ClusterMask Cluster(ClusterData? c, int uniqueField, string where, List<string> errors)
    {
        var mask = new ClusterMask(c?.Scale ?? 0.05, c?.Amount ?? 0, c?.Field ?? uniqueField, c?.Invert ?? false);
        if (mask.Scale <= 0 || mask.Amount is < 0 or > 1) errors.Add($"{FileName}: {where} cluster needs a positive scale and amount 0..1");
        return mask;
    }

    private static FloraSpecies ParseSpecies(string id, int index, SpeciesData s, List<string> errors, DefDatabase defs)
    {
        var where = $"species '{id}'";
        if (!Enum.TryParse<FloraShape>(Pascal(s.Shape), out var shape))
            errors.Add($"{FileName}: {where} has unknown shape '{s.Shape}'");
        var layer = FloraLayer.Standing;
        if (s.Layer is not null && !Enum.TryParse(Pascal(s.Layer), out layer))
            errors.Add($"{FileName}: {where} has unknown layer '{s.Layer}'");
        var season = SeasonClass.None;
        if (s.Season is not null && !Enum.TryParse(Pascal(s.Season), out season))
            errors.Add($"{FileName}: {where} has unknown season class '{s.Season}'");

        Span1 Range(double[]? r, string what)
        {
            if (r is { Length: 2 } && r[0] > 0 && r[1] >= r[0]) return new Span1(r[0], r[1]);
            errors.Add($"{FileName}: {where} needs {what} as [min, max] with 0 < min ≤ max");
            return new Span1(1, 1);
        }

        Rgb dark = Rgb.Black, mid = Rgb.Black, light = Rgb.Black;
        if (s.Colors is { Length: 3 } c)
        {
            dark = Colour(c[0], where, errors);
            mid = Colour(c[1], where, errors);
            light = Colour(c[2], where, errors);
        }
        else errors.Add($"{FileName}: {where} needs three colours: dark, base, light");

        var accents = new List<Rgb>();
        if (s.Accent is not null) accents.Add(Colour(s.Accent, where, errors));
        foreach (var a in s.Accents ?? []) accents.Add(Colour(a, where, errors));
        if (shape is FloraShape.Flowers or FloraShape.BerryBush && accents.Count == 0)
            errors.Add($"{FileName}: {where} needs an accent colour");

        var variants = s.Variants ?? 3;
        if (variants is < 1 or > 16) errors.Add($"{FileName}: {where} variants must be 1..16");
        var sway = s.Sway ?? 0;
        if (sway is < 0 or > 1) errors.Add($"{FileName}: {where} sway must be 0..1");

        return new FloraSpecies(id, index, shape, Range(s.Height, "height"), Range(s.Width, "width"),
            s.Trunk is null ? mid * 0.6 : Colour(s.Trunk, where, errors), dark, mid, light, accents,
            variants, layer, season, sway, Seasonal: ParseSeasons(s, where, errors, defs));
    }

    private static SpeciesSeasons ParseSeasons(SpeciesData s, string where, List<string> errors, DefDatabase defs)
    {
        Seasons.SeasonCurve? Curve(string name)
        {
            if (s.Phenology is null) return null;
            foreach (var (key, value) in s.Phenology)
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    return Seasons.SeasonCurve.Parse(value, defs, $"{FileName}: {where} phenology '{name}'", errors);
            return null;
        }
        foreach (var key in s.Phenology?.Keys ?? Enumerable.Empty<string>())
            if (!new[] { "leaf", "turn", "fresh", "bloom" }.Contains(key, StringComparer.OrdinalIgnoreCase))
                errors.Add($"{FileName}: {where} phenology has unknown curve '{key}' (leaf, turn, fresh, bloom)");
        Rgb? turnDark = null, turnLight = null;
        if (s.Autumn is { } a)
        {
            if (a.Length == 2)
            {
                turnDark = Colour(a[0], where, errors);
                turnLight = Colour(a[1], where, errors);
            }
            else errors.Add($"{FileName}: {where} autumn needs two colours: dark, light");
        }
        return new SpeciesSeasons(Curve("leaf"), Curve("turn"), Curve("fresh"), Curve("bloom"), turnDark, turnLight,
            s.AutumnAlt is null ? null : Colour(s.AutumnAlt, where, errors),
            s.FreshColour is null ? null : Colour(s.FreshColour, where, errors),
            s.Blossom is null ? null : Colour(s.Blossom, where, errors));
    }

    /// <summary>"berry_bush" → "BerryBush".</summary>
    private static string Pascal(string? s) =>
        string.Concat((s ?? "").Split('_').Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    private static Rgb Colour(string hex, string what, List<string> errors)
    {
        if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
        errors.Add($"{FileName}: {what} has a colour that is not #rrggbb ('{hex}')");
        return Rgb.Black;
    }

    private sealed class FileData
    {
        public Dictionary<string, SpeciesData>? Species { get; set; }
        public Dictionary<string, SpeciesData>? Props { get; set; }
        public Dictionary<string, RuleData[]>? Biomes { get; set; }
        public RuleData[]? Shore { get; set; }
        public Dictionary<string, string>? Deposits { get; set; }
        public string? Sapling { get; set; }
        public ClearanceData? Clearance { get; set; }
        public int? SpriteScale { get; set; }
        public string? RiverTerrain { get; set; }
    }

    private sealed class SpeciesData
    {
        public string? Shape { get; set; }
        public double[]? Height { get; set; }
        public double[]? Width { get; set; }
        public string? Trunk { get; set; }
        public string[]? Colors { get; set; }
        public string? Accent { get; set; }
        public string[]? Accents { get; set; }
        public int? Variants { get; set; }
        public string? Layer { get; set; }
        public string? Season { get; set; }
        public double? Sway { get; set; }
        public Dictionary<string, JsonElement>? Phenology { get; set; }
        public string[]? Autumn { get; set; }
        public string? AutumnAlt { get; set; }
        public string? FreshColour { get; set; }
        public string? Blossom { get; set; }
    }

    private sealed class RuleData
    {
        public string? Species { get; set; }
        public double? Spacing { get; set; }
        public double? Density { get; set; }
        public ClusterData? Cluster { get; set; }
        public double? MaxElevation { get; set; }
        public double? From { get; set; }
        public double? To { get; set; }
        public bool? Still { get; set; }
        public bool? River { get; set; }
    }

    private sealed class ClusterData
    {
        public double? Scale { get; set; }
        public double? Amount { get; set; }
        public int? Field { get; set; }
        public bool? Invert { get; set; }
    }

    private sealed class ClearanceData
    {
        public double? Standing { get; set; }
        public double? Ground { get; set; }
    }
}
