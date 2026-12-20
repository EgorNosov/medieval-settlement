using System.Text.Json;
using System.Text.Json.Serialization;
using Settlement.Core.Defs;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Roads;
using Settlement.Presentation.Terrain;

namespace Settlement.Presentation.Buildings;

/// <summary>
/// Visual data of the world (data/visuals). Loaded once and validated against the game
/// definitions, like <see cref="DefDatabase"/>: a broken file fails at start-up, not as an
/// invisible building later.
/// </summary>
public sealed class VisualCatalog
{
    public const string BuildingsFile = "buildings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Dictionary<string, BuildingLook> _buildings;

    private VisualCatalog(Dictionary<string, BuildingLook> buildings, TerrainLook terrain, RoadLook roads, FloraLook flora)
    {
        Flora = flora;
        _buildings = buildings;
        Terrain = terrain;
        Roads = roads;
    }

    /// <summary>How roads join, round and switch between cobbles and dirt.</summary>
    public RoadLook Roads { get; }

    /// <summary>Trees, bushes, grass, rocks and what grows where.</summary>
    public FloraLook Flora { get; }

    /// <summary>How the ground is painted.</summary>
    public TerrainLook Terrain { get; }

    /// <summary>Look of a building type (every building type has one: defaults fill the gaps).</summary>
    public BuildingLook Building(string defId) =>
        _buildings.TryGetValue(defId, out var look) ? look : throw new KeyNotFoundException($"No look for building '{defId}'");

    public static VisualCatalog LoadFromDirectory(string directory, DefDatabase defs)
    {
        string? Optional(string name) => File.Exists(Path.Combine(directory, name)) ? File.ReadAllText(Path.Combine(directory, name)) : null;
        return Parse(File.ReadAllText(Path.Combine(directory, BuildingsFile)), defs, Optional(TerrainLook.FileName), Optional(RoadLook.FileName),
            Optional(FloraLook.FileName));
    }

    /// <summary>Parses the visual files; a missing terrain or roads file means built-in defaults, no flora file means no flora.</summary>
    public static VisualCatalog Parse(string buildingsJson, DefDatabase defs, string? terrainJson = null, string? roadsJson = null,
        string? floraJson = null)
    {
        var file = JsonSerializer.Deserialize<BuildingsFileData>(buildingsJson, JsonOptions)
                   ?? throw new InvalidDataException($"{BuildingsFile} is empty");
        var errors = new List<string>();
        var defaults = file.Defaults ?? new LookData();
        var known = defs.Buildings.Select(b => b.Id).ToHashSet();
        foreach (var id in (file.Buildings ?? []).Keys.Order(StringComparer.Ordinal))
            if (!known.Contains(id)) errors.Add($"{BuildingsFile}: unknown building '{id}'");

        var looks = new Dictionary<string, BuildingLook>();
        foreach (var def in defs.Buildings)
        {
            var own = file.Buildings?.GetValueOrDefault(def.Id) ?? new LookData();
            var look = new BuildingLook(
                own.WallHeight ?? defaults.WallHeight ?? 3,
                own.RoofHeight ?? defaults.RoofHeight ?? 2,
                own.Roof ?? defaults.Roof ?? RoofKind.Gable,
                own.WallColor ?? defaults.WallColor ?? "#d9c9a3",
                own.RoofColor ?? defaults.RoofColor);
            if (look.WallHeight < 0 || look.RoofHeight < 0) errors.Add($"{BuildingsFile}: '{def.Id}' has a negative height");
            if (!IsColour(look.WallColor) || (look.RoofColor is { } roof && !IsColour(roof)))
                errors.Add($"{BuildingsFile}: '{def.Id}' has a colour that is not #rrggbb");
            looks[def.Id] = look;
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        var terrain = terrainJson is null ? TerrainLook.FromDefs(defs) : TerrainLook.Parse(terrainJson, defs);
        var roads = roadsJson is null ? RoadLook.Default : RoadLook.Parse(roadsJson);
        var flora = floraJson is null ? FloraLook.Empty(defs) : FloraLook.Parse(floraJson, defs);
        return new VisualCatalog(looks, terrain, roads, flora);
    }

    private static bool IsColour(string s) =>
        s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    private sealed class BuildingsFileData
    {
        public LookData? Defaults { get; set; }
        public Dictionary<string, LookData>? Buildings { get; set; }
    }

    private sealed class LookData
    {
        public double? WallHeight { get; set; }
        public double? RoofHeight { get; set; }
        public RoofKind? Roof { get; set; }
        public string? WallColor { get; set; }
        public string? RoofColor { get; set; }
    }
}
