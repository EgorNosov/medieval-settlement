using Settlement.Core.Geometry;

namespace Settlement.Presentation.Iso;

/// <summary>
/// Dimetric 2:1 ("isometric") projection of the world onto the screen canvas:
/// <c>screen = ((x − y)·s, ((x + y) / 2 − z·h)·s)</c>, where s is pixels per metre and h the height
/// scale. On the ground plane this is an affine map, so ground drawings (terrain, roads, footprints)
/// are projected exactly by one transform and picking is its exact inverse. The simulation never
/// sees this: it keeps working in metres on the plane.
/// </summary>
public sealed class IsoProjection
{
    /// <summary>Vertical metres look this much longer than a metre along a ground axis (true dimetric: √(3/2)).</summary>
    public const double DefaultHeightScale = 1.2247448713915890;

    public IsoProjection(double pixelsPerMetre = 4, double heightScale = DefaultHeightScale)
    {
        if (pixelsPerMetre <= 0) throw new ArgumentOutOfRangeException(nameof(pixelsPerMetre));
        if (heightScale <= 0) throw new ArgumentOutOfRangeException(nameof(heightScale));
        PixelsPerMetre = pixelsPerMetre;
        HeightScale = heightScale;
        ViewDirection = new Vec3(heightScale, heightScale, 1).Normalized();
    }

    public double PixelsPerMetre { get; }
    public double HeightScale { get; }

    /// <summary>Unit direction from a point towards the viewer. Points along it share one screen position.</summary>
    public Vec3 ViewDirection { get; }

    /// <summary>Screen pixels of one metre along the world X axis (first column of the ground matrix).</summary>
    public Vec2 GroundAxisX => new(PixelsPerMetre, PixelsPerMetre / 2);

    /// <summary>Screen pixels of one metre along the world Y axis (second column of the ground matrix).</summary>
    public Vec2 GroundAxisY => new(-PixelsPerMetre, PixelsPerMetre / 2);

    public Vec2 Project(Vec2 world, double z = 0) =>
        new((world.X - world.Y) * PixelsPerMetre, ((world.X + world.Y) / 2 - z * HeightScale) * PixelsPerMetre);

    public Vec2 Project(Vec3 p) => Project(p.Ground, p.Z);

    /// <summary>Ground point under a screen position on the flat ground (exact inverse of <see cref="Project(Vec2, double)"/> at z = 0).</summary>
    public Vec2 Unproject(Vec2 screen)
    {
        var a = screen.X / PixelsPerMetre;      // x − y
        var b = 2 * screen.Y / PixelsPerMetre;  // x + y
        return new Vec2((a + b) / 2, (b - a) / 2);
    }

    /// <summary>
    /// Ground point under a screen position over a height field: fixed-point iteration from the flat
    /// answer. Exact in one step for flat ground.
    /// </summary>
    public Vec2 Unproject(Vec2 screen, IHeightField heights, int iterations = 8)
    {
        var p = Unproject(screen);
        for (var i = 0; i < iterations; i++)
        {
            var z = heights.HeightAt(p);
            if (z == 0) return p;
            p = Unproject(new Vec2(screen.X, screen.Y + z * HeightScale * PixelsPerMetre));
        }
        return p;
    }

    /// <summary>Drawing order key of a ground point: larger is nearer the viewer (drawn later).</summary>
    public static double Depth(Vec2 world) => world.X + world.Y;

    /// <summary>Whether a face with this outward normal is turned towards the viewer.</summary>
    public bool FacesViewer(Vec3 normal) => Vec3.Dot(normal, ViewDirection) > 1e-9;

    /// <summary>Moves a screen point so the ground under it stays within the map rectangle.</summary>
    public Vec2 ClampToMap(Vec2 screen, double worldWidth, double worldHeight)
    {
        var p = Unproject(screen);
        return Project(new Vec2(Math.Clamp(p.X, 0, worldWidth), Math.Clamp(p.Y, 0, worldHeight)));
    }
}
