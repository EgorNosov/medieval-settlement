namespace Settlement.Simulation.Buildings;

/// <summary>
/// Condition of a building (redesign stage R9). Decided by the simulation alone
/// (<see cref="World.BuildingConditionRules"/>, thresholds in condition.json); the look only shows it.
/// </summary>
public enum BuildingCondition
{
    /// <summary>Little wear, whole.</summary>
    Intact,
    /// <summary>Worn with time: works as usual, needs care.</summary>
    Worn,
    /// <summary>Below the damaged share of its hit points, or burning: works slower, no combinations.</summary>
    Damaged,
    /// <summary>What is left of a destroyed building.</summary>
    Ruin,
}
