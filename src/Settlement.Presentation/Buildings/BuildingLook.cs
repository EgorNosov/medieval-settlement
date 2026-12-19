namespace Settlement.Presentation.Buildings;

/// <summary>Roof shapes of the procedural buildings.</summary>
public enum RoofKind
{
    /// <summary>Two slopes and a ridge along the longer side.</summary>
    Gable,
    /// <summary>Four slopes: a shorter ridge, triangles at the ends.</summary>
    Hip,
    /// <summary>Four slopes meeting at one point (towers, wells, tents).</summary>
    Tent,
    /// <summary>Flat top at the wall height (walls, gates).</summary>
    Flat,
    /// <summary>Nothing above the walls (fields; walls of height 0 mean a purely ground object).</summary>
    None,
}

/// <summary>
/// How a building type looks, from data/visuals/buildings.json. Pure visual data: the simulation
/// never reads it. <see cref="RoofColor"/> null means the building type's own colour.
/// </summary>
public sealed record BuildingLook(double WallHeight, double RoofHeight, RoofKind Roof, string WallColor, string? RoofColor)
{
    /// <summary>Whether anything rises above the ground.</summary>
    public bool HasMass => WallHeight > 0 || (Roof is not (RoofKind.None or RoofKind.Flat) && RoofHeight > 0);

    /// <summary>Highest point above the ground, metres.</summary>
    public double TotalHeight => WallHeight + (Roof is RoofKind.None or RoofKind.Flat ? 0 : RoofHeight);
}
