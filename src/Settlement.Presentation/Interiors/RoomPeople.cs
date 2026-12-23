using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Noise;
using Settlement.Presentation.People;

namespace Settlement.Presentation.Interiors;

/// <summary>A place for one person in a furnished room, in the room's frame.</summary>
/// <param name="Z">Height of the seat or of the bedding.</param>
/// <param name="Facing">Where the person looks (a sleeper: from the head to the feet).</param>
/// <param name="Quarter">Quarter turns of the furniture the place belongs to.</param>
/// <param name="Cover">Blanket material of a bed.</param>
public sealed record RoomPlace(RoomUseKind Use, double X, double Y, double Z, Vec2 Facing, bool Seat, string? Pose, int Rank, int Quarter = 0, int Cover = 0)
{
    /// <summary>What the person takes up, for the drawing order.</summary>
    public RoomBlock Block => new(X - RoomPeople.Half, Y - RoomPeople.Half, X + RoomPeople.Half, Y + RoomPeople.Half, Seat ? Z + 0.01 : 0, Seat ? Z + 0.95 : 1.75);
}

/// <summary>Somebody in the building.</summary>
/// <param name="Index">Their number among those who live (or work) here: keeps everyone at the same bed and bench.</param>
/// <param name="Asleep">Resting by night.</param>
/// <param name="Height">Life size, metres.</param>
public readonly record struct RoomGuest(long Id, RoomTask Task, int Index, bool Asleep, double Height, Rgb Skin, Rgb Hair);

/// <summary>A person at their place.</summary>
public sealed record RoomFigure(RoomGuest Guest, RoomPlace Place);

/// <summary>
/// Gives everyone in an opened building a place that suits what they are doing (stage R11d): a bed
/// by night, a bench at the table, the anvil; whoever finds none stands on free floor. The same
/// people always get the same places. Looks only: the simulation keeps them at the door.
/// </summary>
public static class RoomPeople
{
    /// <summary>Half of the floor a person takes up, metres.</summary>
    public const double Half = 0.2;
    private const double Gap = 0.45;
    private const double Step = 0.25;

    /// <summary>Every place in the room: those at the furniture that can be reached, then free floor.</summary>
    public static IReadOnlyList<RoomPlace> Places(OrientedRect room, IReadOnlyList<PlacedFurniture> furniture, IReadOnlyList<RoomBlock> stacks)
    {
        var (hw, hd) = (room.Width / 2, room.Depth / 2);
        var solid = furniture.Where(p => !p.Item.Flat).Select(RoomPlanner.BlockOf).Concat(stacks).ToList();
        bool Free(double x, double y)
        {
            if (Math.Abs(x) > hw - Half || Math.Abs(y) > hd - Half) return false;
            var b = new RoomBlock(x - Half, y - Half, x + Half, y + Half, 0, 1.75);
            foreach (var s in solid)
                if (b.Overlaps(s)) return false;
            return true;
        }

        var places = new List<RoomPlace>();
        foreach (var p in furniture)
            foreach (var s in p.Item.Spots)
            {
                var at = p.ToRoom(s.X, s.Y);
                if (!s.Seat && s.Use != RoomUseKind.Sleep && !Free(at.X, at.Y)) continue;
                places.Add(new RoomPlace(s.Use, at.X, at.Y, s.Z, p.Toward(s.Use == RoomUseKind.Sleep ? 2 : s.Quarter), s.Seat, s.Pose, s.Rank, p.Quarter,
                    s.Cover.Count == 0 ? 0 : s.Cover[p.Lot % s.Cover.Count]));
            }
        var atFurniture = places.OrderBy(p => p.Rank).ToList(); // stable: the most important furniture first
        var floor = new List<RoomPlace>();
        for (var y = 0.0; y <= hd; y += Step)
            for (var x = 0.0; x <= hw; x += Step)
                foreach (var (px, py) in new[] { (x, y), (-x, y), (x, -y), (-x, -y) }.Distinct())
                    if (Free(px, py)) floor.Add(new RoomPlace(RoomUseKind.Stand, px, py, 0, default, false, null, 0));
        return [.. atFurniture, .. floor.OrderBy(p => p.X * p.X + p.Y * p.Y).ThenBy(p => p.Y).ThenBy(p => p.X)];
    }

    /// <summary>The places people take. The order of <paramref name="guests"/> does not matter.</summary>
    public static IReadOnlyList<RoomFigure> Seat(IReadOnlyList<RoomPlace> places, IEnumerable<RoomGuest> guests)
    {
        var rest = guests.OrderBy(g => g.Id).ToList();
        var taken = new List<RoomPlace>();
        var result = new List<RoomFigure>();
        var byUse = places.GroupBy(p => p.Use).ToDictionary(g => g.Key, g => g.ToList());

        // First everyone whose own place is free, so one person coming or leaving moves nobody else.
        for (var i = 0; i < rest.Count; i++)
        {
            var list = byUse.GetValueOrDefault(Uses(rest[i])[0]);
            if (list is null || Uses(rest[i])[0] == RoomUseKind.Stand) continue;
            var own = list[First(rest[i], list.Count)];
            if (!Take(rest[i], own, Gap)) continue;
            rest.RemoveAt(i--);
        }
        foreach (var g in rest)
        {
            var found = false;
            foreach (var gap in new[] { Gap, 0.2 })
                foreach (var use in Uses(g))
                {
                    if (found || byUse.GetValueOrDefault(use) is not { } list) continue;
                    var first = First(g, list.Count);
                    for (var k = 0; k < list.Count && !found; k++) found = Take(g, list[(first + k) % list.Count], gap);
                }
        }
        return [.. result.OrderBy(f => f.Guest.Id)];

        bool Take(RoomGuest g, RoomPlace p, double gap)
        {
            foreach (var t in taken)
                // The two beds of a bunk are one over the other.
                if (Math.Abs(t.X - p.X) < gap && Math.Abs(t.Y - p.Y) < gap && Math.Abs(t.Z - p.Z) < 0.6) return false;
            taken.Add(p);
            result.Add(new RoomFigure(g, p));
            return true;
        }
    }

    /// <summary>What suits a person, the best first.</summary>
    private static RoomUseKind[] Uses(RoomGuest g) => g.Task switch
    {
        RoomTask.Rest when g.Asleep => [RoomUseKind.Sleep, RoomUseKind.Sit, RoomUseKind.Stand],
        RoomTask.Rest or RoomTask.Sit => [RoomUseKind.Sit, RoomUseKind.Stand],
        RoomTask.Work => [RoomUseKind.Work, RoomUseKind.Stand],
        RoomTask.Lie => [RoomUseKind.Sleep, RoomUseKind.Stand],
        _ => [RoomUseKind.Stand],
    };

    private static int First(RoomGuest g, int count) => (g.Task is RoomTask.Work or RoomTask.Rest && g.Index >= 0
        ? g.Index : (int)(LatticeHash.Unit(g.Id, 5, 0x5EA7UL) * 4096)) % count;

    /// <summary>A sleeper: the head on the pillow, the body a mound under the blanket.</summary>
    public static (PlacedFurniture Body, IReadOnlyList<Rgb?> Tints) Sleeper(RoomFigure f)
    {
        var k = f.Guest.Height / 1.74;
        var length = 1.18 * k;
        var solids = new FurnitureSolid[]
        {
            new(0, -0.11, 0, 0.23, 0.09, 0.15, 0.9, false, [0]),
            new(0, 0.04, 0, 0.21, 0.21, 0.17, 0.85, true, [0]),
            new(0, 0.17 + length / 2, 0, 0.48, length, 0.16, 0.8, false, [f.Place.Cover]),
        };
        return (new PlacedFurniture(new FurnitureLook("sleeper", 0.5, 2.8, solids), f.Place.X, f.Place.Y, f.Place.Quarter, 0), [f.Guest.Hair, f.Guest.Skin, null]);
    }
}
