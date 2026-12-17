using System.Text.Json;
using System.Text.RegularExpressions;

namespace Settlement.Core.Defs;

public sealed class DefValidationException(IReadOnlyList<string> errors)
    : Exception("Invalid game definitions:\n - " + string.Join("\n - ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// All static game data. Loaded once at startup and validated as a whole: any broken
/// reference fails loading with a full list of problems instead of failing mid-game.
/// </summary>
public sealed partial class DefDatabase
{
    public const string TerrainFile = "terrain.json";
    public const string BuildingsFile = "buildings.json";
    public const string WorldGenFile = "worldgen.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, int> _terrainIndex;
    private readonly Dictionary<string, BuildingDef> _buildings;
    private readonly Dictionary<string, RoadDef> _roads;

    public IReadOnlyList<TerrainDef> Terrains { get; }
    public IReadOnlyList<BuildingCategoryDef> Categories { get; }
    /// <summary>Buildings in file order (also the build menu order).</summary>
    public IReadOnlyList<BuildingDef> Buildings { get; }
    public IReadOnlyList<RoadDef> Roads { get; }
    public WorldGenSettings WorldGen { get; }

    public DefDatabase(
        IReadOnlyList<TerrainDef> terrains,
        IReadOnlyList<BuildingCategoryDef> categories,
        IReadOnlyList<BuildingDef> buildings,
        IReadOnlyList<RoadDef> roads,
        WorldGenSettings worldGen)
    {
        Terrains = terrains;
        Categories = categories;
        Buildings = buildings;
        Roads = roads;
        WorldGen = worldGen;

        var errors = Validate();
        if (errors.Count > 0) throw new DefValidationException(errors);

        _terrainIndex = terrains.Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
        _buildings = buildings.ToDictionary(b => b.Id);
        _roads = roads.ToDictionary(r => r.Id);
    }

    public static DefDatabase LoadFromDirectory(string directory)
    {
        var terrain = Read<TerrainFileModel>(directory, TerrainFile);
        var buildings = Read<BuildingsFileModel>(directory, BuildingsFile);
        var worldGen = Read<WorldGenSettings>(directory, WorldGenFile);
        return new DefDatabase(terrain.Terrains, buildings.Categories, buildings.Buildings, buildings.Roads, worldGen);
    }

    private static T Read<T>(string directory, string file)
    {
        var path = Path.Combine(directory, file);
        if (!File.Exists(path)) throw new DefValidationException([$"{file}: file not found at '{path}'"]);
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
                   ?? throw new DefValidationException([$"{file}: empty document"]);
        }
        catch (JsonException ex)
        {
            throw new DefValidationException([$"{file}: {ex.Message}"]);
        }
    }

    public int TerrainIndexOf(string id) => _terrainIndex[id];
    public TerrainDef Terrain(int index) => Terrains[index];
    public BuildingDef Building(string id) => _buildings[id];
    public bool TryGetBuilding(string id, out BuildingDef def) => _buildings.TryGetValue(id, out def!);
    public RoadDef Road(string id) => _roads[id];
    public bool TryGetRoad(string id, out RoadDef def) => _roads.TryGetValue(id, out def!);

    private List<string> Validate()
    {
        var errors = new List<string>();
        var colour = ColourRegex();

        CheckUniqueIds(Terrains.Select(t => t.Id), "terrain", errors);
        CheckUniqueIds(Categories.Select(c => c.Id), "category", errors);
        CheckUniqueIds(Buildings.Select(b => b.Id), "building", errors);
        CheckUniqueIds(Roads.Select(r => r.Id), "road", errors);

        if (Terrains.Count == 0) errors.Add("terrain: at least one terrain is required");
        if (Terrains.Count > 255) errors.Add("terrain: at most 255 terrains are supported");
        foreach (var t in Terrains)
            if (!colour.IsMatch(t.Color)) errors.Add($"terrain '{t.Id}': colour '{t.Color}' is not #RRGGBB");

        var categoryIds = Categories.Select(c => c.Id).ToHashSet();
        foreach (var b in Buildings)
        {
            if (!categoryIds.Contains(b.Category)) errors.Add($"building '{b.Id}': unknown category '{b.Category}'");
            if (b.Width <= 0 || b.Depth <= 0) errors.Add($"building '{b.Id}': width and depth must be positive");
            if (!colour.IsMatch(b.Color)) errors.Add($"building '{b.Id}': colour '{b.Color}' is not #RRGGBB");
            if (string.IsNullOrWhiteSpace(b.Name)) errors.Add($"building '{b.Id}': name is required");
        }

        foreach (var r in Roads)
        {
            if (r.Width <= 0) errors.Add($"road '{r.Id}': width must be positive");
            if (r.MinLength <= 0 || r.MaxLength < r.MinLength) errors.Add($"road '{r.Id}': need 0 < minLength <= maxLength");
            if (!colour.IsMatch(r.Color)) errors.Add($"road '{r.Id}': colour '{r.Color}' is not #RRGGBB");
        }

        var w = WorldGen;
        if (w.Width < 16 || w.Height < 16) errors.Add("worldgen: map must be at least 16x16 cells");
        if (w.CellSize <= 0) errors.Add("worldgen: cellSize must be positive");
        if (w.Elevation.Octaves <= 0 || w.Moisture.Octaves <= 0) errors.Add("worldgen: octaves must be positive");
        if (w.Elevation.Scale <= 0 || w.Moisture.Scale <= 0) errors.Add("worldgen: noise scale must be positive");
        var l = w.Levels;
        if (!(l.DeepWater <= l.Water && l.Water <= l.Beach && l.Beach <= l.Hills && l.Hills <= l.Mountain))
            errors.Add("worldgen: levels must satisfy deepWater <= water <= beach <= hills <= mountain");
        if (w.StartAreaSize <= 0) errors.Add("worldgen: startAreaSize must be positive");

        var terrainIds = Terrains.Select(t => t.Id).ToHashSet();
        var m = w.Terrain;
        foreach (var (band, id) in new[]
                 {
                     ("deepWater", m.DeepWater), ("water", m.Water), ("beach", m.Beach), ("grass", m.Grass),
                     ("forest", m.Forest), ("hills", m.Hills), ("mountain", m.Mountain), ("river", m.River),
                 })
        {
            if (!terrainIds.Contains(id)) errors.Add($"worldgen: terrain.{band} refers to unknown terrain '{id}'");
        }

        return errors;
    }

    private static void CheckUniqueIds(IEnumerable<string> ids, string kind, List<string> errors)
    {
        var seen = new HashSet<string>();
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id)) errors.Add($"{kind}: empty id");
            else if (!seen.Add(id)) errors.Add($"{kind}: duplicate id '{id}'");
        }
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColourRegex();

    private sealed record TerrainFileModel
    {
        public List<TerrainDef> Terrains { get; init; } = [];
    }

    private sealed record BuildingsFileModel
    {
        public List<BuildingCategoryDef> Categories { get; init; } = [];
        public List<BuildingDef> Buildings { get; init; } = [];
        public List<RoadDef> Roads { get; init; } = [];
    }
}
