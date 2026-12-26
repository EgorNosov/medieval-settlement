using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>Planted cells grow into forest again when their time has come (factions stage Ф4); tells once when the woodcutters' forest is running out (С3).</summary>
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

        if (w.LastForestDay == w.Day || w.Creative.Enabled) return;
        w.LastForestDay = w.Day;
        var left = ForestRules.RunsOutIn(w);
        if (left is { } days && !w.ForestWarned) c.Events.Publish(new ForestRunsOut((int)days));
        // The pace of felling goes up and down: only a good deal more forest lets it be told again.
        w.ForestWarned = left is not null || w.ForestWarned && ForestRules.Of(w)?.Days < 2 * w.Defs.WorldGen.ForestWarningDays;
    }
}
