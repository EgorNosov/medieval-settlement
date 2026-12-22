using Settlement.Core.Events;

namespace Settlement.Simulation.Creative;

/// <summary>
/// Creative mode (GDD §13): a separate kind of game with free, instant building and sandbox tools.
/// Chosen when the game starts and kept in saves; the tools are commands that ordinary games reject.
/// </summary>
public sealed class CreativeState
{
    /// <summary>The game was started in creative mode.</summary>
    public bool Enabled { get; internal set; }
    /// <summary>Storages are kept full of every resource.</summary>
    public bool InfiniteResources { get; internal set; }
    /// <summary>Season fixed by the player; null follows the calendar.</summary>
    public int? Season { get; internal set; }
    /// <summary>Weather fixed by the player; null draws it every day.</summary>
    public int? Weather { get; internal set; }
    /// <summary>Strength of the weather fixed by the player (0..1, stage R10); null: the spell's own.</summary>
    public double? Intensity { get; internal set; }
    /// <summary>Wind strength fixed by the player (0..1, stage R10); null: the spell's own.</summary>
    public double? Wind { get; internal set; }
    /// <summary>Wind direction fixed by the player (radians, the way it blows; stage R10); null: the spell's own.</summary>
    public double? WindAngle { get; internal set; }
    /// <summary>Snow cover fixed by the player (0..1, where snow can lie in the season); null follows the climate.</summary>
    public double? Snow { get; internal set; }
    /// <summary>Time of day fixed by the player (stage R8, shown only); null follows the clock.</summary>
    public Settlement.Core.Defs.DayPhase? TimeOfDay { get; internal set; }
}

public sealed record CreativeChanged : IDomainEvent;
