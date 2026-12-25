namespace Settlement.Presentation.Interface;

/// <summary>A place on a picture as parts of its width and height.</summary>
public readonly record struct PicturePoint(double X, double Y);

/// <summary>The pictures shown in some months of the year (1..12), one after another.</summary>
public sealed record MenuSeason(IReadOnlyList<int> Months, IReadOnlyList<string> Pictures);

/// <summary>The village behind the main menu (interface.json "menu"): which pictures, how they change, where smoke rises.</summary>
/// <param name="Hold">Real seconds a picture stands still.</param>
/// <param name="Turn">Real seconds it takes to become the next one.</param>
/// <param name="Sway">How much nearer the view comes and goes back (0.04 = 4 %).</param>
/// <param name="FocusX">Which part stays in sight when the window is narrower than the picture: 0 = left, 1 = right.</param>
/// <param name="Shade">How dark the picture is behind the main menu, 0..1.</param>
public sealed record MenuLook(IReadOnlyList<MenuSeason> Seasons, double Hold, double Turn, double Sway, double SwaySeconds, double FocusX, double FocusY,
    double Shade, double SmokeHeight, IReadOnlyList<PicturePoint> Smoke)
{
    public static readonly MenuLook None = new([], 10, 5, 0, 60, 0.5, 0.5, 0.82, 0.05, []);

    /// <summary>The pictures of a month, 1..12.</summary>
    public IReadOnlyList<string> PicturesOf(int month) => Seasons.FirstOrDefault(s => s.Months.Contains(month))?.Pictures ?? [];

    /// <summary>The picture at a moment since the menu opened, and how far the next one has come through it (0..1, softly).</summary>
    public (int Picture, double Blend) At(double seconds, int count)
    {
        if (count < 2) return (0, 0);
        var each = Hold + Turn;
        var round = seconds / each;
        var t = Math.Clamp(((round - Math.Floor(round)) * each - Hold) / Turn, 0, 1);
        return ((int)(Math.Floor(round) % count), t * t * (3 - 2 * t));
    }
}
