using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Diplomacy;

public enum Stance { Peace, War }

public enum Treaty { TradeAgreement, Alliance }

/// <summary>
/// An independent faction (GDD §9): a settlement beyond the map edge with its own people, wealth and
/// army, an attitude to the player and relations with the other factions. Plain data: it is saved as is.
/// </summary>
public sealed class Faction
{
    public string Id { get; set; } = "";
    /// <summary>Where its people enter the local map and leave it: the map-edge point on the way to its capital.</summary>
    public Vec2 Home { get; set; }
    /// <summary>−100 (hatred) … 100 (friendship).</summary>
    public double Attitude { get; set; }
    public Stance Stance { get; set; }
    /// <summary>Day the current stance began.</summary>
    public long StanceSince { get; set; }
    public bool TradeAgreement { get; set; }
    public bool Alliance { get; set; }
    /// <summary>Its towns on the world map, the capital first; never empty while the faction lives.</summary>
    public List<Town> Towns { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public Town Capital => Towns.FirstOrDefault(t => t.Capital) ?? Towns[0];
    /// <summary>The people of all its towns.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Population => Towns.Sum(t => t.Population);
    /// <summary>Fighting strength (warriors' worth); peacetime level is population × militaryShare.</summary>
    public double Strength { get; set; }
    public double Wealth { get; set; }
    /// <summary>Relations with other factions (faction id → −100..100).</summary>
    public SortedDictionary<string, double> Relations { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The faction it is at war with (not the player), and until which day.</summary>
    public string? AtWarWith { get; set; }
    public long WarUntil { get; set; }
    /// <summary>Day its last war band against the player arrives.</summary>
    public long LastWarRaidDay { get; set; } = -1;
    public long LastAidDay { get; set; } = -1000;
    /// <summary>Days its last army (against another faction) and its last reinforcement set out.</summary>
    public long LastArmyDay { get; set; } = -1000;
    public long LastReinforcementDay { get; set; } = -1000;
    /// <summary>Day its last caravan came.</summary>
    public long LastCaravanDay { get; set; }
    /// <summary>What it remembers the player for, the oldest first, and what the player last learnt of it.</summary>
    public List<Deed> Deeds { get; set; } = [];
    public FactionNews? News { get; set; }

    // ----- Special deals (Ф4) -----
    /// <summary>What the player owes it.</summary>
    public Loan? Loan { get; set; }
    /// <summary>It protects the settlement for coins (one faction at a time); the day the next pay is due.</summary>
    public bool Protects { get; set; }
    public long NextProtectionPay { get; set; }
    public long LastTributeDay { get; set; } = -1000;
    public long LastFairDay { get; set; } = -1000;
    public long LastGuestDay { get; set; } = -1000;

    // ----- Monastery, horde, brotherhood, kin (Ф5) -----
    /// <summary>The settler who came from this faction by marriage.</summary>
    public int? Kin { get; set; }
    public long LastRefugeesDay { get; set; } = -1000;
    /// <summary>Day the horde's coming was announced, and until when the tribute paid keeps the peace.</summary>
    public long WarnedDay { get; set; } = -1000;
    public long TributeUntil { get; set; } = -1;
    /// <summary>The night thieves are to come (0 = none planned), the last one they came, and until when they are paid off.</summary>
    public long TheftDay { get; set; }
    public long LastTheftDay { get; set; } = -1000;
    public long TruceUntil { get; set; } = -1;
    /// <summary>Day its capital was taken (only of the <see cref="DiplomacyState.Fallen"/>, Ф6).</summary>
    public long FallenDay { get; set; }
    /// <summary>The day its kinsmen set out to avenge it (0 = nobody will, or they have already).</summary>
    public long RevengeDay { get; set; }
}

/// <summary>Coins borrowed from a faction; past its day the debt grows.</summary>
public sealed class Loan
{
    public double Owed { get; set; }
    /// <summary>The last day to pay it back without trouble.</summary>
    public long Due { get; set; }
    public long LastBandDay { get; set; } = -1000;
}

/// <summary>A town on the world map.</summary>
public sealed class Town
{
    public string Name { get; set; } = "";
    public bool Capital { get; set; }
    /// <summary>Leagues from the world map's corner.</summary>
    public Vec2 Position { get; set; }
    public double Population { get; set; }
    /// <summary>Taken by the player, it pays tribute until this day (Ф6); −1 = it does not.</summary>
    public long TributeUntil { get; set; } = -1;
    /// <summary>Plundered, it keeps watch until this day (Ф7); −1 = it does not.</summary>
    public long WatchUntil { get; set; } = -1;
}

/// <summary>
/// People of a faction on the road beyond the local map: an envoy to the player, or an army marching on
/// another faction's town or on the player (no <see cref="Target"/>). Armies whose road runs by the settlement enter the local map as a <see cref="Party"/>.
/// </summary>
public sealed class Journey
{
    public string Faction { get; set; } = "";
    public PartyKind Kind { get; set; }
    public int Count { get; set; }
    /// <summary>For an army: the faction it marches on.</summary>
    public string? Target { get; set; }
    public Vec2 From { get; set; }
    public Vec2 To { get; set; }
    public long StartDay { get; set; }
    public long ArrivesDay { get; set; }
    /// <summary>It ends at the player's settlement: the people then walk onto the local map.</summary>
    public bool ToPlayer { get; set; }
    public DiplomaticRequest? Request { get; set; }
    public DiplomaticOffer? Offer { get; set; }
    /// <summary>A war band marching on the player's settlement.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AgainstPlayer => Kind == PartyKind.Band || Kind == PartyKind.Army && Target is null;
}

public enum RequestKind
{
    /// <summary>The faction asks for goods by a deadline and pays part of their price.</summary>
    Goods,
    /// <summary>The faction asks the player to take its side against another faction.</summary>
    Support,
    /// <summary>The faction demands coins and gives nothing for them (Ф4).</summary>
    Tribute,
    /// <summary>The faction asks the player to take people in who have lost their homes (Ф5).</summary>
    Refugees,
    /// <summary>A wandering singer asks for supper and sings of a good deed (Ф9).</summary>
    Song,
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
    /// <summary>Factions' people on the roads of the wider world.</summary>
    public List<Journey> Journeys { get; set; } = [];
    /// <summary>The player's own people on their way to factions and back (Ф3).</summary>
    public List<Embassy> Embassies { get; set; } = [];
    public int NextEmbassyId { get; set; } = 1;
    /// <summary>Factions of the game data left out when this game was started.</summary>
    public List<string> Absent { get; set; } = [];
    /// <summary>Last day the daily diplomacy step ran.</summary>
    public long LastDay { get; set; } = -1;
    /// <summary>Last day the daily step of special deals ran (Ф4).</summary>
    public long LastDealDay { get; set; } = -1;
    /// <summary>Forest cells felled and planted since the forest folk last counted.</summary>
    public int Felled { get; set; }
    public int Planted { get; set; }

    /// <summary>Factions whose capital the player took: they are no more, but their ruins stay on the map (Ф6).</summary>
    public List<Faction> Fallen { get; set; } = [];
    /// <summary>Reports of the player's battles for towns, the oldest first.</summary>
    public List<BattleReport> Battles { get; set; } = [];
    /// <summary>The settlement feasts a victory until this moment, in game days (Ф7).</summary>
    public double FeastUntil { get; set; }
    /// <summary>What people tell of the settlement, the oldest first (Ф8).</summary>
    public List<Tale> Tales { get; set; } = [];
    /// <summary>What the neighbours call the settlement: key of fame.nicknames, null = nothing yet.</summary>
    public string? Nickname { get; set; }
    public long LastBardDay { get; set; }

    /// <summary>A faction, living or fallen.</summary>
    public Faction? Find(string id) => Get(id) ?? Fallen.FirstOrDefault(f => f.Id == id);

    public Faction? Get(string id) => Factions.FirstOrDefault(f => f.Id == id);
}

/// <summary>Something changed in the outside world (for the UI).</summary>
public sealed record DiplomacyChanged : IDomainEvent;
/// <summary>A faction declared war on the player (Player = false) or the player on it (true).</summary>
public sealed record WarDeclared(string Faction, bool ByPlayer) : IDomainEvent;
public sealed record PeaceMade(string Faction) : IDomainEvent;
public sealed record RequestReceived(int Request) : IDomainEvent;
public sealed record OfferReceived(int Offer) : IDomainEvent;
