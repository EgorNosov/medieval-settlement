using Settlement.Core.Events;

namespace Settlement.Simulation.Economy;

/// <summary>Totals of one finished game day.</summary>
public sealed record DayRecord
{
    public long Day { get; init; }
    public IReadOnlyDictionary<string, int> Produced { get; init; } = new SortedDictionary<string, int>();
    public IReadOnlyDictionary<string, int> Consumed { get; init; } = new SortedDictionary<string, int>();
    /// <summary>What went bad in the stores (stage С1).</summary>
    public IReadOnlyDictionary<string, int> Spoiled { get; init; } = new SortedDictionary<string, int>();
    public int Population { get; init; }
    public int Arrivals { get; init; }
    public int Deaths { get; init; }
    public double AverageMood { get; init; }
    public double AverageHealth { get; init; }
    /// <summary>Food in storage at the end of the day (sum of food values).</summary>
    public double FoodStock { get; init; }
    /// <summary>Every resource in storage at the end of the day; empty = not known (days from older saves).</summary>
    public IReadOnlyDictionary<string, int> Stock { get; init; } = new SortedDictionary<string, int>();
}

/// <summary>
/// Production and consumption per game day. Systems record events as they happen; at the end of
/// each day the totals are archived (the last <c>statsDays</c> days are kept).
/// Plain data so it can be saved.
/// </summary>
public sealed class EconomyStats
{
    private readonly SortedDictionary<string, int> _produced = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _consumed = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _producedTotal = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _consumedTotal = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _spoiled = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _spoiledTotal = new(StringComparer.Ordinal);
    private readonly List<DayRecord> _history = [];

    public IReadOnlyDictionary<string, int> ProducedToday => _produced;
    public IReadOnlyDictionary<string, int> ConsumedToday => _consumed;
    public IReadOnlyDictionary<string, int> SpoiledToday => _spoiled;
    public int ArrivalsToday { get; private set; }
    public int DeathsToday { get; private set; }
    public int TotalArrivals { get; private set; }
    public int TotalDeaths { get; private set; }
    /// <summary>Children born here (С3).</summary>
    public int TotalBirths { get; internal set; }
    /// <summary>Finished days, oldest first.</summary>
    public IReadOnlyList<DayRecord> History => _history;

    public void Produced(string resource, int amount)
    {
        if (amount <= 0) return;
        _produced[resource] = _produced.GetValueOrDefault(resource) + amount;
        _producedTotal[resource] = _producedTotal.GetValueOrDefault(resource) + amount;
    }

    public void Consumed(string resource, int amount)
    {
        if (amount <= 0) return;
        _consumed[resource] = _consumed.GetValueOrDefault(resource) + amount;
        _consumedTotal[resource] = _consumedTotal.GetValueOrDefault(resource) + amount;
    }

    public void Spoiled(string resource, int amount)
    {
        if (amount <= 0) return;
        _spoiled[resource] = _spoiled.GetValueOrDefault(resource) + amount;
        _spoiledTotal[resource] = _spoiledTotal.GetValueOrDefault(resource) + amount;
    }

    /// <summary>All-time totals since the game started.</summary>
    // ----- Saves -----
    internal IReadOnlyDictionary<string, int> ProducedTotals => _producedTotal;
    internal IReadOnlyDictionary<string, int> ConsumedTotals => _consumedTotal;
    internal IReadOnlyDictionary<string, int> SpoiledTotals => _spoiledTotal;

    internal void RestoreSpoiled(IReadOnlyDictionary<string, int> today, IReadOnlyDictionary<string, int> total)
    {
        foreach (var (k, v) in today) _spoiled[k] = v;
        foreach (var (k, v) in total) _spoiledTotal[k] = v;
    }

    internal void Restore(IReadOnlyDictionary<string, int> producedToday, IReadOnlyDictionary<string, int> consumedToday,
        IReadOnlyDictionary<string, int> producedTotal, IReadOnlyDictionary<string, int> consumedTotal,
        int arrivalsToday, int deathsToday, int totalArrivals, int totalDeaths, IEnumerable<DayRecord> history)
    {
        Fill(_produced, producedToday);
        Fill(_consumed, consumedToday);
        Fill(_producedTotal, producedTotal);
        Fill(_consumedTotal, consumedTotal);
        ArrivalsToday = arrivalsToday;
        DeathsToday = deathsToday;
        TotalArrivals = totalArrivals;
        TotalDeaths = totalDeaths;
        _history.Clear();
        _history.AddRange(history);

        static void Fill(SortedDictionary<string, int> target, IReadOnlyDictionary<string, int> source)
        {
            target.Clear();
            foreach (var (k, v) in source) target[k] = v;
        }
    }

    public int TotalProduced(string resource) => _producedTotal.GetValueOrDefault(resource);
    public int TotalConsumed(string resource) => _consumedTotal.GetValueOrDefault(resource);

    public int TotalSpoiled(string resource) => _spoiledTotal.GetValueOrDefault(resource);

    public void Arrived(int n) { ArrivalsToday += n; TotalArrivals += n; }
    public void Born() => TotalBirths++;
    public void Died() { DeathsToday++; TotalDeaths++; }

    /// <summary>Archives the running totals as day <paramref name="day"/> and starts a new day.</summary>
    public DayRecord CloseDay(long day, int population, double mood, double health, double food, IReadOnlyDictionary<string, int> stock, int keepDays)
    {
        var record = new DayRecord
        {
            Day = day,
            Produced = new SortedDictionary<string, int>(_produced, StringComparer.Ordinal),
            Consumed = new SortedDictionary<string, int>(_consumed, StringComparer.Ordinal),
            Spoiled = new SortedDictionary<string, int>(_spoiled, StringComparer.Ordinal),
            Population = population,
            Arrivals = ArrivalsToday,
            Deaths = DeathsToday,
            AverageMood = mood,
            AverageHealth = health,
            FoodStock = food,
            Stock = stock,
        };
        _history.Add(record);
        if (_history.Count > keepDays) _history.RemoveRange(0, _history.Count - keepDays);
        _produced.Clear();
        _consumed.Clear();
        _spoiled.Clear();
        ArrivalsToday = 0;
        DeathsToday = 0;
        return record;
    }

    /// <summary>Average per day over the kept history (0 when there is none yet).</summary>
    public double AveragePerDay(string resource, bool produced)
    {
        if (_history.Count == 0) return 0;
        return _history.Average(d => (produced ? d.Produced : d.Consumed).GetValueOrDefault(resource));
    }
}

public sealed record DayEnded(DayRecord Record) : IDomainEvent;
public sealed record FamineChanged(bool Famine) : IDomainEvent;
