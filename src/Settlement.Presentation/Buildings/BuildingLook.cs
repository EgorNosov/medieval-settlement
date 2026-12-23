using Settlement.Presentation.Colour;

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
    /// <summary>One slope falling to the front (lean-tos, sheds against a wall).</summary>
    Shed,
    /// <summary>Flat top at the wall height (walls, gates, chimneys).</summary>
    Flat,
    /// <summary>Nothing above the walls (fields; walls of height 0 mean a purely ground object).</summary>
    None,
}

/// <summary>
/// Surface patterns of the building materials. The ground truth of the look is the shader that
/// draws them (game/shaders/building.gdshader): the numbers here are its pattern indices.
/// </summary>
public enum MaterialPattern
{
    Plain = 0,
    Logs = 1,
    Planks = 2,
    Timber = 3,
    Plaster = 4,
    Stone = 5,
    Stakes = 6,
    Thatch = 7,
    Shingles = 8,
    Tiles = 9,
    Slate = 10,
    Boards = 11,
    Door = 12,
    Window = 13,
    Canvas = 14,
    Brick = 15,
    /// <summary>Embers: they glow while the fire burns (stage R11d).</summary>
    Embers = 16,
    /// <summary>Tongues of fire over a whole face (0..1 both ways).</summary>
    Flame = 17,
}

/// <summary>A building material: its pattern and base colour (data/visuals/buildings.json "materials").</summary>
public sealed record MaterialLook(string Id, int Index, MaterialPattern Pattern, Rgb Color);

/// <summary>What a part of a building is.</summary>
public enum PartKind
{
    /// <summary>Walls and a roof (the house, a lean-to, a tower).</summary>
    Body,
    /// <summary>A stack on the roof: walls up to its height, flat top; drawn with the roof it stands on.</summary>
    Chimney,
    /// <summary>A roof on corner posts with no walls (well, awning, open shed).</summary>
    Canopy,
    /// <summary>Windmill sails: four blades turning in a vertical plane on the front of the part's box.</summary>
    Sails,
}

/// <summary>Which walls of a body are left open (a woodshed has no front wall).</summary>
public enum OpenSides { None, Front, All }

/// <summary>
/// One box of a building, in the footprint's local frame: centre and size as shares of the
/// footprint (−0.5..0.5 and 0..1; +Y is the front, where the entrance is), heights in metres.
/// </summary>
public sealed record PartSpec(
    PartKind Kind,
    double X,
    double Y,
    double Width,
    double Depth,
    double Base,
    double WallHeight,
    double RoofHeight,
    RoofKind Roof,
    int WallMaterial,
    int RoofMaterial,
    double Overhang,
    OpenSides Open,
    bool Door,
    double DoorWidth,
    int FrontWindows,
    int SideWindows);

/// <summary>One architectural variant of a building: its parts.</summary>
public sealed record ArchitectureVariant(string Name, IReadOnlyList<PartSpec> Parts)
{
    /// <summary>Highest point above the ground, metres.</summary>
    public double TotalHeight => Parts.Count == 0 ? 0 : Parts.Max(p => p.Base + p.WallHeight + (p.Roof is RoofKind.None or RoofKind.Flat ? 0 : p.RoofHeight));

    /// <summary>Whether anything rises above the ground.</summary>
    public bool HasMass => Parts.Any(p => p.WallHeight > 0 || p.Kind == PartKind.Canopy || (p.Roof is not (RoofKind.None or RoofKind.Flat) && p.RoofHeight > 0));
}

/// <summary>Where around a building a decoration goes.</summary>
public enum DecorPlace
{
    /// <summary>Beside the entrance.</summary>
    Front,
    /// <summary>Along a side wall.</summary>
    Side,
    /// <summary>Behind the building.</summary>
    Back,
    /// <summary>Anywhere around.</summary>
    Around,
}

/// <summary>A decoration rule: how many of a prop go where around a building.</summary>
public sealed record DecorRule(int Prop, DecorPlace Place, int MinCount, int MaxCount);

/// <summary>
/// How a condition changes a yard (stage R9e, buildings.json "conditions"): the share of the
/// building's own decor that stays, and what is added (debris, rubble, weeds).
/// </summary>
public sealed record ConditionDecor(double Keep, IReadOnlyList<DecorRule> Add)
{
    public static readonly ConditionDecor None = new(1, []);
}

/// <summary>
/// How a building type looks, from data/visuals/buildings.json. Pure visual data: the simulation
/// never reads it. Variants are picked per building (stable for its id); levels replace the
/// variant list from that level up.
/// </summary>
public sealed record BuildingLook(
    IReadOnlyList<ArchitectureVariant> Variants,
    IReadOnlyDictionary<int, IReadOnlyList<ArchitectureVariant>> Levels,
    IReadOnlyList<DecorRule> Decor,
    double Yard,
    bool Field)
{
    /// <summary>The variants used at a building level (the highest defined level not above it).</summary>
    public IReadOnlyList<ArchitectureVariant> VariantsAt(int level)
    {
        var best = 0;
        foreach (var l in Levels.Keys)
            if (l <= level && l > best) best = l;
        return best > 0 ? Levels[best] : Variants;
    }

    /// <summary>The variant a building shows: stable for its id and level.</summary>
    public ArchitectureVariant VariantFor(int level, ulong pick)
    {
        var list = VariantsAt(level);
        return list[(int)(pick % (ulong)list.Count)];
    }

    /// <summary>Whether anything rises above the ground.</summary>
    public bool HasMass => Variants.Any(v => v.HasMass);

    /// <summary>Highest point of the first variant, metres.</summary>
    public double TotalHeight => Variants[0].TotalHeight;
}
