using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Population;

/// <summary>A wound left by an enemy (realism stage С2). Plain data.</summary>
public sealed class Wound
{
    /// <summary>Days until it closes, or until the festering passes by itself.</summary>
    public double DaysLeft { get; set; }
    /// <summary>Cleaned and dressed by a healer: heals faster and does not fester.</summary>
    public bool Treated { get; set; }
    public bool Festering { get; set; }
    /// <summary>The least health the settler was left with: a deep wound can cripple.</summary>
    public double Worst { get; set; } = 1;
    /// <summary>The enemy that gave it.</summary>
    public string Cause { get; set; } = "";
}

/// <summary>Somebody who died on the map and is not buried yet (realism stage С2). Plain data.</summary>
public sealed class Body
{
    public required SettlerId Id { get; init; }
    public required string Name { get; init; }
    public required string RaceId { get; init; }
    public Appearance Appearance { get; init; }
    /// <summary>Years it lived; null in the bodies of games before ages.</summary>
    public int? Age { get; init; }
    /// <summary>Where it lies; while <see cref="Carried"/> it is with its bearer.</summary>
    public Vec2 Position { get; set; }
    /// <summary>Game days (with the fraction) at the death.</summary>
    public double DiedAt { get; init; }
    public string Cause { get; init; } = "";
    /// <summary>The settler who came to bury it.</summary>
    public SettlerId? Bearer { get; set; }
    public bool Carried { get; set; }
}

/// <summary>A grave at a cemetery.</summary>
public sealed record Grave(int Id, string Name, long Day, string Cause, int? Age = null);

public sealed record SettlerWounded(SettlerId Id, string Cause) : IDomainEvent;
public sealed record WoundFestered(SettlerId Id) : IDomainEvent;
/// <summary>A neighbour brought the wounded one to the healer.</summary>
public sealed record WoundedCarried(SettlerId Id, SettlerId Bearer) : IDomainEvent;
public sealed record WoundDressed(SettlerId Id) : IDomainEvent;
/// <param name="Lame">It left the settler lame; otherwise only a scar at most.</param>
public sealed record WoundHealed(SettlerId Id, bool Lame, bool Scar) : IDomainEvent;
public sealed record SettlerBuried(SettlerId Id, string Name, Buildings.BuildingId Cemetery) : IDomainEvent;
/// <summary>Nobody buried the body in time.</summary>
public sealed record BodyDecayed(SettlerId Id, string Name, Vec2 Position) : IDomainEvent;
