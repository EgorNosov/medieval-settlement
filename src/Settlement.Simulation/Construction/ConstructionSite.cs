namespace Settlement.Simulation.Construction;

/// <summary>
/// A building that is not finished yet: first all materials are delivered, then builders work.
/// </summary>
public sealed class ConstructionSite
{
    private readonly SortedDictionary<string, int> _required;
    private readonly SortedDictionary<string, int> _delivered = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _incoming = new(StringComparer.Ordinal);

    public ConstructionSite(IReadOnlyDictionary<string, int> cost, double workRequired)
    {
        _required = new SortedDictionary<string, int>(cost.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);
        WorkRequired = workRequired;
    }

    public IReadOnlyDictionary<string, int> Required => _required;
    public IReadOnlyDictionary<string, int> Delivered => _delivered;
    public double WorkRequired { get; }
    public double WorkDone { get; private set; }

    /// <summary>Units settlers are bringing right now (saves).</summary>
    internal IReadOnlyDictionary<string, int> Incoming => _incoming;

    /// <summary>Restores progress from a save.</summary>
    internal void Restore(IReadOnlyDictionary<string, int> delivered, IReadOnlyDictionary<string, int> incoming, double workDone)
    {
        foreach (var (k, v) in delivered) _delivered[k] = v;
        foreach (var (k, v) in incoming) _incoming[k] = v;
        WorkDone = workDone;
    }

    public int DeliveredAmount(string resource) => _delivered.GetValueOrDefault(resource);

    /// <summary>Units still needed that nobody is bringing yet.</summary>
    public int Unclaimed(string resource) =>
        _required.GetValueOrDefault(resource) - DeliveredAmount(resource) - _incoming.GetValueOrDefault(resource);

    public bool AllDelivered => _required.All(kv => DeliveredAmount(kv.Key) >= kv.Value);
    public bool IsComplete => AllDelivered && WorkDone >= WorkRequired;

    /// <summary>0..1, materials and work weighted equally.</summary>
    public double Progress
    {
        get
        {
            var needed = _required.Values.Sum();
            var materials = needed == 0 ? 1 : (double)_required.Sum(kv => Math.Min(kv.Value, DeliveredAmount(kv.Key))) / needed;
            var work = WorkRequired <= 0 ? 1 : Math.Min(1, WorkDone / WorkRequired);
            return (materials + work) / 2;
        }
    }

    public bool ReserveDelivery(string resource, int amount)
    {
        if (amount <= 0 || Unclaimed(resource) < amount) return false;
        _incoming[resource] = _incoming.GetValueOrDefault(resource) + amount;
        return true;
    }

    public void ReleaseDelivery(string resource, int amount) =>
        _incoming[resource] = Math.Max(0, _incoming.GetValueOrDefault(resource) - amount);

    public void Deliver(string resource, int amount)
    {
        ReleaseDelivery(resource, amount);
        _delivered[resource] = DeliveredAmount(resource) + amount;
    }

    /// <summary>Adds work; returns true when the building is finished.</summary>
    public bool AddWork(double seconds)
    {
        if (!AllDelivered) return false;
        WorkDone = Math.Min(WorkRequired, WorkDone + seconds);
        return IsComplete;
    }
}
