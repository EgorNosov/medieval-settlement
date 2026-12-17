using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Roads;

public readonly record struct RoadId(int Value)
{
    public override string ToString() => $"R{Value}";
}

/// <summary>Straight road segment. Segments may overlap each other to form junctions.</summary>
public sealed record Road(RoadId Id, string DefId, Vec2 Start, Vec2 End, OrientedRect Footprint);

public sealed record RoadPlaced(Road Road) : IDomainEvent;
public sealed record RoadRemoved(RoadId Id) : IDomainEvent;
