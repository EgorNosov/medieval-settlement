namespace Settlement.Core.Geometry;

/// <summary>
/// 2D vector in world units (metres). Y grows "down" to match screen space,
/// so a positive rotation turns clockwise on screen, same as Godot.
/// </summary>
public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0, 0);

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator -(Vec2 a) => new(-a.X, -a.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(double s, Vec2 a) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, double s) => new(a.X / s, a.Y / s);

    public double Length => Math.Sqrt(X * X + Y * Y);
    public double LengthSquared => X * X + Y * Y;

    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

    public double DistanceTo(Vec2 other) => (this - other).Length;

    public Vec2 Normalized()
    {
        var len = Length;
        return len < 1e-12 ? Zero : this / len;
    }

    /// <summary>Rotates by <paramref name="radians"/> (same convention as Godot's Vector2.Rotated).</summary>
    public Vec2 Rotated(double radians)
    {
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return new Vec2(X * c - Y * s, X * s + Y * c);
    }

    public override string ToString() => $"({X:0.##}, {Y:0.##})";
}
