using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.Diplomacy;

/// <summary>What an embassy is sent for; whatever it carries is given first (coins of a peace embassy pay for the peace).</summary>
public enum EmbassyPurpose { Gift, TradeAgreement, Alliance, Peace }

public enum EmbassyPhase
{
    /// <summary>Its people walk to the edge of the local map.</summary>
    Gathering,
    Going,
    /// <summary>In the faction's capital, its errand done.</summary>
    Staying,
    Returning,
    /// <summary>Seized: a war broke out. Peace or a ransom sets them free.</summary>
    Held,
    /// <summary>Called back or set free: turns home from where it is.</summary>
    TurningBack,
}

/// <summary>
/// The player's own people on a journey to a faction's capital (factions stage Ф3). While they are on the
/// road they are not in <c>GameWorld.Settlers</c> but in <c>GameWorld.Away</c>. Plain data: it is saved as is.
/// </summary>
public sealed class Embassy
{
    public int Id { get; set; }
    public string Faction { get; set; } = "";
    public EmbassyPurpose Purpose { get; set; }
    /// <summary>Settler ids; the dead are taken off.</summary>
    public List<int> People { get; set; } = [];
    public string? Resource { get; set; }
    public int Amount { get; set; }
    /// <summary>Weapons taken along; they come back to the stores.</summary>
    public int Weapons { get; set; }
    public EmbassyPhase Phase { get; set; }
    /// <summary>Called off while still gathering.</summary>
    public bool Recalled { get; set; }
    /// <summary>Game days (with their fraction) when the present leg of the journey, or the stay, began and ends.</summary>
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>Whole days on the road each way.</summary>
    public int RoadDays { get; set; }
    /// <summary>The faction's capital on the world map.</summary>
    public Vec2 Place { get; set; }
    /// <summary>Days on the road already looked at for adventures.</summary>
    public int Rolls { get; set; }
    /// <summary>What they saw in the capital: the player learns it when they are home.</summary>
    public FactionNews? News { get; set; }
}

/// <summary>A settler left the local map with an embassy (it is not dead).</summary>
public sealed record SettlerDeparted(SettlerId Id) : IDomainEvent;
