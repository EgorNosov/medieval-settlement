using Settlement.Core.Events;

namespace Settlement.Simulation.World;

/// <summary>
/// Natural resources lying on map cells (trees, stone, berry bushes). One deposit per cell.
/// Stores the resource index (into DefDatabase.Resources) + 1, so 0 means "nothing".
/// </summary>
public sealed class DepositLayer(int width, int height)
{
    private readonly byte[] _resource = new byte[width * height];
    private readonly ushort[] _amount = new ushort[width * height];
    private readonly HashSet<int> _reserved = [];
    private readonly SortedDictionary<int, double> _saplings = [];
    private readonly SortedSet<int> _grove = [];

    public int Width { get; } = width;
    public int Height { get; } = height;

    /// <summary>Resource index at the cell, or -1 when the cell has no deposit.</summary>
    public int ResourceAt(int x, int y) => _resource[y * Width + x] - 1;
    public int AmountAt(int x, int y) => _amount[y * Width + x];
    public bool HasDeposit(int x, int y) => _amount[y * Width + x] > 0;

    public void Set(int x, int y, int resourceIndex, int amount)
    {
        var i = y * Width + x;
        _resource[i] = amount > 0 ? checked((byte)(resourceIndex + 1)) : (byte)0;
        _amount[i] = checked((ushort)Math.Max(0, amount));
    }

    public void Clear(int x, int y) => Set(x, y, -1, 0);

    /// <summary>Removes up to <paramref name="amount"/>; returns what was taken.</summary>
    public int Take(int x, int y, int amount)
    {
        var i = y * Width + x;
        var taken = Math.Min(amount, _amount[i]);
        _amount[i] -= (ushort)taken;
        if (_amount[i] == 0) _resource[i] = 0;
        return taken;
    }

    // ----- Planted cells (Ф4) -----
    public bool HasSapling(int x, int y) => _saplings.ContainsKey(y * Width + x);
    /// <summary>Plants the cell; it is grown at the given time in game days.</summary>
    internal void Plant(int x, int y, double grown) => _saplings[y * Width + x] = grown;
    internal void Uproot(int x, int y) => _saplings.Remove(y * Width + x);
    internal List<(int X, int Y)> Grown(double days) => _saplings.Where(s => s.Value <= days).Select(s => (s.Key % Width, s.Key / Width)).ToList();

    // ----- Cells marked to be forest (Ф5) -----
    public bool InGrove(int x, int y) => _grove.Contains(y * Width + x);
    /// <summary>Indices (y × width + x) of the marked cells, in order.</summary>
    public IReadOnlyCollection<int> Grove => _grove;
    internal bool MarkGrove(int x, int y, bool on) => on ? _grove.Add(y * Width + x) : _grove.Remove(y * Width + x);

    // ----- Saves -----
    internal SortedDictionary<int, double> RawSaplings => _saplings;
    internal byte[] RawResources => _resource;
    internal ushort[] RawAmounts => _amount;
    internal IEnumerable<int> ReservedCells => _reserved.Order();

    internal void Restore(byte[] resources, ushort[] amounts, IEnumerable<int> reserved, IEnumerable<KeyValuePair<int, double>> saplings, IEnumerable<int> grove)
    {
        if (resources.Length != _resource.Length || amounts.Length != _amount.Length)
            throw new InvalidDataException("Deposit layer size does not match the map.");
        resources.CopyTo(_resource, 0);
        amounts.CopyTo(_amount, 0);
        _reserved.Clear();
        foreach (var i in reserved) _reserved.Add(i);
        _saplings.Clear();
        foreach (var (i, grown) in saplings)
        {
            if (i < 0 || i >= _amount.Length || !double.IsFinite(grown)) throw new InvalidDataException("A planted cell lies outside the map.");
            _saplings[i] = grown;
        }
        _grove.Clear();
        foreach (var i in grove)
        {
            if (i < 0 || i >= _amount.Length) throw new InvalidDataException("A cell of a grove lies outside the map.");
            _grove.Add(i);
        }
    }

    public bool IsReserved(int x, int y) => _reserved.Contains(y * Width + x);
    public bool Reserve(int x, int y) => _reserved.Add(y * Width + x);
    public void Release(int x, int y) => _reserved.Remove(y * Width + x);
}

/// <summary>A cell changed (deposit depleted or terrain changed); renderers redraw it.</summary>
public sealed record CellChanged(int X, int Y) : IDomainEvent;
