using Settlement.Simulation.Buildings;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Buildings;

/// <summary>
/// Shader parameters of a condition (game/shaders/building.gdshader). The condition and its wear and
/// soot stages come from the simulation (<see cref="ConditionStages"/>, stage R9): the look has no
/// thresholds of its own, it only turns each stage into an intensity.
/// </summary>
public readonly record struct ConditionLook(double Wear, double Damage, double Soot)
{
    /// <summary>Wear drawn at the last wear stage (the stages in between are even steps).</summary>
    public const double FullWear = 0.9;
    /// <summary>Soot of a burning building that has no soot stage yet.</summary>
    public const double BurningSoot = 0.5;

    public static ConditionLook Of(ConditionStages stages, bool burning = false)
    {
        var wear = FullWear * stages.WearLevel;
        var soot = stages.SootLevel;
        if (burning) soot = Math.Max(soot, BurningSoot);
        return stages.Condition switch
        {
            BuildingCondition.Damaged => new(Math.Max(wear, 0.3), 0.7, soot),
            BuildingCondition.Ruin => new(1, 1, Math.Max(0.3, soot)),
            _ => new(wear, 0, soot),
        };
    }

    /// <summary>
    /// Typical stages of a condition, for the showcase and the bench that force one (never the game):
    /// worn at two thirds of the wear stages, damaged also a little sooty, a ruin at the last stage.
    /// </summary>
    public static ConditionStages Typical(BuildingCondition condition, int steps = 3) => condition switch
    {
        BuildingCondition.Worn => new(condition, 2 * steps / 3, 0, steps, steps),
        BuildingCondition.Damaged => new(condition, 2 * steps / 3, 1, steps, steps),
        BuildingCondition.Ruin => new(condition, steps, 1, steps, steps),
        _ => new(condition, 0, 0, steps, steps),
    };
}
