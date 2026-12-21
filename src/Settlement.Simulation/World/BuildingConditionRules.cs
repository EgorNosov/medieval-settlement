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

    /// <summary>Whether the building works fully: neither damaged nor a ruin.</summary>
    public static bool Works(BuildingCondition condition) => condition is BuildingCondition.Intact or BuildingCondition.Worn;
}
