using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.World;

/// <summary>
/// The one place that decides a building's condition (redesign stage R9) from its state and
/// condition.json. Everything that depends on the condition — work speed, combinations, the look —
/// asks here, so none of them can disagree.
/// </summary>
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
        var x = worldSeed ^ ((ulong)id.Value * 0x9E3779B97F4A7C15UL) ^ 0x5745415253505244UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        x ^= x >> 31;
        var unit = (x >> 11) * (1.0 / (1UL << 53)); // 0..1
        return 1 + settings.WearSpread * (2 * unit - 1);
    }

    /// <summary>Whether the building works fully: neither damaged nor a ruin.</summary>
    public static bool Works(BuildingCondition condition) => condition is BuildingCondition.Intact or BuildingCondition.Worn;
}
