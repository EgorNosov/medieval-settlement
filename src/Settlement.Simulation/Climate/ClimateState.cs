using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Climate;

/// <summary>
/// One spell of weather (stage R10): which weather (index into <c>DefDatabase.Weather</c>), how
/// strong it is (0..1; its effects in climate.json are those at full strength) and its wind: the
/// world direction the wind blows towards (radians) and its strength 0..1.
/// </summary>
public readonly record struct WeatherSpell(int Weather, double Intensity, double WindAngle, double Wind)
{
    /// <summary>The wind as a vector: direction it blows towards × strength.</summary>
    public Vec2 WindVector => new Vec2(Math.Cos(WindAngle), Math.Sin(WindAngle)) * Wind;
}

/// <summary>The ice on still water as something to walk on (stage R10c).</summary>
public enum IceState
{
    /// <summary>Open water, or ice too thin to step on.</summary>
    None,
    /// <summary>It held and is melting: still walkable, but paths avoid it.</summary>
    Thin,
    Firm,
}

/// <summary>
/// Current season and weather, and what they leave on the land: the snow cover and the ice on
/// still water, 0..1 of full.
/// Stage R10: weather comes in fronts. A spell lasts for days (tomorrow depends on today), and a
/// change takes a while: during it the effects of the old spell (<see cref="From"/>) give way to
/// those of the new one (<see cref="To"/>) by <see cref="Blend"/>. A change planned for later in
/// the day waits in <see cref="Next"/>.
/// </summary>
public sealed class ClimateState
{
    public int Season { get; internal set; }
    /// <summary>The weather now: the one coming in during a change (it is "starting to rain").</summary>
    public int Weather => To.Weather;
    /// <summary>Day the weather was planned for; -1 before the first plan (or to have it planned now).</summary>
    public long WeatherDay { get; internal set; } = -1;

    /// <summary>The spell giving way during a change (equal to <see cref="To"/> when none is under way).</summary>
    public WeatherSpell From { get; internal set; }
    /// <summary>The spell coming in, or the settled one.</summary>
    public WeatherSpell To { get; internal set; }
    /// <summary>Tick the change from <see cref="From"/> to <see cref="To"/> began.</summary>
    public long ChangeStart { get; internal set; }
    /// <summary>How many ticks the change takes (at least 1).</summary>
    public long ChangeTicks { get; internal set; } = 1;
    /// <summary>A change planned for later today, or null.</summary>
    public WeatherSpell? Next { get; internal set; }
    /// <summary>Tick the planned change begins.</summary>
    public long NextStart { get; internal set; }
    /// <summary>How far the change has come, 0..1 (1 = settled on <see cref="To"/>).</summary>
    public double Blend { get; internal set; } = 1;
    /// <summary>A creative command changed the season or the weather: the climate system applies it now.</summary>
    internal bool Replan { get; set; }

    /// <summary>Strength of the weather now (the spells' blended).</summary>
    public double Intensity => From.Intensity + (To.Intensity - From.Intensity) * Blend;
    /// <summary>The wind now: direction it blows towards × strength 0..1 (the spells' blended).</summary>
    public Vec2 WindVector => From.WindVector + (To.WindVector - From.WindVector) * Blend;
    public double Wind => WindVector.Length;

    /// <summary>Settles on one spell at once (start of a game, old saves, tests).</summary>
    internal void Hold(WeatherSpell spell)
    {
        From = To = spell;
        Next = null;
        Blend = 1;
    }

    /// <summary>Starts a change to a spell from what there is now (a change under way is caught where it stands).</summary>
    internal void ChangeTo(WeatherSpell spell, long start, long ticks)
    {
        From = Current;
        To = spell;
        ChangeStart = start;
        ChangeTicks = Math.Max(1, ticks);
        Blend = 0;
    }

    /// <summary>A change under way settles within this many ticks from now; it goes on from where it is.</summary>
    internal void Hurry(long tick, long ticks)
    {
        if ((1 - Blend) * ChangeTicks <= ticks) return;
        ChangeTicks = Math.Max(1, (long)Math.Round(ticks / (1 - Blend)));
        ChangeStart = tick - (long)Math.Round(Blend * ChangeTicks);
    }

    /// <summary>The spell as it stands now: during a change, the new weather with the blended strength and wind.</summary>
    public WeatherSpell Current
    {
        get
        {
            if (Blend >= 1) return To;
            var wind = WindVector;
            return new WeatherSpell(Blend >= 0.5 ? To.Weather : From.Weather, Intensity,
                wind.Length > 1e-9 ? Math.Atan2(wind.Y, wind.X) : To.WindAngle, wind.Length);
        }
    }

    /// <summary>Day the snow and ice below belong to; -1 before the first day.</summary>
    public long CoverDay { get; internal set; } = -1;
    /// <summary>Snow cover at the start of <see cref="CoverDay"/>.</summary>
    public double SnowBefore { get; internal set; }
    /// <summary>Snow cover the day ends with (after its season and weather).</summary>
    public double Snow { get; internal set; }
    public double IceBefore { get; internal set; }
    public double Ice { get; internal set; }

    /// <summary>How wet the ground is, 0 dry .. 1 soaked with puddles (stage R10e): rain soaks it, sun and wind dry it.</summary>
    public double Wet { get; internal set; }

    /// <summary>How many of climate.json's ground.snowStages the snow has reached: walking off the roads is slower at each.</summary>
    public int SnowStage { get; internal set; }
    public IceState IceState { get; internal set; }

    /// <summary>Snow cover a share of the way through the day (the change is spread over it).</summary>
    public double SnowAt(double dayFraction) => SnowBefore + (Snow - SnowBefore) * Math.Clamp(dayFraction, 0, 1);
    public double IceAt(double dayFraction) => IceBefore + (Ice - IceBefore) * Math.Clamp(dayFraction, 0, 1);
}

public sealed record SeasonChanged(int Season) : IDomainEvent;
/// <summary>A new weather has begun to come in (its change has started).</summary>
public sealed record WeatherChanged(int Weather) : IDomainEvent;
