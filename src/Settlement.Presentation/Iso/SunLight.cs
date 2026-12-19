namespace Settlement.Presentation.Iso;

/// <summary>
/// Directional light for shading faces. Fixed for now; the day/night stage will drive it from the
/// time of day.
/// </summary>
public sealed record SunLight(Vec3 Direction, double Ambient)
{
    /// <summary>Late-morning sun from the upper left of the screen.</summary>
    public static readonly SunLight Default = new(new Vec3(-0.35, 0.55, 0.75).Normalized(), 0.55);

    /// <summary>Brightness multiplier of a face with this outward normal, Ambient..1.</summary>
    public double Brightness(Vec3 normal) =>
        Ambient + (1 - Ambient) * Math.Max(0, Vec3.Dot(normal.Normalized(), Direction.Normalized()));
}
