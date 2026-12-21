using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Buildings;

/// <summary>Kind of a scaffolding piece: upright poles, horizontal ledgers with boards, diagonal braces.</summary>
public enum ScaffoldPiece { Pole, Ledger, Brace }

/// <summary>One straight piece of scaffolding in world space.</summary>
public readonly record struct ScaffoldSegment(ScaffoldPiece Piece, Vec3 From, Vec3 To);

/// <summary>
/// Scaffolding put up while builders repair or upgrade a building (stage R9e): poles a little
/// outside the walls of its main body that face the viewer, ledgers every lift, a brace in every
/// other bay. Only the walls turned to the viewer get it, so it can be drawn over the building.
/// Pure function of its inputs.
/// </summary>
public static class Scaffolding
{
    /// <summary>Distance of the poles from the wall, metres.</summary>
    public const double Standoff = 0.45;
    /// <summary>Largest gap between poles, metres.</summary>
    public const double Bay = 2.2;
    /// <summary>Height of one lift (ledger spacing), metres.</summary>
    public const double Lift = 1.3;

    public static List<ScaffoldSegment> Build(OrientedRect footprint, ArchitectureVariant variant, IsoProjection projection)
    {
        var result = new List<ScaffoldSegment>();
        var body = variant.Parts.Where(p => p.Kind == PartKind.Body).OrderByDescending(p => p.Width * p.Depth).FirstOrDefault();
        if (body is null) return result;
        var center = footprint.ToWorld(new Vec2(body.X * footprint.Width, body.Y * footprint.Depth));
        var box = new OrientedRect(center, body.Width * footprint.Width + 2 * Standoff, body.Depth * footprint.Depth + 2 * Standoff, footprint.Rotation);
        var top = body.Base + body.WallHeight + 0.5;
        var corners = box.Corners();
        for (var i = 0; i < corners.Length; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Length];
            var mid = (a + b) * 0.5 - box.Center;
            var normal = new Vec3(mid.X, mid.Y, 0).Normalized();
            if (!projection.FacesViewer(normal)) continue;
            var length = (b - a).Length;
            var bays = Math.Max(1, (int)Math.Ceiling(length / Bay));
            var lifts = Math.Max(1, (int)Math.Round(top / Lift));
            Vec3 At(double t, double z) { var g = a + (b - a) * t; return new Vec3(g.X, g.Y, z); }
            for (var k = 0; k <= bays; k++)
                result.Add(new ScaffoldSegment(ScaffoldPiece.Pole, At((double)k / bays, 0), At((double)k / bays, top)));
            for (var l = 1; l <= lifts; l++)
            {
                var z = top * l / lifts - 0.15;
                result.Add(new ScaffoldSegment(ScaffoldPiece.Ledger, At(0, z), At(1, z)));
            }
            for (var k = i % 2; k < bays; k += 2)
                result.Add(new ScaffoldSegment(ScaffoldPiece.Brace, At((double)k / bays, 0), At((double)(k + 1) / bays, Math.Min(top, 2 * Lift))));
        }
        return result;
    }
}
