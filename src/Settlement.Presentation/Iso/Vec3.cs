using Settlement.Core.Geometry;

namespace Settlement.Presentation.Iso;

/// <summary>A point or direction in world space: X, Y on the ground plane (metres), Z up (metres).</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public Vec3(Vec2 ground, double z) : this(ground.X, ground.Y, z) { }

    public Vec2 Ground => new(X, Y);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vec3 Cross(Vec3 a, Vec3 b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public Vec3 Normalized()
    {
        var l = Length;
        return l < 1e-12 ? default : new Vec3(X / l, Y / l, Z / l);
    }
}
