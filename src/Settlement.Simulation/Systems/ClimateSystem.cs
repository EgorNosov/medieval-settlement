using Settlement.Core.Randomness;
using Settlement.Simulation.Climate;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Keeps the season in step with the calendar and draws one weather per day from the season's
/// chances. The draw depends only on the world seed and the day number, so it is the same on
/// every run, at any game speed.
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
        var weather = w.Creative.Weather ?? DrawWeather(w.Defs, w.Seed, w.Day, season);
        var weatherChanged = climate.WeatherDay < 0 || weather != climate.Weather;
        climate.Weather = weather;
        climate.WeatherDay = w.Day;
        if (seasonChanged) c.Events.Publish(new SeasonChanged(season));
        if (weatherChanged) c.Events.Publish(new WeatherChanged(weather));
    }

    /// <summary>Weather index for a day: a weighted draw over the season's chances.</summary>
    public static int DrawWeather(Core.Defs.DefDatabase defs, ulong seed, long day, int season)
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
