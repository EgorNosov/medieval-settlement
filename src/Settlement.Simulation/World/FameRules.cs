using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Threats;

namespace Settlement.Simulation.World;

/// <summary>
/// The settlement's fame (factions stage Ф8), −100 (robbers) .. 100 (people of their word): the sum of the
/// tales of its deeds. A faction judges only by the tales that have reached it. All numbers: diplomacy.json, "fame".
/// </summary>
public static class FameRules
{
    private static FameSettings Settings(GameWorld w) => w.Defs.Diplomacy.Fame;

    /// <summary>Starts a tale of what was done to a faction, in its town or (none given) at home.</summary>
    internal static void Tell(GameWorld w, TaleKind kind, Faction f, Town? town = null)
    {
        var value = Worth(w, kind);
        // Nobody pities robbers: whoever harms them does the neighbours a favour.
        if (value < 0 && kind is TaleKind.Plundered or TaleKind.CapitalRazed && DiplomacyRules.Def(w, f).Brigands) value *= -Settings(w).BrigandShare;
        Forget(w);
        if (value != 0) w.Diplomacy.Tales.Add(new Tale { Day = w.Day, Kind = kind, Faction = f.Id, Town = town?.Name, Place = town?.Position ?? WorldMapRules.PlayerPlace(w.Defs), Value = value });
    }

    private static double Worth(GameWorld w, TaleKind kind)
    {
        var s = Settings(w);
        return kind switch
        {
            TaleKind.TreatyBroken => s.TreatyBroken,
            TaleKind.LoanOverdue => s.LoanOverdue,
            TaleKind.LoanRepaid => s.LoanRepaid,
            TaleKind.RefugeesTaken => s.RefugeesTaken,
            TaleKind.Plundered => s.Plundered,
            TaleKind.CapitalRazed => s.CapitalRazed,
            TaleKind.TownSpared => s.TownSpared,
            _ => s.CapitalSpared,
        };
    }

    /// <summary>Drops the tales nobody tells any more.</summary>
    internal static void Forget(GameWorld w) => w.Diplomacy.Tales.RemoveAll(t => w.Day - t.Day >= Settings(w).Days);

    /// <summary>What is left of a tale's worth today.</summary>
    public static double Now(GameWorld w, Tale t) => t.Value * Math.Max(0, 1 - (w.Day - t.Day) / (double)Settings(w).Days);

    /// <summary>The day the tale reaches the faction's capital: the farther, the later.</summary>
    public static long Reaches(GameWorld w, Tale t, Faction f) => t.Faction == f.Id ? t.Day : t.Day + WorldMapRules.Days(w, t.Place, f.Capital.Position);

    /// <summary>The tales a faction judges by, the oldest first. The same kindness to the same faction is told once: only the newest that was heard counts.</summary>
    public static List<Tale> Heard(GameWorld w, Faction f)
    {
        var heard = w.Diplomacy.Tales.Where(t => Reaches(w, t, f) <= w.Day).ToList();
        return heard.Where((t, i) => t.Value < 0 || !heard.Skip(i + 1).Any(o => o.Kind == t.Kind && o.Faction == t.Faction)).ToList();
    }

    /// <summary>What the faction thinks the settlement is worth.</summary>
    public static double Of(GameWorld w, Faction f) => Clamp(Heard(w, f).Sum(t => Now(w, t)));

    /// <summary>What is said on the roads: the factions' opinions on average.</summary>
    public static double OnTheRoads(GameWorld w) =>
        w.Diplomacy.Factions.Count > 0 ? w.Diplomacy.Factions.Average(f => Of(w, f)) : Clamp(w.Diplomacy.Tales.Sum(t => Now(w, t)));

    private static double Clamp(double v) => Math.Clamp(v, DiplomacyRules.MinAttitude, DiplomacyRules.MaxAttitude);

    // ----- What it brings -----

    /// <summary>By how much less attitude is needed for a treaty or a deal (more, with a bad name).</summary>
    public static double TreatyBonus(GameWorld w, Faction f) => Of(w, f) * Settings(w).TreatyShare;

    /// <summary>Merchants ask more of those with a bad name: for the risk.</summary>
    public static double PriceFactor(GameWorld w, Faction? f) => 1 + Math.Max(0, -(f is null ? OnTheRoads(w) : Of(w, f))) * Settings(w).PriceShare;

    /// <summary>A terrible name makes the settlement seem stronger than it is.</summary>
    public static double Fear(GameWorld w, Faction f) => 1 + Math.Max(0, -Of(w, f)) * Settings(w).FearShare;

    /// <summary>How many more (or fewer) newcomers come at once.</summary>
    public static int Newcomers(GameWorld w)
    {
        var fame = OnTheRoads(w);
        return Math.Abs(fame) >= Settings(w).ArrivalFrom ? Math.Sign(fame) * Settings(w).ArrivalBonus : 0;
    }

    /// <summary>A town (never a capital) opens its gates to an army of terrible fame that is much the stronger, if only tribute is wanted.</summary>
    public static bool Surrenders(GameWorld w, Faction f, Town t, CampaignAim aim, double ours, double defence) =>
        aim == CampaignAim.Tribute && !t.Capital && Of(w, f) <= -Settings(w).SurrenderFrom && ours >= defence * Settings(w).SurrenderRatio;
}
