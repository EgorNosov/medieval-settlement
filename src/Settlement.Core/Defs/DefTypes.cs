namespace Settlement.Core.Defs;

// Plain data loaded from data/defs/*.json. Only fields that are actually used by the
// implemented stages are defined; later stages extend these records.

public sealed record TerrainDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Hex colour "#RRGGBB" used by the placeholder renderer.</summary>
    public string Color { get; init; } = "#000000";
    public bool Buildable { get; init; }
    public bool Water { get; init; }
    public bool Walkable { get; init; } = true;
    /// <summary>Walking cost multiplier (1 = plain ground; higher is slower).</summary>
    public double MoveCost { get; init; } = 1;
}

public sealed record ResourceCategoryDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

public sealed record ResourceDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Color { get; init; } = "#ffffff";
    /// <summary>How much one unit restores of each need when consumed (e.g. food: 0.5).</summary>
    public Dictionary<string, double> Needs { get; init; } = new();
}

public sealed record BuildingCategoryDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

public sealed record HarvestDef
{
    public string Resource { get; init; } = "";
    /// <summary>Workers look for deposits within this distance of the building (metres).</summary>
    public double Radius { get; init; }
    /// <summary>Game seconds of work per trip.</summary>
    public double WorkTime { get; init; }
    public int AmountPerTrip { get; init; }
}

public sealed record BuildingDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    /// <summary>Footprint size along local X, metres.</summary>
    public double Width { get; init; }
    /// <summary>Footprint size along local Y, metres. The entrance is on the +Y side.</summary>
    public double Depth { get; init; }
    public string Color { get; init; } = "#888888";
    /// <summary>Short text drawn on the placeholder shape.</summary>
    public string Label { get; init; } = "";
    /// <summary>Materials that must be delivered to the site before construction work starts.</summary>
    public Dictionary<string, int> Cost { get; init; } = new();
    /// <summary>Builder-seconds of work after all materials are delivered.</summary>
    public double BuildWork { get; init; }
    public int Workers { get; init; }
    public int StorageCapacity { get; init; }
    public int Beds { get; init; }
    public HarvestDef? Harvest { get; init; }
    /// <summary>Workers cannot work here without tools (otherwise tools only speed them up).</summary>
    public bool ToolsRequired { get; init; }
    /// <summary>Default cap on the settlement stock of what this building makes; workers stop at it. Null = none.</summary>
    public int? StockLimit { get; init; }
    /// <summary>Needs restored by visiting the building (need id → amount per visit).</summary>
    public Dictionary<string, double> Services { get; init; } = new();
    /// <summary>Game seconds one visit takes.</summary>
    public double ServiceTime { get; init; }
    /// <summary>A need satisfied for everyone whose home is within <see cref="CoverageRadius"/>.</summary>
    public string? CoverageNeed { get; init; }
    public double CoverageRadius { get; init; }
}

public sealed record RoadDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double Width { get; init; }
    public double MinLength { get; init; }
    public double MaxLength { get; init; }
    public string Color { get; init; } = "#8b6b45";
    /// <summary>Walking speed multiplier on the road.</summary>
    public double SpeedMultiplier { get; init; } = 1;
}

public sealed record RaceDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Color { get; init; } = "#e8c39e";
    public double SpeedMultiplier { get; init; } = 1;
    public List<string> Names { get; init; } = [];
}

public sealed record PopulationSettings
{
    /// <summary>Base walking speed, metres per game second.</summary>
    public double WalkSpeed { get; init; }
    public int CarryCapacity { get; init; }
    /// <summary>While construction sites exist, at least this many settlers stay free for building.</summary>
    public int MinBuilders { get; init; }
    public int MaxBuildersPerSite { get; init; }
    /// <summary>How close (metres) a settler must be to a building entrance to use it.</summary>
    public double InteractDistance { get; init; }
    /// <summary>Game seconds an idle settler waits before looking for work again.</summary>
    public double IdleWait { get; init; }
    /// <summary>Share of construction materials returned when a finished building is demolished.</summary>
    public double DemolishRefund { get; init; }
    /// <summary>Resource that workers equip as tools.</summary>
    public string ToolResource { get; init; } = "";
    /// <summary>Work seconds one tool lasts.</summary>
    public double ToolLifetime { get; init; }
    /// <summary>Work speed bonus with tools in buildings that do not require them (0.5 = +50 %).</summary>
    public double ToolBonus { get; init; }
    /// <summary>Game seconds to eat or use one unit of a consumable.</summary>
    public double ConsumeTime { get; init; }
}

public sealed record StartBuilding
{
    public string Id { get; init; } = "";
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public double Rotation { get; init; }
}

public sealed record StartSettings
{
    public string Race { get; init; } = "";
    public int Settlers { get; init; }
    public List<StartBuilding> Buildings { get; init; } = [];
    public Dictionary<string, int> Resources { get; init; } = new();
}

public sealed record NoiseSettings
{
    /// <summary>Noise frequency per map cell.</summary>
    public double Scale { get; init; }
    public int Octaves { get; init; }
    public double Persistence { get; init; } = 0.5;
}

public sealed record ElevationLevels
{
    public double DeepWater { get; init; }
    public double Water { get; init; }
    public double Beach { get; init; }
    public double Hills { get; init; }
    public double Mountain { get; init; }
}

public sealed record RiverSettings
{
    public int Count { get; init; }
    public double MinSourceHeight { get; init; }
    public int MaxLength { get; init; }
    public int MinLength { get; init; }
}

/// <summary>Which terrain id each generated band maps to.</summary>
public sealed record TerrainMapping
{
    public string DeepWater { get; init; } = "";
    public string Water { get; init; } = "";
    public string Beach { get; init; } = "";
    public string Grass { get; init; } = "";
    public string Forest { get; init; } = "";
    public string Hills { get; init; } = "";
    public string Mountain { get; init; } = "";
    public string River { get; init; } = "";
}

/// <summary>Natural resource placed on cells of one terrain type.</summary>
public sealed record DepositRule
{
    public string Resource { get; init; } = "";
    public string Terrain { get; init; } = "";
    /// <summary>Fraction of matching cells that get a deposit (0..1).</summary>
    public double Chance { get; init; }
    public int Amount { get; init; }
    /// <summary>Terrain the cell turns into when exhausted (e.g. cleared forest → grass). Null keeps it.</summary>
    public string? DepletedTerrain { get; init; }
}

public sealed record WorldGenSettings
{
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>Size of one internal map cell in metres. The grid is never shown to the player.</summary>
    public double CellSize { get; init; }
    public NoiseSettings Elevation { get; init; } = new();
    public NoiseSettings Moisture { get; init; } = new();
    public ElevationLevels Levels { get; init; } = new();
    public double ForestMoisture { get; init; }
    public RiverSettings Rivers { get; init; } = new();
    public TerrainMapping Terrain { get; init; } = new();
    /// <summary>Side of the square area (metres) that must be fully buildable at the start position.</summary>
    public double StartAreaSize { get; init; }
    public List<DepositRule> Deposits { get; init; } = [];
}

/// <summary>Everything the definition files contain, before validation.</summary>
public sealed record DefSet
{
    public List<TerrainDef> Terrains { get; init; } = [];
    public List<ResourceCategoryDef> ResourceCategories { get; init; } = [];
    public List<ResourceDef> Resources { get; init; } = [];
    public List<BuildingCategoryDef> Categories { get; init; } = [];
    public List<BuildingDef> Buildings { get; init; } = [];
    public List<RoadDef> Roads { get; init; } = [];
    public List<RaceDef> Races { get; init; } = [];
    public WorldGenSettings WorldGen { get; init; } = new();
    public PopulationSettings Population { get; init; } = new();
    public StartSettings Start { get; init; } = new();
    public List<RecipeDef> Recipes { get; init; } = [];
    public NeedsSettings Needs { get; init; } = new();
    public CalendarSettings Calendar { get; init; } = new();
}

/// <summary>A production recipe: workers turn inputs (from the building's input buffer) into outputs.</summary>
public sealed record RecipeDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Building that runs the recipe (one recipe per building for now).</summary>
    public string Building { get; init; } = "";
    public Dictionary<string, int> Inputs { get; init; } = new();
    public Dictionary<string, int> Outputs { get; init; } = new();
    /// <summary>Worker-seconds per cycle at full efficiency.</summary>
    public double WorkTime { get; init; }
}

public enum NeedKind
{
    /// <summary>Eat/use a resource that has a value for this need (see <see cref="ResourceDef.Needs"/>).</summary>
    Consume,
    /// <summary>Visit a building that offers it as a service.</summary>
    Visit,
    /// <summary>Satisfied while the settler has a home.</summary>
    Home,
    /// <summary>Satisfied while the settler's home is covered by a building (e.g. a watchtower).</summary>
    Coverage,
}

public sealed record NeedDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public NeedKind Kind { get; init; }
    /// <summary>Loss per game day (needs range 0..1). Passive needs also recover at this rate.</summary>
    public double DecayPerDay { get; init; }
    /// <summary>Settlers act on the need when it drops below this value (active needs only).</summary>
    public double SeekBelow { get; init; }
    /// <summary>Share in mood.</summary>
    public double Weight { get; init; } = 1;
    /// <summary>At zero the settler loses health (food, water).</summary>
    public bool Vital { get; init; }
    /// <summary>Consume needs only: the resource is carried home and used there (firewood).</summary>
    public bool AtHome { get; init; }
}

public sealed record HealthSettings
{
    /// <summary>Health lost per game day while any vital need is at zero.</summary>
    public double DamagePerDay { get; init; }
    /// <summary>Health regained per game day while vital needs are above <see cref="RecoverAbove"/>.</summary>
    public double RecoveryPerDay { get; init; }
    public double RecoverAbove { get; init; }
}

public sealed record MoodSettings
{
    /// <summary>Work speed at mood 0; it rises linearly to 1 at mood 1.</summary>
    public double MinEfficiency { get; init; } = 1;
}

public sealed record ImmigrationSettings
{
    public double IntervalDays { get; init; }
    public double MinMood { get; init; }
    public int MaxPerArrival { get; init; }
    /// <summary>Food units (sum of food values) in storage required per current settler.</summary>
    public double MinFoodPerSettler { get; init; }
}

public sealed record NeedsSettings
{
    public List<NeedDef> Needs { get; init; } = [];
    public HealthSettings Health { get; init; } = new();
    public MoodSettings Mood { get; init; } = new();
    public ImmigrationSettings Immigration { get; init; } = new();
    /// <summary>Need whose lack means famine (shown to the player).</summary>
    public string FoodNeed { get; init; } = "";
}

public sealed record CalendarSettings
{
    public double SecondsPerDay { get; init; }
    public int DaysPerYear { get; init; }
    /// <summary>Days of economy statistics kept.</summary>
    public int StatsDays { get; init; }
}
