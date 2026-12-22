using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Creative;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Keeps the season in step with the calendar and runs the weather (stage R10: fronts). Each
/// morning it plans the day: the weather holds with the chance <c>persist</c>, otherwise a new
/// one (season's chances × the old weather's <c>next</c> weights) comes in at a drawn hour and
/// takes <c>fronts.transitionDays</c> to settle. A morning weather (fog) forms at dawn and gives
/// way at its <c>until</c>. Each spell has its own strength and wind. The day's season and
/// weather then change the snow cover and the ice. Every draw depends only on the world seed,
/// the day and the state the day starts with, so it is the same on every run, at any game speed.
/// </summary>
public sealed class ClimateSystem : ISimulationSystem
{
    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var climate = w.Climate;
        var defs = w.Defs;
        var ticksPerDay = TicksPerDay(defs, c.Dt);

        if (climate.WeatherDay != w.Day)
        {
            var season = w.Creative.Season ?? defs.SeasonIndexOfDay(w.Day);
            var seasonChanged = climate.WeatherDay < 0 || season != climate.Season;
            var first = climate.WeatherDay < 0;
            var before = climate.Weather;
            climate.Season = season;
            PlanDay(defs, w.Seed, climate, w.Day, w.Day * ticksPerDay, ticksPerDay, w.Creative, first);
            climate.WeatherDay = w.Day;
            climate.Replan = false;
            if (seasonChanged) c.Events.Publish(new SeasonChanged(season));
            if (first || climate.Weather != before) c.Events.Publish(new WeatherChanged(climate.Weather));
        }
        else if (climate.Replan)
        {
            // A creative change of the season or the weather: applied now, not at dawn.
            var season = w.Creative.Season ?? defs.SeasonIndexOfDay(w.Day);
            var seasonChanged = season != climate.Season;
            var before = climate.Weather;
            climate.Season = season;
            ApplyCreative(defs, w.Seed, climate, w.Day, c.Tick, (long)Math.Ceiling(defs.Climate.Fronts.CreativeTransitionSeconds / c.Dt), w.Creative);
            climate.Replan = false;
            Cover(defs, climate, w.Day, season, DayShares(climate, w.Day * ticksPerDay, ticksPerDay), w.Creative);
            if (seasonChanged) c.Events.Publish(new SeasonChanged(season));
            if (climate.Weather != before) c.Events.Publish(new WeatherChanged(climate.Weather));
        }

        // A change planned for later today begins; a change under way moves on.
        if (climate.Next is { } next && c.Tick >= climate.NextStart)
        {
            climate.ChangeTo(next, climate.NextStart, (long)Math.Round(defs.Climate.Fronts.TransitionDays * ticksPerDay));
            climate.Next = null;
            c.Events.Publish(new WeatherChanged(climate.Weather));
        }
        climate.Blend = Math.Clamp((double)(c.Tick - climate.ChangeStart) / climate.ChangeTicks, 0, 1);
        climate.Wet = Math.Clamp(climate.Wet + w.WetChangePerDay / ticksPerDay, 0, 1);
    }

    public static long TicksPerDay(DefDatabase defs, double dt) => (long)Math.Round(defs.Calendar.SecondsPerDay / dt);

    /// <summary>
    /// Plans a day: what weather it starts with, whether and when it changes, and the snow and ice
    /// it leaves. The first day of a game draws its weather from the season's chances and holds it.
    /// </summary>
    internal static void PlanDay(DefDatabase defs, ulong seed, ClimateState climate, long day, long dayStart, long ticksPerDay,
        CreativeState creative, bool first)
    {
        var fronts = defs.Climate.Fronts;
        var rng = DayRng(seed, day);
        var season = climate.Season;
        // Whatever was planned and not reached yesterday is settled now.
        if (climate.Next is { } late) climate.Hold(late);
        else if (!first) climate.Hold(climate.Current);

        if (creative.Weather is { } fixedWeather && defs.WeatherPossible(fixedWeather, season))
        {
            var spell = Creative(defs, !first && climate.To.Weather == fixedWeather ? climate.To : Spell(defs, rng, fixedWeather, first ? null : climate.To), creative);
            if (first) climate.Hold(spell);
            else if (spell != climate.To) climate.ChangeTo(spell, dayStart, 1);
        }
        else if (first)
        {
            var weather = DrawWeather(defs, seed, day, season);
            climate.Hold(Creative(defs, Spell(defs, rng, weather, null), creative));
            if (defs.Weather[weather].Until is { } until) PlanAfterMorning(defs, rng, climate, season, dayStart, ticksPerDay, until, creative);
        }
        else
        {
            var now = climate.To;
            var def = defs.Weather[now.Weather];
            var forced = !defs.WeatherPossible(now.Weather, season) || def.Until is not null;
            var stays = !forced && rng.NextDouble() < def.Persist;
            if (!stays)
            {
                var weather = DrawNext(defs, rng, season, now.Weather, morning: true);
                var spell = Creative(defs, Spell(defs, rng, weather, now), creative);
                if (defs.Weather[weather].Until is { } until)
                {
                    // Fog forms at dawn and lifts later in the morning.
                    climate.ChangeTo(spell, dayStart, (long)Math.Round(fronts.FormDays * ticksPerDay));
                    PlanAfterMorning(defs, rng, climate, season, dayStart, ticksPerDay, until, creative);
                }
                else if (forced)
                    climate.ChangeTo(spell, dayStart, (long)Math.Round(fronts.TransitionDays * ticksPerDay));
                else if (weather != now.Weather)
                {
                    var at = fronts.ChangeWindow[0] + rng.NextDouble() * (fronts.ChangeWindow[1] - fronts.ChangeWindow[0]);
                    climate.Next = spell;
                    climate.NextStart = dayStart + (long)Math.Round(at * ticksPerDay);
                }
            }
        }
        Cover(defs, climate, day, season, DayShares(climate, dayStart, ticksPerDay), creative);
    }

    /// <summary>The weather a morning weather (fog) gives way to, planned at its <c>until</c>.</summary>
    private static void PlanAfterMorning(DefDatabase defs, DeterministicRng rng, ClimateState climate, int season,
        long dayStart, long ticksPerDay, double until, CreativeState creative)
    {
        var after = DrawNext(defs, rng, season, climate.To.Weather, morning: false);
        climate.Next = Creative(defs, Spell(defs, rng, after, climate.To), creative);
        climate.NextStart = dayStart + (long)Math.Round(until * ticksPerDay);
    }

    /// <summary>A creative change: the chosen weather comes in now, quickly; a weather the season cannot have gives way.</summary>
    internal static void ApplyCreative(DefDatabase defs, ulong seed, ClimateState climate, long day, long tick, long ticks, CreativeState creative)
    {
        var season = climate.Season;
        var rng = new DeterministicRng(DaySeed(seed, day) ^ (ulong)tick * 0x2545F4914F6CDD1DUL);
        WeatherSpell target;
        if (creative.Weather is { } x && defs.WeatherPossible(x, season))
        {
            climate.Next = null;
            target = climate.To.Weather == x ? climate.To : Spell(defs, rng, x, climate.To);
        }
        else if (!defs.WeatherPossible(climate.To.Weather, season))
        {
            climate.Next = null;
            target = Spell(defs, rng, DrawWeather(defs, seed, day, season), climate.To);
        }
        else target = climate.To;
        target = Creative(defs, target, creative);
        if (target != climate.To) climate.ChangeTo(target, tick, ticks);
        else if (creative.Weather is not null) climate.Hurry(tick, ticks);
        if (climate.Next is { } n) climate.Next = Creative(defs, n, creative);
    }

    /// <summary>A creative strength or wind replaces the spell's own.</summary>
    private static WeatherSpell Creative(DefDatabase defs, WeatherSpell spell, CreativeState creative) => spell with
    {
        Intensity = creative.Intensity ?? spell.Intensity,
        Wind = creative.Wind ?? spell.Wind,
        WindAngle = creative.WindAngle ?? spell.WindAngle,
    };

    /// <summary>
    /// A new spell of a weather: its strength from the weather's range; its wind strength from its
    /// range, its direction turned from the old spell's a little at random and back towards the
    /// prevailing wind.
    /// </summary>
    internal static WeatherSpell Spell(DefDatabase defs, DeterministicRng rng, int weather, WeatherSpell? before)
    {
        var def = defs.Weather[weather];
        var fronts = defs.Climate.Fronts;
        var prevailing = fronts.PrevailingWind * Math.PI / 180;
        var intensity = def.Intensity[0] + rng.NextDouble() * (def.Intensity[1] - def.Intensity[0]);
        var wind = def.Wind[0] + rng.NextDouble() * (def.Wind[1] - def.Wind[0]);
        var from = before?.WindAngle ?? prevailing;
        var back = Math.IEEERemainder(prevailing - from, Math.Tau) * fronts.WindReturn;
        var drift = (rng.NextDouble() * 2 - 1) * fronts.WindDrift * Math.PI / 180;
        var angle = Math.IEEERemainder(from + back + drift, Math.Tau);
        return new WeatherSpell(weather, intensity, angle, wind);
    }

    /// <summary>The weather after another: season chances × (1 − persist) × the old one's <c>next</c> weights (a morning weather only at dawn).</summary>
    internal static int DrawNext(DefDatabase defs, DeterministicRng rng, int season, int after, bool morning)
    {
        var seasonId = defs.Seasons[season].Id;
        var follow = defs.Weather[after].Next;
        double Weight(int i)
        {
            var x = defs.Weather[i];
            if (!morning && x.Until is not null) return 0;
            if (x.Until is not null && i == after) return 0; // no fog twice in a row
            // × (1 − persist): a weather that lasts longer comes less often, so that over a season
            // each weather holds about its "chance" share of the days.
            return x.Chance.GetValueOrDefault(seasonId) * (1 - x.Persist) * follow.GetValueOrDefault(x.Id, 1);
        }
        var total = Enumerable.Range(0, defs.Weather.Count).Sum(Weight);
        if (total <= 0) return DrawWeather(defs, rng, season, lasting: !morning);
        var roll = rng.NextDouble() * total;
        for (var i = 0; i < defs.Weather.Count; i++)
        {
            roll -= Weight(i);
            if (roll < 0) return i;
        }
        for (var i = defs.Weather.Count - 1; i >= 0; i--)
            if (Weight(i) > 0) return i;
        return 0;
    }

    /// <summary>Shares of the day each spell holds (a change counts from its start), for the day's snow and ice.</summary>
    internal static List<(WeatherSpell Spell, double Share)> DayShares(ClimateState climate, long dayStart, long ticksPerDay)
    {
        if (climate.Next is not { } next) return [(climate.To, 1)];
        var at = Math.Clamp((double)(climate.NextStart - dayStart) / ticksPerDay, 0, 1);
        return [(climate.To, at), (next, 1 - at)];
    }

    /// <summary>
    /// The day's weather: the creative one if it can happen in the season (no snowstorm in
    /// summer), else the day's independent draw (first day of a game, old saves).
    /// </summary>
    public static int WeatherOf(DefDatabase defs, ulong seed, long day, int season, CreativeState creative) =>
        creative.Weather is { } x && defs.WeatherPossible(x, season) ? x : DrawWeather(defs, seed, day, season);

    /// <summary>
    /// The day's snow and ice: yesterday's end plus the day's season and weather change, each
    /// weather by its share of the day and its strength. Applied again on the same day (a
    /// creative change) it starts from the same morning value.
    /// </summary>
    internal static void Cover(DefDatabase defs, ClimateState climate, long day, int season,
        IReadOnlyList<(WeatherSpell Spell, double Share)> weather, CreativeState creative)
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
        var snow = s.Snow;
        var ice = s.Ice;
        foreach (var (spell, share) in weather)
        {
            var x = defs.Weather[spell.Weather];
            snow += x.Snow * spell.Intensity * share;
            ice += x.Ice * spell.Intensity * share;
        }
        climate.Snow = Math.Clamp(climate.SnowBefore + snow, 0, 1);
        climate.Ice = Math.Clamp(climate.IceBefore + ice, 0, 1);
        // A creative snow cover holds where snow can lie at all; in summer the season's own (none) shows.
        if (creative.Snow is { } fixedSnow && defs.SnowCanLie(season))
            climate.SnowBefore = climate.Snow = fixedSnow;
    }

    /// <summary>
    /// Rebuilds the snow and ice of a save made before they were kept (format 4): the weather
    /// fronts are replayed over the last year from bare ground (every summer melts all), which in
    /// a game younger than a year is exactly what it had; then the saved day's own weather.
    /// </summary>
    public static void Replay(DefDatabase defs, ulong seed, ClimateState climate, long day, CreativeState creative)
    {
        var ticksPerDay = TicksPerDay(defs, 1.0 / new Settlement.Core.Time.GameClock().TicksPerSecond);
        var replay = new ClimateState();
        var start = Math.Max(0, day - defs.Calendar.DaysPerYear);
        for (var d = start; d < day; d++)
        {
            replay.Season = defs.SeasonIndexOfDay(d);
            PlanDay(defs, seed, replay, d, d * ticksPerDay, ticksPerDay, new CreativeState(), first: d == start);
            replay.Blend = 1; // the day's change has run its course by the next morning
        }
        if (climate.WeatherDay == day)
            Cover(defs, replay, day, climate.Season, DayShares(climate, day * ticksPerDay, ticksPerDay), creative);
        climate.CoverDay = replay.CoverDay;
        climate.SnowBefore = replay.SnowBefore;
        climate.Snow = replay.Snow;
        climate.IceBefore = replay.IceBefore;
        climate.Ice = replay.Ice;
    }

    /// <summary>A spell for a weather loaded from a save made before fronts (format 7 and older): middle strength, its wind from the seed.</summary>
    public static WeatherSpell OldSpell(DefDatabase defs, ulong seed, long day, int weather) =>
        Spell(defs, DayRng(seed, day), weather, null) with
        {
            Intensity = (defs.Weather[weather].Intensity[0] + defs.Weather[weather].Intensity[1]) / 2,
        };

    private static ulong DaySeed(ulong seed, long day) => seed ^ (0x9E3779B97F4A7C15UL * (ulong)(day + 1)) ^ 0xC11A7E;
    private static DeterministicRng DayRng(ulong seed, long day) => new(DaySeed(seed, day) ^ 0xF407715UL);

    /// <summary>Weather index for a day: a weighted draw over the season's chances, independent of other days.</summary>
    public static int DrawWeather(DefDatabase defs, ulong seed, long day, int season) =>
        DrawWeather(defs, new DeterministicRng(DaySeed(seed, day)), season, lasting: false);

    private static int DrawWeather(DefDatabase defs, DeterministicRng rng, int season, bool lasting)
    {
        var seasonId = defs.Seasons[season].Id;
        double Weight(int i) => lasting && defs.Weather[i].Until is not null ? 0 : defs.Weather[i].Chance.GetValueOrDefault(seasonId);
        var total = Enumerable.Range(0, defs.Weather.Count).Sum(Weight);
        var roll = rng.NextDouble() * total;
        for (var i = 0; i < defs.Weather.Count; i++)
        {
            roll -= Weight(i);
            if (roll < 0) return i;
        }
        // Rounding: the last weather possible in this season.
        for (var i = defs.Weather.Count - 1; i >= 0; i--)
            if (Weight(i) > 0) return i;
        return 0;
    }
}
