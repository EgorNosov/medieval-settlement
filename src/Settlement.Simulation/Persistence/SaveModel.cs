using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;

namespace Settlement.Simulation.Persistence;

// Plain data written to save files. Everything is ids, numbers and strings, so the format does not
// depend on the object graph of the running simulation. Change the shape only together with
// SaveFile.FormatVersion and a migration (docs/ARCHITECTURE.md §7).

/// <summary>Short description of a save, readable without unpacking the body (slot lists).</summary>
public sealed record SaveHeader
{
    public int Version { get; init; }
    public ulong Seed { get; init; }
    public long Tick { get; init; }
    public long Day { get; init; }
    public int Population { get; init; }
    public bool Creative { get; init; }
    /// <summary>What the neighbours call the settlement (Ф9); null in older files.</summary>
    public string? Nickname { get; init; }
    /// <summary>When the file was written, as the presentation layer formatted it (not used by the simulation).</summary>
    public string SavedAt { get; init; } = "";
    /// <summary>Lower-case hex SHA-256 of the compressed body.</summary>
    public string Checksum { get; init; } = "";
}

public sealed class SaveModel
{
    public ulong Seed { get; set; }
    public long Tick { get; set; }
    /// <summary>Hash of the soil layer, which the generator makes from the seed and the data and nothing changes later.
    /// A mismatch means the map data changed since the game was saved.</summary>
    public string MapFingerprint { get; set; } = "";
    public WorldData World { get; set; } = new();
}

public sealed class WorldData
{
    public long Day { get; set; }
    public long LastArrivalDay { get; set; }
    // Format 24 (families С3).
    public long LastFamilyDay { get; set; } = -1;
    public long LastSkillDay { get; set; } = -1;
    public bool ForestWarned { get; set; }
    public long LastForestDay { get; set; } = -1;
    public List<Clan>? Clans { get; set; }
    public List<MasterRecord>? Masters { get; set; }
    // Format 28 (old age).
    public List<Ancestor>? Ancestors { get; set; }
    public long LastAgeDay { get; set; } = -1;
    // Format 29 (council of elders).
    public bool HasCouncil { get; set; }
    public WeddingDay? Wedding { get; set; }
    public long LastWeddingFeast { get; set; } = -1000;
    public bool Famine { get; set; }
    public bool EatSeed { get; set; }
    public bool ThreatsEnabled { get; set; }
    public CreativeData Creative { get; set; } = new();
    public int NextBuildingId { get; set; }
    public int NextRoadId { get; set; }
    public int NextSettlerId { get; set; }
    public int NextCaravanId { get; set; }
    public int NextEnemyId { get; set; }
    public int NextRaidId { get; set; }
    public int NextSquadId { get; set; }

    public string Terrain { get; set; } = "";
    public string DepositResources { get; set; } = "";
    public string DepositAmounts { get; set; } = "";
    public List<int> ReservedDeposits { get; set; } = [];
    /// <summary>Format 14: planted cells and the day (with its fraction) each is grown.</summary>
    public SortedDictionary<int, double> Saplings { get; set; } = [];
    /// <summary>Cells marked to be forest (format 15).</summary>
    public List<int> Grove { get; set; } = [];

    public List<BuildingData> Buildings { get; set; } = [];
    public List<RoadData> Roads { get; set; } = [];
    /// <summary>Ruins (stage R9d); missing in older saves.</summary>
    public List<RuinData> Ruins { get; set; } = [];
    public List<SettlerData> Settlers { get; set; } = [];
    /// <summary>Settlers away with embassies (format 13); empty in older saves.</summary>
    public List<SettlerData> Away { get; set; } = [];

    /// <summary>The dead not buried yet (format 21); none in older saves.</summary>
    public List<BodyData> Bodies { get; set; } = [];

    public ClimateData Climate { get; set; } = new();
    public ResearchData Research { get; set; } = new();
    public StatsData Stats { get; set; } = new();
    public MarketData Market { get; set; } = new();
    public SortedDictionary<string, TradeOrder> TradeOrders { get; set; } = new(StringComparer.Ordinal);
    public List<CaravanData> Caravans { get; set; } = [];
    public long LastCaravanDay { get; set; }
    public TradeRecord? LastTrade { get; set; }

    public List<EnemyData> Enemies { get; set; } = [];
    public List<RaidData> Raids { get; set; } = [];
    public List<SquadData> Squads { get; set; } = [];
    public List<LogEntry> EventLog { get; set; } = [];
    public SortedDictionary<string, long> EventLastDay { get; set; } = new(StringComparer.Ordinal);
    public long LastThreatDay { get; set; }
    public List<string> ForcedEvents { get; set; } = [];
    public long LastEventRollDay { get; set; }
    /// <summary>Race of the founders (format 3; migration fills it in from the first settler).</summary>
    public string PlayerRace { get; set; } = "";
    /// <summary>Level of difficulty (format 10; empty in older files: the default one).</summary>
    public string Difficulty { get; set; } = "";
    /// <summary>Factions, requests and offers (format 2; null in files migrated from format 1).</summary>
    public Diplomacy.DiplomacyState? Diplomacy { get; set; }
}

public sealed class CreativeData
{
    public bool Enabled { get; set; }
    public bool InfiniteResources { get; set; }
    public int? Season { get; set; }
    public int? Weather { get; set; }
    public double? Snow { get; set; }
    public Settlement.Core.Defs.DayPhase? TimeOfDay { get; set; }
    // Format 8 (redesign R10).
    public double? Intensity { get; set; }
    public double? Wind { get; set; }
    public double? WindAngle { get; set; }
}

public sealed class SiteData
{
    public SortedDictionary<string, int> Required { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Delivered { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Incoming { get; set; } = new(StringComparer.Ordinal);
    public double WorkRequired { get; set; }
    public double WorkDone { get; set; }
}

public sealed class StockData
{
    public int Capacity { get; set; }
    public SortedDictionary<string, int> Amounts { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> ReservedOut { get; set; } = new(StringComparer.Ordinal);
    public int ReservedIn { get; set; }
    public SortedDictionary<string, double> Spoiling { get; set; } = new(StringComparer.Ordinal);
}

public sealed class FieldData
{
    public string Crop { get; set; } = "";
    public string? Growing { get; set; }
    public FieldStage Stage { get; set; }
    public double Growth { get; set; }
    public double Health { get; set; }
    public int Remaining { get; set; }
    public bool Claimed { get; set; }
    public double Fertility { get; set; }
    public double AreaM2 { get; set; }
    public double Soil { get; set; } = 1;
    public string? LastCrop { get; set; }
    public double Sown { get; set; } = 1;
    public bool Resting { get; set; }
}

public sealed class BuildingData
{
    public int Id { get; set; }
    public string Def { get; set; } = "";
    public Vec2 Position { get; set; }
    public double Rotation { get; set; }
    public SiteData? Site { get; set; }
    public SiteData? Upgrade { get; set; }
    public SiteData? Repair { get; set; }
    public int Level { get; set; }
    public FieldData? Field { get; set; }
    public StockData? Storage { get; set; }
    public StockData? Input { get; set; }
    public StockData? Output { get; set; }
    public List<int> Workers { get; set; } = [];
    public List<int> Residents { get; set; } = [];
    public List<int> Garrison { get; set; } = [];
    /// <summary>Format 21: who lies at a cemetery.</summary>
    public List<Grave>? Graves { get; set; }
    public World.WorkStatus Status { get; set; }
    public bool Unreachable { get; set; }
    public double Hp { get; set; }
    public double Fire { get; set; }
    public long HearthUntil { get; set; }
    public double Wear { get; set; }
    public double Scorch { get; set; }
    public double DefenseCooldown { get; set; }
    public int Priority { get; set; }
    public int WorkerLimit { get; set; }
    public bool Paused { get; set; }
    public int? StockLimit { get; set; }
    /// <summary>Since v9: the farm reckons its own limit.</summary>
    public bool AutoLimit { get; set; }
    public bool Replant { get; set; }
    /// <summary>Missing in saves before stage R9c: normal.</summary>
    public Buildings.RepairPriority RepairPriority { get; set; } = Buildings.RepairPriority.Normal;
}

public sealed class RuinData
{
    public int Id { get; set; }
    public string Def { get; set; } = "";
    public int Level { get; set; }
    public Vec2 Position { get; set; }
    public double Rotation { get; set; }
    public long Day { get; set; }
    public string Cause { get; set; } = "";
    public SiteData? Clearing { get; set; }
}

public sealed class RoadData
{
    public int Id { get; set; }
    public string Def { get; set; } = "";
    public Vec2 Start { get; set; }
    public Vec2 End { get; set; }
}

public sealed class SoldierData
{
    public string Unit { get; set; } = "";
    public int Squad { get; set; }
    public bool OnDuty { get; set; }
    public int? GarrisonedIn { get; set; }
    public double Cooldown { get; set; }
    public int? Target { get; set; }
    public double RepathTimer { get; set; }
    public Vec2 PathGoal { get; set; }
}

public sealed class SettlerData
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Race { get; set; } = "";
    /// <summary>Visual appearance type; null in saves before format 4 (derived from the seed on load).</summary>
    public Appearance? Appearance { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 PreviousPosition { get; set; }
    public int? Home { get; set; }
    public int? Workplace { get; set; }
    public string? CargoResource { get; set; }
    public int CargoAmount { get; set; }
    public List<TaskStep> Plan { get; set; } = [];
    public int StepIndex { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    public double Timer { get; set; }
    public bool StepStarted { get; set; }
    public SettlerActivity Activity { get; set; }
    public List<Reservation> Reservations { get; set; } = [];
    public double[] Needs { get; set; } = [];
    public double Health { get; set; }
    public double Mood { get; set; }
    public double Efficiency { get; set; }
    public double ToolLife { get; set; }
    public SoldierData? Soldier { get; set; }
    public string? Disease { get; set; }
    public double DiseaseLeft { get; set; }
    public double ImmuneUntilDay { get; set; }
    public bool Hiding { get; set; }
    public string? HarmCause { get; set; }
    public int? Embassy { get; set; }
    // Format 14 (factions Ф4).
    public int Journeys { get; set; }
    public bool Herbalist { get; set; }
    // Format 15 (factions Ф5).
    public string? Craft { get; set; }
    public int? Spouse { get; set; }
    // Format 21 (realism С2).
    public Wound? Wound { get; set; }
    public bool Lame { get; set; }
    public string? Scar { get; set; }
    public double Grief { get; set; }
    public int? GriefFor { get; set; }
    // Format 22 (ideas after С2).
    public int? Carrier { get; set; }
    public long? MemorialDay { get; set; }
    // Format 23 (realism С3): null in older games, see Snapshot.
    public Sex? Sex { get; set; }
    public double? Born { get; set; }
    // Format 24 (families).
    public int? Mother { get; set; }
    public int? Father { get; set; }
    public int? Betrothed { get; set; }
    public long WeddingDay { get; set; }
    public double? DueAt { get; set; }
    public int? ExpectsFrom { get; set; }
    public double? LastBirthAt { get; set; }
    public double LyingInUntil { get; set; }
    public bool Nursed { get; set; }
    public string? Namesake { get; set; }
    public long? CelebratedDay { get; set; }
    // Format 25 (childhood).
    public int? Guardian { get; set; }
    public double NextChoreAt { get; set; }
    // Format 26 (trades).
    public SortedDictionary<string, double>? Skills { get; set; }
    public SortedDictionary<string, int>? Deeds { get; set; }
    public double SecretWork { get; set; }
    public int? Teacher { get; set; }
    public double NextLessonAt { get; set; }
    public int? Clan { get; set; }
    // Format 28 (old age).
    public double? FadesUntil { get; set; }
    // Format 29 (farewells and what the old leave).
    public List<int>? Farewells { get; set; }
    public Heirloom? Heirloom { get; set; }
    public Nickname? Nickname { get; set; }
    public double Temper { get; set; } = 0.65;
}

public sealed class BodyData
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Race { get; set; } = "";
    public Appearance Appearance { get; set; }
    public int? Age { get; set; }
    public Vec2 Position { get; set; }
    public double DiedAt { get; set; }
    public string Cause { get; set; } = "";
    public int? Bearer { get; set; }
    public bool Carried { get; set; }
}

public sealed class ClimateData
{
    public int Season { get; set; }
    public int Weather { get; set; }
    public long WeatherDay { get; set; }
    // Format 5 (redesign R7): snow and ice. Null in older saves: the loader replays the climate.
    public long? CoverDay { get; set; }
    public double? SnowBefore { get; set; }
    public double? Snow { get; set; }
    public double? IceBefore { get; set; }
    public double? Ice { get; set; }
    // Format 8 (redesign R10): weather fronts. Null in older saves: the loader holds the saved
    // weather at its middle strength with a wind from the seed.
    public WeatherSpellData? From { get; set; }
    public WeatherSpellData? To { get; set; }
    public long ChangeStart { get; set; }
    public long ChangeTicks { get; set; } = 1;
    public WeatherSpellData? Next { get; set; }
    public long NextStart { get; set; }
    // Stage R10c; missing (0) in earlier format 8 saves: the ground follows within a second.
    public double Wet { get; set; }
    public int SnowStage { get; set; }
    public Settlement.Simulation.Climate.IceState IceState { get; set; }
}

public sealed class WeatherSpellData
{
    public int Weather { get; set; }
    public double Intensity { get; set; }
    public double WindAngle { get; set; }
    public double Wind { get; set; }
}

public sealed class ResearchData
{
    public string? Current { get; set; }
    public SortedDictionary<string, double> Progress { get; set; } = new(StringComparer.Ordinal);
    public List<string> Done { get; set; } = [];
}

public sealed class StatsData
{
    public SortedDictionary<string, int> ProducedToday { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> ConsumedToday { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> ProducedTotal { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> ConsumedTotal { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> SpoiledToday { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> SpoiledTotal { get; set; } = new(StringComparer.Ordinal);
    public int ArrivalsToday { get; set; }
    public int DeathsToday { get; set; }
    public int TotalArrivals { get; set; }
    public int TotalDeaths { get; set; }
    public int TotalBirths { get; set; }
    public List<DayData> History { get; set; } = [];
}

public sealed class DayData
{
    public long Day { get; set; }
    public SortedDictionary<string, int> Produced { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Consumed { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> Spoiled { get; set; } = new(StringComparer.Ordinal);
    public int Population { get; set; }
    public int Arrivals { get; set; }
    public int Deaths { get; set; }
    public double AverageMood { get; set; }
    public double AverageHealth { get; set; }
    public double FoodStock { get; set; }
    /// <summary>Missing in saves made before stage R12c: that day's stock is not known.</summary>
    public SortedDictionary<string, int> Stock { get; set; } = new(StringComparer.Ordinal);

    public static DayData From(DayRecord r) => new()
    {
        Day = r.Day,
        Produced = new(r.Produced.ToDictionary(), StringComparer.Ordinal),
        Consumed = new(r.Consumed.ToDictionary(), StringComparer.Ordinal),
        Spoiled = new(r.Spoiled.ToDictionary(), StringComparer.Ordinal),
        Population = r.Population,
        Arrivals = r.Arrivals,
        Deaths = r.Deaths,
        AverageMood = r.AverageMood,
        AverageHealth = r.AverageHealth,
        FoodStock = r.FoodStock,
        Stock = new(r.Stock.ToDictionary(), StringComparer.Ordinal),
    };

    public DayRecord ToRecord() => new()
    {
        Day = Day,
        Produced = new SortedDictionary<string, int>(Produced, StringComparer.Ordinal),
        Consumed = new SortedDictionary<string, int>(Consumed, StringComparer.Ordinal),
        Spoiled = new SortedDictionary<string, int>(Spoiled, StringComparer.Ordinal),
        Population = Population,
        Arrivals = Arrivals,
        Deaths = Deaths,
        AverageMood = AverageMood,
        AverageHealth = AverageHealth,
        FoodStock = FoodStock,
        Stock = new SortedDictionary<string, int>(Stock, StringComparer.Ordinal),
    };
}

public sealed class MarketData
{
    public SortedDictionary<string, double> SellFactor { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, double> BuyFactor { get; set; } = new(StringComparer.Ordinal);
    public double CoinBalance { get; set; }
    public long LastRecoveryDay { get; set; }
}

public sealed class CaravanData
{
    public int Id { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 PreviousPosition { get; set; }
    public Vec2 Exit { get; set; }
    public int Post { get; set; }
    public CaravanPhase Phase { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    public double Timer { get; set; }
    public SortedDictionary<string, int> Goods { get; set; } = new(StringComparer.Ordinal);
    public string? Faction { get; set; }
}

public sealed class EnemyData
{
    public int Id { get; set; }
    public string Def { get; set; } = "";
    public int Raid { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 PreviousPosition { get; set; }
    public double Hp { get; set; }
    public double Cooldown { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    public Vec2 PathGoal { get; set; }
    public double RepathTimer { get; set; }
    public bool Leaving { get; set; }
    public double Stealing { get; set; }
    public string? LootResource { get; set; }
    public int LootAmount { get; set; }
    public int? TargetSettler { get; set; }
    public int? TargetBuilding { get; set; }
}

public sealed class RaidData
{
    public int Id { get; set; }
    public string EventId { get; set; } = "";
    public string Enemy { get; set; } = "";
    public Vec2 Exit { get; set; }
    public double StartSeconds { get; set; }
    public List<int> Members { get; set; } = [];
    public RaidPhase Phase { get; set; }
    public int Killed { get; set; }
    public int InitialCount { get; set; }
    public SortedDictionary<string, int> Stolen { get; set; } = new(StringComparer.Ordinal);
    public string? Faction { get; set; }
}

public sealed class SquadData
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Home { get; set; }
    public List<int> Members { get; set; } = [];
    public SquadOrder Order { get; set; } = SquadOrder.None;
    public bool Levy { get; set; }
}
