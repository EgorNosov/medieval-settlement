using Settlement.Core.Events;

namespace Settlement.Simulation.Climate;

/// <summary>
/// Current season and weather (indices into <c>DefDatabase.Seasons</c> / <c>Weather</c>), and what
/// they leave on the land: the snow cover and the ice on still water, 0..1 of full.
/// Stage R7: snow and ice are shown on the map only; no system reads them yet (weather effects
/// come with stage R10).
/// </summary>
public sealed class ClimateState
{
    public int Season { get; internal set; }
    public int Weather { get; internal set; }
    /// <summary>Day the weather was drawn for; -1 before the first draw (or to have it redrawn now).</summary>
    public long WeatherDay { get; internal set; } = -1;

    /// <summary>Day the snow and ice below belong to; -1 before the first day.</summary>
    public long CoverDay { get; internal set; } = -1;
    /// <summary>Snow cover at the start of <see cref="CoverDay"/>.</summary>
    public double SnowBefore { get; internal set; }
    /// <summary>Snow cover the day ends with (after its season and weather).</summary>
    public double Snow { get; internal set; }
    public double IceBefore { get; internal set; }
    public double Ice { get; internal set; }

    /// <summary>Snow cover a share of the way through the day (the change is spread over it).</summary>
    public double SnowAt(double dayFraction) => SnowBefore + (Snow - SnowBefore) * Math.Clamp(dayFraction, 0, 1);
    public double IceAt(double dayFraction) => IceBefore + (Ice - IceBefore) * Math.Clamp(dayFraction, 0, 1);
}

public sealed record SeasonChanged(int Season) : IDomainEvent;
public sealed record WeatherChanged(int Weather) : IDomainEvent;
