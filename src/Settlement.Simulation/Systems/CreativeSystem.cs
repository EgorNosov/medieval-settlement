namespace Settlement.Simulation.Systems;

/// <summary>
/// Creative mode with infinite resources: once a second every storage is enlarged to the creative
/// capacity and each resource is topped up to <c>keepStock</c> in the storages, so nothing runs out.
/// Does nothing in ordinary games.
/// </summary>
public sealed class CreativeSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (!w.Creative.Enabled || !w.Creative.InfiniteResources) return;
        var settings = w.Defs.Creative;
        var storages = w.Storages().ToList();
        if (storages.Count == 0) return;
        foreach (var (_, storage) in storages)
            if (storage.Capacity < settings.StorageCapacity) storage.Resize(settings.StorageCapacity);
        var origin = w.Map.StartPosition;
        foreach (var r in w.Defs.Resources)
        {
            if (settings.NotInfinite.Contains(r.Id)) continue;
            var missing = settings.KeepStock - w.StockTotal(r.Id);
            if (missing > 0) w.AddToStorages(r.Id, missing, origin);
        }
    }
}
