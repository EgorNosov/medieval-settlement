using Settlement.Simulation.Buildings;

namespace Settlement.Presentation.Buildings;

/// <summary>
/// Shader parameters of a condition (game/shaders/building.gdshader). The condition itself comes
/// from the simulation (<see cref="BuildingCondition"/>, stage R9): the look has no thresholds of its own.
/// </summary>
public readonly record struct ConditionLook(double Wear, double Damage, double Soot)
{
    public static ConditionLook Of(BuildingCondition condition, double fireMarks = 0) => condition switch
    {
        BuildingCondition.Intact => new(0, 0, fireMarks),
        BuildingCondition.Worn => new(0.75, 0, fireMarks),
        BuildingCondition.Damaged => new(0.6, 0.7, Math.Max(0.35, fireMarks)),
        BuildingCondition.Ruin => new(1, 1, Math.Max(0.6, fireMarks)),
        _ => new(0, 0, 0),
    };
}
