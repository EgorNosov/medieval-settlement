using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Diplomacy;

public enum Stance { Peace, War }

/// <summary>
/// An independent faction (GDD §9): a settlement beyond the map edge with its own people, wealth and
/// army, an attitude to the player and relations with the other factions. Plain data: it is saved as is.
/// </summary>
public sealed class Faction
{
    public string Id { get; set; } = "";
    /// <summary>Where its people come from and go back to (a map-edge point on its side).</summary>
    public Vec2 Home { get; set; }
    /// <summary>−100 (hatred) … 100 (friendship).</summary>
    public double Attitude { get; set; }
    public Stance Stance { get; set; }
    /// <summary>Day the current stance began.</summary>
    public long StanceSince { get; set; }
    public bool TradeAgreement { get; set; }
    public bool Alliance { get; set; }
    public double Population { get; set; }
    /// <summary>Fighting strength (warriors' worth); peacetime level is population × militaryShare.</summary>
    public double Strength { get; set; }
    public double Wealth { get; set; }
    /// <summary>Relations with other factions (faction id → −100..100).</summary>
    public SortedDictionary<string, double> Relations { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The faction it is at war with (not the player), and until which day.</summary>
    public string? AtWarWith { get; set; }
    public long WarUntil { get; set; }
    public long LastWarRaidDay { get; set; } = -1;
    public long LastAidDay { get; set; } = -1000;
    /// <summary>Days its last army (against another faction) and its last reinforcement set out.</summary>
    public long LastArmyDay { get; set; } = -1000;
    public long LastReinforcementDay { get; set; } = -1000;
}

public enum RequestKind
{
    /// <summary>The faction asks for goods by a deadline and pays part of their price.</summary>
    Goods,
    /// <summary>The faction asks the player to take its side against another faction.</summary>
    Support,
}

public enum OfferKind { TradeAgreement, Alliance, Peace }

public sealed class DiplomaticRequest
{
    public int Id { get; set; }
    public string Faction { get; set; } = "";
    public RequestKind Kind { get; set; }
    public string? Resource { get; set; }
    public int Amount { get; set; }
    /// <summary>For <see cref="RequestKind.Support"/>: the faction it fights.</summary>
    public string? Against { get; set; }
    /// <summary>Last day it can be answered.</summary>
    public long Until { get; set; }
}

public sealed class DiplomaticOffer
{
    public int Id { get; set; }
    public string Faction { get; set; } = "";
    public OfferKind Kind { get; set; }
    /// <summary>Coins asked for a peace (0 = free).</summary>
    public int Tribute { get; set; }
    public long Until { get; set; }
}

/// <summary>Everything about the outside world: factions, open requests and offers.</summary>
public sealed class DiplomacyState
{
    public List<Faction> Factions { get; set; } = [];
    public List<DiplomaticRequest> Requests { get; set; } = [];
    public List<DiplomaticOffer> Offers { get; set; } = [];
    public int NextId { get; set; } = 1;
    /// <summary>Factions' parties on the map (stage 8).</summary>
    public List<Party> Parties { get; set; } = [];
    public int NextPartyId { get; set; } = 1;
    /// <summary>Last day the daily diplomacy step ran.</summary>
    public long LastDay { get; set; } = -1;

    public Faction? Get(string id) => Factions.FirstOrDefault(f => f.Id == id);
}

/// <summary>Something changed in the outside world (for the UI).</summary>
public sealed record DiplomacyChanged : IDomainEvent;
/// <summary>A faction declared war on the player (Player = false) or the player on it (true).</summary>
public sealed record WarDeclared(string Faction, bool ByPlayer) : IDomainEvent;
public sealed record PeaceMade(string Faction) : IDomainEvent;
public sealed record RequestReceived(int Request) : IDomainEvent;
public sealed record OfferReceived(int Offer) : IDomainEvent;
