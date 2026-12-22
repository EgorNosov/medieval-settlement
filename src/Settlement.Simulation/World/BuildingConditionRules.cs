using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Threats;

namespace Settlement.Simulation.World;

/// <summary>
/// The one place that decides a building's condition (redesign stage R9) from its state and
/// condition.json. Everything that depends on the condition — work speed, combinations, the look —
/// asks here, so none of them can disagree.
/// </summary>
/// <summary>
/// What the look of a building shows (stage R9e): its condition, and the wear and soot stages it
/// has reached out of how many there are (condition.json).
/// </summary>
public readonly record struct ConditionStages(BuildingCondition Condition, int Wear, int Soot, int WearSteps, int SootSteps)
{
    /// <summary>Wear stage as a share 0..1 of the last one.</summary>
    public double WearLevel => WearSteps > 0 ? (double)Wear / WearSteps : 0;

    /// <summary>Soot stage as a share 0..1 of the last one.</summary>
    public double SootLevel => SootSteps > 0 ? (double)Soot / SootSteps : 0;
}

public static class BuildingConditionRules
{
    /// <summary>Condition of a standing building: damaged first (burning or low hit points), then worn.</summary>
    public static BuildingCondition Of(BuildingDef def, BuildingState state, ConditionSettings settings)
    {
        if (state.Burning || IsLowOnHp(def, state, settings)) return BuildingCondition.Damaged;
        return state.Wear >= settings.WornAt - 1e-12 ? BuildingCondition.Worn : BuildingCondition.Intact;
    }

    public static bool IsLowOnHp(BuildingDef def, BuildingState state, ConditionSettings settings) =>
        def.Hp > 0 && state.Hp < def.Hp * settings.DamagedBelow - 1e-9;

    /// <summary>
    /// How fast this building wears compared with its type: 1 ± wearSpread, fixed for the building
    /// (a hash of its id and the world seed), so buildings put up together age apart.
    /// </summary>
    public static double WearRate(ulong worldSeed, BuildingId id, ConditionSettings settings)
    {
        var unit = Unit(worldSeed ^ ((ulong)id.Value * 0x9E3779B97F4A7C15UL) ^ 0x5745415253505244UL);
        return 1 + settings.WearSpread * (2 * unit - 1);
    }

    /// <summary>
    /// How hard a day's storm hits a building compared with a new one of an average type (stage
    /// R10c): its stormFactor, more the more it is worn, and the luck of the day (1 ± stormSpread,
    /// from the world seed, the day and the building's id).
    /// </summary>
    public static double StormExposure(ulong worldSeed, long day, BuildingId id, BuildingDef def, BuildingState state, ConditionSettings settings)
    {
        var luck = Unit(worldSeed ^ ((ulong)id.Value * 0x9E3779B97F4A7C15UL) ^ ((ulong)(day + 1) * 0xD6E8FEB86659FD93UL) ^ 0x53544F524DUL);
        return def.StormFactor * (1 + settings.StormWearFactor * state.Wear) * (1 + settings.StormSpread * (2 * luck - 1));
    }

    /// <summary>A number 0..1 from a hash.</summary>
    private static double Unit(ulong x)
    {
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return (x >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>
    /// How much a repair has to make good (stage R9c), 0..1: the larger of the building's wear and
    /// the share of hit points it has lost.
    /// </summary>
    public static double RepairNeed(BuildingDef def, BuildingState state) =>
        Math.Clamp(Math.Max(state.Wear, def.Hp > 0 ? 1 - state.Hp / def.Hp : 0), 0, 1);

    /// <summary>
    /// Whether a repair site should open now: a finished building with nothing else being built on
    /// it, not burning, repairs not switched off, and worn (repairAtWear) or low on hit points (repairBelowHp).
    /// </summary>
    public static bool CallsForRepair(BuildingDef def, BuildingState state, ConditionSettings settings) =>
        state.IsComplete && state.Upgrade is null && state.Repair is null && !state.Burning
        && state.RepairPriority != RepairPriority.Off
        && (state.Wear >= settings.RepairAtWear - 1e-12 || (def.Hp > 0 && state.Hp < def.Hp * settings.RepairBelowHp - 1e-9));

    /// <summary>
    /// Steps of the look (stage R9e): the condition plus how many of the wear and soot stages of
    /// condition.json the building has reached (0 = none). A ruin shows the last wear stage, and the
    /// last soot stage when fire made it.
    /// </summary>
    public static ConditionStages StagesOf(BuildingDef def, BuildingState state, ConditionSettings settings) =>
        new(Of(def, state, settings), Stage(state.Wear, settings.WearStages), Stage(state.Scorch, settings.SootStages),
            settings.WearStages.Count, settings.SootStages.Count);

    public static ConditionStages StagesOf(Ruin ruin, ConditionSettings settings) =>
        new(BuildingCondition.Ruin, settings.WearStages.Count, ruin.Cause == BuildingDestroyed.Fire ? settings.SootStages.Count : 0,
            settings.WearStages.Count, settings.SootStages.Count);

    /// <summary>How many of the rising thresholds the value has reached.</summary>
    public static int Stage(double value, IReadOnlyList<double> thresholds)
    {
        var n = 0;
        while (n < thresholds.Count && value >= thresholds[n] - 1e-12) n++;
        return n;
    }

    /// <summary>Whether the building works fully: neither damaged nor a ruin.</summary>
    public static bool Works(BuildingCondition condition) => condition is BuildingCondition.Intact or BuildingCondition.Worn;
}
