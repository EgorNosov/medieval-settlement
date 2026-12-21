using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Construction;

namespace Settlement.Simulation.World;

/// <summary>
/// What is left of a building destroyed by decay, fire or enemies (redesign stage R9d). It keeps the
/// building's id (so its look stays the same), type, level and placement until the player clears it
/// or restores the building on the same spot with the same id. A ruin is walked through slowly
/// (condition.json ruinMoveCost) and reserves its ground: nothing can be built on it.
/// Ids never clash: building ids are never reused, and a ruin's id belongs to no standing building.
/// </summary>
public sealed class Ruin
{
    public required BuildingId Id { get; init; }
    public required string DefId { get; init; }
    public required int Level { get; init; }
    public required Vec2 Position { get; init; }
    public required double Rotation { get; init; }
    public required OrientedRect Footprint { get; init; }
    /// <summary>Day the building was destroyed.</summary>
    public required long Day { get; init; }
    /// <summary>Why: <see cref="Threats.BuildingDestroyed"/> causes (decay, fire) or the enemy's id.</summary>
    public required string Cause { get; init; }
    /// <summary>Non-null while builders clear the ruin (work only, no materials).</summary>
    public ConstructionSite? Clearing { get; set; }
}

public sealed record RuinAppeared(BuildingId Id) : IDomainEvent;
/// <summary>A ruin is gone: cleared, or turned back into a building site (restored).</summary>
public sealed record RuinRemoved(BuildingId Id) : IDomainEvent;
public sealed record RuinCleared(BuildingId Id) : IDomainEvent;
public sealed record RuinRestoring(BuildingId Id) : IDomainEvent;
