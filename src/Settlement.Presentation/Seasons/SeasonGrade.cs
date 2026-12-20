using Settlement.Core.Defs;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Seasons;

/// <summary>
/// The overall grade at a point of the year: the season's own, eased in from the previous
/// season's over the first quarter of the season (no jump at midnight).
/// </summary>
public static class SeasonGrade
{
    public const double BlendShare = 0.25;

    public static Rgb At(SeasonLook look, DefDatabase defs, double year)
    {
        var day = (year - Math.Floor(year)) * defs.Calendar.DaysPerYear;
        var season = defs.SeasonIndexOfDay((long)Math.Floor(day));
        var into = (day - defs.SeasonStartDay(season)) / defs.Seasons[season].Days;
        var previous = (season + defs.Seasons.Count - 1) % defs.Seasons.Count;
        var t = Math.Clamp(into / BlendShare, 0, 1);
        t = t * t * (3 - 2 * t);
        return look.Grades[previous].Lerp(look.Grades[season], t);
    }
}
