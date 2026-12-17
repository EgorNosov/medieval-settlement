namespace Settlement.Core.Time;

/// <summary>
/// Converts real (frame) time into a whole number of fixed simulation ticks,
/// honouring pause and game speed. Simulation systems must only ever advance
/// by ticks produced here, never by frame delta.
/// </summary>
public sealed class GameClock
{
    private double _accumulatedSeconds;

    /// <param name="ticksPerSecond">Simulation ticks per second of game time at speed 1.</param>
    /// <param name="maxTicksPerAdvance">Upper bound per call, protects against a spiral of death on slow frames.</param>
    public GameClock(int ticksPerSecond = 10, int maxTicksPerAdvance = 50)
    {
        if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
        if (maxTicksPerAdvance <= 0) throw new ArgumentOutOfRangeException(nameof(maxTicksPerAdvance));
        TicksPerSecond = ticksPerSecond;
        MaxTicksPerAdvance = maxTicksPerAdvance;
    }

    public int TicksPerSecond { get; }
    public int MaxTicksPerAdvance { get; }

    /// <summary>Game seconds represented by a single tick.</summary>
    public double TickDuration => 1.0 / TicksPerSecond;

    /// <summary>Total ticks elapsed since the start of the game. Persisted in saves.</summary>
    public long CurrentTick { get; private set; }

    public bool IsPaused { get; private set; }

    /// <summary>
    /// How far real time has progressed towards the next tick (0..1). Renderers use it to
    /// interpolate positions between ticks; it never affects the simulation.
    /// </summary>
    public double Alpha => Math.Clamp(_accumulatedSeconds * TicksPerSecond, 0, 1);

    /// <summary>Speed multiplier applied to real time (1 = normal).</summary>
    public double Speed { get; private set; } = 1.0;

    public void Pause() => IsPaused = true;
    public void Resume() => IsPaused = false;
    public void TogglePause() => IsPaused = !IsPaused;

    public void SetSpeed(double speed)
    {
        if (speed <= 0 || double.IsNaN(speed) || double.IsInfinity(speed))
            throw new ArgumentOutOfRangeException(nameof(speed), "Use Pause() to stop time.");
        Speed = speed;
    }

    /// <summary>
    /// Feeds elapsed real time and returns how many ticks the simulation must run now.
    /// The caller runs exactly that many ticks; CurrentTick is advanced here.
    /// </summary>
    public int Advance(double realDeltaSeconds)
    {
        if (realDeltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(realDeltaSeconds));
        if (IsPaused) return 0;

        _accumulatedSeconds += realDeltaSeconds * Speed;
        var ticks = (int)Math.Floor(_accumulatedSeconds * TicksPerSecond + 1e-9);
        if (ticks > MaxTicksPerAdvance)
        {
            ticks = MaxTicksPerAdvance;
            // Drop the backlog rather than let it grow without bound.
            _accumulatedSeconds = 0;
        }
        else
        {
            _accumulatedSeconds -= ticks * TickDuration;
            if (_accumulatedSeconds < 0) _accumulatedSeconds = 0;
        }

        CurrentTick += ticks;
        return ticks;
    }

    /// <summary>Restores the tick counter when loading a save.</summary>
    public void RestoreTick(long tick)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        CurrentTick = tick;
        _accumulatedSeconds = 0;
    }
}
