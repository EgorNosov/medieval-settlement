using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Buildings;

public enum FaceKind { Wall, Roof, Gable }

/// <summary>A flat polygon of a building's body in world space, with its outward unit normal.</summary>
public sealed record Face(FaceKind Kind, Vec3[] Points, Vec3 Normal);

/// <summary>
/// Builds the body of a procedural building — walls rising from the exact footprint and a roof —
/// as flat faces in world metres. Works for any rotation: the faces are then projected point by
/// point, so the body always stands exactly on the footprint the simulation uses.
/// The body is convex, so drawing only the faces turned to the viewer needs no sorting.
/// </summary>
public static class BuildingMassing
{
    /// <param name="footprint">The building's footprint (from the simulation).</param>
    /// <param name="look">Heights and roof shape.</param>
    /// <param name="built">Construction share 0..1: walls grow with it, the roof appears at 1.</param>
    public static IReadOnlyList<Face> Build(OrientedRect footprint, BuildingLook look, double built = 1)
    {
        built = Math.Clamp(built, 0, 1);
        var h = look.WallHeight * built;
        var r = built >= 1 ? look.RoofHeight : 0;
        var faces = new List<Face>();
        var hw = footprint.Width / 2;
        var hd = footprint.Depth / 2;
        Vec3 P(double lx, double ly, double z) => new(footprint.ToWorld(new Vec2(lx, ly)), z);

        // Corners counter-clockwise in local space.
        (double X, double Y)[] c = [(-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd)];
        if (h > 0)
            for (var i = 0; i < 4; i++)
            {
                var (ax, ay) = c[i];
                var (bx, by) = c[(i + 1) % 4];
                faces.Add(MakeFace(FaceKind.Wall, [P(ax, ay, 0), P(bx, by, 0), P(bx, by, h), P(ax, ay, h)]));
            }

        var roof = r > 0 ? look.Roof : look.Roof == RoofKind.None ? RoofKind.None : RoofKind.Flat;
        // A building that has not grown any walls yet has no body at all.
        if (h <= 0 && roof is RoofKind.Flat) roof = RoofKind.None;
        // Ridge along the longer local axis.
        var alongX = footprint.Width >= footprint.Depth;
        switch (roof)
        {
            case RoofKind.Flat:
                faces.Add(MakeFace(FaceKind.Roof, [P(-hw, -hd, h), P(hw, -hd, h), P(hw, hd, h), P(-hw, hd, h)]));
                break;
            case RoofKind.Gable:
                if (alongX)
                {
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw, -hd, h), P(hw, -hd, h), P(hw, 0, h + r), P(-hw, 0, h + r)]));
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw, hd, h), P(hw, hd, h), P(hw, 0, h + r), P(-hw, 0, h + r)]));
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, -hd, h), P(-hw, hd, h), P(-hw, 0, h + r)]));
                    faces.Add(MakeFace(FaceKind.Gable, [P(hw, -hd, h), P(hw, hd, h), P(hw, 0, h + r)]));
                }
                else
                {
                    faces.Add(MakeFace(FaceKind.Roof, [P(-hw, -hd, h), P(-hw, hd, h), P(0, hd, h + r), P(0, -hd, h + r)]));
                    faces.Add(MakeFace(FaceKind.Roof, [P(hw, -hd, h), P(hw, hd, h), P(0, hd, h + r), P(0, -hd, h + r)]));
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, -hd, h), P(hw, -hd, h), P(0, -hd, h + r)]));
                    faces.Add(MakeFace(FaceKind.Gable, [P(-hw, hd, h), P(hw, hd, h), P(0, hd, h + r)]));
                }
                break;
            case RoofKind.Hip:
            {
                // The ridge is shorter than the building by the depth, so the end slopes match the sides.
                var e = alongX ? Math.Max(0, hw - hd) : Math.Max(0, hd - hw);
                Vec3 r0 = alongX ? P(-e, 0, h + r) : P(0, -e, h + r);
                Vec3 r1 = alongX ? P(e, 0, h + r) : P(0, e, h + r);
                Vec3[] eaves = [P(-hw, -hd, h), P(hw, -hd, h), P(hw, hd, h), P(-hw, hd, h)];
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
                var apex = P(0, 0, h + r);
                for (var i = 0; i < 4; i++)
                {
                    var (ax, ay) = c[i];
                    var (bx, by) = c[(i + 1) % 4];
                    faces.Add(MakeFace(FaceKind.Roof, [P(ax, ay, h), P(bx, by, h), apex]));
                }
                break;
            }
        }

        // Orient every normal away from a point inside the body.
        var inside = new Vec3(footprint.Center, h * 0.5 + r * 0.1);
        for (var i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            if (Vec3.Dot(f.Normal, Centroid(f.Points) - inside) < 0) faces[i] = f with { Normal = -f.Normal };
        }
        return faces;
    }

    /// <summary>Screen silhouette of the body (or of the bare footprint for ground-only buildings).</summary>
    public static Vec2[] Silhouette(OrientedRect footprint, IReadOnlyList<Face> faces, IsoProjection projection)
    {
        var points = faces.Count > 0
            ? faces.SelectMany(f => f.Points).Select(projection.Project)
            : footprint.Corners().Select(c => projection.Project(c));
        return ScreenGeometry.ConvexHull(points);
    }

    private static Face MakeFace(FaceKind kind, Vec3[] points)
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
        return new Face(kind, points, new Vec3(nx, ny, nz).Normalized());
    }

    private static Vec3 Centroid(Vec3[] points)
    {
        var s = new Vec3(0, 0, 0);
        foreach (var p in points) s += p;
        return s * (1.0 / points.Length);
    }
}
