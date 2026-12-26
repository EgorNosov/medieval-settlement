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
/// <item>Free settlers fill workplaces in priority order (5 → 1, then in a famine those that turn
/// stored grain into food, then oldest building), the skilled first and then the nearest; if a higher-priority job is still empty, a worker
/// is moved from a lower-priority building. Light work goes to the old first, heavy work last (stage С3).</item>
/// </list>
/// </summary>
public sealed class LaborSystem : ISimulationSystem
{
    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;

        // ----- 1. Demand per workplace; release surplus -----
        // Rank: the player's priority, and among equals the mill and the bakery of a starving village.
        var demand = new List<(Building Building, BuildingState State, int Wanted, int Rank)>();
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
            while (state.Workers.Count > wanted) Release(w, b, state);
            demand.Add((b, state, wanted, state.Priority * 2 + (w.Famine && MakesFoodNow(w, b, state) ? 1 : 0)));
        }
        // Highest rank first; ties go to the older building.
        demand.Sort((a, b) => a.Rank != b.Rank
            ? b.Rank.CompareTo(a.Rank)
            : a.Building.Id.Value.CompareTo(b.Building.Id.Value));

        // ----- 2. Builder reserve -----
        var reserve = w.NeedsBuilderReserve() ? w.Defs.Population.MinBuilders : 0;
        var free = w.Settlers.Count(s => s is { Workplace: null, IsSoldier: false, Embassy: null } && FamilyRules.CanWork(w, s));
        for (var i = demand.Count - 1; i >= 0 && free < reserve; i--)
        {
            while (free < reserve && demand[i].State.Workers.Count > 0)
            {
                Release(w, demand[i].Building, demand[i].State);
                free++;
            }
        }
        var assignable = free - reserve;

        // ----- 3. Fill by priority, moving workers from lower priorities if needed -----
        for (var i = 0; i < demand.Count; i++)
        {
            var (b, state, wanted, rank) = demand[i];
            while (state.Workers.Count < wanted)
            {
                Settler? candidate = null;
                if (assignable > 0)
                {
                    candidate = w.Settlers
                        .Where(s => s is { Workplace: null, IsSoldier: false, Embassy: null, HasCargo: false } && FamilyRules.CanWork(w, s) && IsInterruptible(s))
                        .OrderByDescending(s => SkillRules.Fitness(w, s, b.Id)).ThenBy(s => AgeRules.Preference(w, s, b.Id)).ThenBy(s => s.Position.DistanceTo(b.Position)).ThenBy(s => s.Id.Value)
                        .FirstOrDefault();
                    if (candidate is not null) assignable--;
                }
                if (candidate is null)
                {
                    // Take one from the lowest-priority workplace that is strictly less important.
                    for (var j = demand.Count - 1; j > i && candidate is null; j--)
                        if (demand[j].Rank < rank && demand[j].State.Workers.Count > 0)
                            candidate = w.GetSettler(Release(w, demand[j].Building, demand[j].State));
                }
                if (candidate is null) break;

                candidate.Workplace = b.Id;
                state.Workers.Add(candidate.Id);
                w.AbortPlan(candidate); // any cargo is kept and unloaded by the next plan
            }
        }
        MastersFirst(w, demand);
        LightWorkForTheOld(w, demand);
    }

    // ----- 5. An old one without work, or with heavy work it is no master of, changes places with a younger novice at light work -----
    private static void LightWorkForTheOld(GameWorld w, List<(Building Building, BuildingState State, int Wanted, int Rank)> demand)
    {
        foreach (var s in w.Settlers)
        {
            if (s is not { IsSoldier: false, Embassy: null, HasCargo: false } || !AgeRules.IsOld(w, s) || !FamilyRules.CanWork(w, s) || !IsInterruptible(s)) continue;
            if (s.Workplace is { } now && (AgeRules.IsLight(w, now) || SkillRules.Of(w, now) is { } heavy && SkillRules.IsMaster(w, s, heavy.Id))) continue;
            foreach (var (b, state, wanted, _) in demand)
            {
                if (wanted == 0 || !AgeRules.IsLight(w, b.Id) || w.Defs.SkillOf(b.DefId) is not { } skill) continue;
                var younger = state.Workers.Select(w.GetSettler).OfType<Settler>().FirstOrDefault(o => !AgeRules.IsOld(w, o) && SkillRules.Level(w, o, skill.Id) == SkillLevel.Novice);
                if (younger is null) continue;
                var old = s.Workplace;
                state.Workers.Remove(younger.Id);
                state.Workers.Add(s.Id);
                if (old is { } left && w.GetState(left) is { } place)
                {
                    place.Workers.Remove(s.Id);
                    place.Workers.Add(younger.Id);
                }
                (s.Workplace, younger.Workplace) = (b.Id, old);
                w.AbortPlan(s);
                w.AbortPlan(younger);
                break;
            }
        }
    }

    // ----- 4. A master without work takes the place of a novice at its own trade -----
    private static void MastersFirst(GameWorld w, List<(Building Building, BuildingState State, int Wanted, int Rank)> demand)
    {
        foreach (var s in w.Settlers)
        {
            if (s is not { Workplace: null, IsSoldier: false, Embassy: null, HasCargo: false, Skills.Count: > 0 } || !FamilyRules.CanWork(w, s) || !IsInterruptible(s)) continue;
            foreach (var (b, state, wanted, _) in demand)
            {
                if (wanted == 0 || w.Defs.SkillOf(b.DefId) is not { } skill || !SkillRules.IsMaster(w, s, skill.Id)) continue;
                if (!state.Workers.Any(id => w.GetSettler(id) is { } o && SkillRules.Level(w, o, skill.Id) == SkillLevel.Novice)) continue;
                Release(w, b, state); // the least skilled
                s.Workplace = b.Id;
                state.Workers.Add(s.Id);
                w.AbortPlan(s);
                break;
            }
        }
    }

    /// <summary>It makes food of what lies in the stores: nobody should starve beside a full granary.</summary>
    private static bool MakesFoodNow(GameWorld w, Building b, BuildingState state) =>
        w.Defs.RecipeFor(b.DefId) is { } recipe && recipe.Outputs.Keys.Any(r => w.Defs.FoodWorth(r) > 0)
        && recipe.Inputs.All(i => w.StockTotal(i.Key) + (state.Input?.Amount(i.Key) ?? 0) >= i.Value);

    /// <summary>Removes the least skilled worker of a building, the newest among equals; returns that settler.</summary>
    private static SettlerId Release(GameWorld w, Building b, BuildingState state)
    {
        var last = state.Workers.Count - 1;
        for (var i = last - 1; i >= 0; i--)
            if (FitnessOf(i) < FitnessOf(last)) last = i;
        var id = state.Workers[last];
        state.Workers.RemoveAt(last);
        int FitnessOf(int i) => w.GetSettler(state.Workers[i]) is { } x ? SkillRules.Fitness(w, x, b.Id) : 0;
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
