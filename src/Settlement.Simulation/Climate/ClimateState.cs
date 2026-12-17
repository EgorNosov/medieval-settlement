using Settlement.Core.Events;

namespace Settlement.Simulation.Climate;

/// <summary>Current season and weather (indices into <c>DefDatabase.Seasons</c> / <c>Weather</c>).</summary>
public sealed class ClimateState
{
    public int Season { get; internal set; }
    public int Weather { get; internal set; }
    /// <summary>Day the weather was drawn for; -1 before the first draw.</summary>
    public long WeatherDay { get; internal set; } = -1;
}

public sealed record SeasonChanged(int Season) : IDomainEvent;
public sealed record WeatherChanged(int Weather) : IDomainEvent;
