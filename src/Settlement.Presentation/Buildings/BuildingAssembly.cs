using Settlement.Simulation.Buildings;
using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Buildings;

/// <summary>
/// A polygon ready to draw: world points, material coordinates in metres (U along the surface's
/// horizontal, V up the surface), material, and its sun brightness.
/// </summary>
public sealed record DrawFace(FaceKind Kind, Vec3[] Points, Vec2[] Uv, Vec3 Normal, int Material, double Light)
{
    /// <summary>Seen inside an opened building (stage R11): lit by its own light, out of the weather.</summary>
    public bool Indoors { get; init; }
    /// <summary>Taken off while the building opens: drawn fainter the wider it is open.</summary>
    public bool Fading { get; init; }
    /// <summary>Colour in place of the material's own (a sleeper's skin and hair, stage R11d).</summary>
    public Colour.Rgb? Tint { get; init; }
}

/// <summary>
/// Puts a building together from its architectural variant: every part's box (walls, roof,
/// posts), doors and windows on the walls, chimneys and windmill sails, in the order they are to
/// be drawn so that nearer surfaces cover farther ones. Only surfaces turned to the viewer are
/// returned (sails, being thin, are drawn from either side). Pure function of its inputs.
/// </summary>
public static class BuildingAssembly
{
    public const double WindowSize = 0.62;
    public const double DoorHeight = 1.95;
    /// <summary>Decals stand this far in front of their wall so they never sink into it.</summary>
    private const double DecalOffset = 0.03;

    /// <param name="footprint">The building's footprint (from the simulation).</param>
    /// <param name="variant">Architecture to build.</param>
    /// <param name="style">Materials and the door and window materials.</param>
    /// <param name="projection">View, to keep only the surfaces turned to the viewer.</param>
    /// <param name="built">Construction share 0..1: walls grow with it, roofs and details appear at 1.</param>
    /// <param name="condition">A ruin loses its roofs and its walls break off unevenly.</param>
    /// <param name="sailAngle">Windmill sails rotation, radians.</param>
    /// <param name="seed">Seeds the uneven ruin walls.</param>
    public static List<DrawFace> Build(OrientedRect footprint, ArchitectureVariant variant, BuildingStyle style, IsoProjection projection,
        double built = 1, BuildingCondition condition = BuildingCondition.Intact, double sailAngle = 0, ulong seed = 0)
    {
        var sun = SunLight.Default;
        var ruin = condition == BuildingCondition.Ruin && built >= 1;
        var finished = built >= 1;
        var parts = new List<(PartSpec Spec, OrientedRect Box, double Depth, int Order)>();
        for (var i = 0; i < variant.Parts.Count; i++)
        {
            var p = variant.Parts[i];
            if (!finished && p.Kind is PartKind.Chimney or PartKind.Sails) continue;
            if (ruin && p.Kind == PartKind.Sails) continue;
            var center = footprint.ToWorld(new Vec2(p.X * footprint.Width, p.Y * footprint.Depth));
            var box = new OrientedRect(center, Math.Max(0.05, p.Width * footprint.Width), Math.Max(0.05, p.Depth * footprint.Depth), footprint.Rotation);
            parts.Add((p, box, IsoProjection.Depth(center), i));
        }

        // Chimneys and sails draw with the part they stand on: behind it when on its far side.
        var hosts = parts.Where(x => x.Spec.Kind is PartKind.Body or PartKind.Canopy).ToList();
        double KeyOf((PartSpec Spec, OrientedRect Box, double Depth, int Order) x)
        {
            if (x.Spec.Kind is PartKind.Body or PartKind.Canopy || hosts.Count == 0) return x.Depth;
            var host = hosts.OrderBy(h => h.Box.Contains(x.Box.Center) ? 0 : 1).ThenBy(h => h.Box.Center.DistanceTo(x.Box.Center)).First();
            var front = x.Spec.Kind == PartKind.Sails
                ? projection.FacesViewer(FrontNormal(x.Box))
                : x.Depth > host.Depth + 1e-6;
            return host.Depth + (front ? 1e-4 : -1e-4);
        }
        var ordered = parts.OrderBy(KeyOf).ThenBy(x => x.Spec.Base).ThenBy(x => x.Order).ToList();

        var result = new List<DrawFace>();
        var rng = 0;
        foreach (var (spec, box, _, order) in ordered)
        {
            if (spec.Kind == PartKind.Sails)
            {
                AddSails(result, spec, box, style, sailAngle, sun);
                continue;
            }
            var shape = BoxShape.Of(spec);
            if (ruin) shape = shape with { Roof = RoofKind.None, RoofHeight = 0, Overhang = 0 };
            var faces = BuildingMassing.Build(box, shape, built);
            if (ruin && spec.Kind == PartKind.Chimney) faces = BuildingMassing.Build(box, shape with { WallHeight = shape.WallHeight * 0.45 }, built);
            // Walls first, then posts and gables, then roof slopes; decals right after their wall.
            foreach (var kind in new[] { FaceKind.Wall, FaceKind.Post, FaceKind.Gable, FaceKind.Roof })
                foreach (var f in faces)
                {
                    if (f.Kind != kind || !projection.FacesViewer(f.Normal)) continue;
                    var points = f.Points;
                    if (ruin && f.Kind == FaceKind.Wall && spec.Kind == PartKind.Body)
                    {
                        foreach (var piece in BrokenWall(f, seed, order * 4 + rng++))
                            result.Add(Make(FaceKind.Wall, piece, f.Normal, spec.WallMaterial, sun));
                        continue;
                    }
                    var material = f.Kind is FaceKind.Roof ? spec.RoofMaterial : spec.WallMaterial;
                    if (f.Kind == FaceKind.Roof && shape.Roof == RoofKind.Flat) material = spec.WallMaterial;
                    result.Add(Make(f.Kind, points, f.Normal, material, sun));
                    if (f.Kind == FaceKind.Wall && finished && !ruin) AddOpenings(result, f, spec, box, style, sun);
                }
        }
        return result;
    }

    /// <summary>
    /// Tops of the chimneys of a finished building (where its hearth's smoke rises, stage R8), in
    /// world space; none for a ruin or a building without chimneys.
    /// </summary>
    public static IReadOnlyList<Vec3> ChimneyTops(OrientedRect footprint, ArchitectureVariant variant, BuildingCondition condition = BuildingCondition.Intact)
    {
        if (condition == BuildingCondition.Ruin) return [];
        var tops = new List<Vec3>();
        foreach (var p in variant.Parts)
        {
            if (p.Kind != PartKind.Chimney) continue;
            var c = footprint.ToWorld(new Vec2(p.X * footprint.Width, p.Y * footprint.Depth));
            tops.Add(new Vec3(c.X, c.Y, p.Base + p.WallHeight));
        }
        return tops;
    }

    /// <summary>Outward normal of a box's front wall (+Y local).</summary>
    private static Vec3 FrontNormal(OrientedRect box)
    {
        var f = box.ToWorld(new Vec2(0, 1)) - box.Center;
        return new Vec3(f.X, f.Y, 0).Normalized();
    }

    private static DrawFace Make(FaceKind kind, Vec3[] points, Vec3 normal, int material, SunLight sun) =>
        new(kind, points, SurfaceUv(points, normal), normal, material, sun.Brightness(normal));

    /// <summary>
    /// Material coordinates in metres on the face's plane: U along its horizontal direction, V up
    /// the plane (height for walls, along the slope for roofs), from the lowest point.
    /// </summary>
    public static Vec2[] SurfaceUv(Vec3[] points, Vec3 normal)
    {
        var up = new Vec3(0, 0, 1);
        var across = Vec3.Cross(up, normal);
        if (across.Length < 1e-6) across = new Vec3(1, 0, 0); // a flat top: any horizontal axis
        across = across.Normalized();
        var slope = Vec3.Cross(normal, across).Normalized();
        if (slope.Z < 0) slope = -slope;
        var origin = points.MinBy(p => p.Z);
        var uv = new Vec2[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var d = points[i] - origin;
            uv[i] = new Vec2(Vec3.Dot(d, across), Vec3.Dot(d, slope));
        }
        // Keep U positive: shift so the smallest is zero.
        var minU = uv.Min(v => v.X);
        for (var i = 0; i < uv.Length; i++) uv[i] = new Vec2(uv[i].X - minU, uv[i].Y);
        return uv;
    }

    /// <summary>Door on the front wall and windows on every wall, as quads just in front of it.</summary>
    internal static void AddOpenings(List<DrawFace> result, Face wall, PartSpec spec, OrientedRect box, BuildingStyle style, SunLight sun)
    {
        if (spec.Kind != PartKind.Body || wall.Side == WallSide.None) return;
        var a = wall.Points[0];
        var b = wall.Points[1];
        var length = (b.Ground - a.Ground).Length;
        var height = Math.Min(wall.Points[2].Z, wall.Points[3].Z) - a.Z;
        if (length < 0.8 || height < 1.2) return;
        var dir = (b - a) * (1 / length);
        var offset = wall.Normal * DecalOffset;
        Vec3 At(double along, double up) => a + dir * along + new Vec3(0, 0, up) + offset;
        void Quad(FaceKind kind, double centre, double width, double bottom, double top, int material)
        {
            var pts = new[] { At(centre - width / 2, bottom), At(centre + width / 2, bottom), At(centre + width / 2, top), At(centre - width / 2, top) };
            result.Add(new DrawFace(kind, pts, [new(0, 0), new(width, 0), new(width, top - bottom), new(0, top - bottom)], wall.Normal, material, sun.Brightness(wall.Normal)));
        }

        var door = spec.Door && wall.Side == WallSide.Front;
        var doorWidth = DoorWidthOn(spec, length);
        var doorTop = Math.Min(DoorHeight * Math.Max(1, doorWidth / 1.6), height * 0.85);
        if (door) Quad(FaceKind.Door, length / 2, doorWidth, 0, doorTop, style.DoorMaterial);

        foreach (var (t, sill, size) in WindowsOf(spec, wall.Side, length, height))
            Quad(FaceKind.Window, t, size, sill, sill + size, style.WindowMaterial);
    }

    /// <summary>Width of the door on a front wall of this length.</summary>
    internal static double DoorWidthOn(PartSpec spec, double length) => Math.Min(spec.DoorWidth, length * 0.6);

    /// <summary>The windows of one wall: their middle along it (from its first corner, see BuildingMassing), sill height and size.</summary>
    internal static List<(double At, double Sill, double Size)> WindowsOf(PartSpec spec, WallSide wallSide, double length, double height)
    {
        var windows = new List<(double, double, double)>();
        var door = spec.Door && wallSide == WallSide.Front;
        var doorWidth = DoorWidthOn(spec, length);
        var count = wallSide is WallSide.Front or WallSide.Back ? spec.FrontWindows : spec.SideWindows;
        if (count <= 0 || length < 0.8 || height < 1.2) return windows;
        var size = Math.Min(WindowSize, height * 0.3);
        var sill = Math.Clamp(height * 0.42, 0.8, 1.15);
        if (sill + size > height - 0.25) sill = Math.Max(0.3, height - 0.25 - size);
        // Windows spread over the wall, skipping the door's middle span.
        var slots = new List<double>();
        if (door)
        {
            var side = (length - doorWidth) / 2;
            var perSide = (count + 1) / 2;
            for (var k = 0; k < perSide; k++)
            {
                var t = side * (k + 0.5) / perSide;
                if (side < size + 0.5) break;
                slots.Add(t);
                if (slots.Count < count) slots.Add(length - t);
            }
        }
        else
            for (var k = 0; k < count; k++) slots.Add(length * (k + 0.5) / count);
        foreach (var t in slots.Take(count))
            if (t - size / 2 > 0.25 && t + size / 2 < length - 0.25)
                windows.Add((t, sill, size));
        return windows;
    }

    /// <summary>A ruined wall: three strips broken off at uneven heights.</summary>
    private static IEnumerable<Vec3[]> BrokenWall(Face wall, ulong seed, int salt)
    {
        var a = wall.Points[0];
        var b = wall.Points[1];
        var h = Math.Min(wall.Points[2].Z, wall.Points[3].Z) - a.Z;
        const int strips = 3;
        double Height(int k) => h * (0.2 + 0.6 * LatticeHash.Unit(salt, k, seed ^ 0x5EEDBA5EUL));
        for (var k = 0; k < strips; k++)
        {
            var p0 = a + (b - a) * ((double)k / strips);
            var p1 = a + (b - a) * ((double)(k + 1) / strips);
            yield return [p0, p1, p1 + new Vec3(0, 0, Height(k + 1) * 0.9 + Height(k) * 0.1), p0 + new Vec3(0, 0, Height(k))];
        }
    }

    /// <summary>Four blades turning in the plane of the part's front, from the hub out to the roof height.</summary>
    private static void AddSails(List<DrawFace> result, PartSpec spec, OrientedRect box, BuildingStyle style, double angle, SunLight sun)
    {
        var front = FrontNormal(box);
        var hub = new Vec3(box.ToWorld(new Vec2(0, box.Depth / 2)), spec.Base + spec.WallHeight) + front * 0.1;
        var across = new Vec3(-front.Y, front.X, 0);
        var up = new Vec3(0, 0, 1);
        var length = spec.RoofHeight;
        const double width = 0.75;
        for (var k = 0; k < 4; k++)
        {
            var t = angle + k * Math.PI / 2;
            var along = across * Math.Cos(t) + up * Math.Sin(t);
            var side = across * -Math.Sin(t) + up * Math.Cos(t);
            Vec3[] blade = [hub + along * 0.5, hub + along * length, hub + along * length + side * width, hub + along * 0.5 + side * width];
            result.Add(new DrawFace(FaceKind.Sail, blade, [new(0, 0), new(length - 0.5, 0), new(length - 0.5, width), new(0, width)], front, spec.WallMaterial,
                sun.Brightness(front)));
            // The stock (spar) along the blade's inner edge.
            Vec3[] spar = [hub, hub + along * length, hub + along * length + side * 0.12, hub + side * 0.12];
            result.Add(new DrawFace(FaceKind.Sail, spar, [new(0, 0), new(length, 0), new(length, 0.12), new(0, 0.12)], front, spec.RoofMaterial,
                sun.Brightness(front)));
        }
    }
}

/// <summary>Materials of all buildings and which of them are doors and windows.</summary>
public sealed record BuildingStyle(IReadOnlyList<MaterialLook> Materials, int DoorMaterial, int WindowMaterial)
{
    public MaterialLook Material(int index) => Materials[index];
}
