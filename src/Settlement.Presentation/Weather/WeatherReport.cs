using System.Globalization;
using Settlement.Simulation.Climate;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Weather;

/// <summary>
/// The weather in words for the player (stage R10f): what it is, how strong, the wind, and what it
/// does to the game right now. Every number is the simulation's current one, never the definition's:
/// a weak or a coming spell reads as weak as it is. Only what matters now is listed.
/// </summary>
public static class WeatherReport
{
    /// <summary>Below this share an effect is not worth a line.</summary>
    private const double Least = 0.005;
    /// <summary>From this snow cover on the ground is not seen.</summary>
    private const double DeepSnow = 0.35;
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>"Дощ 70 %", or "Ясно → Дощ" while it changes.</summary>
    public static string Short(GameWorld w)
    {
        var c = w.Climate;
        if (c.Blend < 1 && c.From.Weather != c.To.Weather)
            return $"{w.Defs.Weather[c.From.Weather].Name} → {w.Defs.Weather[c.To.Weather].Name}";
        return Varies(w, c.To.Weather) ? $"{w.Weather.Name} {Percent(c.To.Intensity)}" : w.Weather.Name;
    }

    public static string Wind(double strength) => strength switch
    {
        < 0.05 => "штиль",
        < 0.3 => "легкий вітер",
        < 0.55 => "помірний вітер",
        < 0.8 => "сильний вітер",
        _ => "буревій",
    };

    /// <summary>How the ground is: dry, damp, wet, in puddles.</summary>
    public static string Ground(double wet) => wet switch
    {
        < 0.05 => "суха",
        < 0.4 => "волога",
        < 0.75 => "мокра",
        _ => "мокра, стоять калюжі",
    };

    /// <summary>What it is like now: the weather, the wind, the ground, snow and ice.</summary>
    public static IReadOnlyList<string> Now(GameWorld w)
    {
        var c = w.Climate;
        var lines = new List<string>
        {
            c.Blend < 1 && c.From.Weather != c.To.Weather
                ? $"Погода змінюється: {Short(w)} ({Percent(c.Blend)})"
                : Varies(w, c.To.Weather) ? $"{w.Weather.Name}, сила {Percent(c.To.Intensity)}" : w.Weather.Name,
            $"Вітер: {Wind(c.Wind)} ({Percent(c.Wind)})",
            c.Snow >= DeepSnow ? "Земля: під снігом" : $"Земля: {Ground(c.Wet)} ({Percent(c.Wet)})",
        };
        if (c.Snow > Least) lines.Add($"Сніг: {Percent(c.Snow)}");
        if (c.Ice > Least)
            lines.Add($"Лід: {Percent(c.Ice)} — " + c.IceState switch
            {
                IceState.Firm => "озера можна перейти",
                IceState.Thin => "тане, ходити небезпечно",
                _ => "ще не тримає",
            });
        return lines;
    }

    /// <summary>What the weather, the snow and the wet ground change in the game now.</summary>
    public static IReadOnlyList<string> Effects(GameWorld w)
    {
        var lines = new List<string>();
        void Factor(string name, double f)
        {
            if (Math.Abs(f - 1) >= Least) lines.Add($"{name}: {(f > 1 ? "+" : "−")}{Percent(Math.Abs(f - 1))}");
        }

        Factor("Швидкість ходьби", w.WalkSpeedFactor);
        if (w.Climate.SnowStage is var stage and > 0)
            lines.Add($"Глибокий сніг: поза дорогами йти в {w.Defs.Climate.Ground.SnowMoveCost[stage - 1].ToString("0.##", Uk)} раза довше");
        foreach (var need in w.Defs.Needs)
            Factor($"Витрата потреби «{need.Name}»", w.WeatherNeedDecay(need.Id));
        if (w.Season.Growth > 0) Factor("Ріст посівів", w.WeatherGrowth);
        if (w.CropDamagePerDay > Least) lines.Add($"Шкода посівам: −{Percent(w.CropDamagePerDay)} за день");
        if (w.StormDamagePerDay > 1e-4) lines.Add($"Шкода будівлям: до −{(w.StormDamagePerDay * 100).ToString("0.#", Uk)} % міцності за день, зношеним більше");
        Factor("Видимість", w.Visibility);
        var growth = w.Defs.Threats.Fire.GrowthPerSecond;
        if (w.FireDamp >= growth) lines.Add("Пожежі: згасають самі");
        else Factor("Пожежі розгоряються", 1 - w.FireDamp / growth);
        Factor("Пожежі перекидаються", w.FireSpreadFactor);
        return lines;
    }

    private static bool Varies(GameWorld w, int weather) => w.Defs.Weather[weather].Intensity is [var min, var max] && min < max || w.Creative.Intensity is not null;

    private static string Percent(double x) => $"{Math.Round(x * 100).ToString("0", Uk)} %";
}
