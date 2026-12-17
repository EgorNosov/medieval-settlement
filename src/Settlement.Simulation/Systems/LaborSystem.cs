using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Automatic workforce allocation (stage 2 rules):
/// finished workplaces are filled with free settlers in building order, but while any
/// construction site exists at least <c>minBuilders</c> settlers stay free to build.
/// Player-set priorities arrive in stage 3.
/// </summary>
public sealed class LaborSystem : ISimulationSystem
{
    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var sitesExist = w.ConstructionSites().Any();
        var reserve = sitesExist ? w.Defs.Population.MinBuilders : 0;
        var free = w.Settlers.Where(s => s.Workplace is null).ToList();

        // Free workers back up if construction is starving (newest workplaces give theirs up first).
        if (free.Count < reserve)
        {
            var needed = reserve - free.Count;
            foreach (var b in w.Buildings.Reverse())
            {
                var state = w.GetState(b.Id)!;
                while (needed > 0 && state.Workers.Count > 0)
                {
                    var id = state.Workers[^1];
                    state.Workers.RemoveAt(state.Workers.Count - 1);
                    var s = w.GetSettler(id)!;
                    s.Workplace = null;
                    w.AbortPlan(s); // any cargo is kept and unloaded by the next plan
                    needed--;
                }
                if (needed == 0) break;
            }
            return;
        }

        var assignable = free.Count - reserve;
        if (assignable <= 0) return;

        foreach (var b in w.Buildings)
        {
            var def = w.Defs.Building(b.DefId);
            var state = w.GetState(b.Id)!;
            if (def.Workers <= 0 || !state.IsComplete) continue;

            while (state.Workers.Count < def.Workers && assignable > 0)
            {
                // Prefer settlers that are not in the middle of something.
                var candidate = free
                    .Where(s => s.Workplace is null && !s.HasCargo && IsInterruptible(s))
                    .OrderBy(s => s.Position.DistanceTo(b.Position)).ThenBy(s => s.Id.Value)
                    .FirstOrDefault();
                if (candidate is null) return;

                candidate.Workplace = b.Id;
                state.Workers.Add(candidate.Id);
                w.AbortPlan(candidate);
                assignable--;
            }
        }
    }

    private static bool IsInterruptible(Settler s) =>
        s.CurrentStep is null || s.CurrentStep.Kind == StepKind.Wait ||
        s.Activity is SettlerActivity.Idle or SettlerActivity.GoingHome or SettlerActivity.Resting;
}
