using System.Text.Json;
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
    internal static void Forget(GameWorld w) => w.Diplomacy.Tales.RemoveAll(t => w.Day - Fresh(t) >= Settings(w).Days);

    /// <summary>The day it was last news.</summary>
    private static long Fresh(Tale t) => t.Sung ?? t.Day;

    /// <summary>What is left of a tale's worth today.</summary>
    public static double Now(GameWorld w, Tale t) => t.Value * Math.Max(0, 1 - (w.Day - Fresh(t)) / (double)Settings(w).Days);

    /// <summary>The day the tale reaches the faction's capital: the farther, the later.</summary>
    public static long Reaches(GameWorld w, Tale t, Faction f) =>
        t.Faction == f.Id ? t.Day : Math.Min(t.Day + WorldMapRules.Days(w, t.Place, f.Capital.Position), t.Sung is { } sung ? sung + Settings(w).BardDays : long.MaxValue);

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

    // ----- Songs, alms and nicknames (Ф9) -----

    /// <summary>What a singer would sing of: the best good deed not sung yet, the newest of equals.</summary>
    public static Tale? Song(GameWorld w) => w.Diplomacy.Tales.Where(t => t.Value > 0 && t.Sung is null).OrderByDescending(t => t.Value).ThenByDescending(t => t.Day).FirstOrDefault();

    /// <summary>What alms would soften: the ill deed that weighs most of those nobody has spoken for yet.</summary>
    public static Tale? Sin(GameWorld w) => w.Diplomacy.Tales.Where(t => t.Value < 0 && !t.Atoned).OrderBy(t => Now(w, t)).ThenBy(t => t.Day).FirstOrDefault();

    internal static void Atone(GameWorld w, Tale t) => (t.Value, t.Atoned) = (t.Value * (1 - Settings(w).AtoneShare), true);

    /// <summary>Key of the nickname for a tale; for harm done to brigands it is a praise.</summary>
    private static string NicknameKey(Tale t) =>
        t is { Kind: TaleKind.Plundered or TaleKind.CapitalRazed, Value: > 0 } ? "brigandsBeaten" : JsonNamingPolicy.CamelCase.ConvertName(t.Kind.ToString());

    /// <summary>What the neighbours call the settlement; null = nothing yet.</summary>
    public static string? Nickname(GameWorld w) => w.Diplomacy.Nickname is { } key ? Settings(w).Nicknames.GetValueOrDefault(key) : null;

    /// <summary>Once a day: the nickname follows the kind of deed that weighs most.</summary>
    internal static void Name(GameWorld w)
    {
        var best = w.Diplomacy.Tales.GroupBy(NicknameKey).Select(g => (g.Key, Weight: Math.Abs(g.Sum(t => Now(w, t)))))
            .OrderByDescending(x => x.Weight).ThenBy(x => x.Key, StringComparer.Ordinal).FirstOrDefault();
        var key = best.Weight >= Settings(w).NicknameFrom ? best.Key : null;
        if (key == w.Diplomacy.Nickname) return;
        w.Diplomacy.Nickname = key;
        if (Nickname(w) is { } name) w.Log(LogEntry.Diplomacy, $"Сусіди дали вашим людям прізвисько: «{name}».", major: true);
    }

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
