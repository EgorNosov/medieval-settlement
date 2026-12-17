using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.Population;

/// <summary>Military part of a settler who became a soldier (squads live in the Military module).</summary>
public sealed class SoldierInfo(string unit, int squad)
{
    public string Unit { get; } = unit;
    public int Squad { get; set; } = squad;
    /// <summary>Controlled by the military system this tick (fighting or following an order).</summary>
    public bool OnDuty { get; set; }
    /// <summary>Tower the soldier sits in, if garrisoned.</summary>
    public BuildingId? GarrisonedIn { get; set; }
    public double Cooldown { get; set; }
    /// <summary>Enemy being fought.</summary>
    public int? Target { get; set; }
    public double RepathTimer { get; set; }
    public Vec2 PathGoal { get; set; }
}
