using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Creative;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Keeps the season in step with the calendar, draws one weather per day from the season's
/// chances and lets the day's season and weather change the snow cover and the ice. The draw
/// depends only on the world seed and the day number, so it is the same on every run, at any
/// game speed.
/// </summary>
public sealed class ClimateSystem : ISimulationSystem
{
    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var climate = w.Climate;
        if (climate.WeatherDay == w.Day) return;

        // Creative mode can fix the season and the weather (CreativeState); otherwise the calendar and the draw decide.
        var season = w.Creative.Season ?? w.Defs.SeasonIndexOfDay(w.Day);
        var seasonChanged = climate.WeatherDay < 0 || season != climate.Season;
        climate.Season = season;
        var weather = WeatherOf(w.Defs, w.Seed, w.Day, season, w.Creative);
        var weatherChanged = climate.WeatherDay < 0 || weather != climate.Weather;
        climate.Weather = weather;
        climate.WeatherDay = w.Day;
        Cover(w.Defs, climate, w.Day, season, weather, w.Creative);
        if (seasonChanged) c.Events.Publish(new SeasonChanged(season));
        if (weatherChanged) c.Events.Publish(new WeatherChanged(weather));
    }

    /// <summary>
    /// The day's weather: the creative one if it can happen in the season (no snowstorm in
    /// summer), else the day's draw. A fixed weather that does not fit waits for a season it fits.
    /// </summary>
    public static int WeatherOf(DefDatabase defs, ulong seed, long day, int season, CreativeState creative) =>
        creative.Weather is { } x && defs.WeatherPossible(x, season) ? x : DrawWeather(defs, seed, day, season);

    /// <summary>
    /// The day's snow and ice: yesterday's end plus the day's season and weather change. Applied
    /// again on the same day (a creative change) it starts from the same morning value.
    /// </summary>
    internal static void Cover(DefDatabase defs, ClimateState climate, long day, int season, int weather, CreativeState creative)
    {
        if (climate.CoverDay != day)
        {
            if (climate.CoverDay >= 0)
            {
                climate.SnowBefore = climate.Snow;
                climate.IceBefore = climate.Ice;
            }
            climate.CoverDay = day;
        }
        var s = defs.Seasons[season];
        var x = defs.Weather[weather];
        climate.Snow = Math.Clamp(climate.SnowBefore + s.Snow + x.Snow, 0, 1);
        climate.Ice = Math.Clamp(climate.IceBefore + s.Ice + x.Ice, 0, 1);
        // A creative snow cover holds where snow can lie at all; in summer the season's own (none) shows.
        if (creative.Snow is { } fixedSnow && defs.SnowCanLie(season))
            climate.SnowBefore = climate.Snow = fixedSnow;
    }

    /// <summary>
    /// Rebuilds the snow and ice of a save made before they were kept (format 4): the climate is
    /// replayed over the last year from bare ground, which is what the game itself had (every
    /// summer melts all), with the saved season and weather on the last day.
    /// </summary>
    public static void Replay(DefDatabase defs, ulong seed, ClimateState climate, long day, CreativeState creative)
    {
        var replay = new ClimateState();
        for (var d = Math.Max(0, day - defs.Calendar.DaysPerYear); d < day; d++)
        {
            var season = defs.SeasonIndexOfDay(d);
            Cover(defs, replay, d, season, DrawWeather(defs, seed, d, season), new CreativeState());
        }
        if (climate.WeatherDay == day) Cover(defs, replay, day, climate.Season, climate.Weather, creative);
        climate.CoverDay = replay.CoverDay;
        climate.SnowBefore = replay.SnowBefore;
        climate.Snow = replay.Snow;
        climate.IceBefore = replay.IceBefore;
        climate.Ice = replay.Ice;
    }

    /// <summary>Weather index for a day: a weighted draw over the season's chances.</summary>
    public static int DrawWeather(DefDatabase defs, ulong seed, long day, int season)
    {
        var seasonId = defs.Seasons[season].Id;
        var rng = new DeterministicRng(seed ^ (0x9E3779B97F4A7C15UL * (ulong)(day + 1)) ^ 0xC11A7E);
        var total = defs.Weather.Sum(x => x.Chance.GetValueOrDefault(seasonId));
        var roll = rng.NextDouble() * total;
        for (var i = 0; i < defs.Weather.Count; i++)
        {
            roll -= defs.Weather[i].Chance.GetValueOrDefault(seasonId);
            if (roll < 0) return i;
        }
        // Rounding: the last weather possible in this season.
        for (var i = defs.Weather.Count - 1; i >= 0; i--)
            if (defs.Weather[i].Chance.GetValueOrDefault(seasonId) > 0) return i;
        return 0;
    }
}
