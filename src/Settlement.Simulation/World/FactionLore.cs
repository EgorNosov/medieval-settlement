using Settlement.Simulation.Diplomacy;

namespace Settlement.Simulation.World;

/// <summary>How well the player knows a faction: by hearsay, from its merchants some days ago, or (an ally) as it is.</summary>
public enum Knowledge { Rumour, News, Ally }

/// <summary>A number the player knows exactly (both ends equal) or only roughly.</summary>
public readonly record struct Estimate(double Low, double High)
{
    public bool Exact => Low == High;
}

public sealed record FactionReport(Knowledge Knowledge, long Age, Estimate Strength, Estimate Wealth, Estimate People, IReadOnlyList<Estimate> Towns);

/// <summary>What factions remember of the player and what the player knows of them (factions stage Ф2).</summary>
public static class FactionLore
{
    /// <summary>
    /// Changes the attitude and remembers why. The same deed on the same day is one line. Of too many lines
    /// the oldest are forgotten (what they weighed stays in the attitude).
    /// </summary>
    public static void Remember(GameWorld w, Faction f, DeedKind kind, double change, string? subject = null, int amount = 0)
    {
        var before = f.Attitude;
        DiplomacyRules.ChangeAttitude(f, change);
        var real = f.Attitude - before; // the scale has ends
        if (f.Deeds.LastOrDefault(d => d.Day == w.Day && d.Kind == kind && d.Subject == subject) is { } same)
        {
            same.Count++;
            same.Amount += amount;
            same.Change += real;
            same.Weight += real;
            return;
        }
        f.Deeds.Add(new Deed { Day = w.Day, Kind = kind, Subject = subject, Amount = amount, Change = real, Weight = real });
        while (f.Deeds.Count > w.Defs.Diplomacy.DeedsKept) f.Deeds.RemoveAt(0);
    }

    /// <summary>What is left of the attitude beside the temper and the remembered deeds: things long past.</summary>
    public static double Forgotten(GameWorld w, Faction f) =>
        f.Attitude - DiplomacyRules.Def(w, f).BaseAttitude - f.Deeds.Sum(d => d.Weight);

    /// <summary>The player learns how the faction stands now.</summary>
    public static void Learn(GameWorld w, Faction f) => f.News = Now(w, f);

    internal static FactionNews Now(GameWorld w, Faction f) => new()
    {
        Day = w.Day, Strength = f.Strength, Wealth = f.Wealth, Towns = f.Towns.Select(t => t.Population).ToList(),
    };

    /// <summary>What the player knows: an ally hides nothing, merchants' news stay good for some days, the rest is hearsay.</summary>
    public static FactionReport Report(GameWorld w, Faction f)
    {
        static Estimate As(double v) => new(Math.Round(v), Math.Round(v));
        if (f.Alliance)
            return new(Knowledge.Ally, 0, As(f.Strength), As(f.Wealth), As(f.Population), f.Towns.Select(t => As(t.Population)).ToList());
        if (f.News is { } n && w.Day - n.Day <= w.Defs.Diplomacy.NewsDays && n.Towns.Count == f.Towns.Count)
            return new(Knowledge.News, w.Day - n.Day, As(n.Strength), As(n.Wealth), As(n.Towns.Sum()), n.Towns.Select(As).ToList());
        return new(Knowledge.Rumour, f.News is { } old ? w.Day - old.Day : -1, Rough(f.Strength), Rough(f.Wealth), Rough(f.Population), f.Towns.Select(t => Rough(t.Population)).ToList());
    }

    /// <summary>What people say of a number: it lies between two of 0, 5, 10, 20, 50, 100, 200, 500...</summary>
    public static Estimate Rough(double value)
    {
        double low = 0, high = 5;
        for (var i = 0; value >= high; i++) (low, high) = (high, high * (i % 3 == 2 ? 2.5 : 2));
        return new(low, high);
    }
}
