using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Core.Time;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
using Settlement.Simulation.Systems;
using Settlement.Simulation.World;
using Settlement.Simulation.World.Generation;

namespace Settlement.Simulation.Engine;

/// <summary>
/// Entry point used by the presentation layer: owns the world, clock, event bus, command queue
/// and systems. The host calls <see cref="Update"/> once per frame with real elapsed time.
/// </summary>
public sealed class GameSimulation
{
    private readonly Queue<IGameCommand> _commands = new();

    /// <param name="applyStart">Place the starting buildings, goods and settlers from start.json.</param>
    /// <param name="creative">Creative mode (GDD §13): free, instant building, infinite resources, no threats.</param>
    /// <param name="race">Race of the founders (races.json); null = start.json's.</param>
    /// <param name="factions">Factions of diplomacy.json in this game; null = all.</param>
    public GameSimulation(DefDatabase defs, ulong seed, GameClock? clock = null, bool applyStart = true, bool creative = false, string? race = null,
        string? difficulty = null, IReadOnlyCollection<string>? factions = null)
        : this(Chosen(new GameWorld(defs, MapGenerator.Generate(defs, seed), seed, factions), race, difficulty), clock, applyStart)
    {
        if (!creative) return;
        World.Creative.Enabled = true;
        World.Creative.InfiniteResources = true;
        World.ThreatsEnabled = false;
    }

    public GameSimulation(GameWorld world, GameClock? clock = null, bool applyStart = false)
    {
        World = world;
        Clock = clock ?? new GameClock();
        Events = new EventBus();
        // Fixed order: close the day, set season and weather, snow and ice underfoot, roll random events, the outside world's day, the settlement's embassies, grow crops, sickness
        // and fires, building combinations, food going bad, update needs, assign jobs and homes, let newcomers in, settlers act on all of that,
        // then soldiers and towers, enemies, factions' parties, and caravans move and trade; last, creative mode refills storages.
        Scheduler = new SystemScheduler(
        [
            new CalendarSystem(), new ClimateSystem(), new GroundCoverSystem(), new EventSystem(), new DiplomacySystem(), new DealSystem(), new EmbassySystem(), new ForestSystem(), new FarmingSystem(), new DiseaseSystem(), new WoundSystem(), new BurialSystem(),
            new FireSystem(), new ConditionSystem(), new ComboSystem(), new SpoilageSystem(), new NeedsSystem(), new LaborSystem(), new FamilySystem(), new SkillSystem(), new AgeSystem(), new HousingSystem(), new ImmigrationSystem(),
            new SettlerSystem(), new MilitarySystem(), new EnemySystem(), new PartySystem(), new CaravanSystem(), new CreativeSystem(),
        ]);
        if (applyStart) ApplyStart();
        _ = new Chronicle(World, Events); // after the start: the founding camp is no news
        // Combinations are derived from the buildings: known right away, also for a loaded world.
        ComboRules.Refresh(World);
    }

    private static GameWorld Chosen(GameWorld world, string? race, string? difficulty)
    {
        if (race is not null)
        {
            _ = world.Defs.Race(race); // unknown race: KeyNotFoundException
            world.PlayerRace = race;
        }
        if (difficulty is not null) world.Difficulty = world.Defs.Difficulty(difficulty); // unknown: KeyNotFoundException
        return world;
    }

    public GameWorld World { get; }
    public GameClock Clock { get; }
    public EventBus Events { get; }
    public SystemScheduler Scheduler { get; }

    /// <summary>Game time elapsed, in seconds.</summary>
    public double GameSeconds => Clock.CurrentTick * Clock.TickDuration;

    public void Enqueue(IGameCommand command) => _commands.Enqueue(command);

    /// <summary>
    /// Applies queued commands, then advances time tick by tick. Commands are applied even while
    /// paused, so the player can plan construction on pause (stamped with the current tick).
    /// Returns the number of ticks simulated.
    /// </summary>
    public int Update(double realDeltaSeconds)
    {
        ApplyCommands();
        var startTick = Clock.CurrentTick;
        var ticks = Clock.Advance(realDeltaSeconds);
        for (var i = 1; i <= ticks; i++) Step(startTick + i);
        Events.Flush();
        return ticks;
    }

    /// <summary>Runs exactly one tick without touching the clock's real-time accounting (tests, tools).</summary>
    public void StepOnce()
    {
        ApplyCommands();
        Clock.RestoreTick(Clock.CurrentTick + 1);
        Step(Clock.CurrentTick);
        Events.Flush();
    }

    private void Step(long tick)
    {
        Scheduler.Tick(new SimContext(World, Events, tick, Clock.TickDuration));
        Events.Flush();
    }

    private void ApplyCommands()
    {
        var context = new CommandContext(World, Events, Clock.CurrentTick);
        while (_commands.Count > 0) _commands.Dequeue().Execute(context);
    }

    /// <summary>Starting camp: buildings (finished), goods in storage and settlers around it.</summary>
    private void ApplyStart()
    {
        var start = World.Defs.Start;
        var origin = World.Map.StartPosition;
        foreach (var sb in start.Buildings)
        {
            var b = World.AddBuilding(sb.Id, new Vec2(origin.X + sb.OffsetX, origin.Y + sb.OffsetY), sb.Rotation, complete: true);
            Events.Publish(new BuildingPlaced(b));
            Events.Publish(new BuildingCompleted(b.Id));
        }
        foreach (var (res, amount) in start.Resources.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (World.AddToStorages(res, (int)Math.Round(amount * World.Difficulty.StartGoods), origin) is > 0 and var lost) World.LogLost(res, lost, origin);

        var anchor = World.Buildings.FirstOrDefault() is { } first ? World.AccessPoint(first.Id) ?? origin : origin;
        for (var i = 0; i < start.Settlers; i++)
        {
            // Small deterministic ring around the entrance of the first building.
            var angle = i * (Math.PI * 2 / Math.Max(1, start.Settlers));
            var p = anchor + new Vec2(Math.Cos(angle), Math.Sin(angle)) * 2.5;
            if (!World.Nav.IsWalkable(p)) p = anchor;
            Events.Publish(new SettlerSpawned(World.AddSettler(World.PlayerRace, p)));
        }
        Events.Flush();
    }
}
