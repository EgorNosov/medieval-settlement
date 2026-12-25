namespace Settlement.Presentation.People;

/// <summary>
/// How the fallen are drawn (stage В4): nobody vanishes on the spot. The figure in its last pose tips
/// over, lies for a while and fades. Seconds of game time: it stops on pause.
/// </summary>
public sealed record FallSettings(double Fall = 0.6, double Lie = 12, double Fade = 4)
{
    public double Total => Fall + Lie + Fade;

    /// <summary>The body <paramref name="age"/> seconds after the blow.</summary>
    /// <param name="standsUpright">People and giants tip over by a right angle; a beast on four legs sinks on its side.</param>
    public FallPose At(double age, bool standsUpright)
    {
        // Slow at first, then faster, as a body falls.
        var t = Math.Clamp(age / Fall, 0, 1);
        t *= t;
        var alpha = 1 - Math.Clamp((age - Fall - Lie) / Fade, 0, 1);
        return standsUpright ? new FallPose(t * 86, 1, alpha) : new FallPose(t * 14, 1 - 0.5 * t, alpha);
    }
}

/// <param name="Angle">Degrees tipped over from standing.</param>
/// <param name="Height">Share of the height left.</param>
/// <param name="Alpha">1 = solid, 0 = gone.</param>
public readonly record struct FallPose(double Angle, double Height, double Alpha);
