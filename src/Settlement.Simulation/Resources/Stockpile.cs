namespace Settlement.Simulation.Resources;

/// <summary>
/// Contents of one storage building. Settlers reserve stock before walking to pick it up and
/// reserve space before carrying goods in, so two settlers never count on the same units.
/// </summary>
public sealed class Stockpile(int capacity)
{
    private readonly SortedDictionary<string, int> _amounts = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _reservedOut = new(StringComparer.Ordinal);

    public int Capacity { get; private set; } = capacity;
    public int Total { get; private set; }
    /// <summary>Space promised to settlers who are on their way with goods.</summary>
    public int ReservedIn { get; private set; }
    public int FreeSpace => Capacity - Total - ReservedIn;

    public IEnumerable<KeyValuePair<string, int>> Contents => _amounts.Where(kv => kv.Value > 0);

    /// <summary>Reserved outgoing units by resource (saves).</summary>
    internal IReadOnlyDictionary<string, int> ReservedOut => _reservedOut;

    /// <summary>Restores contents and claims from a save.</summary>
    internal void Restore(IReadOnlyDictionary<string, int> amounts, IReadOnlyDictionary<string, int> reservedOut, int reservedIn)
    {
        _amounts.Clear();
        _reservedOut.Clear();
        foreach (var (k, v) in amounts) _amounts[k] = v;
        foreach (var (k, v) in reservedOut) _reservedOut[k] = v;
        Total = _amounts.Values.Sum();
        ReservedIn = reservedIn;
    }

    public int Amount(string resource) => _amounts.GetValueOrDefault(resource);
    public int Available(string resource) => Amount(resource) - _reservedOut.GetValueOrDefault(resource);

    /// <summary>Enlarges the stockpile (building upgrade). Never shrinks below what it holds.</summary>
    public void Resize(int capacity) => Capacity = Math.Max(capacity, Total + ReservedIn);

    /// <summary>Removes up to <paramref name="amount"/> unreserved units; returns how many were taken.</summary>
    public int TakeUnreserved(string resource, int amount)
    {
        var taken = Math.Clamp(amount, 0, Math.Max(0, Available(resource)));
        if (taken == 0) return 0;
        _amounts[resource] = Amount(resource) - taken;
        Total -= taken;
        return taken;
    }

    /// <summary>Adds up to <paramref name="amount"/> without a reservation; returns what fitted.</summary>
    public int Add(string resource, int amount)
    {
        var accepted = Math.Clamp(amount, 0, Math.Max(0, FreeSpace));
        if (accepted == 0) return 0;
        _amounts[resource] = Amount(resource) + accepted;
        Total += accepted;
        return accepted;
    }

    public bool ReserveOut(string resource, int amount)
    {
        if (amount <= 0 || Available(resource) < amount) return false;
        _reservedOut[resource] = _reservedOut.GetValueOrDefault(resource) + amount;
        return true;
    }

    public void ReleaseOut(string resource, int amount)
    {
        var left = _reservedOut.GetValueOrDefault(resource) - amount;
        if (left < 0) throw new InvalidOperationException($"Released more {resource} than reserved.");
        _reservedOut[resource] = left;
    }

    /// <summary>Hands out goods previously reserved with <see cref="ReserveOut"/>.</summary>
    public void TakeReserved(string resource, int amount)
    {
        ReleaseOut(resource, amount);
        var left = Amount(resource) - amount;
        if (left < 0) throw new InvalidOperationException($"Took more {resource} than stored.");
        _amounts[resource] = left;
        Total -= amount;
    }

    public bool ReserveIn(int amount)
    {
        if (amount <= 0 || FreeSpace < amount) return false;
        ReservedIn += amount;
        return true;
    }

    public void ReleaseIn(int amount)
    {
        if (amount > ReservedIn) throw new InvalidOperationException("Released more space than reserved.");
        ReservedIn -= amount;
    }

    /// <summary>Stores goods into space previously reserved with <see cref="ReserveIn"/>.</summary>
    public void StoreReserved(string resource, int amount)
    {
        ReleaseIn(amount);
        _amounts[resource] = Amount(resource) + amount;
        Total += amount;
    }
}
