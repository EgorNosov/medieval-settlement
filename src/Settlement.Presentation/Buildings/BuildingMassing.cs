using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Buildings;

public enum FaceKind { Wall, Roof, Gable, Post, Door, Window, Sail, Floor, Cut, Furniture }

/// <summary>Wall sides in a box's local frame: back (−Y), right (+X), front (+Y, the entrance), left (−X).</summary>
public enum WallSide { None = -1, Back = 0, Right = 1, Front = 2, Left = 3 }

/// <summary>A flat polygon of a building's body in world space, with its outward unit normal.</summary>
public sealed record Face(FaceKind Kind, Vec3[] Points, Vec3 Normal, WallSide Side = WallSide.None);

/// <summary>Shape of one box of a building: heights in metres from its base.</summary>
public sealed record BoxShape(double Base, double WallHeight, double RoofHeight, RoofKind Roof, double Overhang = 0, OpenSides Open = OpenSides.None)
{
    public static BoxShape Of(PartSpec p) => new(p.Base, p.WallHeight, p.RoofHeight, p.Roof, p.Overhang, p.Kind == PartKind.Canopy ? OpenSides.All : p.Open);
}

/// <summary>
/// Builds one box of a procedural building — walls rising from an exact rectangle and a roof —
/// as flat faces in world metres. Works for any rotation: the faces are then projected point by
/// point, so the body always stands exactly on the footprint the simulation uses.
/// Each box is convex (the roof overhang only adds faces above the walls), so drawing walls, then
/// gables, then roof slopes turned to the viewer needs no sorting inside it.
/// </summary>
public static class BuildingMassing
{
    /// <summary>Side of the square corner posts of open walls, metres.</summary>
    public const double PostSize = 0.22;

    /// <param name="box">The box's rectangle on the ground.</param>
    /// <param name="shape">Heights, roof and open sides.</param>
    /// <param name="built">Construction share 0..1: walls grow with it, the roof appears at 1.</param>
    public static List<Face> Build(OrientedRect box, BoxShape shape, double built = 1)
    {
        built = Math.Clamp(built, 0, 1);
        var z0 = shape.Base;
        var h = shape.WallHeight * built;
        var r = built >= 1 ? shape.RoofHeight : 0;
        var faces = new List<Face>();
        var hw = box.Width / 2;
        var hd = box.Depth / 2;
        Vec3 P(double lx, double ly, double z) => new(box.ToWorld(new Vec2(lx, ly)), z);

        var roof = r > 0 ? shape.Roof : shape.Roof == RoofKind.None ? RoofKind.None : RoofKind.Flat;
        // A box that has not grown any walls yet has no body at all.
        if (h <= 0 && roof is RoofKind.Flat) roof = RoofKind.None;
        var shed = roof == RoofKind.Shed;
        // Corners counter-clockwise in local space; walls: back, right, front, left.
        (double X, double Y)[] c = [(-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd)];
        // A shed roof rises to the back: the back wall is taller by the roof height.
        double Top(double ly) => z0 + h + (shed ? r * (0.5 - ly / (2 * hd)) : 0);
        if (h > 0 && shape.Open != OpenSides.All)
            for (var i = 0; i < 4; i++)
            {
                if (shape.Open == OpenSides.Front && i == (int)WallSide.Front) continue;
                var (ax, ay) = c[i];
                var (bx, by) = c[(i + 1) % 4];
                faces.Add(MakeFace(FaceKind.Wall, [P(ax, ay, z0), P(bx, by, z0), P(bx, by, Top(by)), P(ax, ay, Top(ay))], (WallSide)i));
            }
        if (h > 0 && shape.Open != OpenSides.None)
        {
            // Corner posts where walls are missing (all four for a canopy, the front two for an open front).
            var s = PostSize / 2;
            foreach (var (px, py) in c)
            {
                if (shape.Open == OpenSides.Front && py < 0) continue;
                var ix = px - Math.Sign(px) * s;
                var iy = py - Math.Sign(py) * s;
                var post = new OrientedRect(box.ToWorld(new Vec2(ix, iy)), PostSize, PostSize, box.Rotation);
                foreach (var f in Build(post, new BoxShape(z0, Top(py) - z0, 0, RoofKind.None)))
                    faces.Add(f with { Kind = FaceKind.Post, Side = WallSide.None });
            }
        }

        var o = roof is RoofKind.Flat or RoofKind.None ? 0 : shape.Overhang;
        var top = z0 + h;
        // Ridge along the longer local axis.
        var alongX = box.Width >= box.Depth;
        switch (roof)
        {
            case RoofKind.Flat:
                faces.Add(MakeFace(FaceKind.Roof, [P(-hw, -hd, top), P(hw, -hd, top), P(hw, hd, top), P(-hw, hd, top)]));
                break;
            case RoofKind.Gable:
                if (alongX)
                {
                    var drop = o * r / hd;
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, -hd, top), P(-hw, hd, top), P(-hw, 0, top + r)], WallSide.Left));
                    faces.Add(MakeFace(FaceKind.Gable, [P(hw, -hd, top), P(hw, hd, top), P(hw, 0, top + r)], WallSide.Right));
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw - o, -hd - o, top - drop), P(hw + o, -hd - o, top - drop), P(hw + o, 0, top + r), P(-hw - o, 0, top + r)]));
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw - o, hd + o, top - drop), P(hw + o, hd + o, top - drop), P(hw + o, 0, top + r), P(-hw - o, 0, top + r)]));
                }
                else
                {
                    var drop = o * r / hw;
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, -hd, top), P(hw, -hd, top), P(0, -hd, top + r)], WallSide.Back));
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, hd, top), P(hw, hd, top), P(0, hd, top + r)], WallSide.Front));
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw - o, -hd - o, top - drop), P(-hw - o, hd + o, top - drop), P(0, hd + o, top + r), P(0, -hd - o, top + r)]));
                    faces.Add(MakeFace(FaceKind.Roof, [P(hw + o, -hd - o, top - drop), P(hw + o, hd + o, top - drop), P(0, hd + o, top + r), P(0, -hd - o, top + r)]));
                }
                break;
            case RoofKind.Hip:
            {
                // The ridge is shorter than the building by the depth, so the end slopes match the sides.
                var e = alongX ? Math.Max(0, hw - hd) : Math.Max(0, hd - hw);
                var drop = o * r / Math.Min(hw, hd);
                Vec3 r0 = alongX ? P(-e, 0, top + r) : P(0, -e, top + r);
                Vec3 r1 = alongX ? P(e, 0, top + r) : P(0, e, top + r);
                var ez = top - drop;
                Vec3[] eaves = [P(-hw - o, -hd - o, ez), P(hw + o, -hd - o, ez), P(hw + o, hd + o, ez), P(-hw - o, hd + o, ez)];
                if (alongX)
                {
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[0], eaves[1], r1, r0]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[2], eaves[3], r0, r1]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[3], eaves[0], r0]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[1], eaves[2], r1]));
                }
                else
                {
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[1], eaves[2], r1, r0]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[3], eaves[0], r0, r1]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[0], eaves[1], r0]));
                    faces.Add(MakeFace(FaceKind.Roof, [eaves[2], eaves[3], r1]));
                }
                break;
            }
            case RoofKind.Tent:
            {
                var apex = P(0, 0, top + r);
                var drop = o * r / Math.Min(hw, hd);
                for (var i = 0; i < 4; i++)
                {
                    var (ax, ay) = c[i];
                    var (bx, by) = c[(i + 1) % 4];
                    faces.Add(MakeFace(FaceKind.Roof, [P(ax + Math.Sign(ax) * o, ay + Math.Sign(ay) * o, top - drop),
                        P(bx + Math.Sign(bx) * o, by + Math.Sign(by) * o, top - drop), apex]));
                }
                break;
            }
            case RoofKind.Shed:
            {
                // One slope from the back (high) to the front (low), overhanging on every side.
                var slope = r / (2 * hd);
                faces.Add(MakeFace(FaceKind.Roof, [P(-hw - o, -hd - o, top + r + o * slope), P(hw + o, -hd - o, top + r + o * slope),
                    P(hw + o, hd + o, top - o * slope), P(-hw - o, hd + o, top - o * slope)]));
                break;
            }
        }

        // Orient every normal away from a point inside the box.
        var inside = new Vec3(box.Center, z0 + h * 0.5 + r * 0.1);
        for (var i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            if (f.Kind == FaceKind.Post) continue; // already oriented by their own box
            if (Vec3.Dot(f.Normal, Centroid(f.Points) - inside) < 0) faces[i] = f with { Normal = -f.Normal };
        }
        return faces;
    }

    /// <summary>Screen silhouette of faces (or of the bare footprint for ground-only buildings).</summary>
    public static Vec2[] Silhouette(OrientedRect footprint, IEnumerable<Face> faces, IsoProjection projection)
    {
        var points = faces.SelectMany(f => f.Points).Select(projection.Project).ToList();
        if (points.Count == 0) points = footprint.Corners().Select(c => projection.Project(c)).ToList();
        return ScreenGeometry.ConvexHull(points);
    }

    internal static Face MakeFace(FaceKind kind, Vec3[] points, WallSide side = WallSide.None)
    {
        // Newell's method: robust for any planar polygon.
        double nx = 0, ny = 0, nz = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            nx += (a.Y - b.Y) * (a.Z + b.Z);
            ny += (a.Z - b.Z) * (a.X + b.X);
            nz += (a.X - b.X) * (a.Y + b.Y);
        }
        return new Face(kind, points, new Vec3(nx, ny, nz).Normalized(), side);
    }

    internal static Vec3 Centroid(Vec3[] points)
    {
        var s = new Vec3(0, 0, 0);
        foreach (var p in points) s += p;
        return s * (1.0 / points.Length);
    }
}
