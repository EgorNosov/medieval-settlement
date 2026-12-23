using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Interiors;

/// <summary>One convex solid in the room with what is seen of it.</summary>
/// <param name="Item">The furniture it belongs to; null for the hearth's stack, flames and people.</param>
/// <param name="Person">A person on their feet or seated, drawn as a figure in place of faces (stage R11d).</param>
public sealed record RoomPiece(PlacedFurniture? Item, RoomBlock Block, List<DrawFace> Faces, long? Person = null);

/// <summary>
/// Turns furniture into faces and puts every solid in the room into drawing order (stage R11c):
/// what stands farther from the viewer or lower comes first, whichever way the building is turned.
/// </summary>
public static class RoomContents
{
    private const int DrumSides = 8;

    public static IEnumerable<RoomPiece> Solids(OrientedRect room, double floor, PlacedFurniture p, IsoProjection projection, double z = 0)
    {
        foreach (var solid in p.Item.Solids)
        {
            var s = z == 0 ? solid : solid with { Z = solid.Z + z };
            var material = s.Materials[p.Lot % s.Materials.Count];
            var foot = new List<Vec2>();
            var top = new List<Vec2>();
            var count = s.Round ? DrumSides : 4;
            for (var k = 0; k < count; k++)
            {
                var a = (k + 0.5) * 2 * Math.PI / count;
                // A drum's sides touch the edges of its size; a box's corners are its size.
                var (x, y) = s.Round ? (Math.Cos(a) / Math.Cos(Math.PI / count) / 2, Math.Sin(a) / Math.Cos(Math.PI / count) / 2) : (Math.Sign(Math.Cos(a)) * 0.5, Math.Sign(Math.Sin(a)) * 0.5);
                foot.Add(p.ToRoom(s.X + x * s.Width, s.Y + y * s.Depth));
                top.Add(p.ToRoom(s.X + x * s.Width * s.Top, s.Y + y * s.Depth * s.Top));
            }
            Vec3 P(Vec2 q, double z) => new(room.ToWorld(q), floor + z);
            var faces = new List<DrawFace>();
            var inside = P(p.ToRoom(s.X, s.Y), s.Z + s.Height / 2);
            for (var k = 0; k < count; k++)
            {
                var j = (k + 1) % count;
                Add([P(foot[k], s.Z), P(foot[j], s.Z), P(top[j], s.Z + s.Height), P(top[k], s.Z + s.Height)]);
            }
            Add([.. top.Select(q => P(q, s.Z + s.Height))]);
            yield return new RoomPiece(p, new RoomBlock(foot.Min(q => q.X), foot.Min(q => q.Y), foot.Max(q => q.X), foot.Max(q => q.Y), s.Z, s.Z + s.Height), faces);

            void Add(Vec3[] points)
            {
                var normal = BuildingMassing.MakeFace(FaceKind.Furniture, points).Normal;
                if (Vec3.Dot(normal, BuildingMassing.Centroid(points) - inside) < 0) normal = -normal;
                if (projection.FacesViewer(normal))
                    faces.Add(new DrawFace(FaceKind.Furniture, points, BuildingAssembly.SurfaceUv(points, normal), normal, material, SunLight.Default.Brightness(normal)) { Indoors = true });
            }
        }
    }

    /// <summary>A flame: an upright face turned to the viewer, 0..1 across and up it.</summary>
    public static RoomPiece Flame(OrientedRect room, double floor, PlacedFurniture p, FlameLook flame, int material)
    {
        const double depth = 0.05;
        var at = p.ToRoom(flame.X, flame.Y);
        var c = room.ToWorld(at);
        // Along the screen: the world direction in which the view depth does not change.
        var half = new Vec2(1, -1) * (flame.Width / 2 / Math.Sqrt(2));
        Vec3 P(Vec2 q, double z) => new(q, floor + flame.Z + z);
        Vec3[] points = [P(c - half, 0), P(c + half, 0), P(c + half, flame.Height), P(c - half, flame.Height)];
        var face = new DrawFace(FaceKind.Furniture, points, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)], new Vec3(1, 1, 0).Normalized(), material, 1) { Indoors = true };
        return new RoomPiece(null, new RoomBlock(at.X - depth, at.Y - depth, at.X + depth, at.Y + depth, flame.Z, flame.Z + flame.Height), [face]);
    }

    /// <summary>
    /// Drawing order of solids that do not run into one another. One must come before another when
    /// it could be hidden by it but not hide it; of those free to go, the farthest goes first.
    /// </summary>
    public static List<RoomPiece> InOrder(OrientedRect room, IReadOnlyList<RoomPiece> pieces)
    {
        var sight = Sight.Of(room);
        var (vx, vy) = (sight.X, sight.Y);
        bool Flat(RoomPiece p) => p.Item is { Item.Flat: true };
        double Depth(RoomPiece p) => (p.Block.MinX + p.Block.MaxX) * vx + (p.Block.MinY + p.Block.MaxY) * vy;

        var rest = pieces.Select((p, i) => (Piece: p, Index: i)).Where(x => !Flat(x.Piece)).OrderBy(x => Depth(x.Piece)).ThenBy(x => x.Index).Select(x => x.Piece).ToList();
        var result = pieces.Where(Flat).ToList();
        var waits = new int[rest.Count];
        for (var i = 0; i < rest.Count; i++)
            for (var j = 0; j < rest.Count; j++)
                if (i != j && Before(rest[j], rest[i])) waits[i]++;
        var done = new bool[rest.Count];
        for (var n = 0; n < rest.Count; n++)
        {
            var next = -1;
            for (var i = 0; i < rest.Count && next < 0; i++)
                if (!done[i] && waits[i] == 0) next = i;
            // A ring of solids each hiding the next: no order is right, the farthest goes first.
            if (next < 0) next = Array.IndexOf(done, false);
            done[next] = true;
            result.Add(rest[next]);
            for (var i = 0; i < rest.Count; i++)
                if (!done[i] && Before(rest[next], rest[i])) waits[i]--;
        }
        return result;

        bool Before(RoomPiece a, RoomPiece b) => sight.Before(a.Block, b.Block);
    }

    /// <summary>
    /// Which solids (and which of each other) are drawn before and after those walking, as one number: while it stays the
    /// same, the drawing order found earlier still holds.
    /// </summary>
    public static ulong OrderKey(OrientedRect room, IReadOnlyList<RoomPiece> pieces, params IReadOnlyList<RoomBlock> walkers)
    {
        var sight = Sight.Of(room);
        var key = 14695981039346656037UL;
        for (var i = 0; i < walkers.Count; i++)
        {
            foreach (var p in pieces) Add(p.Block, walkers[i]);
            for (var j = 0; j < i; j++) Add(walkers[j], walkers[i]);
        }
        return key;

        void Add(RoomBlock a, RoomBlock b) => key = (key ^ (sight.Before(a, b) ? 1UL : sight.Before(b, a) ? 2UL : 3UL)) * 1099511628211UL;
    }

    /// <summary>The way the viewer looks in the room's frame: how much nearer one goes along X and Y.</summary>
    private readonly record struct Sight(double X, double Y)
    {
        public static Sight Of(OrientedRect room)
        {
            var origin = IsoProjection.Depth(room.Center);
            return new Sight(IsoProjection.Depth(room.ToWorld(new Vec2(1, 0))) - origin, IsoProjection.Depth(room.ToWorld(new Vec2(0, 1))) - origin);
        }

        /// <summary>One must be drawn before another when it could be hidden by it but not hide it.</summary>
        public bool Before(RoomBlock a, RoomBlock b) => CanHide(b, a) && !CanHide(a, b);

        private bool CanHide(RoomBlock a, RoomBlock b) =>
            !Beyond(a.MinX, a.MaxX, b.MinX, b.MaxX, X) && !Beyond(a.MinY, a.MaxY, b.MinY, b.MaxY, Y) && !Beyond(a.MinZ, a.MaxZ, b.MinZ, b.MaxZ, 1);

        // Whether a solid between these bounds is wholly on the far side of (or beside) the other along one axis.
        private static bool Beyond(double min, double max, double otherMin, double otherMax, double toward) =>
            Math.Abs(toward) < 1e-9 ? max <= otherMin + 1e-6 || min >= otherMax - 1e-6 : toward > 0 ? max <= otherMin + 1e-6 : min >= otherMax - 1e-6;
    }
}
