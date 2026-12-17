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
    public const string ResourcesFile = "resources.json";
    public const string BuildingsFile = "buildings.json";
    public const string RacesFile = "races.json";
    public const string WorldGenFile = "worldgen.json";
    public const string PopulationFile = "population.json";
    public const string StartFile = "start.json";
    public const string RecipesFile = "recipes.json";
    public const string NeedsFile = "needs.json";
    public const string CalendarFile = "calendar.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Dictionary<string, int> _terrainIndex;
    private readonly Dictionary<string, BuildingDef> _buildings;
    private readonly Dictionary<string, RoadDef> _roads;
    private readonly Dictionary<string, ResourceDef> _resources;
    private readonly Dictionary<string, RaceDef> _races;
    private readonly Dictionary<string, RecipeDef> _recipeByBuilding;
    private readonly Dictionary<string, int> _needIndex;

    public DefDatabase(DefSet set)
    {
        Set = set;
        var errors = Validate(set);
        if (errors.Count > 0) throw new DefValidationException(errors);

        _terrainIndex = set.Terrains.Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
        _buildings = set.Buildings.ToDictionary(b => b.Id);
        _roads = set.Roads.ToDictionary(r => r.Id);
        _resources = set.Resources.ToDictionary(r => r.Id);
        _races = set.Races.ToDictionary(r => r.Id);
        _recipeByBuilding = set.Recipes.ToDictionary(r => r.Building);
        _needIndex = set.Needs.Needs.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
    }

    /// <summary>The raw definitions (useful to derive modified copies in tests and tools).</summary>
    public DefSet Set { get; }

    public IReadOnlyList<TerrainDef> Terrains => Set.Terrains;
    public IReadOnlyList<ResourceCategoryDef> ResourceCategories => Set.ResourceCategories;
    /// <summary>Resources in file order (also the order of the resource bar).</summary>
    public IReadOnlyList<ResourceDef> Resources => Set.Resources;
    public IReadOnlyList<BuildingCategoryDef> Categories => Set.Categories;
    /// <summary>Buildings in file order (also the build menu order).</summary>
    public IReadOnlyList<BuildingDef> Buildings => Set.Buildings;
    public IReadOnlyList<RoadDef> Roads => Set.Roads;
    public IReadOnlyList<RaceDef> Races => Set.Races;
    public WorldGenSettings WorldGen => Set.WorldGen;
    public PopulationSettings Population => Set.Population;
    public StartSettings Start => Set.Start;
    public IReadOnlyList<RecipeDef> Recipes => Set.Recipes;
    /// <summary>Needs in file order; settlers store need values in this order.</summary>
    public IReadOnlyList<NeedDef> Needs => Set.Needs.Needs;
    public NeedsSettings NeedSettings => Set.Needs;
    public CalendarSettings Calendar => Set.Calendar;

    public static DefDatabase LoadFromDirectory(string directory)
    {
        var terrain = Read<TerrainFileModel>(directory, TerrainFile);
        var resources = Read<ResourcesFileModel>(directory, ResourcesFile);
        var buildings = Read<BuildingsFileModel>(directory, BuildingsFile);
        var races = Read<RacesFileModel>(directory, RacesFile);
        return new DefDatabase(new DefSet
        {
            Terrains = terrain.Terrains,
            ResourceCategories = resources.Categories,
            Resources = resources.Resources,
            Categories = buildings.Categories,
            Buildings = buildings.Buildings,
            Roads = buildings.Roads,
            Races = races.Races,
            WorldGen = Read<WorldGenSettings>(directory, WorldGenFile),
            Population = Read<PopulationSettings>(directory, PopulationFile),
            Start = Read<StartSettings>(directory, StartFile),
            Recipes = Read<RecipesFileModel>(directory, RecipesFile).Recipes,
            Needs = Read<NeedsSettings>(directory, NeedsFile),
            Calendar = Read<CalendarSettings>(directory, CalendarFile),
        });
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
    public bool TryGetTerrainIndex(string id, out int index) => _terrainIndex.TryGetValue(id, out index);
    public TerrainDef Terrain(int index) => Set.Terrains[index];
    public BuildingDef Building(string id) => _buildings[id];
    public bool TryGetBuilding(string id, out BuildingDef def) => _buildings.TryGetValue(id, out def!);
    public RoadDef Road(string id) => _roads[id];
    public bool TryGetRoad(string id, out RoadDef def) => _roads.TryGetValue(id, out def!);
    public ResourceDef Resource(string id) => _resources[id];
    public RaceDef Race(string id) => _races[id];
    public bool TryGetResource(string id, out ResourceDef def) => _resources.TryGetValue(id, out def!);
    /// <summary>The recipe a building runs, or null for non-production buildings.</summary>
    public RecipeDef? RecipeFor(string buildingId) => _recipeByBuilding.GetValueOrDefault(buildingId);
    public int NeedIndex(string id) => _needIndex[id];
    public bool TryGetNeedIndex(string id, out int index) => _needIndex.TryGetValue(id, out index);

    private static List<string> Validate(DefSet s)
    {
        var errors = new List<string>();
        var colour = ColourRegex();

        CheckUniqueIds(s.Terrains.Select(t => t.Id), "terrain", errors);
        CheckUniqueIds(s.ResourceCategories.Select(c => c.Id), "resource category", errors);
        CheckUniqueIds(s.Resources.Select(r => r.Id), "resource", errors);
        CheckUniqueIds(s.Categories.Select(c => c.Id), "category", errors);
        CheckUniqueIds(s.Buildings.Select(b => b.Id), "building", errors);
        CheckUniqueIds(s.Roads.Select(r => r.Id), "road", errors);
        CheckUniqueIds(s.Races.Select(r => r.Id), "race", errors);

        // ----- Terrain -----
        if (s.Terrains.Count == 0) errors.Add("terrain: at least one terrain is required");
        if (s.Terrains.Count > 255) errors.Add("terrain: at most 255 terrains are supported");
        foreach (var t in s.Terrains)
        {
            if (!colour.IsMatch(t.Color)) errors.Add($"terrain '{t.Id}': colour '{t.Color}' is not #RRGGBB");
            if (t.Walkable && t.MoveCost <= 0) errors.Add($"terrain '{t.Id}': moveCost must be positive");
        }
        var terrainIds = s.Terrains.Select(t => t.Id).ToHashSet();

        // ----- Resources -----
        var resourceCategoryIds = s.ResourceCategories.Select(c => c.Id).ToHashSet();
        foreach (var r in s.Resources)
        {
            if (!resourceCategoryIds.Contains(r.Category)) errors.Add($"resource '{r.Id}': unknown category '{r.Category}'");
            if (!colour.IsMatch(r.Color)) errors.Add($"resource '{r.Id}': colour '{r.Color}' is not #RRGGBB");
        }
        var resourceIds = s.Resources.Select(r => r.Id).ToHashSet();

        // ----- Buildings -----
        var categoryIds = s.Categories.Select(c => c.Id).ToHashSet();
        foreach (var b in s.Buildings)
        {
            if (!categoryIds.Contains(b.Category)) errors.Add($"building '{b.Id}': unknown category '{b.Category}'");
            if (b.Width <= 0 || b.Depth <= 0) errors.Add($"building '{b.Id}': width and depth must be positive");
            if (!colour.IsMatch(b.Color)) errors.Add($"building '{b.Id}': colour '{b.Color}' is not #RRGGBB");
            if (string.IsNullOrWhiteSpace(b.Name)) errors.Add($"building '{b.Id}': name is required");
            foreach (var (res, amount) in b.Cost)
            {
                if (!resourceIds.Contains(res)) errors.Add($"building '{b.Id}': cost uses unknown resource '{res}'");
                if (amount <= 0) errors.Add($"building '{b.Id}': cost of '{res}' must be positive");
            }
            if (b.BuildWork < 0) errors.Add($"building '{b.Id}': buildWork must not be negative");
            if (b.Workers < 0 || b.StorageCapacity < 0 || b.Beds < 0) errors.Add($"building '{b.Id}': workers, storageCapacity and beds must not be negative");
            if (b.Harvest is { } h)
            {
                if (!resourceIds.Contains(h.Resource)) errors.Add($"building '{b.Id}': harvests unknown resource '{h.Resource}'");
                if (h.Radius <= 0 || h.WorkTime <= 0 || h.AmountPerTrip <= 0) errors.Add($"building '{b.Id}': harvest radius, workTime and amountPerTrip must be positive");
                if (b.Workers <= 0) errors.Add($"building '{b.Id}': a harvesting building needs workers");
            }
        }
        var buildingIds = s.Buildings.Select(b => b.Id).ToHashSet();

        foreach (var r in s.Roads)
        {
            if (r.Width <= 0) errors.Add($"road '{r.Id}': width must be positive");
            if (r.MinLength <= 0 || r.MaxLength < r.MinLength) errors.Add($"road '{r.Id}': need 0 < minLength <= maxLength");
            if (!colour.IsMatch(r.Color)) errors.Add($"road '{r.Id}': colour '{r.Color}' is not #RRGGBB");
            if (r.SpeedMultiplier <= 0) errors.Add($"road '{r.Id}': speedMultiplier must be positive");
        }
        if (s.Roads.Count == 0) errors.Add("road: at least one road type is required");

        // ----- Races -----
        if (s.Races.Count == 0) errors.Add("race: at least one race is required");
        foreach (var r in s.Races)
        {
            if (r.Names.Count == 0) errors.Add($"race '{r.Id}': names list is empty");
            if (r.SpeedMultiplier <= 0) errors.Add($"race '{r.Id}': speedMultiplier must be positive");
            if (!colour.IsMatch(r.Color)) errors.Add($"race '{r.Id}': colour '{r.Color}' is not #RRGGBB");
        }

        // ----- World generation -----
        var w = s.WorldGen;
        if (w.Width < 16 || w.Height < 16) errors.Add("worldgen: map must be at least 16x16 cells");
        if (w.CellSize <= 0) errors.Add("worldgen: cellSize must be positive");
        if (w.Elevation.Octaves <= 0 || w.Moisture.Octaves <= 0) errors.Add("worldgen: octaves must be positive");
        if (w.Elevation.Scale <= 0 || w.Moisture.Scale <= 0) errors.Add("worldgen: noise scale must be positive");
        var l = w.Levels;
        if (!(l.DeepWater <= l.Water && l.Water <= l.Beach && l.Beach <= l.Hills && l.Hills <= l.Mountain))
            errors.Add("worldgen: levels must satisfy deepWater <= water <= beach <= hills <= mountain");
        if (w.StartAreaSize <= 0) errors.Add("worldgen: startAreaSize must be positive");

        var m = w.Terrain;
        foreach (var (band, id) in new[]
                 {
                     ("deepWater", m.DeepWater), ("water", m.Water), ("beach", m.Beach), ("grass", m.Grass),
                     ("forest", m.Forest), ("hills", m.Hills), ("mountain", m.Mountain), ("river", m.River),
                 })
        {
            if (!terrainIds.Contains(id)) errors.Add($"worldgen: terrain.{band} refers to unknown terrain '{id}'");
        }
        foreach (var d in w.Deposits)
        {
            if (!resourceIds.Contains(d.Resource)) errors.Add($"worldgen: deposit uses unknown resource '{d.Resource}'");
            if (!terrainIds.Contains(d.Terrain)) errors.Add($"worldgen: deposit uses unknown terrain '{d.Terrain}'");
            if (d.DepletedTerrain is not null && !terrainIds.Contains(d.DepletedTerrain))
                errors.Add($"worldgen: deposit depletedTerrain '{d.DepletedTerrain}' is unknown");
            if (d.Chance is < 0 or > 1) errors.Add($"worldgen: deposit '{d.Resource}' chance must be within 0..1");
            if (d.Amount is <= 0 or > ushort.MaxValue) errors.Add($"worldgen: deposit '{d.Resource}' amount must be 1..65535");
        }
        if (w.Deposits.Select(d => (d.Terrain, d.Resource)).Distinct().Count() != w.Deposits.Count)
            errors.Add("worldgen: duplicate deposit rule (same terrain and resource)");
        foreach (var g in w.Deposits.GroupBy(d => d.Terrain).Where(g => g.Sum(d => d.Chance) > 1 + 1e-9))
            errors.Add($"worldgen: deposit chances on terrain '{g.Key}' add up to more than 1");

        // ----- Population and start -----
        var p = s.Population;
        if (p.WalkSpeed <= 0) errors.Add("population: walkSpeed must be positive");
        if (p.CarryCapacity <= 0) errors.Add("population: carryCapacity must be positive");
        if (p.MinBuilders < 0) errors.Add("population: minBuilders must not be negative");
        if (p.MaxBuildersPerSite <= 0) errors.Add("population: maxBuildersPerSite must be positive");
        if (p.InteractDistance <= 0) errors.Add("population: interactDistance must be positive");
        if (p.IdleWait <= 0) errors.Add("population: idleWait must be positive");
        if (p.DemolishRefund is < 0 or > 1) errors.Add("population: demolishRefund must be within 0..1");

        var st = s.Start;
        if (!s.Races.Any(r => r.Id == st.Race)) errors.Add($"start: unknown race '{st.Race}'");
        if (st.Settlers < 0) errors.Add("start: settlers must not be negative");
        foreach (var b in st.Buildings)
            if (!buildingIds.Contains(b.Id)) errors.Add($"start: unknown building '{b.Id}'");
        foreach (var (res, amount) in st.Resources)
        {
            if (!resourceIds.Contains(res)) errors.Add($"start: unknown resource '{res}'");
            if (amount < 0) errors.Add($"start: amount of '{res}' must not be negative");
        }
        if (st.Resources.Values.Sum() > 0 && !st.Buildings.Any(b => buildingIds.Contains(b.Id) && s.Buildings.First(x => x.Id == b.Id).StorageCapacity > 0))
            errors.Add("start: starting resources need at least one starting storage building");

        if (!resourceIds.Contains(p.ToolResource)) errors.Add($"population: toolResource '{p.ToolResource}' is unknown");
        if (p.ToolLifetime <= 0) errors.Add("population: toolLifetime must be positive");
        if (p.ToolBonus < 0) errors.Add("population: toolBonus must not be negative");
        if (p.ConsumeTime <= 0) errors.Add("population: consumeTime must be positive");

        // ----- Recipes -----
        CheckUniqueIds(s.Recipes.Select(r => r.Id), "recipe", errors);
        foreach (var r in s.Recipes)
        {
            if (!buildingIds.Contains(r.Building)) { errors.Add($"recipe '{r.Id}': unknown building '{r.Building}'"); continue; }
            var b = s.Buildings.First(x => x.Id == r.Building);
            if (b.Workers <= 0) errors.Add($"recipe '{r.Id}': building '{r.Building}' has no workers");
            if (b.Harvest is not null) errors.Add($"recipe '{r.Id}': building '{r.Building}' already harvests");
            if (r.Outputs.Count == 0) errors.Add($"recipe '{r.Id}': needs at least one output");
            if (r.WorkTime <= 0) errors.Add($"recipe '{r.Id}': workTime must be positive");
            foreach (var (res, n) in r.Inputs.Concat(r.Outputs))
            {
                if (!resourceIds.Contains(res)) errors.Add($"recipe '{r.Id}': unknown resource '{res}'");
                if (n <= 0) errors.Add($"recipe '{r.Id}': amount of '{res}' must be positive");
            }
            if (r.Inputs.Values.Sum() > 0 && r.Inputs.Values.Max() > p.CarryCapacity * 4)
                errors.Add($"recipe '{r.Id}': an input amount is too large to fetch");
        }
        foreach (var dup in s.Recipes.GroupBy(r => r.Building).Where(g => g.Count() > 1))
            errors.Add($"recipe: building '{dup.Key}' has more than one recipe (not supported yet)");

        // ----- Needs -----
        var n0 = s.Needs;
        CheckUniqueIds(n0.Needs.Select(x => x.Id), "need", errors);
        var needIds = n0.Needs.Select(x => x.Id).ToHashSet();
        foreach (var need in n0.Needs)
        {
            if (need.DecayPerDay < 0) errors.Add($"need '{need.Id}': decayPerDay must not be negative");
            if (need.SeekBelow is < 0 or > 1) errors.Add($"need '{need.Id}': seekBelow must be within 0..1");
            if (need.Weight < 0) errors.Add($"need '{need.Id}': weight must not be negative");
            if (need.AtHome && need.Kind != NeedKind.Consume) errors.Add($"need '{need.Id}': atHome applies to consume needs only");
        }
        if (n0.Needs.Count > 0 && n0.Needs.Sum(x => x.Weight) <= 0) errors.Add("needs: total weight must be positive");
        if (!needIds.Contains(n0.FoodNeed)) errors.Add($"needs: foodNeed '{n0.FoodNeed}' is unknown");
        if (n0.Health.DamagePerDay <= 0) errors.Add("needs: health.damagePerDay must be positive");
        if (n0.Health.RecoveryPerDay < 0) errors.Add("needs: health.recoveryPerDay must not be negative");
        if (n0.Mood.MinEfficiency is <= 0 or > 1) errors.Add("needs: mood.minEfficiency must be within (0, 1]");
        if (n0.Immigration.IntervalDays <= 0) errors.Add("needs: immigration.intervalDays must be positive");
        if (n0.Immigration.MaxPerArrival < 0) errors.Add("needs: immigration.maxPerArrival must not be negative");
        foreach (var r in s.Resources)
        foreach (var (need, value) in r.Needs)
        {
            if (!needIds.Contains(need)) errors.Add($"resource '{r.Id}': unknown need '{need}'");
            if (value <= 0) errors.Add($"resource '{r.Id}': value for need '{need}' must be positive");
        }
        foreach (var b in s.Buildings)
        {
            foreach (var (need, value) in b.Services)
            {
                if (!needIds.Contains(need)) errors.Add($"building '{b.Id}': service for unknown need '{need}'");
                if (value <= 0) errors.Add($"building '{b.Id}': service value for '{need}' must be positive");
            }
            if (b.Services.Count > 0 && b.ServiceTime <= 0) errors.Add($"building '{b.Id}': serviceTime must be positive");
            if (b.CoverageNeed is { } cn && (!needIds.Contains(cn) || b.CoverageRadius <= 0))
                errors.Add($"building '{b.Id}': coverage needs a known need and a positive radius");
            if (b.StockLimit is < 0) errors.Add($"building '{b.Id}': stockLimit must not be negative");
        }

        // ----- Calendar -----
        var cal = s.Calendar;
        if (cal.SecondsPerDay <= 0) errors.Add("calendar: secondsPerDay must be positive");
        if (cal.DaysPerYear <= 0) errors.Add("calendar: daysPerYear must be positive");
        if (cal.StatsDays <= 0) errors.Add("calendar: statsDays must be positive");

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

    private sealed record ResourcesFileModel
    {
        public List<ResourceCategoryDef> Categories { get; init; } = [];
        public List<ResourceDef> Resources { get; init; } = [];
    }

    private sealed record BuildingsFileModel
    {
        public List<BuildingCategoryDef> Categories { get; init; } = [];
        public List<BuildingDef> Buildings { get; init; } = [];
        public List<RoadDef> Roads { get; init; } = [];
    }

    private sealed record RecipesFileModel
    {
        public List<RecipeDef> Recipes { get; init; } = [];
    }

    private sealed record RacesFileModel
    {
        public List<RaceDef> Races { get; init; } = [];
    }
}
