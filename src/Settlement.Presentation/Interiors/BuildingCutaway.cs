using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Interiors;

/// <summary>
/// An opened building in layers: <see cref="Back"/> (floor, far walls) is drawn
/// before what stands in the room (<see cref="Room"/>, in drawing order: hearth stacks and
/// furniture), <see cref="Front"/> (low sills, the roof fading away) after it.
/// </summary>
public sealed record CutawayFaces(List<DrawFace> Back, List<RoomPiece> Room, List<DrawFace> Front);

/// <summary>What is in a room besides its furniture (stage R11d).</summary>
/// <param name="Fire">The fire burns in the hearths, ovens and forges.</param>
public sealed record RoomLife(IReadOnlyList<StoredGoods> Goods, IReadOnlyList<RoomFigure> People, bool Fire)
{
    public static readonly RoomLife None = new([], [], false);
}

/// <summary>
/// Cuts a building open (stage R11b): the roof fades, the walls towards the viewer sink to a sill,
/// the far walls show their inner side. The room is the building's main body (with the door, else
/// the largest); other parts behind it stay whole, those in front of it are cut to the sill too.
/// Pure function of its inputs; works on any rotation.
/// </summary>
public static class BuildingCutaway
{
    /// <summary>The body whose inside is shown, null for a building without one.</summary>
    public static PartSpec? MainBody(ArchitectureVariant variant) =>
        variant.Parts.Where(p => p.Kind == PartKind.Body).OrderByDescending(p => p.Door).ThenByDescending(p => p.Width * p.Depth).FirstOrDefault();

    public static OrientedRect BoxOf(OrientedRect footprint, PartSpec p) =>
        new(footprint.ToWorld(new Vec2(p.X * footprint.Width, p.Y * footprint.Depth)), p.Width * footprint.Width, p.Depth * footprint.Depth, footprint.Rotation);

    /// <summary>The floor inside the walls.</summary>
    public static OrientedRect RoomOf(OrientedRect footprint, PartSpec body, CutawayLook look)
    {
        var box = BoxOf(footprint, body);
        return box with { Width = box.Width - 2 * look.Wall, Depth = box.Depth - 2 * look.Wall };
    }

    /// <param name="open">0 = closed (every wall at its height, the roof solid) .. 1 = open.</param>
    public static CutawayFaces Build(OrientedRect footprint, ArchitectureVariant variant, BuildingStyle style, IsoProjection projection,
        InteriorLook interiors, RoomLook room, double open, double sailAngle = 0, IReadOnlyList<PlacedFurniture>? furniture = null, RoomLife? life = null)
    {
        open = Math.Clamp(open, 0, 1);
        var back = new List<DrawFace>();
        var front = new List<DrawFace>();
        if (MainBody(variant) is not { } main) return new CutawayFaces(back, [], front);
        var look = interiors.Cutaway;
        var sun = SunLight.Default;
        double Cut(double full, double to) => full + (Math.Min(full, to) - full) * open;

        var depth = IsoProjection.Depth(BoxOf(footprint, main).Center);
        var bodies = variant.Parts.Where(p => p.Kind is PartKind.Body or PartKind.Canopy).ToList();
        bool Behind(PartSpec p) => !ReferenceEquals(p, main) && IsoProjection.Depth(BoxOf(footprint, p).Center) <= depth;
        PartSpec HostOf(PartSpec p)
        {
            var at = BoxOf(footprint, p).Center;
            return bodies.OrderBy(b => BoxOf(footprint, b).Contains(at) ? 0 : 1).ThenBy(b => BoxOf(footprint, b).Center.DistanceTo(at)).First();
        }

        // What stands behind the room, whole.
        var whole = variant.Parts.Where(p => bodies.Contains(p) ? Behind(p) : Behind(HostOf(p))).ToList();
        back.AddRange(BuildingAssembly.Build(footprint, variant with { Parts = whole }, style, projection, sailAngle: sailAngle));
        // What is taken off: roofs, gables and sails of everything else.
        var off = variant.Parts.Where(p => p.Kind != PartKind.Chimney && !whole.Contains(p)).ToList();

        AddRoom(main, back, front, look.FarWall);
        var inside = RoomOf(footprint, main, look);
        var pieces = new List<RoomPiece>();
        foreach (var stack in variant.Parts.Where(p => p.Kind == PartKind.Chimney && !whole.Contains(p)).OrderBy(p => IsoProjection.Depth(BoxOf(footprint, p).Center)))
        {
            var cut = stack with { WallHeight = Cut(stack.WallHeight, look.Chimney) };
            var box = BoxOf(footprint, stack);
            var faces = BuildingAssembly.Build(footprint, variant with { Parts = [cut] }, style, projection).Select(f => f with { Indoors = true }).ToList();
            if (!inside.Contains(box.Center)) { back.AddRange(faces); continue; }
            var at = inside.ToLocal(box.Center);
            pieces.Add(new RoomPiece(null, new RoomBlock(at.X - box.Width / 2, at.Y - box.Depth / 2, at.X + box.Width / 2, at.Y + box.Depth / 2, 0, cut.WallHeight), faces));
        }
        foreach (var piece in furniture ?? []) pieces.AddRange(RoomContents.Solids(inside, main.Base, piece, projection));
        life ??= RoomLife.None;
        foreach (var g in life.Goods) pieces.AddRange(RoomContents.Solids(inside, main.Base, g.Look, projection, g.Z));
        foreach (var f in life.People)
        {
            if (f.Place.Use != RoomUseKind.Sleep)
            {
                pieces.Add(new RoomPiece(null, f.Place.Block, [], f.Guest.Id));
                continue;
            }
            var (body, tints) = RoomPeople.Sleeper(f);
            pieces.AddRange(RoomContents.Solids(inside, main.Base, body, projection, f.Place.Z)
                .Select((p, i) => tints[i] is { } tint ? p with { Faces = [.. p.Faces.Select(x => x with { Tint = tint })] } : p));
        }
        if (life.Fire)
            foreach (var p in furniture ?? [])
                if (p.Item.Flame is { } flame) pieces.Add(RoomContents.Flame(inside, main.Base, p, flame, look.FlameMaterial));
        foreach (var p in off.Where(p => p.Kind is PartKind.Body or PartKind.Canopy && !ReferenceEquals(p, main)).OrderBy(p => IsoProjection.Depth(BoxOf(footprint, p).Center)))
            AddRoom(p, front, front, look.Sill);
        if (open < 1)
            foreach (var f in BuildingAssembly.Build(footprint, variant with { Parts = off }, style, projection, sailAngle: sailAngle))
                if (f.Kind is FaceKind.Roof or FaceKind.Gable or FaceKind.Sail) front.Add(f with { Fading = true });
        return new CutawayFaces(back, RoomContents.InOrder(inside, pieces), front);

        // One body without its roof: floor, far walls from inside, near walls as sills.
        void AddRoom(PartSpec spec, List<DrawFace> far, List<DrawFace> near, double farWall)
        {
            var box = BoxOf(footprint, spec);
            var hw = box.Width / 2;
            var hd = box.Depth / 2;
            var th = Math.Min(look.Wall, Math.Min(hw, hd) * 0.5);
            var z0 = spec.Base;
            Vec3 P(double x, double y, double z) => new(box.ToWorld(new Vec2(x, y)), z);
            var farTop = z0 + Cut(spec.WallHeight, farWall);
            var nearTop = z0 + Cut(spec.WallHeight, look.Sill);
            var up = new Vec3(0, 0, 1);

            // Boards run along the longer side.
            (double X, double Y)[] fc = [(-hw + th, -hd + th), (hw - th, -hd + th), (hw - th, hd - th), (-hw + th, hd - th)];
            var alongX = hw >= hd;
            far.Add(new DrawFace(FaceKind.Floor, [.. fc.Select(c => P(c.X, c.Y, z0))],
                [.. fc.Select(c => alongX ? new Vec2(c.Y + hd, c.X + hw) : new Vec2(c.X + hw, c.Y + hd))], up, room.Floor, sun.Brightness(up)) { Indoors = true });

            var posts = spec.Kind == PartKind.Canopy || spec.Open != OpenSides.None;
            if (posts)
                foreach (var f in BuildingMassing.Build(box, BoxShape.Of(spec) with { WallHeight = nearTop - z0, Roof = RoofKind.None, RoofHeight = 0 }))
                    if (f.Kind == FaceKind.Post && projection.FacesViewer(f.Normal)) near.Add(Plain(f.Kind, f.Points, f.Normal, spec.WallMaterial));
            if (spec.Kind == PartKind.Canopy || spec.Open == OpenSides.All) return;

            // Corners counter-clockwise: back-left, back-right, front-right, front-left; wall i runs from i to i + 1.
            (double X, double Y)[] c = [(-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd)];
            (double X, double Y)[] n = [(0, -1), (1, 0), (0, 1), (-1, 0)];
            Vec3 Normal(int i) => (P(n[i].X, n[i].Y, 0) - P(0, 0, 0)).Normalized();
            bool Near(int i) => projection.FacesViewer(Normal(i));
            bool Missing(int i) => spec.Open == OpenSides.Front && i == (int)WallSide.Front;

            for (var i = 0; i < 4; i++)
            {
                if (Missing(i) || Near(i)) continue;
                var (a, b) = (c[i], c[(i + 1) % 4]);
                // The inner side ends at the room's corner, but runs on through a sunk or missing wall.
                (double X, double Y) Inner(int corner, int other) =>
                    Near(other) || Missing(other) ? (c[corner].X - n[i].X * th, c[corner].Y - n[i].Y * th) : fc[corner];
                var (ai, bi) = (Inner(i, (i + 3) % 4), Inner((i + 1) % 4, (i + 1) % 4));
                var inward = -Normal(i);
                if (projection.FacesViewer(inward))
                {
                    var wall = new Face(FaceKind.Wall, [P(ai.X, ai.Y, z0), P(bi.X, bi.Y, z0), P(bi.X, bi.Y, farTop), P(ai.X, ai.Y, farTop)], inward, (WallSide)i);
                    far.Add(Plain(FaceKind.Wall, wall.Points, inward, interiors.InnerWall(room, spec.WallMaterial)) with { Indoors = true });
                    var decals = new List<DrawFace>();
                    BuildingAssembly.AddOpenings(decals, wall, spec, box, style, sun);
                    far.AddRange(decals.Select(d => d with { Indoors = true }));
                }
                far.Add(Plain(FaceKind.Cut, [P(a.X, a.Y, farTop), P(b.X, b.Y, farTop), P(bi.X, bi.Y, farTop), P(ai.X, ai.Y, farTop)], up, look.CutMaterial));
                // Where it meets a sunk (or missing) wall, the end of the far wall shows its cut.
                foreach (var (corner, j, toward) in new[] { (a, (i + 3) % 4, b), (b, (i + 1) % 4, a) })
                {
                    if (!Near(j)) continue;
                    // Along wall j, away from this wall: this wall's inward direction.
                    var q = (X: corner.X - n[i].X * th, Y: corner.Y - n[i].Y * th);
                    var foot = Missing(j) ? z0 : nearTop;
                    if (farTop - foot > 0.01)
                        far.Add(Plain(FaceKind.Cut, [P(corner.X, corner.Y, foot), P(q.X, q.Y, foot), P(q.X, q.Y, farTop), P(corner.X, corner.Y, farTop)], Normal(j), look.CutMaterial));
                }
            }

            for (var i = 0; i < 4; i++)
            {
                if (Missing(i) || !Near(i)) continue;
                var (a, b) = (c[i], c[(i + 1) % 4]);
                var length = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
                var dir = (X: (b.X - a.X) / length, Y: (b.Y - a.Y) / length);
                (double X, double Y) At(double t, double inset) => (a.X + dir.X * t - n[i].X * inset, a.Y + dir.Y * t - n[i].Y * inset);
                var normal = Normal(i);
                var gap = spec.Door && i == (int)WallSide.Front ? Math.Min(spec.DoorWidth, length * 0.6) : 0;
                List<(double From, double To)> runs = gap > 0 ? [(0, (length - gap) / 2), ((length + gap) / 2, length)] : [(0, length)];
                foreach (var (from, to) in runs)
                {
                    // Mitred at the corners, square at the doorway.
                    var (p, q) = (At(from, 0), At(to, 0));
                    var (pi, qi) = (At(from == 0 ? th : from, th), At(to == length ? length - th : to, th));
                    near.Add(Plain(FaceKind.Cut, [P(p.X, p.Y, nearTop), P(q.X, q.Y, nearTop), P(qi.X, qi.Y, nearTop), P(pi.X, pi.Y, nearTop)], up, look.CutMaterial));
                    var along = (P(dir.X, dir.Y, 0) - P(0, 0, 0)).Normalized();
                    foreach (var (at, jamb) in new[] { (from, -along), (to, along) })
                        if (at > 0 && at < length && projection.FacesViewer(jamb))
                        {
                            var (o, inner) = (At(at, 0), At(at, th));
                            near.Add(Plain(FaceKind.Cut, [P(o.X, o.Y, z0), P(inner.X, inner.Y, z0), P(inner.X, inner.Y, nearTop), P(o.X, o.Y, nearTop)], jamb, look.CutMaterial));
                        }
                    near.Add(Plain(FaceKind.Wall, [P(p.X, p.Y, z0), P(q.X, q.Y, z0), P(q.X, q.Y, nearTop), P(p.X, p.Y, nearTop)], normal, spec.WallMaterial));
                }
                // Door and windows while the wall is still high enough for them.
                BuildingAssembly.AddOpenings(near, new Face(FaceKind.Wall, [P(a.X, a.Y, z0), P(b.X, b.Y, z0), P(b.X, b.Y, nearTop), P(a.X, a.Y, nearTop)], normal, (WallSide)i),
                    spec, box, style, sun);
            }
        }

        DrawFace Plain(FaceKind kind, Vec3[] points, Vec3 normal, int material) =>
            new(kind, points, BuildingAssembly.SurfaceUv(points, normal), normal, material, sun.Brightness(normal));
    }
}
