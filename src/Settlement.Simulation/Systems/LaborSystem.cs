using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Automatic workforce allocation.
/// <list type="number">
/// <item>Each finished workplace wants <c>min(workerLimit, workers)</c> people, or none while it is
/// paused or its stock limit is reached; surplus workers are released.</item>
/// <item>While construction or upgrade sites, or high or urgent repairs (stage R9c), exist, <c>minBuilders</c> settlers stay free for building
/// (lowest-priority workers give up their jobs first).</item>
/// <item>Free settlers fill workplaces in priority order (5 → 1, then oldest building); if a
/// higher-priority job is still empty, a worker is moved from a lower-priority building.</item>
/// </list>
/// </summary>
public sealed class LaborSystem : ISimulationSystem
{
    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;

        // ----- 1. Demand per workplace; release surplus -----
        var demand = new List<(Building Building, BuildingState State, int Wanted)>();
        foreach (var b in w.Buildings)
        {
            var def = w.Defs.Building(b.DefId);
            var state = w.GetState(b.Id)!;
            var maxWorkers = w.WorkersOf(b.Id);
            if (maxWorkers <= 0 || !state.IsComplete) continue;
            var limitReached = w.IsStockLimitReached(b.Id);
            if (state.Paused) state.Status = WorkStatus.Paused;
            else if (limitReached) state.Status = WorkStatus.StockLimitReached;
            else if (state.Status is WorkStatus.Paused or WorkStatus.StockLimitReached) state.Status = WorkStatus.Ok;

            var wanted = state.Paused || limitReached ? 0 : Math.Clamp(state.WorkerLimit, 0, maxWorkers);
            // Nothing to work on: keep a single worker who notices when that changes.
            if (state.Status is WorkStatus.NoDeposits or WorkStatus.NoInputs or WorkStatus.NoTools or WorkStatus.StorageFull
                or WorkStatus.OutOfSeason or WorkStatus.NoFieldWork or WorkStatus.NoResearch or WorkStatus.NoPatients)
                wanted = Math.Min(wanted, 1);
            while (state.Workers.Count > wanted) Release(w, state);
            demand.Add((b, state, wanted));
        }
        // Highest priority first; ties go to the older building.
        demand.Sort((a, b) => a.State.Priority != b.State.Priority
            ? b.State.Priority.CompareTo(a.State.Priority)
            : a.Building.Id.Value.CompareTo(b.Building.Id.Value));

        // ----- 2. Builder reserve -----
        var reserve = w.NeedsBuilderReserve() ? w.Defs.Population.MinBuilders : 0;
        var free = w.Settlers.Count(s => s is { Workplace: null, IsSoldier: false, Embassy: null });
        for (var i = demand.Count - 1; i >= 0 && free < reserve; i--)
        {
            while (free < reserve && demand[i].State.Workers.Count > 0)
            {
                Release(w, demand[i].State);
                free++;
            }
        }
        var assignable = free - reserve;

        // ----- 3. Fill by priority, moving workers from lower priorities if needed -----
        for (var i = 0; i < demand.Count; i++)
        {
            var (b, state, wanted) = demand[i];
            while (state.Workers.Count < wanted)
            {
                Settler? candidate = null;
                if (assignable > 0)
                {
                    candidate = w.Settlers
                        .Where(s => s is { Workplace: null, IsSoldier: false, Embassy: null, HasCargo: false } && IsInterruptible(s))
                        .OrderBy(s => s.Position.DistanceTo(b.Position)).ThenBy(s => s.Id.Value)
                        .FirstOrDefault();
                    if (candidate is not null) assignable--;
                }
                if (candidate is null)
                {
                    // Take one from the lowest-priority workplace that is strictly less important.
                    for (var j = demand.Count - 1; j > i && candidate is null; j--)
                        if (demand[j].State.Priority < state.Priority && demand[j].State.Workers.Count > 0)
                            candidate = w.GetSettler(Release(w, demand[j].State));
                }
                if (candidate is null) break;

                candidate.Workplace = b.Id;
                state.Workers.Add(candidate.Id);
                w.AbortPlan(candidate); // any cargo is kept and unloaded by the next plan
            }
        }
    }

    /// <summary>Removes the newest worker of a building; returns that settler.</summary>
    private static SettlerId Release(GameWorld w, BuildingState state)
    {
        var id = state.Workers[^1];
        state.Workers.RemoveAt(state.Workers.Count - 1);
        if (w.GetSettler(id) is { } s)
        {
            s.Workplace = null;
            w.AbortPlan(s);
        }
        return id;
    }

    private static bool IsInterruptible(Settler s) =>
        s.CurrentStep is null || s.CurrentStep.Kind == StepKind.Wait ||
        s.Activity is SettlerActivity.Idle or SettlerActivity.GoingHome or SettlerActivity.Resting;
}
