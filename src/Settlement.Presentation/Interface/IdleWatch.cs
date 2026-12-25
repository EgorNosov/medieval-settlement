using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>Hands and workshops that do nothing (stage R12d), in the order of their ids.</summary>
public static class IdleWatch
{
    /// <summary>People without a job who do no builder's work now either; the sick and soldiers are not idle.</summary>
    public static List<SettlerId> People(GameWorld w) =>
    [
        .. w.Settlers.Where(s => s.Workplace is null && !s.IsSoldier && s.Disease is null && s.Wound is null && !s.HasCargo && s.Reservations.Count == 0 && FamilyRules.CanWork(w, s)
                && s.Activity is SettlerActivity.Idle or SettlerActivity.Waiting or SettlerActivity.GoingHome or SettlerActivity.Resting
                    or SettlerActivity.Visiting or SettlerActivity.Eating)
            .Select(s => s.Id).OrderBy(id => id.Value),
    ];

    /// <summary>
    /// Workplaces that stand though the player wants them to work: something is missing or nobody
    /// comes. Paused ones, those with enough made, out of season or with nobody to treat are in order.
    /// </summary>
    public static List<BuildingId> Buildings(GameWorld w) => [.. w.Buildings.Where(b => Stands(w, b.Id)).Select(b => b.Id).OrderBy(id => id.Value)];

    private static bool Stands(GameWorld w, BuildingId id)
    {
        if (w.GetState(id) is not { IsComplete: true, Paused: false, WorkerLimit: > 0 } state || w.WorkersOf(id) <= 0) return false;
        return state.Status switch
        {
            WorkStatus.Ok => state.Workers.Count == 0 || state.Unreachable,
            WorkStatus.NoDeposits or WorkStatus.StorageFull or WorkStatus.NoInputs or WorkStatus.NoTools or WorkStatus.NoResearch => true,
            _ => false,
        };
    }

    /// <summary>The one after <paramref name="last"/> in the list, round and round; the first when that one is gone.</summary>
    public static T? Next<T>(IReadOnlyList<T> list, T? last) where T : struct
    {
        if (list.Count == 0) return null;
        for (var i = 0; i < list.Count; i++)
            if (last is { } l && list[i].Equals(l)) return list[(i + 1) % list.Count];
        return list[0];
    }
}
