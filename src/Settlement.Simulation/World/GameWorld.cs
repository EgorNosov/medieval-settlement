using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Construction;
using Settlement.Simulation.Creative;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.Research;
using Settlement.Simulation.Resources;
using Settlement.Simulation.Roads;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;

namespace Settlement.Simulation.World;

public enum PlacementError
{
    None,
    UnknownDefinition,
    OutOfBounds,
    BlockedTerrain,
    BlockedByResource,
    OverlapsBuilding,
    OverlapsRoad,
    TooShort,
    TooLong,
    NotFound,
    CannotMoveCompleted,
    /// <summary>The request does not apply here (not a field, maximum level, nothing to trade…).</summary>
    NotAvailable,
    /// <summary>The technology it needs is not researched yet.</summary>
    Locked,
    /// <summary>Goods it needs are not in storage.</summary>
    NotEnoughResources,
    /// <summary>No settler can be taken for it.</summary>
    NoOneAvailable,
    /// <summary>A ruin lies there (stage R9d): clear it first, or restore the building.</summary>
    OverlapsRuin,
}

/// <summary>
/// Complete simulation state: terrain, deposits, buildings (placement + runtime state), roads,
/// settlers and the navigation grid. Mutation happens only through commands and systems;
/// the UI uses the read-only queries.
/// </summary>
public sealed class GameWorld
{
    // SortedDictionary keeps iteration order stable (determinism rule).
    private readonly SortedDictionary<int, Building> _buildings = new();
    private readonly SortedDictionary<int, BuildingState> _states = new();
    private readonly SortedDictionary<int, Road> _roads = new();
    private readonly SortedDictionary<int, Settler> _settlers = new();
    private readonly SortedDictionary<int, Settler> _away = new();
    private readonly SortedDictionary<int, Ruin> _ruins = new();
    private int _nextBuildingId = 1;
    private int _nextRoadId = 1;
    private int _nextSettlerId = 1;

    /// <param name="factions">Ids of the factions in this game; null = all of them.</param>
    public GameWorld(DefDatabase defs, TerrainMap map, ulong seed, IReadOnlyCollection<string>? factions = null)
    {
        Defs = defs;
        Map = map;
        Seed = seed;
        Nav = new NavGrid(map.Width, map.Height, map.CellSize);
        EnemyNav = new NavGrid(map.Width, map.Height, map.CellSize);
        _groundCost = new float[map.Width * map.Height];
        _groundKind = new GroundKind[map.Width * map.Height];
        ThreatsEnabled = defs.Threats.Enabled;
        PlayerRace = defs.Start.Race;
        Difficulty = defs.DefaultDifficulty;
        var cheapestTerrain = defs.Terrains.Where(t => t.Walkable).Select(t => t.MoveCost).DefaultIfEmpty(1).Min();
        var fastestRoad = defs.Roads.Select(r => r.SpeedMultiplier).DefaultIfEmpty(1).Max();
        Nav.MinCost = (float)Math.Min(cheapestTerrain, cheapestTerrain / fastestRoad);
        EnemyNav.MinCost = Nav.MinCost;
        RecomputeNav(0, 0, map.Width - 1, map.Height - 1);
        SetUpFactions(factions);
    }

    /// <summary>The chosen factions of diplomacy.json at their starting values, with their towns on the world map.</summary>
    private void SetUpFactions(IReadOnlyCollection<string>? chosen)
    {
        if (chosen?.FirstOrDefault(id => Defs.Factions.All(f => f.Id != id)) is { } unknown) throw new KeyNotFoundException($"unknown faction '{unknown}'");
        if (!Defs.Diplomacy.Enabled) return;
        var present = Defs.Factions.Where(f => chosen is null || chosen.Contains(f.Id)).ToList();
        var towns = WorldMapRules.Settle(Defs, Seed);
        Diplomacy.Absent.AddRange(Defs.Factions.Except(present).Select(f => f.Id));
        foreach (var def in present)
        {
            var f = new Faction
            {
                Id = def.Id,
                Towns = towns[def.Id],
                Home = RoadEnd(towns[def.Id][0].Position),
                Attitude = def.BaseAttitude,
                Strength = def.Population * def.MilitaryShare,
                Wealth = def.Wealth,
            };
            foreach (var other in present.Where(o => o.Id != def.Id))
                f.Relations[other.Id] = def.Relations.GetValueOrDefault(other.Id, other.Relations.GetValueOrDefault(def.Id));
            Diplomacy.Factions.Add(f);
        }
    }

    /// <summary>
    /// Where the road from a place of the world map comes onto the local map: of the walkable edge cells
    /// from which the start is reachable, the one nearest to the point where that direction meets the edge.
    /// </summary>
    public Vec2 RoadEnd(Vec2 worldPlace)
    {
        var start = Map.StartPosition;
        var region = Nav.RegionOf(start);
        var way = worldPlace - WorldMapRules.PlayerPlace(Defs);
        var (hw, hh) = (Map.WorldWidth / 2, Map.WorldHeight / 2);
        var reach = Math.Min(Math.Abs(way.X) < 1e-9 ? double.MaxValue : hw / Math.Abs(way.X), Math.Abs(way.Y) < 1e-9 ? double.MaxValue : hh / Math.Abs(way.Y));
        var point = reach == double.MaxValue ? new Vec2(hw, 0) : new Vec2(hw, hh) + way * reach;
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        void Try(int x, int y)
        {
            if (!EnemyNav.IsGround(x, y) || (region >= 0 && Nav.RegionOf(x, y) != region)) return;
            var p = Map.CellCenter(x, y);
            var d = p.DistanceTo(point);
            if (d < bestDistance) { bestDistance = d; best = p; }
        }
        for (var x = 0; x < Map.Width; x++) { Try(x, 0); Try(x, Map.Height - 1); }
        for (var y = 1; y < Map.Height - 1; y++) { Try(0, y); Try(Map.Width - 1, y); }
        return best ?? EdgeEntry(start) ?? start;
    }

    public DefDatabase Defs { get; }
    public TerrainMap Map { get; }
    public NavGrid Nav { get; }
    /// <summary>Navigation for enemies: like <see cref="Nav"/> but gates are closed.</summary>
    public NavGrid EnemyNav { get; }
    public ulong Seed { get; }

    // ----- Settlement-wide state -----
    public EconomyStats Stats { get; } = new();
    /// <summary>Current game day (0-based), advanced by the stats system.</summary>
    public long Day { get; internal set; }
    public long LastArrivalDay { get; internal set; }
    // ----- Families (С3) -----
    public long LastFamilyDay { get; internal set; } = -1;
    public long LastSkillDay { get; internal set; } = -1;
    /// <summary>The player has been told that the forest is running out (until it is enough again).</summary>
    public bool ForestWarned { get; internal set; }
    public long LastForestDay { get; internal set; } = -1;
    /// <summary>Families that have a name, by the settler their line begins with.</summary>
    public SortedDictionary<int, Clan> Clans { get; } = [];
    /// <summary>Living masters by trade, as they were last seen.</summary>
    public List<MasterRecord> Masters { get; } = [];
    /// <summary>Everybody who died here, by settler id, for the family trees.</summary>
    public SortedDictionary<int, Ancestor> Ancestors { get; } = [];
    /// <summary>The last day nicknames were given.</summary>
    public long LastAgeDay { get; internal set; } = -1;
    /// <summary>The respected old sit in council (С3).</summary>
    public bool HasCouncil { get; internal set; }
    /// <summary>The last day with weddings.</summary>
    public WeddingDay? Wedding { get; internal set; }
    /// <summary>Day of the last wedding everybody celebrated.</summary>
    public long LastWeddingFeast { get; internal set; } = -1000;
    /// <summary>Someone is starving and there is no food in storage.</summary>
    public bool Famine { get; internal set; }
    public ClimateState Climate { get; } = new();
    /// <summary>Creative mode settings (stage 6).</summary>
    public CreativeState Creative { get; } = new();
    public ResearchState Research { get; } = new();
    /// <summary>Building combinations in force (stage R5); derived from the buildings, not saved.</summary>
    public ComboState Combos { get; } = new();
    public Market Market { get; } = new();
    /// <summary>The race the player's settlement was founded by (chosen in a new game).</summary>
    public string PlayerRace { get; internal set; } = "";
    /// <summary>How forgiving this game is (chosen in a new game).</summary>
    public DifficultyDef Difficulty { get; internal set; }
    /// <summary>What 100 m² of a crop yield in this game, before soil and weather.</summary>
    public double YieldPer100M2(CropDef crop) => crop.YieldPer100M2 * Difficulty.Harvest;
    /// <summary>Factions, their requests and offers (stage 7).</summary>
    public DiplomacyState Diplomacy { get; internal set; } = new();
    /// <summary>Player trade orders by resource.</summary>
    public SortedDictionary<string, TradeOrder> TradeOrders { get; } = new(StringComparer.Ordinal);
    public List<Caravan> Caravans { get; } = [];
    public long LastCaravanDay { get; internal set; }
    internal int NextCaravanId { get; set; } = 1;
    /// <summary>What the last caravan bought and sold (shown in the trade panel).</summary>
    public TradeRecord? LastTrade { get; internal set; }

    // ----- Threats and military (stage 5) -----
    private readonly SortedDictionary<int, Enemy> _enemies = new();
    /// <summary>Random events happen (off in tests and peaceful games).</summary>
    public bool ThreatsEnabled { get; set; }
    public IEnumerable<Enemy> Enemies => _enemies.Values;
    public int EnemyCount => _enemies.Count;
    public Enemy? GetEnemy(int id) => _enemies.GetValueOrDefault(id);
    public List<Raid> Raids { get; } = [];
    public SortedDictionary<int, Squad> Squads { get; } = new();
    internal int NextEnemyId { get; set; } = 1;
    internal int NextRaidId { get; set; } = 1;
    internal int NextSquadId { get; set; } = 1;
    /// <summary>Recent random events, oldest first.</summary>
    public List<LogEntry> EventLog { get; } = [];
    /// <summary>Day each event last happened.</summary>
    public SortedDictionary<string, long> EventLastDay { get; } = new(StringComparer.Ordinal);
    /// <summary>Day of the last event of any kind (quiet days follow it).</summary>
    public long LastThreatDay { get; internal set; } = -1000;
    /// <summary>Events asked for by <c>TriggerEventCommand</c>; the event system starts them on its next run.</summary>
    public List<string> ForcedEvents { get; } = [];
    /// <summary>Day the event roll last ran.</summary>
    public long LastEventRollDay { get; internal set; } = -1;

    public IEnumerable<Building> Buildings => _buildings.Values;
    public IEnumerable<Road> Roads => _roads.Values;
    public IEnumerable<Settler> Settlers => _settlers.Values;
    public int BuildingCount => _buildings.Count;
    public int RoadCount => _roads.Count;
    public int SettlerCount => _settlers.Count;

    public Building? GetBuilding(BuildingId id) => _buildings.GetValueOrDefault(id.Value);

    /// <summary>Ruins of destroyed buildings (stage R9d), by id.</summary>
    public IEnumerable<Ruin> Ruins => _ruins.Values;
    public int RuinCount => _ruins.Count;
    public Ruin? GetRuin(BuildingId id) => _ruins.GetValueOrDefault(id.Value);
    public BuildingState? GetState(BuildingId id) => _states.GetValueOrDefault(id.Value);
    public Road? GetRoad(RoadId id) => _roads.GetValueOrDefault(id.Value);
    /// <summary>Settlers away with an embassy (factions stage Ф3): alive, but nowhere on this map. Their beds wait for them.</summary>
    public IEnumerable<Settler> Away => _away.Values;
    public int AwayCount => _away.Count;
    public Settler? GetAway(SettlerId id) => _away.GetValueOrDefault(id.Value);
    public Settler? GetSettler(SettlerId id) => _settlers.GetValueOrDefault(id.Value);

    public bool IsComplete(BuildingId id) => GetState(id)?.IsComplete ?? false;

    // =====================================================================
    // Placement queries
    // =====================================================================

    public OrientedRect BuildingFootprint(BuildingDef def, Vec2 position, double rotation) =>
        new(position, def.Width, def.Depth, rotation);

    public PlacementError CheckBuildingPlacement(string defId, Vec2 position, double rotation, BuildingId? ignore = null)
    {
        if (!Defs.TryGetBuilding(defId, out var def)) return PlacementError.UnknownDefinition;
        if (!Research.IsDone(def.RequiresTech)) return PlacementError.Locked;
        var rect = BuildingFootprint(def, position, rotation);

        var terrain = CheckTerrain(rect);
        if (terrain != PlacementError.None) return terrain;

        foreach (var b in _buildings.Values)
            if (b.Id != ignore && b.Footprint.Intersects(rect)) return PlacementError.OverlapsBuilding;
        foreach (var r in _roads.Values)
            if (r.Footprint.Intersects(rect)) return PlacementError.OverlapsRoad;
        foreach (var ruin in _ruins.Values)
            if (ruin.Footprint.Intersects(rect)) return PlacementError.OverlapsRuin;

        return PlacementError.None;
    }

    public PlacementError CheckMove(BuildingId id, Vec2 position, double rotation)
    {
        var b = GetBuilding(id);
        if (b is null) return PlacementError.NotFound;
        if (IsComplete(id)) return PlacementError.CannotMoveCompleted;
        return CheckBuildingPlacement(b.DefId, position, rotation, ignore: id);
    }

    public PlacementError CheckRoadPlacement(string defId, Vec2 start, Vec2 end)
    {
        if (!Defs.TryGetRoad(defId, out var def)) return PlacementError.UnknownDefinition;
        var length = start.DistanceTo(end);
        if (length < def.MinLength) return PlacementError.TooShort;
        if (length > def.MaxLength) return PlacementError.TooLong;

        var rect = OrientedRect.FromSegment(start, end, def.Width);
        var terrain = CheckTerrain(rect);
        if (terrain != PlacementError.None) return terrain;

        foreach (var b in _buildings.Values)
            if (b.Footprint.Intersects(rect)) return PlacementError.OverlapsBuilding;
        foreach (var ruin in _ruins.Values)
            if (ruin.Footprint.Intersects(rect)) return PlacementError.OverlapsRuin;

        // Roads may cross and join other roads.
        return PlacementError.None;
    }

    /// <summary>Topmost building whose footprint contains the point (highest id wins).</summary>
    public Building? FindBuildingAt(Vec2 point) =>
        _buildings.Values.LastOrDefault(b => b.Footprint.Contains(point));

    /// <summary>Ruin whose footprint contains the point (highest id wins).</summary>
    public Ruin? FindRuinAt(Vec2 point) =>
        _ruins.Values.LastOrDefault(r => r.Footprint.Contains(point));

    public Road? FindRoadAt(Vec2 point) =>
        _roads.Values.LastOrDefault(r => r.Footprint.Contains(point));

    /// <summary>Nearest settler within the radius; settlers hidden in buildings or towers are not on the map.</summary>
    public Settler? FindSettlerAt(Vec2 point, double radius = 1.5) =>
        _settlers.Values
            .Where(s => !s.Sheltered && s.Position.DistanceTo(point) <= radius)
            .OrderBy(s => s.Position.DistanceTo(point)).ThenBy(s => s.Id.Value)
            .FirstOrDefault();

    /// <summary>
    /// Samples the footprint at half-cell spacing (edges included) so no covered cell is skipped.
    /// </summary>
    private PlacementError CheckTerrain(OrientedRect rect)
    {
        foreach (var corner in rect.Corners())
            if (!Map.InWorldBounds(corner)) return PlacementError.OutOfBounds;

        var step = Map.CellSize / 2;
        var nx = Math.Max(1, (int)Math.Ceiling(rect.Width / step));
        var ny = Math.Max(1, (int)Math.Ceiling(rect.Depth / step));
        var resource = false;
        for (var j = 0; j <= ny; j++)
        for (var i = 0; i <= nx; i++)
        {
            var p = rect.ToWorld(new Vec2(-rect.Width / 2 + rect.Width * i / nx, -rect.Depth / 2 + rect.Depth * j / ny));
            var t = Map.TerrainAtWorld(p);
            if (t < 0) return PlacementError.OutOfBounds;
            if (!Defs.Terrain(t).Buildable) return PlacementError.BlockedTerrain;
            var (cx, cy) = Map.CellOf(p);
            if (Map.Deposits.HasDeposit(cx, cy)) resource = true;
        }
        return resource ? PlacementError.BlockedByResource : PlacementError.None;
    }

    // =====================================================================
    // Logistics queries
    // =====================================================================

    /// <summary>
    /// Walkable point just outside the building, preferring the entrance (+Y side), then the
    /// back and the two sides. Null when every side is blocked.
    /// </summary>
    public Vec2? AccessPoint(BuildingId id)
    {
        var b = GetBuilding(id);
        // A ruin is walked onto: builders clear it standing on it.
        if (b is null) return GetRuin(id) is { } ruin && Nav.IsGround(ruin.Position) ? ruin.Position : null;
        // Fields and other walkable buildings are worked from inside.
        if (Defs.Building(b.DefId).Walkable) return Nav.IsGround(b.Position) ? b.Position : null;
        var f = b.Footprint;
        var gap = Map.CellSize * 0.75 + 0.1;
        Span<Vec2> candidates =
        [
            new(0, f.Depth / 2 + gap), new(0, -f.Depth / 2 - gap),
            new(f.Width / 2 + gap, 0), new(-f.Width / 2 - gap, 0),
        ];
        foreach (var local in candidates)
        {
            var p = f.ToWorld(local);
            if (Map.InWorldBounds(p) && Nav.IsGround(p)) return p;
        }
        return null;
    }

    public IEnumerable<(Building Building, Stockpile Storage)> Storages()
    {
        foreach (var (id, state) in _states)
            if (state.Storage is { } s) yield return (_buildings[id], s);
    }

    public int StockTotal(string resource) => Storages().Sum(x => x.Storage.Amount(resource));
    /// <summary>
    /// Room settlers may fill with a resource: raw goods leave a share of every storage (population.json)
    /// to bread, firewood, tools and the like; wood and stone leave more, so the harvest finds room too.
    /// </summary>
    public int RoomFor(Stockpile storage, string resource)
    {
        if (storage.FoodOnly && Defs.FoodWorth(resource) <= 0) return 0;
        if (!Defs.IsRaw(resource)) return storage.FreeSpace;
        var settings = Defs.Population;
        var forFinished = storage.FreeSpace - (int)Math.Ceiling(storage.Capacity * settings.FinishedGoodsShare);
        var forOthers = storage.FoodOnly ? 0 : settings.KeptShare.Keys.Where(r => r != resource).Sum(r => KeptRoom(storage, r));
        var room = Defs.FoodWorth(resource) > 0 ? forFinished - forOthers
            : Math.Min(forFinished - forOthers, storage.FreeSpace - (int)Math.Ceiling(storage.Capacity * settings.FoodAndGoodsShare));
        var own = KeptRoom(storage, resource);
        return own > 0 ? Math.Max(room, Math.Min(own, forFinished)) : room;
    }

    /// <summary>What is still free of a resource's own place in a storage (population.json, keptShare).</summary>
    private int KeptRoom(Stockpile storage, string resource) =>
        Defs.Population.KeptShare.TryGetValue(resource, out var share) ? Math.Max(0, (int)Math.Ceiling(storage.Capacity * share) - storage.Amount(resource)) : 0;

    public int StorageCapacityTotal => Storages().Sum(x => x.Storage.Capacity);
    public int StorageUsedTotal => Storages().Sum(x => x.Storage.Total);

    /// <summary>Storages ordered by straight-line distance (then id) from a point.</summary>
    public IEnumerable<(Building Building, Stockpile Storage)> StoragesByDistance(Vec2 from) =>
        Storages().OrderBy(x => x.Building.Position.DistanceTo(from)).ThenBy(x => x.Building.Id.Value);

    /// <summary>
    /// Storages that take a resource, in the order in which it is brought to them (stage С1): what
    /// spoils quickly goes to the coolest store first, everything else leaves the cellars for it.
    /// </summary>
    public IEnumerable<(Building Building, Stockpile Storage)> StoragesFor(string resource, Vec2 from)
    {
        var food = Defs.FoodWorth(resource) > 0;
        var quick = SpoilRules.IsQuick(this, resource);
        return Storages().Where(x => food || !x.Storage.FoodOnly)
            .OrderBy(x => quick ? Defs.Building(x.Building.DefId).SpoilFactor : x.Storage.FoodOnly ? 1 : 0)
            .ThenBy(x => x.Building.Position.DistanceTo(from)).ThenBy(x => x.Building.Id.Value);
    }

    /// <summary>The player lets the workshops use up the grain kept for sowing (stage С1).</summary>
    public bool EatSeed { get; internal set; }

    public IEnumerable<(Building Building, ConstructionSite Site)> ConstructionSites()
    {
        // New buildings and upgrades alike.
        foreach (var (id, state) in _states)
            if (state.ActiveSite is { } site) yield return (_buildings[id], site);
    }

    // =====================================================================
    // Mutations — called by commands and systems only
    // =====================================================================

    internal Building AddBuilding(string defId, Vec2 position, double rotation, bool complete = false)
    {
        var def = Defs.Building(defId);
        var b = new Building(new BuildingId(_nextBuildingId++), defId, position, rotation, BuildingFootprint(def, position, rotation));
        _buildings.Add(b.Id.Value, b);
        var state = new BuildingState { WorkerLimit = def.Workers, StockLimit = def.StockLimit, AutoLimit = def.AutoLimit, Hp = def.Hp };
        _states.Add(b.Id.Value, state);
        if (complete) Finish(def, state, b);
        else state.Site = new ConstructionSite(def.Cost, def.BuildWork);
        RecomputeNav(b.Footprint.Bounds());
        return b;
    }

    /// <summary>Turns a site into a working building. Returns false if it was not ready.</summary>
    internal bool CompleteConstruction(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Site is not { IsComplete: true }) return false;
        Finish(Defs.Building(_buildings[id.Value].DefId), state, _buildings[id.Value]);
        if (Defs.Building(_buildings[id.Value].DefId).Gate) RecomputeNav(_buildings[id.Value].Footprint.Bounds()); // the gate opens for settlers
        return true;
    }

    /// <summary>Finishes a built upgrade: next level, larger capacities. Returns false if it was not ready.</summary>
    internal bool CompleteUpgrade(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Upgrade is not { IsComplete: true }) return false;
        var def = Defs.Building(_buildings[id.Value].DefId);
        var oldWorkers = WorkersOf(id);
        state.Upgrade = null;
        state.Level++;
        state.Wear = 0; // an upgrade renews the building (stage R9)
        if (state.WorkerLimit >= oldWorkers) state.WorkerLimit = WorkersOf(id); // a full limit stays full
        if (state.Storage is { } storage) storage.Resize(StorageCapacityOf(def, state.Level));
        return true;
    }

    /// <summary>Creative mode: the upgrade gets its materials and work at once and is finished.</summary>
    internal bool FinishUpgradeNow(BuildingId id)
    {
        if (GetState(id)?.Upgrade is not { } site) return false;
        foreach (var (res, amount) in site.Required) site.Deliver(res, Math.Max(0, amount - site.DeliveredAmount(res)));
        site.AddWork(site.WorkRequired);
        return CompleteUpgrade(id);
    }

    /// <summary>Why the building cannot be upgraded now; None when it can.</summary>
    public UpgradeError CheckUpgrade(BuildingId id)
    {
        if (GetBuilding(id) is not { } b || GetState(id) is not { } state) return UpgradeError.NotFound;
        if (!state.IsComplete) return UpgradeError.NotFinished;
        if (state.Upgrade is not null) return UpgradeError.InProgress;
        if (state.Repair is not null) return UpgradeError.Repairing;
        if (NextLevel(b.DefId, state.Level) is not { } next) return UpgradeError.MaxLevel;
        return Research.IsDone(next.RequiresTech) ? UpgradeError.None : UpgradeError.Locked;
    }

    /// <summary>Definition of the level after <paramref name="level"/>, or null at the top.</summary>
    public LevelDef? NextLevel(string defId, int level)
    {
        var levels = Defs.Building(defId).Levels;
        return level - 1 < levels.Count ? levels[level - 1] : null;
    }

    internal void StartUpgrade(BuildingId id)
    {
        var state = GetState(id)!;
        var next = NextLevel(_buildings[id.Value].DefId, state.Level)!;
        state.Upgrade = new ConstructionSite(next.Cost, next.BuildWork);
    }

    // ----- Repair (stage R9c) -----

    /// <summary>Materials and work of a repair: shares of what the building cost up to its level, times the need (condition.json).</summary>
    public (SortedDictionary<string, int> Cost, double Work) RepairCostOf(BuildingId id)
    {
        var b = _buildings[id.Value];
        var state = _states[id.Value];
        var def = Defs.Building(b.DefId);
        var settings = Defs.Condition;
        var need = BuildingConditionRules.RepairNeed(def, state);
        var (total, work) = CostUpToLevel(def, state.Level);
        // Rounded up (with a little slack for floating error): any real repair uses some of each material.
        return (Share(total, settings.RepairCostShare * need, up: true), settings.RepairWorkShare * need * work);
    }

    /// <summary>What a building of this level cost in all: its own cost and build work plus those of its upgrades.</summary>
    public static (SortedDictionary<string, int> Cost, double Work) CostUpToLevel(BuildingDef def, int level)
    {
        var total = new SortedDictionary<string, int>(def.Cost, StringComparer.Ordinal);
        var work = def.BuildWork;
        for (var i = 0; i < level - 1 && i < def.Levels.Count; i++)
        {
            foreach (var (res, n) in def.Levels[i].Cost) total[res] = total.GetValueOrDefault(res) + n;
            work += def.Levels[i].BuildWork;
        }
        return (total, work);
    }

    /// <summary>A share of each amount, rounded up or down; zero amounts are left out.</summary>
    private static SortedDictionary<string, int> Share(SortedDictionary<string, int> amounts, double share, bool up)
    {
        var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (res, n) in amounts)
        {
            var amount = up ? (int)Math.Ceiling(n * share - 1e-9) : (int)Math.Floor(n * share + 1e-9);
            if (amount > 0) result[res] = amount;
        }
        return result;
    }

    /// <summary>Opens a repair site on a finished building (callers check <see cref="BuildingConditionRules.CallsForRepair"/>).</summary>
    internal void StartRepair(BuildingId id)
    {
        var (cost, work) = RepairCostOf(id);
        _states[id.Value].Repair = new ConstructionSite(cost, work);
    }

    /// <summary>Finishes a repair: the building is as new — no wear, full hit points, no soot.</summary>
    internal bool CompleteRepair(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Repair is not { IsComplete: true }) return false;
        state.Repair = null;
        state.Wear = 0;
        state.Hp = Defs.Building(_buildings[id.Value].DefId).Hp;
        state.Scorch = 0;
        return true;
    }

    /// <summary>
    /// Closes a repair site that is not finished: settlers bringing or building drop the job (carried
    /// goods go back to storage as usual) and delivered materials return to the nearest storages.
    /// </summary>
    internal bool CancelRepair(BuildingId id)
    {
        if (GetState(id) is not { Repair: { } site } state) return false;
        DropSiteWork(id);
        state.Repair = null;
        var at = _buildings[id.Value].Position;
        foreach (var (res, amount) in site.Delivered) AddToStorages(res, amount, at);
        return true;
    }

    /// <summary>
    /// Whether the builder reserve (<c>minBuilders</c>) is held: new buildings, upgrades, repairs of
    /// high or urgent priority, and ruins being cleared. Normal repairs are left to whoever is free.
    /// </summary>
    public bool NeedsBuilderReserve()
    {
        foreach (var (_, state) in _states)
            if (state.Site is not null || state.Upgrade is not null
                || (state.Repair is not null && state.RepairPriority >= RepairPriority.High))
                return true;
        foreach (var (_, ruin) in _ruins)
            if (ruin.Clearing is not null) return true;
        return false;
    }

    /// <summary>Order in which builders take sites, higher first: urgent and high repairs, then everything else.</summary>
    public static int SiteRank(BuildingState state) =>
        state.Site is null && state.Upgrade is null && state.Repair is not null
            ? state.RepairPriority switch { RepairPriority.Urgent => 2, RepairPriority.High => 1, _ => 0 }
            : 0;

    // ----- Values that depend on the building level -----

    private static T AtLevel<T>(BuildingDef def, int level, T baseValue, Func<LevelDef, T?> pick) where T : struct
    {
        var value = baseValue;
        for (var i = 0; i < level - 1 && i < def.Levels.Count; i++)
            if (pick(def.Levels[i]) is { } v) value = v;
        return value;
    }

    public int WorkersOf(BuildingId id) => GetBuilding(id) is { } b ? WorkersOf(Defs.Building(b.DefId), GetState(id)!.Level) : 0;
    public static int WorkersOf(BuildingDef def, int level) => AtLevel(def, level, def.Workers, l => l.Workers);
    public int BedsOf(BuildingId id) => GetBuilding(id) is { } b ? AtLevel(Defs.Building(b.DefId), GetState(id)!.Level, Defs.Building(b.DefId).Beds, l => l.Beds) : 0;
    public static int StorageCapacityOf(BuildingDef def, int level) => AtLevel(def, level, def.StorageCapacity, l => l.StorageCapacity);
    /// <summary>Work speed multiplier: the building's level, its combinations, and the damaged penalty (stage R9).</summary>
    public double WorkSpeedOf(BuildingId id)
    {
        if (GetBuilding(id) is not { } b) return 1;
        var def = Defs.Building(b.DefId);
        var level = GetState(id)!.Level;
        var speed = level >= 2 && level - 2 < def.Levels.Count ? def.Levels[level - 2].WorkSpeed : 1;
        var damaged = ConditionOf(id) == BuildingCondition.Damaged ? 1 - Defs.Condition.DamagedWorkPenalty : 1;
        return speed * (1 + Combos.BonusOf(id).WorkSpeed) * damaged;
    }

    /// <summary>Condition of a building (stage R9); <see cref="BuildingCondition.Intact"/> for an unknown id.</summary>
    public BuildingCondition ConditionOf(BuildingId id) =>
        GetBuilding(id) is { } b && GetState(id) is { } state
            ? BuildingConditionRules.Of(Defs.Building(b.DefId), state, Defs.Condition)
            : _ruins.ContainsKey(id.Value) ? BuildingCondition.Ruin : BuildingCondition.Intact;

    /// <summary>Condition and wear and soot stages of a building or a ruin (stage R9e), for the look.</summary>
    public ConditionStages StagesOf(BuildingId id) =>
        GetBuilding(id) is { } b && GetState(id) is { } state
            ? BuildingConditionRules.StagesOf(Defs.Building(b.DefId), state, Defs.Condition)
            : _ruins.TryGetValue(id.Value, out var ruin) ? BuildingConditionRules.StagesOf(ruin, Defs.Condition) : default;

    /// <summary>Units a worker of this building carries per trip: the base plus its combinations' bonus.</summary>
    public int CarryCapacityOf(BuildingId? workplace) =>
        Defs.Population.CarryCapacity + (workplace is { } id ? Combos.BonusOf(id).Carry : 0);

    private void Finish(BuildingDef def, BuildingState state, Building building)
    {
        state.Site = null;
        if (def.StorageCapacity > 0) state.Storage = new Stockpile(StorageCapacityOf(def, state.Level)) { FoodOnly = def.FoodOnly };
        if (def.Field)
        {
            state.Field = new FieldState
            {
                Crop = Defs.Crops[0].Id,
                Fertility = FertilityUnder(building.Footprint),
                AreaM2 = def.Width * def.Depth,
            };
        }
        if (Defs.RecipeFor(def.Id) is { } recipe)
        {
            // Room for two cycles of inputs (one being worked, one fetched) and a few of outputs.
            var carry = Defs.Population.CarryCapacity;
            state.Input = new Stockpile(Math.Max(recipe.Inputs.Values.Sum() * 2, carry * Math.Max(1, recipe.Inputs.Count)));
            state.Output = new Stockpile(Math.Max(recipe.Outputs.Values.Sum() * 3, carry));
        }
    }

    internal Building MoveBuilding(BuildingId id, Vec2 position, double rotation)
    {
        var old = _buildings[id.Value];
        var def = Defs.Building(old.DefId);
        var moved = old with { Position = position, Rotation = rotation, Footprint = BuildingFootprint(def, position, rotation) };
        _buildings[id.Value] = moved;
        RecomputeNav(old.Footprint.Bounds());
        RecomputeNav(moved.Footprint.Bounds());
        return moved;
    }

    /// <summary>
    /// Removes a building, frees its settlers and refunds materials into the nearest storages
    /// (full refund for a site, <see cref="PopulationSettings.DemolishRefund"/> for a finished one).
    /// Goods stored inside a demolished storage are lost. Returns false when it does not exist.
    /// </summary>
    internal bool RemoveBuilding(BuildingId id, bool refund = true)
    {
        if (!_buildings.Remove(id.Value, out var b)) return false;
        _states.Remove(id.Value, out var state);

        foreach (var s in _settlers.Values)
        {
            if (s.Home == id) s.Home = null;
            if (s.Workplace == id) s.Workplace = null;
            if (s.Plan.Any(step => step.Building == id) || s.Reservations.Any(r => r.Building == id)) AbortPlan(s);
        }

        foreach (var s in _away.Values)
            if (s.Home == id) s.Home = null;

        if (state is not null)
        {
            // Soldiers in a tower step out.
            foreach (var sid in state.Garrison)
                if (GetSettler(sid) is { Soldier: { } soldier } s) { soldier.GarrisonedIn = null; s.Position = b.Position; }
            state.Garrison.Clear();
        }
        if (state is not null && refund)
        {
            var def = Defs.Building(b.DefId);
            var goods = state.Site is { } site
                ? site.Delivered.ToDictionary(kv => kv.Key, kv => kv.Value)
                : def.Cost.ToDictionary(kv => kv.Key, kv => (int)Math.Floor(kv.Value * Defs.Population.DemolishRefund));
            // Materials already delivered to an unfinished upgrade come back in full …
            if (state.Upgrade is { } upgrade)
                foreach (var (res, amount) in upgrade.Delivered)
                    goods[res] = goods.GetValueOrDefault(res) + amount;
            // … and so do those delivered to an unfinished repair.
            if (state.Repair is { } repair)
                foreach (var (res, amount) in repair.Delivered)
                    goods[res] = goods.GetValueOrDefault(res) + amount;
            foreach (var buffer in new[] { state.Input, state.Output })
                if (buffer is not null)
                    foreach (var (res, amount) in buffer.Contents)
                        goods[res] = goods.GetValueOrDefault(res) + amount;
            foreach (var (res, amount) in goods.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (AddToStorages(res, amount, b.Position) is > 0 and var lost) LogLost(res, lost, b.Position);
        }

        RecomputeNav(b.Footprint.Bounds());
        return true;
    }

    /// <summary>Tells the player that goods found no room in the stores and are gone.</summary>
    internal void LogLost(string resource, int amount, Vec2 where) =>
        Log("lost_goods:" + resource, $"Немає місця на складах, пропало: {Defs.Resource(resource).Name.ToLowerInvariant()} {amount}", new EventPlace(where), bad: true, join: true);

    /// <summary>Puts goods into storages nearest to <paramref name="near"/>; returns what did not fit.</summary>
    internal int AddToStorages(string resource, int amount, Vec2 near)
    {
        foreach (var (_, storage) in StoragesFor(resource, near))
        {
            if (amount <= 0) break;
            amount -= storage.Add(resource, amount);
        }
        return amount;
    }

    internal Road AddRoad(string defId, Vec2 start, Vec2 end)
    {
        var def = Defs.Road(defId);
        var r = new Road(new RoadId(_nextRoadId++), defId, start, end, OrientedRect.FromSegment(start, end, def.Width));
        _roads.Add(r.Id.Value, r);
        RecomputeNav(r.Footprint.Bounds());
        return r;
    }

    internal bool RemoveRoad(RoadId id)
    {
        if (!_roads.Remove(id.Value, out var r)) return false;
        RecomputeNav(r.Footprint.Bounds());
        return true;
    }

    /// <param name="sex">Null = as it happens.</param>
    /// <param name="born">Game day of birth of a child; null = by the ages.</param>
    /// <param name="ages">Ages [from, to] it may have; null = those of newcomers.</param>
    internal Settler AddSettler(string raceId, Vec2 position, Sex? sex = null, IReadOnlyList<int>? ages = null, double? born = null, string? name = null)
    {
        var race = Defs.Race(raceId);
        var life = Defs.Population.Life;
        var n = _nextSettlerId++;
        var appearance = AppearanceTypes.For(race, Seed, n);
        var ofSex = sex ?? BirthRoll.SexFor(appearance, Seed, n);
        if (appearance != Appearance.Neutral) appearance = ofSex == Sex.Male ? Appearance.Masculine : Appearance.Feminine;
        var s = new Settler(new SettlerId(n), name ?? FreeName(race.NamesOf(ofSex), n), raceId, position)
        {
            Appearance = appearance,
            Sex = ofSex,
            Born = born ?? Day - BirthRoll.AgeWithin(ages ?? life.NewcomerAge, Seed, n) * life.DaysPerYear,
            Needs = Enumerable.Repeat(1.0, Defs.Needs.Count).ToArray() };
        _settlers.Add(n, s);
        return s;
    }

    /// <summary>Full years of life.</summary>
    public int AgeOf(Settler s) => (int)Math.Max(0, Math.Floor((Day - s.Born) / Defs.Population.Life.DaysPerYear));

    /// <summary>A name nobody here bears, starting from the person's own place in the list; once all are taken they get numbers.</summary>
    private string FreeName(IReadOnlyList<string> names, int n)
    {
        var taken = _settlers.Values.Concat(_away.Values).Select(s => s.Name).Concat(_bodies.Values.Select(b => b.Name)).ToHashSet();
        for (var number = 1; ; number++)
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[(n - 1 + i) % names.Count] + (number > 1 ? $" {number}" : "");
                if (!taken.Contains(name)) return name;
            }
    }

    /// <summary>Removes a settler (death): releases claims and frees its bed and job. Cargo is lost.</summary>
    internal bool RemoveSettler(SettlerId id)
    {
        if (!_settlers.TryGetValue(id.Value, out var s)) return false;
        AbortPlan(s);
        if (s.Home is { } home) GetState(home)?.Residents.Remove(id);
        if (s.Workplace is { } work) GetState(work)?.Workers.Remove(id);
        if (s.Soldier is { } soldier)
        {
            if (soldier.GarrisonedIn is { } tower) GetState(tower)?.Garrison.Remove(id);
            if (Squads.GetValueOrDefault(soldier.Squad) is { } squad) squad.Members.Remove(id);
        }
        _settlers.Remove(id.Value);
        return true;
    }

    // ----- The dead (realism stage С2) -----

    private readonly SortedDictionary<int, Body> _bodies = [];
    /// <summary>Those who died on the map and are not buried, by id.</summary>
    public IEnumerable<Body> Bodies => _bodies.Values;
    public int BodyCount => _bodies.Count;
    public Body? GetBody(SettlerId id) => _bodies.GetValueOrDefault(id.Value);

    /// <summary>A settler died on the map: it is no longer one of the living, its body lies where it fell and its house mourns.</summary>
    /// <param name="grief">Share of the usual days of mourning.</param>
    internal void Die(Settler s, string cause, double now, double grief = 1)
    {
        Mourn(s, grief);
        Remember(s, cause);
        RemoveSettler(s.Id);
        LayDown(new Body { Id = s.Id, Name = s.Name, RaceId = s.RaceId, Appearance = s.Appearance, Age = AgeOf(s), Position = s.Position, DiedAt = now, Cause = cause });
    }

    private void Remember(Settler s, string cause) =>
        Ancestors[s.Id.Value] = new Ancestor(s.Id.Value, s.Name, ClanRules.KnownAs(this, s), s.Sex, AgeOf(s), Day, cause, s.Mother, s.Father, s.Spouse, SkillRules.Best(this, s)?.Id);

    internal void LayDown(Body body) => _bodies[body.Id.Value] = body;

    internal void RemoveBody(SettlerId id) => _bodies.Remove(id.Value);

    /// <summary>Wife or husband and those of the same house mourn the dead one.</summary>
    internal void Mourn(Settler dead, double share = 1)
    {
        var rules = Defs.Threats.Burial;
        foreach (var s in _settlers.Values.Concat(_away.Values))
        {
            if (s.Id == dead.Id) continue;
            var days = s.Spouse == dead.Id.Value || s.Mother == dead.Id.Value || s.Father == dead.Id.Value || dead.Mother == s.Id.Value || dead.Father == s.Id.Value || s.Guardian == dead.Id.Value || dead.Guardian == s.Id.Value ? rules.GriefDays : s.Home is { } home && home == dead.Home ? rules.HouseGriefDays : 0;
            days *= share * ElderRules.GriefShare(this, dead, s);
            if (days > s.Grief) (s.Grief, s.GriefFor) = (days, dead.Id.Value);
        }
    }

    /// <summary>A settler leaves the map with an embassy; its bed stays its own.</summary>
    internal void SendAway(Settler s)
    {
        AbortPlan(s);
        _settlers.Remove(s.Id.Value);
        _away.Add(s.Id.Value, s);
    }

    /// <summary>One who was away steps onto the map again.</summary>
    internal Settler? BringBack(SettlerId id, Vec2 at)
    {
        if (!_away.Remove(id.Value, out var s)) return null;
        s.Embassy = null;
        s.Position = s.PreviousPosition = at;
        _settlers.Add(id.Value, s);
        return s;
    }

    /// <summary>One who was away died there.</summary>
    internal void RemoveAway(SettlerId id)
    {
        if (!_away.Remove(id.Value, out var s)) return;
        Mourn(s);
        Remember(s, s.HarmCause ?? Systems.NeedsSystem.WeaknessCause);
        if (s.Home is { } home) GetState(home)?.Residents.Remove(id);
        if (s.Soldier is { } soldier && Squads.GetValueOrDefault(soldier.Squad) is { } squad)
        {
            squad.Members.Remove(id);
            if (squad.Members.Count == 0) Squads.Remove(squad.Id);
        }
    }

    /// <summary>A soldier leaves the tower and whatever duty they had (they stay in their squad).</summary>
    internal void StandDown(Settler s)
    {
        AbortPlan(s);
        if (s.Soldier is not { } soldier) return;
        if (soldier.GarrisonedIn is { } tower)
        {
            GetState(tower)?.Garrison.Remove(s.Id);
            soldier.GarrisonedIn = null;
            s.Position = s.PreviousPosition = AccessPoint(tower) ?? s.Position;
        }
        (soldier.OnDuty, soldier.Target) = (false, null);
    }

    // =====================================================================
    // Economy queries
    // =====================================================================

    /// <summary>What a building makes: its harvested resource or its recipe outputs.</summary>
    public IEnumerable<string> ProductsOf(BuildingDef def)
    {
        if (def.Harvest is { } h) yield return h.Resource;
        if (Defs.RecipeFor(def.Id) is { } r)
            foreach (var res in r.Outputs.Keys) yield return res;
    }

    /// <summary>The building's stock limit is set and the settlement already holds that much of every product.</summary>
    public bool IsStockLimitReached(BuildingId id)
    {
        if (GetBuilding(id) is not { } b) return false;
        var products = ProductsOf(Defs.Building(b.DefId)).ToList();
        return products.Count > 0 && products.All(res => (AutoLimitOf(id, res) ?? GetState(id)!.StockLimit) is { } limit && StockTotal(res) >= limit);
    }

    /// <summary>
    /// How much of a food a workshop that reckons for itself makes (stage С1): so many days of what
    /// the people eat, more in the seasons in which food keeps, at least two loads. Null = it goes by the player's stock limit.
    /// </summary>
    public int? AutoLimitOf(BuildingId id, string resource)
    {
        if (GetBuilding(id) is not { } b || GetState(id) is not { AutoLimit: true } || Defs.Building(b.DefId).AutoDays is not (> 0 and var days)) return null;
        var need = Defs.NeedSettings.FoodNeed;
        if (!Defs.Resource(resource).Needs.TryGetValue(need, out var worth)) return null;
        var use = Settlers.Sum(s => NeedFactor(s, need)) * Defs.Needs[Defs.NeedIndex(need)].DecayPerDay;
        return Math.Max(2 * Defs.Population.CarryCapacity, (int)Math.Ceiling(use * days / Math.Clamp(Season.Spoil, 0.4, 1) / worth));
    }

    // ----- Research -----

    /// <summary>Technologies whose prerequisites are researched and that are not done yet.</summary>
    public bool CanResearch(string techId) =>
        Defs.TryGetTech(techId, out var t) && !Research.Done.Contains(techId) && t.Requires.All(Research.Done.Contains);

    internal void SetResearch(string? techId) => Research.Current = techId;

    /// <summary>Adds points to the current technology; returns its id when it gets researched.</summary>
    internal string? AddResearchPoints(double points)
    {
        if (Research.Current is not { } id) return null;
        var progress = Research.ProgressOf(id) + points;
        Research.Progress[id] = progress;
        if (progress + 1e-9 < Defs.Tech(id).Cost) return null;
        Research.Done.Add(id);
        Research.Current = null;
        return id;
    }

    /// <summary>Marks a technology researched (start bonuses, tests).</summary>
    internal void CompleteResearch(string techId)
    {
        Research.Done.Add(techId);
        if (Research.Current == techId) Research.Current = null;
    }

    // ----- Climate -----

    public SeasonDef Season => Defs.Seasons[Climate.Season];
    /// <summary>Position in the year, 0..1 (a creative season stands at its middle); see DefDatabase.YearPosition.</summary>
    public double YearPosition(double dayFraction) => Defs.YearPosition(Day, dayFraction, Creative.Season);
    /// <summary>Time of day 0..1 (0 = midnight) at a game time in seconds; a creative phase stands still. See DefDatabase.DayPosition.</summary>
    public double DayPosition(double gameSeconds) =>
        Defs.DayPosition(gameSeconds, YearPosition(gameSeconds / Defs.Calendar.SecondsPerDay - Day), Creative.TimeOfDay);
    /// <summary>Whether a building's hearth burns at a tick (fuel was used there lately).</summary>
    public bool HearthBurns(BuildingId id, long tick) => GetState(id) is { } s && s.HearthUntil > tick;
    public WeatherDef Weather => Defs.Weather[Climate.Weather];

    // Stage R10: a weather's effects in climate.json are those at full strength. A spell has them
    // by its strength, and during a change the old spell's give way to the new one's.
    private double WeatherFactor(Func<WeatherDef, double> f)
    {
        double Of(Settlement.Simulation.Climate.WeatherSpell x) => 1 + (f(Defs.Weather[x.Weather]) - 1) * x.Intensity;
        var c = Climate;
        return c.Blend >= 1 ? Of(c.To) : Of(c.From) + (Of(c.To) - Of(c.From)) * c.Blend;
    }

    private double WeatherAmount(Func<WeatherDef, double> f)
    {
        double Of(Settlement.Simulation.Climate.WeatherSpell x) => f(Defs.Weather[x.Weather]) * x.Intensity;
        var c = Climate;
        return c.Blend >= 1 ? Of(c.To) : Of(c.From) + (Of(c.To) - Of(c.From)) * c.Blend;
    }

    /// <summary>How much faster than normal a need decays now (season × weather).</summary>
    public double NeedDecayFactor(string needId) => Season.NeedDecay.GetValueOrDefault(needId, 1) * WeatherNeedDecay(needId);
    /// <summary>The weather's own part of <see cref="NeedDecayFactor"/>.</summary>
    public double WeatherNeedDecay(string needId) => WeatherFactor(x => x.NeedDecay.GetValueOrDefault(needId, 1));
    /// <summary>How fast crops grow now: the season, the weather and how wet the soil is (stage R10f).</summary>
    public double CropGrowthFactor => Season.Growth * WeatherGrowth;
    /// <summary>The part of the weather and the wet soil in <see cref="CropGrowthFactor"/>.</summary>
    public double WeatherGrowth => WeatherFactor(x => x.Growth) * (1 + (Defs.Climate.Wet.CropGrowth - 1) * Climate.Wet);
    public double CropDamagePerDay => Season.CropDamage + WeatherAmount(x => x.CropDamage);
    public double WalkSpeedFactor => WeatherFactor(x => x.WalkSpeed);
    /// <summary>Fire intensity the weather (rain) and the wet ground put out per second.</summary>
    public double FireDamp => WeatherAmount(x => x.FireDamp) + Defs.Climate.Wet.FireDamp * Climate.Wet;
    /// <summary>How often a fire jumps now against a calm dry day: more in the wind, less when all is wet.</summary>
    public double FireSpreadFactor => (1 + Defs.Threats.Fire.WindChance * Math.Min(1, Climate.WindVector.Length))
        * (1 + (Defs.Climate.Wet.FireSpread - 1) * Climate.Wet);
    /// <summary>How far one can see now, 0..1 of a clear day (fog, blizzard; stage R10).</summary>
    public double Visibility => WeatherFactor(x => x.Visibility);
    /// <summary>
    /// How far an attack or a look of <paramref name="range"/> metres on a clear day reaches now
    /// (stage R10c). What is within arm's reach (military.json meleeRange) is always seen.
    /// </summary>
    public double InSight(double range) => Math.Max(Math.Min(range, Defs.Military.MeleeRange), range * Visibility);
    /// <summary>Share of its hit points a new building loses per day to the weather now (storms, blizzards).</summary>
    public double StormDamagePerDay => WeatherAmount(x => x.BuildingDamage);
    /// <summary>How fast the ground gets wetter (or, below 0, drier) now, in full soakings per day (stage R10e).</summary>
    public double WetChangePerDay => WeatherAmount(x => x.Wet);
    public bool IsHarvestBlocked(string resource) => Season.BlockedHarvest.Contains(resource);

    /// <summary>Average crop fertility (terrain × soil) of the cells under a footprint.</summary>
    public double FertilityUnder(OrientedRect rect)
    {
        double sum = 0;
        var n = 0;
        var step = Map.CellSize;
        var nx = Math.Max(1, (int)Math.Round(rect.Width / step));
        var ny = Math.Max(1, (int)Math.Round(rect.Depth / step));
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var p = rect.ToWorld(new Vec2(-rect.Width / 2 + step * (i + 0.5), -rect.Depth / 2 + step * (j + 0.5)));
            if (!Map.InWorldBounds(p)) continue;
            var (cx, cy) = Map.CellOf(p);
            sum += Defs.Terrain(Map.TerrainAt(cx, cy)).Fertility * Map.SoilAt(cx, cy);
            n++;
        }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>Sum of the values of all stored resources for a need (e.g. food units in storage).</summary>
    public double StockValueFor(string needId) =>
        Defs.Resources.Sum(r => r.Needs.TryGetValue(needId, out var v) ? v * StockTotal(r.Id) : 0);

    /// <summary>
    /// Takes resource from a deposit cell. When the deposit runs out the cell may turn into
    /// another terrain (cleared forest). Returns the amount taken and whether the cell changed.
    /// </summary>
    internal (int Taken, bool CellChanged) HarvestDeposit(int x, int y, int amount)
    {
        var resource = Map.Deposits.ResourceAt(x, y);
        var taken = Map.Deposits.Take(x, y, amount);
        if (Map.Deposits.HasDeposit(x, y) || resource < 0) return (taken, false);

        var terrainId = Defs.Terrain(Map.TerrainAt(x, y)).Id;
        var resourceId = Defs.Resources[resource].Id;
        var rule = Defs.WorldGen.Deposits.FirstOrDefault(d => d.Terrain == terrainId && d.Resource == resourceId);
        if (rule?.DepletedTerrain is { } depleted)
        {
            Map.SetTerrain(x, y, Defs.TerrainIndexOf(depleted));
            Diplomacy.Felled++;
        }
        RecomputeNav(x, y, x, y);
        return (taken, true);
    }

    /// <summary>How a used up deposit of the resource can be planted anew; null = it cannot.</summary>
    internal Core.Defs.DepositRule? Regrowth(string resource) =>
        Defs.WorldGen.Deposits.FirstOrDefault(d => d.Resource == resource && d is { RegrowDays: > 0, DepletedTerrain: not null });

    /// <summary>Plants a felled cell; false when something else has come there meanwhile.</summary>
    internal bool PlantForest(int x, int y, Core.Defs.DepositRule rule, double days)
    {
        if (!Map.InBounds(x, y) || !IsFreeOf(x, y, rule)) return false;
        Map.Deposits.Plant(x, y, days + rule.RegrowDays);
        Diplomacy.Planted++;
        return true;
    }

    /// <summary>Whether a cell can be marked to be forest: bare ground trees grow on, or forest already.</summary>
    public bool CanBeGrove(int x, int y) => Map.InBounds(x, y) && Defs.WorldGen.Deposits.Any(d => d is { RegrowDays: > 0, DepletedTerrain: not null }
        && (Defs.Terrain(Map.TerrainAt(x, y)).Id == d.Terrain || IsFreeOf(x, y, d)));

    /// <summary>Marks the cells between two corners to be forest, or takes the mark off; returns how many changed.</summary>
    internal int MarkGrove(Vec2 from, Vec2 to, bool on)
    {
        var changed = 0;
        foreach (var (x, y) in GroveCells(from, to))
            if ((!on || CanBeGrove(x, y)) && Map.Deposits.MarkGrove(x, y, on)) changed++;
        return changed;
    }

    /// <summary>Cells between two corners, at most groveSide each way.</summary>
    public IEnumerable<(int X, int Y)> GroveCells(Vec2 from, Vec2 to)
    {
        var side = Defs.WorldGen.GroveSide;
        var (ax, ay) = Map.CellOf(from);
        var (bx, by) = Map.CellOf(to);
        (bx, by) = (Math.Clamp(bx, ax - side + 1, ax + side - 1), Math.Clamp(by, ay - side + 1, ay + side - 1));
        for (var y = Math.Min(ay, by); y <= Math.Max(ay, by); y++)
        for (var x = Math.Min(ax, bx); x <= Math.Max(ax, bx); x++)
            if (Map.InBounds(x, y)) yield return (x, y);
    }

    /// <summary>A planted cell has grown: it is forest again, unless it was built on.</summary>
    internal void GrowForest(int x, int y)
    {
        Map.Deposits.Uproot(x, y);
        if (Defs.WorldGen.Deposits.FirstOrDefault(d => d is { RegrowDays: > 0, DepletedTerrain: not null } && IsFreeOf(x, y, d)) is not { } rule) return;
        Map.SetTerrain(x, y, Defs.TerrainIndexOf(rule.Terrain));
        Map.Deposits.Set(x, y, Defs.Resources.Select((r, i) => (r.Id, i)).First(r => r.Id == rule.Resource).i, rule.Amount);
        RecomputeNav(x, y, x, y);
    }

    /// <summary>The cell is still bare ground: no deposit, building, ruin or road on it.</summary>
    internal bool IsFreeOf(int x, int y, Core.Defs.DepositRule rule)
    {
        if (Map.Deposits.HasDeposit(x, y) || Defs.Terrain(Map.TerrainAt(x, y)).Id != rule.DepletedTerrain) return false;
        var (centre, reach) = (Map.CellCenter(x, y), Map.CellSize * 0.45);
        for (var j = -1; j <= 1; j++)
        for (var i = -1; i <= 1; i++)
        {
            var p = centre + new Vec2(i * reach, j * reach);
            if (_buildings.Values.Any(b => b.Footprint.Contains(p)) || FindRuinAt(p) is not null || FindRoadAt(p) is not null) return false;
        }
        return true;
    }

    /// <summary>Drops a settler's plan and releases everything it had claimed.</summary>
    internal void AbortPlan(Settler s)
    {
        s.Hiding = false;
        // Whoever carries a body lays it down.
        foreach (var r in s.Reservations)
            if (r.Kind == ReservationKind.Burial && GetBody(new SettlerId(r.Amount)) is { Carried: true } body) (body.Carried, body.Position) = (false, s.Position);
        foreach (var r in s.Reservations) Release(r);
        s.Reservations.Clear();
        s.Plan.Clear();
        s.StepIndex = 0;
        s.Path = null;
        s.StepStarted = false;
        s.Timer = 0;
    }

    internal void Release(Reservation r)
    {
        switch (r.Kind)
        {
            case ReservationKind.StorageOut when r.Building is { } b && GetState(b)?.Buffer(r.Buffer) is { } st:
                st.ReleaseOut(r.Resource!, r.Amount);
                break;
            case ReservationKind.StorageIn when r.Building is { } b && GetState(b)?.Buffer(r.Buffer) is { } st:
                st.ReleaseIn(r.Amount);
                break;
            case ReservationKind.SiteDelivery when r.Building is { } b && GetState(b)?.ActiveSite is { } site:
                site.ReleaseDelivery(r.Resource!, r.Amount);
                break;
            case ReservationKind.FieldWork when r.Building is { } b && GetState(b)?.Field is { } field:
                field.Claimed = false;
                break;
            case ReservationKind.Burial when GetBody(new SettlerId(r.Amount)) is { } body:
                body.Bearer = null;
                break;
            case ReservationKind.Rescue when GetSettler(new SettlerId(r.Amount)) is { } wounded:
                wounded.Carrier = null; // set down where the bearer stands
                break;
            case ReservationKind.Deposit:
                Map.Deposits.Release(r.CellX, r.CellY);
                break;
        }
    }

    // =====================================================================
    // Threats and military (stage 5)
    // =====================================================================

    /// <summary>Nearest enemy within the radius.</summary>
    public Enemy? FindEnemyAt(Vec2 point, double radius = 2.0) =>
        _enemies.Values
            .Where(e => e.Position.DistanceTo(point) <= radius)
            .OrderBy(e => e.Position.DistanceTo(point)).ThenBy(e => e.Id)
            .FirstOrDefault();

    /// <summary>Hit points of a settler: the unit's for soldiers, <see cref="MilitarySettings.CivilianHp"/> otherwise.</summary>
    public double MaxHpOf(Settler s) =>
        (s.Soldier is { } soldier ? Defs.Unit(soldier.Unit).Hp : Defs.Military.CivilianHp) * Defs.Race(s.RaceId).HpMultiplier;

    /// <summary>Attack of a settler: the unit's for soldiers, the civilian one otherwise, times the race's.</summary>
    public double AttackOf(Settler s) =>
        (s.Soldier is { } soldier ? Defs.Unit(soldier.Unit).Attack * DealRules.SoldierAttack(this) * DealRules.CraftAttack(this, s) : Defs.Military.CivilianAttack) * Defs.Race(s.RaceId).AttackMultiplier * WoundRules.Attack(this, s);

    /// <summary>
    /// The race's work speed at a building: by building id, else by its category; on a building site,
    /// the "construction" multiplier. 1 when the race says nothing.
    /// </summary>
    public double RaceWorkFactor(string raceId, BuildingId? at)
    {
        var speeds = Defs.Race(raceId).WorkSpeed;
        if (speeds.Count == 0 || at is not { } id || GetBuilding(id) is not { } b) return 1;
        if (!IsComplete(id)) return speeds.GetValueOrDefault("construction", 1);
        var def = Defs.Building(b.DefId);
        return speeds.TryGetValue(def.Id, out var x) ? x : speeds.GetValueOrDefault(def.Category, 1);
    }

    /// <summary>How fast a need runs down for the race (1 = normal).</summary>
    public double RaceNeedFactor(string raceId, string needId) => Defs.Race(raceId).NeedRates.GetValueOrDefault(needId, 1);

    /// <summary>How fast a need runs down for this person: by the race, and children eat less (С3).</summary>
    public double NeedFactor(Settler s, string needId) =>
        RaceNeedFactor(s.RaceId, needId) * (needId == Defs.NeedSettings.FoodNeed ? FamilyRules.Appetite(this, s) : 1);

    public ICombatStats? StatsOf(Settler s) => s.Soldier is { } soldier ? Defs.Unit(soldier.Unit) : null;

    /// <summary>Cover of the terrain under a point (forest protects).</summary>
    public double CoverAt(Vec2 p)
    {
        var t = Map.TerrainAtWorld(p);
        return t < 0 ? 1 : Defs.Terrain(t).Cover;
    }

    /// <summary>Takes hit points from a settler (as a share of health). Death happens in the needs system.</summary>
    /// <returns>True when the blow left a new wound (realism stage С2).</returns>
    internal bool HurtSettler(Settler s, double damage, string cause)
    {
        s.Health = Math.Max(0, s.Health - damage / MaxHpOf(s));
        s.HarmCause = cause;
        var rules = Defs.Threats.Wounds;
        if (s.Health <= 0 || s.Health > rules.From) return false;
        var fresh = s.Wound is null;
        // Another blow opens a wound again, whoever dressed it.
        s.Wound = new Wound { DaysLeft = rules.HealDays, Worst = Math.Min(s.Wound?.Worst ?? 1, s.Health), Cause = cause };
        return fresh;
    }

    /// <summary>Takes hit points from a building; true when it is left with none (the caller destroys it).</summary>
    internal bool DamageBuilding(BuildingId id, double damage)
    {
        if (GetState(id) is not { } state) return false;
        state.Hp = Math.Max(0, state.Hp - damage);
        return state.Hp <= 0;
    }

    /// <summary>Cleans and dresses a wound: it stops festering and heals faster. False if there is nothing to dress.</summary>
    internal bool DressWound(Settler s)
    {
        if (s.Wound is not { Treated: false } wound) return false;
        if (wound.Festering) wound.DaysLeft = Defs.Threats.Wounds.HealDays;
        (wound.Treated, wound.Festering) = (true, false);
        return true;
    }

    /// <summary>Ends a settler's disease and makes it immune for a while. False if it was not sick.</summary>
    internal bool Cure(Settler s)
    {
        if (s.Disease is not { } id) return false;
        s.ImmuneUntilDay = Day + Defs.Disease(id).ImmuneDays;
        s.Disease = null;
        s.DiseaseLeft = 0;
        return true;
    }

    /// <summary>
    /// Removes a building wrecked by enemies: nothing is refunded; of a storage's goods the
    /// <see cref="ThreatSettings.SalvageShare"/> is saved to other storages (as far as they have room).
    /// </summary>
    internal Ruin? WreckBuilding(BuildingId id, string cause)
    {
        var saved = new List<(string Resource, int Amount)>();
        var position = GetBuilding(id)?.Position ?? Vec2.Zero;
        if (GetState(id)?.Storage is { } storage)
            foreach (var r in Defs.Resources)
                if ((int)(storage.Amount(r.Id) * Defs.Threats.SalvageShare) is > 0 and var n) saved.Add((r.Id, n));
        var ruin = DestroyBuilding(id, cause);
        foreach (var (res, n) in saved) AddToStorages(res, n, position);
        return ruin;
    }

    /// <summary>
    /// Removes a destroyed building: nothing is refunded and goods inside are lost. A finished
    /// building other than a field leaves a ruin (stage R9d) with its id, type, level and place;
    /// returns it (the caller publishes <see cref="RuinAppeared"/>), or null.
    /// </summary>
    internal Ruin? DestroyBuilding(BuildingId id, string cause)
    {
        if (GetBuilding(id) is not { } b || GetState(id) is not { } state) return null;
        Ruin? ruin = null;
        if (state.IsComplete && !Defs.Building(b.DefId).Field)
        {
            ruin = new Ruin
            {
                Id = id, DefId = b.DefId, Level = state.Level, Position = b.Position, Rotation = b.Rotation,
                Footprint = b.Footprint, Day = Day, Cause = cause,
            };
            _ruins.Add(id.Value, ruin); // before the removal, which rebuilds navigation with the ruin in it
        }
        RemoveBuilding(id, refund: false);
        return ruin;
    }

    // ----- Ruins (stage R9d) -----

    /// <summary>Starts clearing a ruin: builders work on it (no materials). False if there is no such ruin.</summary>
    internal bool StartClearing(BuildingId id)
    {
        if (GetRuin(id) is not { } ruin) return false;
        var (_, work) = CostUpToLevel(Defs.Building(ruin.DefId), ruin.Level);
        ruin.Clearing ??= new ConstructionSite(new Dictionary<string, int>(), Defs.Condition.ClearWorkShare * work);
        return true;
    }

    /// <summary>Stops clearing a ruin; its builders drop the job. The work done so far is lost.</summary>
    internal bool CancelClearing(BuildingId id)
    {
        if (GetRuin(id) is not { Clearing: not null } ruin) return false;
        DropSiteWork(id);
        ruin.Clearing = null;
        return true;
    }

    /// <summary>
    /// Removes a cleared ruin and puts the salvage (clearSalvageShare of its cost) into storages.
    /// Everyone else heading for it (other builders) drops that plan at once; <paramref name="finisher"/>,
    /// the builder who did the last work, finishes its own step.
    /// </summary>
    internal bool CompleteClearing(BuildingId id, SettlerId? finisher = null)
    {
        if (GetRuin(id) is not { Clearing.IsComplete: true } ruin) return false;
        foreach (var s in _settlers.Values)
            if (s.Id != finisher && (s.Plan.Any(step => step.Building == id) || s.Reservations.Any(r => r.Building == id))) AbortPlan(s);
        var (cost, _) = CostUpToLevel(Defs.Building(ruin.DefId), ruin.Level);
        foreach (var (res, n) in Share(cost, Defs.Condition.ClearSalvageShare, up: false)) AddToStorages(res, n, ruin.Position);
        _ruins.Remove(id.Value);
        RecomputeNav(ruin.Footprint.Bounds());
        return true;
    }

    /// <summary>Materials and work to restore a ruin: restoreCostShare and restoreWorkShare of what it cost up to its level.</summary>
    public (SortedDictionary<string, int> Cost, double Work) RestoreCostOf(Ruin ruin)
    {
        var (cost, work) = CostUpToLevel(Defs.Building(ruin.DefId), ruin.Level);
        return (Share(cost, Defs.Condition.RestoreCostShare, up: true), Defs.Condition.RestoreWorkShare * work);
    }

    /// <summary>
    /// Turns a ruin back into a construction site of the same building: same id, place, rotation and
    /// level (so the same look); builders bring <see cref="RestoreCostOf"/>. Null if there is no such ruin.
    /// </summary>
    internal Building? RestoreRuin(BuildingId id)
    {
        if (GetRuin(id) is not { } ruin) return null;
        DropSiteWork(id);
        _ruins.Remove(id.Value);
        var def = Defs.Building(ruin.DefId);
        var (cost, work) = RestoreCostOf(ruin);
        var state = new BuildingState
        {
            Level = ruin.Level,
            WorkerLimit = WorkersOf(def, ruin.Level),
            StockLimit = def.StockLimit,
            AutoLimit = def.AutoLimit,
            Hp = def.Hp,
            Site = new ConstructionSite(cost, work),
        };
        RestoreBuilding(ruin.DefId, id, ruin.Position, ruin.Rotation, state);
        RecomputeNav(ruin.Footprint.Bounds());
        return _buildings[id.Value];
    }

    /// <summary>Settlers bringing materials to or building on this site drop the job.</summary>
    private void DropSiteWork(BuildingId id)
    {
        foreach (var s in _settlers.Values)
            if (s.Reservations.Any(r => r.Building == id && r.Kind is ReservationKind.SiteDelivery or ReservationKind.SiteBuilder))
                AbortPlan(s);
    }

    /// <summary>Sets a flammable building alight. Returns false if it cannot burn or already burns.</summary>
    internal bool Ignite(BuildingId id)
    {
        if (GetBuilding(id) is not { } b || GetState(id) is not { } state) return false;
        var def = Defs.Building(b.DefId);
        if (!def.Flammable || def.Walkable || state.Burning) return false;
        state.Fire = Defs.Threats.Fire.StartIntensity;
        return true;
    }

    internal Enemy AddEnemy(string defId, int raid, Vec2 position)
    {
        var e = new Enemy(NextEnemyId++, defId, raid, position, Defs.Enemy(defId).Hp * (RaceOfRaid(raid)?.HpMultiplier ?? 1));
        _enemies.Add(e.Id, e);
        return e;
    }

    internal bool RemoveEnemy(int id) => _enemies.Remove(id);

    /// <summary>Race of a faction's war band (null for bandits, beasts and monsters).</summary>
    private RaceDef? RaceOfRaid(int raid) =>
        Raids.FirstOrDefault(r => r.Id == raid)?.Faction is { } faction ? PartyRules.RaceOf(this, faction) : null;

    /// <summary>Hit points, attack and walking speed factor of an enemy: its definition's, times its faction's race.</summary>
    public double EnemyMaxHp(Enemy e) => Defs.Enemy(e.DefId).Hp * (RaceOfRaid(e.Raid)?.HpMultiplier ?? 1);
    public double EnemyAttack(Enemy e) => Defs.Enemy(e.DefId).Attack * (RaceOfRaid(e.Raid)?.AttackMultiplier ?? 1);
    public double EnemySpeed(Enemy e) => Defs.Enemy(e.DefId).Speed * (RaceOfRaid(e.Raid)?.SpeedMultiplier ?? 1);

    /// <summary>Where raiders head and migrants arrive: the storehouse nearest to the start.</summary>
    public Vec2 SettlementHeart() =>
        StoragesByDistance(Map.StartPosition).Select(x => AccessPoint(x.Building.Id)).FirstOrDefault(p => p is not null)
        ?? Map.StartPosition;

    /// <summary>
    /// Puts a band of <paramref name="count"/> enemies in a small cluster at <paramref name="entry"/>.
    /// The caller publishes <c>EnemySpawned</c> for its members and <c>RaidArrived</c>.
    /// </summary>
    internal Raid StartRaid(string eventId, string enemy, Vec2 entry, int count, double startSeconds, string? faction = null)
    {
        var raid = new Raid(NextRaidId++, eventId, enemy, entry, startSeconds) { Faction = faction, InitialCount = count };
        Raids.Add(raid);
        for (var i = 0; i < count; i++)
        {
            // Overlapping is fine.
            var angle = i * 2.4;
            var p = entry + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (1 + i * 0.4);
            if (!Map.InWorldBounds(p) || !EnemyNav.IsGround(p)) p = entry;
            raid.Members.Add(AddEnemy(enemy, raid.Id, p).Id);
        }
        return raid;
    }

    /// <summary>Takes up to <paramref name="amount"/> from the storages nearest to a point; returns what was taken.</summary>
    internal int TakeFromStorages(string resource, int amount, Vec2 near)
    {
        var taken = 0;
        foreach (var (_, storage) in StoragesByDistance(near))
        {
            if (taken >= amount) break;
            taken += storage.TakeUnreserved(resource, amount - taken);
        }
        return taken;
    }

    /// <summary>
    /// A point next to the building that enemies can stand on, in the same area of <see cref="EnemyNav"/>
    /// as <paramref name="from"/>; the one closest to <paramref name="from"/>. Null when they cannot get there.
    /// </summary>
    public Vec2? EnemyApproach(BuildingId id, Vec2 from)
    {
        if (GetBuilding(id) is not { } b) return null;
        var region = EnemyNav.RegionOf(from);
        if (region < 0) return null;
        var f = b.Footprint;
        var reach = Math.Max(f.Width, f.Depth) / 2 + Map.CellSize * 0.75;
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < 16; i++)
        {
            var angle = i * Math.PI / 8;
            var p = b.Position + new Vec2(Math.Cos(angle), Math.Sin(angle)) * reach;
            if (!Map.InWorldBounds(p) || !EnemyNav.IsGround(p) || EnemyNav.RegionOf(p) != region) continue;
            var d = p.DistanceTo(from);
            if (d < bestDistance) { bestDistance = d; best = p; }
        }
        return best;
    }

    /// <summary>Distance from a point to the edge of a building's footprint (0 inside).</summary>
    public double DistanceToBuilding(Building b, Vec2 p)
    {
        var local = b.Footprint.ToLocal(p);
        var dx = Math.Max(0, Math.Abs(local.X) - b.Footprint.Width / 2);
        var dy = Math.Max(0, Math.Abs(local.Y) - b.Footprint.Depth / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// The map-edge cell closest to <paramref name="target"/> that enemies can walk from and from which
    /// settlers' land is reachable (walls may stand in between). Null if there is none.
    /// </summary>
    public Vec2? EdgeEntry(Vec2 target)
    {
        var region = Nav.RegionOf(target);
        if (region < 0) return null;
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        void Try(int x, int y)
        {
            if (!EnemyNav.IsGround(x, y) || Nav.RegionOf(x, y) != region) return;
            var p = Map.CellCenter(x, y);
            var d = p.DistanceTo(target);
            if (d < bestDistance) { bestDistance = d; best = p; }
        }
        for (var x = 0; x < Map.Width; x++) { Try(x, 0); Try(x, Map.Height - 1); }
        for (var y = 1; y < Map.Height - 1; y++) { Try(0, y); Try(Map.Width - 1, y); }
        return best;
    }

    /// <summary>Serial of the last line written into the history (0 = none since the start or loading).</summary>
    public long LogSerial { get; private set; }

    /// <summary>
    /// Writes a line into the settlement's history, dropping the oldest beyond the log size. With
    /// <paramref name="join"/> an equal event of the same day (a wall of thirty segments, a
    /// famine's dead) becomes one line with a count.
    /// </summary>
    internal void Log(string eventId, string text, EventPlace? place = null, bool bad = false, bool join = false, bool major = false)
    {
        var count = 1;
        if (join)
            for (var i = EventLog.Count - 1; i >= 0 && EventLog[i].Day == Day; i--)
            {
                if (EventLog[i].EventId != eventId) continue;
                count += EventLog[i].Count;
                EventLog.RemoveAt(i);
                break;
            }
        EventLog.Add(new LogEntry(Day, eventId, text) { Place = place, Bad = bad, Major = major, Count = count, Joins = join, Serial = ++LogSerial });
        while (EventLog.Count > Defs.Threats.LogSize) EventLog.RemoveAt(0);
    }

    /// <summary>Makes a settler a soldier of a unit in a squad (equipment must already be taken).</summary>
    internal void Enlist(Settler recruit, string unit, Squad squad)
    {
        if (recruit.Workplace is { } work) GetState(work)?.Workers.Remove(recruit.Id);
        recruit.Workplace = null;
        AbortPlan(recruit);
        squad.Members.Add(recruit.Id);
        recruit.Soldier = new SoldierInfo(unit, squad.Id);
    }

    /// <summary>A soldier becomes a settler again; the equipment goes back to storage.</summary>
    internal void Discharge(Settler s)
    {
        if (s.Soldier is not { } soldier) return;
        if (soldier.GarrisonedIn is { } tower)
        {
            GetState(tower)?.Garrison.Remove(s.Id);
            s.Position = s.PreviousPosition = AccessPoint(tower) ?? s.Position;
        }
        if (Squads.GetValueOrDefault(soldier.Squad) is { } squad)
        {
            squad.Members.Remove(s.Id);
            if (squad.Members.Count == 0) Squads.Remove(squad.Id);
        }
        foreach (var (res, n) in Defs.Unit(soldier.Unit).Equipment.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            AddToStorages(res, n, s.Position);
        AbortPlan(s);
        s.Soldier = null;
    }

    /// <summary>A levy squad with a free place, or a new one; it retreats to the given storehouse.</summary>
    internal Squad LevySquad(BuildingId home)
    {
        var squad = Squads.Values.FirstOrDefault(q => q.Levy && q.Members.Count < Defs.Military.SquadSize);
        if (squad is not null) return squad;
        var id = NextSquadId++;
        squad = new Squad(id, $"Ополчення {id}", home) { Levy = true };
        Squads.Add(id, squad);
        return squad;
    }

    /// <summary>Squad of a barracks with a free place, or a new one.</summary>
    internal Squad SquadFor(BuildingId barracks)
    {
        var squad = Squads.Values.FirstOrDefault(q => q.Home == barracks && q.Members.Count < Defs.Military.SquadSize);
        if (squad is not null) return squad;
        var id = NextSquadId++;
        squad = new Squad(id, $"Загін {id}", barracks);
        Squads.Add(id, squad);
        return squad;
    }

    /// <summary>Wall segment positions along a line: centres of the map cells from start to end (8-connected).</summary>
    public IEnumerable<Vec2> WallCells(Vec2 start, Vec2 end)
    {
        var (x0, y0) = Map.CellOf(start);
        var (x1, y1) = Map.CellOf(end);
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            yield return Map.CellCenter(x0, y0);
            if (x0 == x1 && y0 == y1) yield break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    // =====================================================================
    // Saves: raw access for Persistence (no rules applied, navigation rebuilt once at the end)
    // =====================================================================

    internal (int Building, int Road, int Settler) NextIds
    {
        get => (_nextBuildingId, _nextRoadId, _nextSettlerId);
        set => (_nextBuildingId, _nextRoadId, _nextSettlerId) = value;
    }

    internal void RestoreBuilding(string defId, BuildingId id, Vec2 position, double rotation, BuildingState state)
    {
        var b = new Building(id, defId, position, rotation, BuildingFootprint(Defs.Building(defId), position, rotation));
        _buildings.Add(id.Value, b);
        _states.Add(id.Value, state);
    }

    internal void AddRuinFromSave(Ruin ruin) => _ruins.Add(ruin.Id.Value, ruin);

    internal void RestoreRoad(string defId, RoadId id, Vec2 start, Vec2 end) =>
        _roads.Add(id.Value, new Road(id, defId, start, end, OrientedRect.FromSegment(start, end, Defs.Road(defId).Width)));

    internal void RestoreSettler(Settler s) => _settlers.Add(s.Id.Value, s);

    internal void RestoreAway(Settler s) => _away.Add(s.Id.Value, s);

    internal void RestoreEnemy(Enemy e) => _enemies.Add(e.Id, e);

    // =====================================================================
    // Navigation grid upkeep
    // =====================================================================

    /// <summary>Rebuilds the whole nav grid after terrain was edited directly (tools, tests).</summary>
    internal void RefreshNavigation() => RecomputeNav(0, 0, Map.Width - 1, Map.Height - 1);

    private void RecomputeNav(Aabb bounds)
    {
        var (x0, y0) = Map.CellOf(new Vec2(bounds.MinX, bounds.MinY));
        var (x1, y1) = Map.CellOf(new Vec2(bounds.MaxX, bounds.MaxY));
        RecomputeNav(x0, y0, x1, y1);
    }

    /// <summary>Cell cost = terrain cost, blocked under buildings, cheaper on roads, dearer in ruins.</summary>
    private void RecomputeNav(int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var terrain = Defs.Terrain(Map.TerrainAt(x, y));
            var i = y * Map.Width + x;
            if (!terrain.Walkable)
            {
                _groundCost[i] = NavGrid.Blocked;
                _groundKind[i] = terrain.Freezes ? GroundKind.StillWater : GroundKind.Blocked;
                ApplyCover(x, y);
                continue;
            }

            var centre = Map.CellCenter(x, y);
            var cost = (float)terrain.MoveCost;
            var kind = terrain.Freezes ? GroundKind.StillWater : terrain.Water ? GroundKind.Road : GroundKind.Open;
            var blocked = false;
            var gate = false;
            foreach (var b in _buildings.Values)
            {
                var def = Defs.Building(b.DefId);
                if (def.Walkable || !b.Footprint.Bounds().Contains(centre) || !b.Footprint.Contains(centre)) continue;
                // A finished gate lets settlers through but stops enemies.
                if (def.Gate && IsComplete(b.Id)) { gate = true; continue; }
                blocked = true;
                break;
            }
            if (!blocked)
            {
                foreach (var r in _roads.Values)
                {
                    if (!r.Footprint.Bounds().Contains(centre) || !r.Footprint.Contains(centre)) continue;
                    cost = (float)(terrain.MoveCost / Defs.Road(r.DefId).SpeedMultiplier);
                    kind = GroundKind.Road;
                    break;
                }
                // Ruins are walked through, slowly (stage R9d): path costs and the walking speed both use this.
                foreach (var ruin in _ruins.Values)
                {
                    if (!ruin.Footprint.Bounds().Contains(centre) || !ruin.Footprint.Contains(centre)) continue;
                    cost = (float)(cost * Defs.Condition.RuinMoveCost);
                    break;
                }
            }
            _groundCost[i] = cost;
            _groundKind[i] = blocked ? GroundKind.Blocked : gate ? GroundKind.Gate : kind;
            ApplyCover(x, y);
        }
    }

    // Stage R10c: snow and ice change what the ground costs to walk. The cost without them is kept
    // per cell, so a change of the cover need not look at every building and road again.
    private enum GroundKind : byte
    {
        Blocked,
        /// <summary>Snow makes it slower.</summary>
        Open,
        /// <summary>Trodden or flowing: neither snow nor ice changes it.</summary>
        Road,
        /// <summary>As a road for settlers, closed to enemies.</summary>
        Gate,
        /// <summary>Can be walked on while its ice holds.</summary>
        StillWater,
    }

    private readonly float[] _groundCost;
    private readonly GroundKind[] _groundKind;

    private void ApplyCover(int x, int y)
    {
        var i = y * Map.Width + x;
        var kind = _groundKind[i];
        var cost = kind == GroundKind.Blocked ? NavGrid.Blocked : _groundCost[i];
        var seasonal = false;
        var ground = Defs.Climate.Ground;
        if (kind == GroundKind.Open && Climate.SnowStage > 0) cost = (float)(cost * ground.SnowMoveCost[Climate.SnowStage - 1]);
        else if (kind == GroundKind.StillWater && Climate.IceState != IceState.None)
        {
            seasonal = float.IsInfinity(cost); // shallows are waded through all year
            var ice = (float)(Climate.IceState == IceState.Firm ? ground.IceMoveCost : ground.ThinIceMoveCost);
            cost = seasonal ? ice : Math.Min(cost, ice);
        }
        Nav.SetCost(x, y, cost, seasonal);
        EnemyNav.SetCost(x, y, kind == GroundKind.Gate ? NavGrid.Blocked : cost, seasonal);
    }

    /// <summary>The snow stage or the ice has changed: walking costs follow everywhere.</summary>
    internal void RefreshCover()
    {
        for (var y = 0; y < Map.Height; y++)
        for (var x = 0; x < Map.Width; x++)
            ApplyCover(x, y);
    }
}
