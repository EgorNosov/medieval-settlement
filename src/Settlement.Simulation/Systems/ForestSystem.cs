using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>Planted cells grow into forest again when their time has come (factions stage Ф4).</summary>
public sealed class ForestSystem : ISimulationSystem
{
    public int Interval => 50;

    public void Tick(SimContext c)
    {
        var w = c.World;
        foreach (var (x, y) in w.Map.Deposits.Grown(c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay))
        {
            w.GrowForest(x, y);
            c.Events.Publish(new CellChanged(x, y));
        }
    }
}
