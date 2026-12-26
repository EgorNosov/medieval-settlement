using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Interiors;

/// <summary>Something in the room furniture must keep off, in the room's frame (metres).</summary>
public readonly record struct RoomBlock(double MinX, double MinY, double MaxX, double MaxY, double MinZ, double MaxZ)
{
    public bool Overlaps(RoomBlock o, double gap = 0) =>
        MinX < o.MaxX + gap - 1e-9 && o.MinX < MaxX + gap - 1e-9 && MinY < o.MaxY + gap - 1e-9 && o.MinY < MaxY + gap - 1e-9 && MinZ < o.MaxZ - 1e-9 && o.MinZ < MaxZ - 1e-9;
}

/// <summary>Whom the room is for: how many need a bed in the building, how many can work there, its level, how many babies lie in it (С3).</summary>
public readonly record struct RoomUse(int Level, int Residents, int Workers, int Babies = 0);

/// <summary>
/// Furnishes a room (stage R11c): puts the pieces of its rules one after another where they fit,
/// clear of the doorway, the windows, the hearth's stack and one another. Tall and hung pieces go
/// only to the far walls, so they never hide the room; which walls are far depends on how the
/// building is turned. The same building always comes out the same. Pure function of its inputs.
/// </summary>
public static class RoomPlanner
{
    /// <summary>Anything higher than this stands only at a far wall.</summary>
    public const double LowHeight = 1.05;
    /// <summary>Kept free inside the doorway.</summary>
    public const double DoorClearance = 0.9;
    private const double WallGap = 0.06;
    private const double FreeGap = 0.4;
    private const double Step = 0.1;
    private const double WallStep = 0.02;

    public static IReadOnlyList<PlacedFurniture> Plan(OrientedRect footprint, ArchitectureVariant variant, RoomLook look, CutawayLook cutaway,
        IsoProjection projection, RoomUse use, ulong seed)
    {
        if (BuildingCutaway.MainBody(variant) is not { } body || look.Furnishing.Count == 0) return [];
        // Half of the buildings are furnished the other way round. In a cramped room the other
        // ways are tried too, and the one that fits most of what matters most is kept.
        var first = LatticeHash.Unit(3, 11, seed) < 0.5 ? 3 : 0;
        List<PlacedFurniture>? best = null;
        int[] bestCounts = [];
        var chosen = (Flip: false, Turn: false);
        // Cradles come and go: they are put in last and move nothing else.
        var settled = use with { Babies = 0 };
        for (var way = 0; way < 4; way++)
        {
            var (flip, turn) = (((way ^ first) & 1) != 0, ((way ^ first) & 2) != 0);
            var (placed, counts, all) = Try(footprint, variant, body, look, cutaway, projection, settled, seed, flip, turn);
            if (best is null || More(counts, bestCounts)) (best, bestCounts, chosen) = (placed, counts, (flip, turn));
            if (all) break;
        }
        if (use.Babies == 0) return best!;
        var wanted = look.Furnishing.Where(r => r.Per == FurniturePer.Baby).Sum(r => r.CountFor(use.Level, use.Residents, use.Workers, use.Babies));
        var with = Try(footprint, variant, body, look, cutaway, projection, use, seed, chosen.Flip, chosen.Turn).Placed;
        if (with.Count >= best!.Count + wanted) return with;
        // No corner left in a tiny house: the cradle goes in right after the beds, and lesser things make room.
        var urgent = look with { Furnishing = [.. look.Furnishing.OrderBy(r => r.At == FurniturePlace.Hearth ? 0 : r.Per switch { FurniturePer.Resident => 1, FurniturePer.Baby => 2, _ => 3 })] };
        return Try(footprint, variant, body, urgent, cutaway, projection, use, seed, chosen.Flip, chosen.Turn).Placed;

        static bool More(int[] a, int[] b)
        {
            for (var i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return a[i] > b[i];
            return false;
        }
    }

    /// <param name="flip">Walls are filled from their other end.</param>
    /// <param name="turn">The walls are taken in the other order.</param>
    private static (List<PlacedFurniture> Placed, int[] Counts, bool All) Try(OrientedRect footprint, ArchitectureVariant variant, PartSpec body, RoomLook look,
        CutawayLook cutaway, IsoProjection projection, RoomUse use, ulong seed, bool flip, bool turn)
    {
        var room = BuildingCutaway.RoomOf(footprint, body, cutaway);
        var (hw, hd) = (room.Width / 2, room.Depth / 2);
        var stacks = Stacks(footprint, variant, room);
        var taken = new List<RoomBlock>(stacks);
        if (body.Door || body.Open == OpenSides.Front)
        {
            var half = body.Open == OpenSides.Front ? Math.Min(0.7, hw) : BuildingAssembly.DoorWidthOn(body, room.Width) / 2;
            taken.Add(new RoomBlock(-half, hd - DoorClearance, half, hd, 0, 3));
        }
        var windows = new List<RoomBlock>();
        AddWindows(windows, body, footprint, room, cutaway);

        // Far walls are those that stay up when the building opens: not turned to the viewer.
        var walls = new List<int>();
        var near = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            if (body.Open == OpenSides.Front && i == (int)WallSide.Front) continue;
            (projection.FacesViewer(Direction(room, Outward(i).X, Outward(i).Y)) ? near : walls).Add(i);
        }
        if (turn)
        {
            walls.Reverse();
            near.Reverse();
        }
        var counts = new int[look.Furnishing.Count];
        var all = true;
        var placed = new List<PlacedFurniture>();
        for (var r = 0; r < look.Furnishing.Count; r++)
        {
            var rule = look.Furnishing[r];
            var count = rule.CountFor(use.Level, use.Residents, use.Workers, use.Babies);
            if (rule.At == FurniturePlace.Rows)
            {
                counts[r] = PlaceRows(rule.Item, count, r);
                all &= counts[r] == count;
                continue;
            }
            for (var k = 0; k < count; k++)
            {
                var lot = (int)(LatticeHash.Unit(r, k, seed ^ 0xF0A17UL) * 1024);
                var spot = rule.At switch
                {
                    FurniturePlace.Centre => AtCentre(rule.Item, lot) ?? AtWall(rule.Item, lot, false),
                    FurniturePlace.Hearth => AtHearth(rule.Item, lot) ?? AtWall(rule.Item, lot, true),
                    _ => AtWall(rule.Item, lot, rule.At == FurniturePlace.Wall),
                };
                if (spot is null)
                {
                    all = false;
                    break;
                }
                Take(spot);
                counts[r]++;
            }
        }
        return (placed, counts, all);

        void Take(PlacedFurniture p)
        {
            placed.Add(p);
            if (!p.Item.Flat) taken.Add(BlockOf(p));
        }

        bool Fits(PlacedFurniture p, double gap)
        {
            var b = BlockOf(p);
            if (b.MinX < -hw - 1e-6 || b.MaxX > hw + 1e-6 || b.MinY < -hd - 1e-6 || b.MaxY > hd + 1e-6) return false;
            if (p.Item.Flat) return true;
            foreach (var w in windows)
                if (b.Overlaps(w)) return false;
            foreach (var t in taken)
                if (b.Overlaps(t, gap)) return false;
            return true;
        }

        PlacedFurniture? AtWall(FurnitureLook item, int lot, bool farFirst)
        {
            var farOnly = item.Hung || item.Height > LowHeight;
            foreach (var side in farOnly ? walls : farFirst ? walls.Concat(near) : near.Concat(walls))
            {
                var alongX = side is (int)WallSide.Back or (int)WallSide.Front;
                var run = (alongX ? hw : hd) - item.Width / 2;
                var off = (alongX ? hd : hw) - item.Depth / 2;
                var n = Outward(side);
                for (var i = 0; i * WallStep <= 2 * run + 1e-9; i++)
                {
                    var t = -run + i * WallStep;
                    if (flip) t = -t;
                    var p = alongX ? new PlacedFurniture(item, t, n.Y * off, side, lot) : new PlacedFurniture(item, n.X * off, t, side, lot);
                    if (Fits(p, WallGap)) return p;
                }
            }
            return null;
        }

        PlacedFurniture? AtCentre(FurnitureLook item, int lot)
        {
            PlacedFurniture? best = null;
            var bestAt = double.MaxValue;
            // Its long side runs along the room's.
            var quarter = item.Width >= item.Depth == hw >= hd ? 0 : 1;
            foreach (var q in new[] { quarter, 1 - quarter })
            {
                for (var iy = 0; iy * Step <= 2 * hd; iy++)
                    for (var ix = 0; ix * Step <= 2 * hw; ix++)
                    {
                        var p = new PlacedFurniture(item, -hw + ix * Step, -hd + iy * Step, q, lot);
                        var d = p.X * p.X + p.Y * p.Y;
                        if (d < bestAt - 1e-9 && Fits(p, item.Flat ? 0 : FreeGap)) (best, bestAt) = (p, d);
                    }
                if (best is not null) return best;
            }
            return null;
        }

        PlacedFurniture? AtHearth(FurnitureLook item, int lot)
        {
            foreach (var s in stacks)
            {
                var (cx, cy) = ((s.MinX + s.MaxX) / 2, (s.MinY + s.MaxY) / 2);
                // The side with most room before it first; it stands with its back to the stack.
                var sides = new[] { (Q: 0, Free: hd - s.MaxY), (Q: 1, Free: s.MinX + hw), (Q: 2, Free: s.MinY + hd), (Q: 3, Free: hw - s.MaxX) };
                var order = sides.OrderByDescending(x => x.Free).ThenBy(x => x.Q).ToArray();
                if (turn) (order[0], order[1]) = (order[1], order[0]);
                foreach (var (q, _) in order)
                {
                    var half = item.Depth / 2;
                    var p = q switch
                    {
                        0 => new PlacedFurniture(item, cx, s.MaxY + half, q, lot),
                        1 => new PlacedFurniture(item, s.MinX - half, cy, q, lot),
                        2 => new PlacedFurniture(item, cx, s.MinY - half, q, lot),
                        _ => new PlacedFurniture(item, s.MaxX + half, cy, q, lot),
                    };
                    // Slid along the stack so that it stays inside the room.
                    var (px, py) = (hw - p.HalfWidth, hd - p.HalfDepth);
                    if (px < 0 || py < 0) continue;
                    p = q % 2 == 0 ? p with { X = Math.Clamp(p.X, -px, px) } : p with { Y = Math.Clamp(p.Y, -py, py) };
                    if (Fits(p, 0)) return p;
                }
            }
            return null;
        }

        int PlaceRows(FurnitureLook item, int count, int rule)
        {
            const double aisle = 0.35;
            var (dx, dy) = (item.Width + aisle, item.Depth + aisle);
            var best = new List<PlacedFurniture>();
            for (var cols = 1; cols <= count; cols++)
            {
                var rows = (count + cols - 1) / cols;
                if (cols * dx - aisle > 2 * hw || rows * dy - aisle > 2 * hd) continue;
                // The whole block slides to where most of it fits, the nearest to the middle.
                for (var shift = 0; shift <= 20; shift++)
                    foreach (var sign in shift == 0 ? [1] : new[] { -1, 1 })
                    {
                        var found = new List<PlacedFurniture>();
                        for (var k = 0; k < count; k++)
                        {
                            var p = new PlacedFurniture(item, (k % cols - (cols - 1) / 2.0) * dx, (k / cols - (rows - 1) / 2.0) * dy + sign * shift * Step, 0,
                                (int)(LatticeHash.Unit(rule, k, seed ^ 0xF0A17UL) * 1024));
                            if (Fits(p, 0.2)) found.Add(p);
                        }
                        if (found.Count > best.Count) best = found;
                    }
            }
            foreach (var p in best) Take(p);
            return best.Count;
        }
    }

    public static RoomBlock BlockOf(PlacedFurniture p) =>
        new(p.X - p.HalfWidth, p.Y - p.HalfDepth, p.X + p.HalfWidth, p.Y + p.HalfDepth, p.Item.Bottom, p.Item.Height);

    /// <summary>The hearth stacks standing in the room, in its frame.</summary>
    public static IReadOnlyList<RoomBlock> Stacks(OrientedRect footprint, ArchitectureVariant variant, OrientedRect room)
    {
        var list = new List<RoomBlock>();
        foreach (var part in variant.Parts)
        {
            if (part.Kind != PartKind.Chimney) continue;
            var box = BuildingCutaway.BoxOf(footprint, part);
            if (!room.Contains(box.Center)) continue;
            var c = room.ToLocal(box.Center);
            list.Add(new RoomBlock(c.X - box.Width / 2, c.Y - box.Depth / 2, c.X + box.Width / 2, c.Y + box.Depth / 2, 0, 3));
        }
        return list;
    }

    private static void AddWindows(List<RoomBlock> windows, PartSpec body, OrientedRect footprint, OrientedRect room, CutawayLook cutaway)
    {
        var box = BuildingCutaway.BoxOf(footprint, body);
        var height = Math.Min(body.WallHeight, cutaway.FarWall);
        const double reach = 0.1;
        for (var i = 0; i < 4; i++)
        {
            var alongX = i is (int)WallSide.Back or (int)WallSide.Front;
            var length = alongX ? box.Width : box.Depth;
            foreach (var (at, sill, size) in BuildingAssembly.WindowsOf(body, (WallSide)i, length, height))
            {
                // Walls run counter-clockwise from the back-left corner (BuildingMassing).
                var t = at - length / 2;
                if (i is (int)WallSide.Front or (int)WallSide.Left) t = -t;
                var (a, b) = (t - size / 2, t + size / 2);
                var (hw, hd) = (room.Width / 2, room.Depth / 2);
                windows.Add((WallSide)i switch
                {
                    WallSide.Back => new RoomBlock(a, -hd, b, -hd + reach, sill, sill + size),
                    WallSide.Right => new RoomBlock(hw - reach, a, hw, b, sill, sill + size),
                    WallSide.Front => new RoomBlock(a, hd - reach, b, hd, sill, sill + size),
                    _ => new RoomBlock(-hw, a, -hw + reach, b, sill, sill + size),
                });
            }
        }
    }

    private static (double X, double Y) Outward(int side) => side switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };

    internal static Vec3 Direction(OrientedRect room, double x, double y)
    {
        var d = room.ToWorld(new Vec2(x, y)) - room.Center;
        return new Vec3(d.X, d.Y, 0).Normalized();
    }
}
