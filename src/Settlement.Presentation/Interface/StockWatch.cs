using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>A need whose goods are running out: what is left lasts this many days.</summary>
public sealed record ScarceNeed(string Need, double DaysLeft, IReadOnlyList<string> Resources);

/// <summary>How long the stocks last (stage R12b): only reads the world, changes nothing.</summary>
public static class StockWatch
{
    /// <summary>
    /// Days the stocked goods of a need last at the rate the settlers use them; infinite when
    /// nobody uses any. <paramref name="factor"/> is how fast the need falls against its base rate.
    /// </summary>
    public static double DaysLeft(GameWorld w, string need, double factor = 1)
    {
        var decay = w.Defs.Needs[w.Defs.NeedIndex(need)].DecayPerDay * factor;
        var perDay = w.Settlers.Sum(s => w.RaceNeedFactor(s.RaceId, need)) * decay;
        return perDay > 0 ? w.StockValueFor(need) / perDay : double.PositiveInfinity;
    }

    /// <summary>The needs whose goods are running out now, in the order of the rules.</summary>
    public static IReadOnlyList<ScarceNeed> Scarce(GameWorld w, InterfaceLook look)
    {
        var result = new List<ScarceNeed>();
        var now = w.Climate.Season;
        foreach (var rule in look.Scarce)
        {
            if (rule.Seasons.Count > 0 && !rule.Seasons.Contains(now)) continue;
            var seasons = rule.Seasons.Count > 0 ? rule.Seasons : [now];
            var days = DaysLeft(w, rule.Need, seasons.Max(s => w.Defs.Seasons[s].NeedDecay.GetValueOrDefault(rule.Need, 1)));
            if (days >= rule.Days) continue;
            result.Add(new ScarceNeed(rule.Need, days, [.. w.Defs.Resources.Where(r => r.Needs.ContainsKey(rule.Need)).Select(r => r.Id)]));
        }
        return result;
    }
}
