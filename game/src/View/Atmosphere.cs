using Godot;
using Settlement.Presentation.Seasons;

namespace Settlement.Game.View;

/// <summary>
/// The light over the whole world (one CanvasModulate for the world's canvas; the HUD is on its
/// own layer). Stage R7 gives it the weak grade of the season (seasons.json "grade", every
/// channel ≥ <see cref="SeasonLook.MinGrade"/>); day and night (stage R8) and the weather (R10)
/// will multiply their light in here, so there is one place that colours the scene.
/// </summary>
public partial class Atmosphere : CanvasModulate
{
    private Color _season = Colors.White;

    /// <summary>Grade of the season now (blended between seasons over the first days).</summary>
    public Color SeasonGrade => _season;

    public void SetSeasonGrade(Color grade)
    {
        if (grade.IsEqualApprox(_season)) return;
        _season = grade;
        Color = _season;
    }
}
