namespace Settlement.Presentation.Buildings;

/// <summary>
/// How worn a building looks. The groundwork for stage R9 (state and ages): the look of every
/// condition exists now; what drives wear and ruins in the game comes with R9. Today a building is
/// <see cref="New"/>, or <see cref="Damaged"/> while its hit points are low or after a fire.
/// </summary>
public enum BuildingCondition
{
    /// <summary>Clean walls and a whole roof.</summary>
    New,
    /// <summary>Weathered: darker, mossy, streaked walls and roof.</summary>
    Worn,
    /// <summary>Holes in the roof, broken boards, soot.</summary>
    Damaged,
    /// <summary>Broken walls of uneven height, no roof, rubble around.</summary>
    Ruin,
}

/// <summary>Shader parameters of a condition (game/shaders/building.gdshader).</summary>
public readonly record struct ConditionLook(double Wear, double Damage, double Soot)
{
    public static ConditionLook Of(BuildingCondition condition, double fireMarks = 0) => condition switch
    {
        BuildingCondition.New => new(0, 0, fireMarks),
        BuildingCondition.Worn => new(0.75, 0, fireMarks),
        BuildingCondition.Damaged => new(0.6, 0.7, Math.Max(0.35, fireMarks)),
        BuildingCondition.Ruin => new(1, 1, Math.Max(0.6, fireMarks)),
        _ => new(0, 0, 0),
    };

    /// <summary>
    /// The condition a building shows from its game state: damaged below this share of hit points
    /// or while burning. Wear and ruins are not driven by the game yet (stage R9).
    /// </summary>
    public static BuildingCondition FromState(double hpShare, bool burning) =>
        burning || hpShare < DamagedBelow ? BuildingCondition.Damaged : BuildingCondition.New;

    public const double DamagedBelow = 0.6;
}
