using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Buildings;

public readonly record struct BuildingId(int Value)
{
    public override string ToString() => $"B{Value}";
}

/// <summary>
/// A placed building. Immutable: moving a building replaces the record.
/// Construction is instant in stage 1 (no materials or builders yet).
/// </summary>
public sealed record Building(BuildingId Id, string DefId, Vec2 Position, double Rotation, OrientedRect Footprint);

public sealed record BuildingPlaced(Building Building) : IDomainEvent;
public sealed record BuildingMoved(Building Building) : IDomainEvent;
public sealed record BuildingRemoved(BuildingId Id) : IDomainEvent;
