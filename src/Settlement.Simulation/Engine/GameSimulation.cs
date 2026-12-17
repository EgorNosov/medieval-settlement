using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Time;
using Settlement.Simulation.Commands;
using Settlement.Simulation.World;
using Settlement.Simulation.World.Generation;

namespace Settlement.Simulation.Engine;

/// <summary>
/// Entry point used by the presentation layer: owns the world, clock, event bus and
/// command queue. The host calls <see cref="Update"/> once per frame with real elapsed time.
/// </summary>
public sealed class GameSimulation
{
    private readonly Queue<IGameCommand> _commands = new();

    public GameSimulation(DefDatabase defs, ulong seed, GameClock? clock = null)
    {
        World = new GameWorld(defs, MapGenerator.Generate(defs, seed), seed);
        Clock = clock ?? new GameClock();
        Events = new EventBus();
    }

    public GameWorld World { get; }
    public GameClock Clock { get; }
    public EventBus Events { get; }

    /// <summary>Game time elapsed, in seconds.</summary>
    public double GameSeconds => Clock.CurrentTick * Clock.TickDuration;

    public void Enqueue(IGameCommand command) => _commands.Enqueue(command);

    /// <summary>
    /// Applies queued commands, then advances time. Commands are applied even while paused,
    /// so the player can plan construction on pause (stamped with the current tick).
    /// Returns the number of ticks simulated.
    /// </summary>
    public int Update(double realDeltaSeconds)
    {
        ApplyCommands();
        var ticks = Clock.Advance(realDeltaSeconds);
        // Stage 1 has no per-tick systems yet (construction is instant). Systems are
        // introduced with their first real user in stage 2; see docs/STATUS.md.
        Events.Flush();
        return ticks;
    }

    private void ApplyCommands()
    {
        var context = new CommandContext(World, Events, Clock.CurrentTick);
        while (_commands.Count > 0) _commands.Dequeue().Execute(context);
    }
}
