using Settlement.Core.Geometry;

namespace Settlement.Presentation.Interiors;

/// <summary>
/// One solid of a piece of furniture, metres, in the piece's own frame: X along its width, Y towards
/// its front (its back stands at the wall), Z from the floor to the solid's foot.
/// </summary>
/// <param name="Top">Size of the top as a share of the foot (1 = straight sides, 0.6 = a sack).</param>
/// <param name="Round">An eight-sided drum instead of a box.</param>
/// <param name="Materials">One is drawn by lot for each piece (blankets of several colours).</param>
public sealed record FurnitureSolid(double X, double Y, double Z, double Width, double Depth, double Height, double Top, bool Round, IReadOnlyList<int> Materials);

/// <summary>A kind of furniture (interiors.json "furniture").</summary>
public sealed record FurnitureLook(string Id, double Width, double Depth, IReadOnlyList<FurnitureSolid> Solids)
{
    public double Bottom { get; } = Solids.Min(s => s.Z);
    public double Height { get; } = Solids.Max(s => s.Z + s.Height);
    /// <summary>Hangs on a wall: other things may stand under it.</summary>
    public bool Hung => Bottom > 0.5;
    /// <summary>Lies flat on the floor: anything may stand on it.</summary>
    public bool Flat => Height <= 0.05;
}

/// <summary>Where a piece goes in the room.</summary>
public enum FurniturePlace
{
    /// <summary>Back to a wall, the far ones first (tall and hung pieces only there).</summary>
    Wall,
    /// <summary>Back to a wall, the near ones first: low things that should not take up the far walls.</summary>
    Near,
    /// <summary>Free-standing, as near the middle as it fits; in a crowded room at a wall.</summary>
    Centre,
    /// <summary>In front of the hearth's stack; to a wall when the building has none.</summary>
    Hearth,
    /// <summary>In even rows filling the middle, all facing the same way.</summary>
    Rows,
}

/// <summary>What the number of pieces follows.</summary>
public enum FurniturePer { Room, Resident, Worker }

/// <summary>A line of a room's furnishing, in order of importance: what no longer fits is left out.</summary>
/// <param name="Count">Pieces in the room, or people served by one piece when it goes by people.</param>
/// <param name="MinLevel">From this building level…</param>
/// <param name="MaxLevel">…to this one.</param>
public sealed record FurnishingRule(FurnitureLook Item, FurniturePlace At, FurniturePer Per, int Count, int MinLevel, int MaxLevel)
{
    public int CountFor(int level, int residents, int workers) => level < MinLevel || level > MaxLevel ? 0 : Per switch
    {
        FurniturePer.Resident => (residents + Count - 1) / Count,
        FurniturePer.Worker => (workers + Count - 1) / Count,
        _ => Count,
    };
}

/// <summary>A piece standing in a room.</summary>
/// <param name="X">Centre in the room's frame.</param>
/// <param name="Y">Centre in the room's frame.</param>
/// <param name="Quarter">Quarter turns: 0 = its back to the back wall, 1 = to the right, 2 = to the front, 3 = to the left.</param>
/// <param name="Lot">Picks among the materials of its solids.</param>
public sealed record PlacedFurniture(FurnitureLook Item, double X, double Y, int Quarter, int Lot)
{
    public double HalfWidth => (Quarter % 2 == 0 ? Item.Width : Item.Depth) / 2;
    public double HalfDepth => (Quarter % 2 == 0 ? Item.Depth : Item.Width) / 2;

    /// <summary>A point of the piece's own frame in the room's frame.</summary>
    public Vec2 ToRoom(double x, double y) => Quarter switch
    {
        0 => new Vec2(X + x, Y + y),
        1 => new Vec2(X - y, Y + x),
        2 => new Vec2(X - x, Y - y),
        _ => new Vec2(X + y, Y - x),
    };
}
