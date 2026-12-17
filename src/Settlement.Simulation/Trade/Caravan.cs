using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.Trade;

public enum CaravanPhase { Arriving, Trading, Leaving }

/// <summary>A merchant caravan walking from the map edge to a trading post and back.</summary>
public sealed class Caravan(int id, Vec2 position, Vec2 exit, BuildingId post)
{
    public int Id { get; } = id;
    public Vec2 Position { get; set; } = position;
    public Vec2 PreviousPosition { get; set; } = position;
    /// <summary>Map-edge point it came from and returns to.</summary>
    public Vec2 Exit { get; } = exit;
    public BuildingId Post { get; } = post;
    public CaravanPhase Phase { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    /// <summary>Seconds left at the trading post.</summary>
    public double Timer { get; set; }
    /// <summary>Goods for sale (resource → units).</summary>
    public SortedDictionary<string, int> Goods { get; } = new(StringComparer.Ordinal);
    /// <summary>The faction whose merchants these are (null without factions).</summary>
    public string? Faction { get; set; }
}

public enum TradeMode { None, Sell, Buy }

/// <summary>
/// Sell: sell what is above <see cref="Amount"/> in storage. Buy: buy until storage holds <see cref="Amount"/>.
/// </summary>
public sealed record TradeOrder(TradeMode Mode, int Amount);

/// <summary>Prices as factors of the base price; trading moves them, time brings them back to 1.</summary>
public sealed class Market
{
    /// <summary>What merchants pay the settlement (falls as the settlement sells).</summary>
    public SortedDictionary<string, double> SellFactor { get; } = new(StringComparer.Ordinal);
    /// <summary>What merchants ask (rises as the settlement buys).</summary>
    public SortedDictionary<string, double> BuyFactor { get; } = new(StringComparer.Ordinal);
    /// <summary>Fractions of coins not yet paid out (coins are whole units).</summary>
    public double CoinBalance { get; set; }
    public long LastRecoveryDay { get; set; }

    public double Sell(string resource) => SellFactor.GetValueOrDefault(resource, 1);
    public double Buy(string resource) => BuyFactor.GetValueOrDefault(resource, 1);
}

/// <summary>One finished visit: what changed hands.</summary>
public sealed record TradeRecord(
    IReadOnlyDictionary<string, int> Sold,
    IReadOnlyDictionary<string, int> Bought,
    int CoinsEarned,
    int CoinsSpent);

public sealed record CaravanSpawned(Caravan Caravan) : IDomainEvent;
public sealed record CaravanTraded(int Caravan, TradeRecord Record) : IDomainEvent;
public sealed record CaravanLeft(int Caravan) : IDomainEvent;
