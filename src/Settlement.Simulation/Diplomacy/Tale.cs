using Settlement.Core.Geometry;

namespace Settlement.Simulation.Diplomacy;

/// <summary>What people tell of the settlement (factions stage Ф8).</summary>
public enum TaleKind { TreatyBroken, LoanOverdue, LoanRepaid, RefugeesTaken, Plundered, CapitalRazed, TownSpared, CapitalSpared }

/// <summary>
/// A deed of the player that goes from mouth to mouth: it spreads by the roads from the place where it
/// happened and fades with the years. Plain data: who has heard it follows from the day and the place.
/// </summary>
public sealed class Tale
{
    public long Day { get; set; }
    public TaleKind Kind { get; set; }
    /// <summary>The faction it was done to; it knows at once.</summary>
    public string Faction { get; set; } = "";
    /// <summary>Name of the town, if it was about one.</summary>
    public string? Town { get; set; }
    /// <summary>Where on the world map it happened.</summary>
    public Vec2 Place { get; set; }
    /// <summary>What it adds to the player's fame while it is fresh.</summary>
    public double Value { get; set; }
    /// <summary>The day a singer made a song of it (null = nobody did): it goes faster and is as fresh as new.</summary>
    public long? Sung { get; set; }
    /// <summary>Monks spoke for the settlement: it weighs less, and no more can be done about it.</summary>
    public bool Atoned { get; set; }
}
