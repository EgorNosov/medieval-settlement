using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Interface;

/// <summary>A small picture: RGBA, 8 bits, rows from the top, straight (not premultiplied) alpha.</summary>
public sealed record IconImage(int Width, int Height, byte[] Rgba)
{
    public (byte R, byte G, byte B, byte A) At(int x, int y)
    {
        var i = (y * Width + x) * 4;
        return (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]);
    }
}

/// <summary>
/// Icons of the interface (stage R12b), painted from what the game itself draws: a resource as it
/// lies on a shelf (interiors.json), a building by its architecture (buildings.json). Something new
/// in the data has its icon without any code. Pure functions; the game turns them into textures.
/// </summary>
public static class IconArt
{
    /// <summary>Samples per pixel along each axis.</summary>
    private const int Samples = 4;
    private const double Margin = 0.06;
    private static readonly Rgb Outline = new(0.13, 0.09, 0.06);
    private static readonly IsoProjection View = new();

    /// <summary>A resource as it lies on a shelf or stands in a stall; a resource without a look is a crate of its own colour.</summary>
    public static IconImage Resource(ResourceDef def, VisualCatalog visuals, int size)
    {
        var room = new OrientedRect(Vec2.Zero, 1, 1, 0);
        var rooms = visuals.Interiors;
        if ((rooms.Icon(def.Id) ?? rooms.Goods(def.Id) ?? rooms.Held(def.Id)) is { } look)
        {
            var pieces = RoomContents.InOrder(room, [.. RoomContents.Solids(room, 0, new PlacedFurniture(look, 0, 0, 0, 0), View)]);
            return Paint([.. pieces.SelectMany(p => p.Faces)], visuals.Style, size);
        }
        var colour = Rgb.IsHex(def.Color) ? Rgb.Parse(def.Color) : Rgb.White * 0.6;
        var crate = new FurnitureLook(def.Id, 1, 1, [new FurnitureSolid(0, 0, 0, 0.5, 0.5, 0.4, 1, false, [0])]);
        var faces = RoomContents.Solids(room, 0, new PlacedFurniture(crate, 0, 0, 0, 0), View).SelectMany(p => p.Faces).Select(f => f with { Tint = colour });
        return Paint([.. faces], visuals.Style, size);
    }

    /// <summary>A building as it is built at level 1; what has no body (a field) is its plot of ground.</summary>
    public static IconImage Building(BuildingDef def, VisualCatalog visuals, int size)
    {
        var look = visuals.Building(def.Id);
        var plot = new OrientedRect(Vec2.Zero, def.Width, def.Depth, 0);
        var variant = look.VariantsAt(1)[0];
        var faces = BuildingAssembly.Build(plot, variant, visuals.Style, View, sailAngle: 0.35);
        return faces.Count > 0 ? Paint(faces, visuals.Style, size) : Plot(def, visuals.Style, size);
    }

    /// <summary>Beds of a field, in the colour of the building's own definition.</summary>
    private static IconImage Plot(BuildingDef def, BuildingStyle style, int size)
    {
        var soil = new Rgb(0.42, 0.29, 0.18);
        var crop = Rgb.IsHex(def.Color) ? Rgb.Parse(def.Color) : soil * 1.4;
        const int rows = 5;
        var faces = new List<DrawFace> { Ground(-0.5, 0.5, soil) };
        for (var i = 0; i < rows; i++) faces.Add(Ground((i + 0.2) / rows - 0.5, (i + 0.75) / rows - 0.5, crop));
        return Paint(faces, style, size);

        DrawFace Ground(double from, double to, Rgb colour)
        {
            var (w, d) = (def.Width / 2, def.Depth);
            Vec3[] points = [new(-w, from * d, 0), new(w, from * d, 0), new(w, to * d, 0), new(-w, to * d, 0)];
            return new DrawFace(FaceKind.Floor, points, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)], new Vec3(0, 0, 1), 0, 1) { Tint = colour };
        }
    }

    /// <summary>Paints faces in their order, fitted into a square, with a dark line around the whole.</summary>
    private static IconImage Paint(IReadOnlyList<DrawFace> faces, BuildingStyle style, int size)
    {
        var shapes = faces.Select(f => f.Points.Select(p => View.Project(p)).ToArray()).ToList();
        var (minX, maxX) = (shapes.Min(s => s.Min(p => p.X)), shapes.Max(s => s.Max(p => p.X)));
        var (minY, maxY) = (shapes.Min(s => s.Min(p => p.Y)), shapes.Max(s => s.Max(p => p.Y)));
        var n = size * Samples;
        var scale = n * (1 - 2 * Margin) / Math.Max(maxX - minX, maxY - minY);
        var shift = new Vec2(n / 2.0 - (minX + maxX) / 2 * scale, n / 2.0 - (minY + maxY) / 2 * scale);

        var ink = new Rgb?[n * n];
        for (var i = 0; i < faces.Count; i++)
        {
            var points = shapes[i].Select(p => p * scale + shift).ToArray();
            var material = style.Material(faces[i].Material);
            var colour = (faces[i].Tint ?? material.Color) * faces[i].Light;
            Fill(ink, n, points, faces[i].Uv, uv => (faces[i].Tint is null ? Grain(material.Pattern, uv) : 1) is var k ? (colour * k).Clamped() : colour);
        }
        return Reduce(ink, n, size);
    }

    private static void Fill(Rgb?[] ink, int n, Vec2[] points, Vec2[] uv, Func<Vec2, Rgb> colour)
    {
        // Fans of triangles from the first corner: every face of a building or a piece is convex.
        for (var k = 1; k + 1 < points.Length; k++)
        {
            var (a, b, c) = (points[0], points[k], points[k + 1]);
            var area = Cross(b - a, c - a);
            if (Math.Abs(area) < 1e-9) continue;
            var y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
            var y1 = Math.Min(n - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
            var x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
            var x1 = Math.Min(n - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var p = new Vec2(x + 0.5, y + 0.5);
                    var wb = Cross(p - a, c - a) / area;
                    var wc = Cross(b - a, p - a) / area;
                    if (wb < -1e-9 || wc < -1e-9 || wb + wc > 1 + 1e-9) continue;
                    ink[y * n + x] = colour(uv[0] * (1 - wb - wc) + uv[k] * wb + uv[k + 1] * wc);
                }
        }

        static double Cross(Vec2 u, Vec2 v) => u.X * v.Y - u.Y * v.X;
    }

    /// <summary>A hint of the material's pattern (building.gdshader draws it in full): brightness at a place on the surface, metres.</summary>
    private static double Grain(MaterialPattern pattern, Vec2 uv)
    {
        static double Lines(double x, double period, double dark) => (x / period - Math.Floor(x / period)) < 0.22 ? dark : 1.04;
        return pattern switch
        {
            MaterialPattern.Logs => Lines(uv.Y, 0.3, 0.72),
            MaterialPattern.Planks or MaterialPattern.Stakes => Lines(uv.X, 0.3, 0.75),
            MaterialPattern.Thatch => Lines(uv.Y, 0.5, 0.84),
            MaterialPattern.Stone or MaterialPattern.Brick => Lines(uv.Y, 0.4, 0.86),
            MaterialPattern.Plain or MaterialPattern.Plaster => 1,
            _ => Lines(uv.Y, 0.45, 0.85),
        };
    }

    /// <summary>Averages the samples down to pixels; empty pixels at the edge of the shape become its outline.</summary>
    private static IconImage Reduce(Rgb?[] ink, int n, int size)
    {
        var rgba = new byte[size * size * 4];
        // The outline is a sample layer under the ink: every place within reach of the shape.
        var reach = Math.Max(2, (int)Math.Round(n * 0.022));
        var line = new bool[n * n];
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                if (ink[y * n + x] is null) continue;
                // Inside the shape there is nothing to outline: only its border spreads.
                if (x > 0 && x < n - 1 && y > 0 && y < n - 1 && ink[y * n + x - 1] is not null && ink[y * n + x + 1] is not null
                    && ink[(y - 1) * n + x] is not null && ink[(y + 1) * n + x] is not null) continue;
                for (var dy = -reach; dy <= reach; dy++)
                    for (var dx = -reach; dx <= reach; dx++)
                        if (dx * dx + dy * dy <= reach * reach && x + dx >= 0 && x + dx < n && y + dy >= 0 && y + dy < n) line[(y + dy) * n + x + dx] = true;
            }
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var sum = Rgb.Black;
                var covered = 0;
                for (var sy = 0; sy < Samples; sy++)
                    for (var sx = 0; sx < Samples; sx++)
                    {
                        var i = (y * Samples + sy) * n + x * Samples + sx;
                        if (ink[i] is not { } c)
                        {
                            if (!line[i]) continue;
                            c = Outline;
                        }
                        sum += c;
                        covered++;
                    }
                if (covered == 0) continue;
                var at = (y * size + x) * 4;
                rgba[at] = Byte(sum.R / covered);
                rgba[at + 1] = Byte(sum.G / covered);
                rgba[at + 2] = Byte(sum.B / covered);
                rgba[at + 3] = Byte(covered / (double)(Samples * Samples));
            }
        return new IconImage(size, size, rgba);

        static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}
