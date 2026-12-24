using Settlement.Core.Defs;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;

namespace Settlement.Simulation.World;

/// <summary>Why an ally does not go along on a campaign; None = it does.</summary>
public enum AllyRefusal { None, NoAlliance, GoodTerms, OtherWar, NoWarriors, Afraid }

/// <summary>
/// Rules of the player's campaigns against towns (factions stage Ф6), shared by the command, the system and the
/// window: who marches, what both sides are worth, which allies come, what a taken town brings and how a
/// faction ends. Strength is counted in the factions' points (a warrior = strengthPerWarrior). All numbers:
/// diplomacy.json, "campaign".
/// </summary>
public static class CampaignRules
{
    private static CampaignSettings Settings(GameWorld w) => w.Defs.Diplomacy.Campaign;

    /// <summary>Trained soldiers in good health; levied villagers defend their homes only.</summary>
    public static bool MayMarch(GameWorld w, Settler s) =>
        s is { Soldier: { } soldier, Disease: null, Embassy: null } && soldier.Unit != w.Defs.Military.LevyUnit && s.Health > 0.5;

    /// <summary>What a soldier is worth: how long they last against a faction's warrior and how fast they beat one, as a share of an even fight.</summary>
    public static double Worth(GameWorld w, Settler s)
    {
        var foe = PartyRules.Unit(w);
        var min = w.Defs.Military.MinDamage;
        var defense = w.StatsOf(s)?.Defense ?? 0;
        double Hit(double attack, double armour) => Math.Max(min, attack - armour);
        var ours = w.MaxHpOf(s) * s.Health / Hit(foe.Attack, defense) * Hit(w.AttackOf(s), foe.Defense);
        var even = foe.Hp / Hit(foe.Attack, foe.Defense) * Hit(foe.Attack, foe.Defense);
        return Math.Sqrt(ours / even) * w.Defs.Diplomacy.StrengthPerWarrior;
    }

    public static double Worth(GameWorld w, IEnumerable<Settler> people) => people.Sum(s => Worth(w, s));

    /// <summary>The town's share of the faction's people.</summary>
    public static double Share(Faction f, Town t) => f.Population <= 0 ? 1 : t.Population / f.Population;

    /// <summary>The share of the army that stands in the town: a town's by its people, but the whole army gathers to defend the capital.</summary>
    public static double Garrison(Faction f, Town t) => t.Capital ? 1 : Share(f, t);

    /// <summary>What the walls and so many days before them make of a garrison.</summary>
    public static double Walls(GameWorld w, Town t, int siegeDays) =>
        (t.Capital ? Settings(w).CapitalWalls : Settings(w).TownWalls) * Math.Pow(1 - Settings(w).SiegeWeakens, siegeDays);

    /// <summary>A town plundered not long ago keeps watch.</summary>
    public static bool KeepsWatch(GameWorld w, Town t) => t.WatchUntil >= w.Day;

    /// <summary>The garrison and the townsfolk under arms, behind the walls.</summary>
    private static double Defence(GameWorld w, Town t, double garrison, double people, int siegeDays) =>
        (garrison + people * Settings(w).TownMilitia) * Walls(w, t, siegeDays) * (KeepsWatch(w, t) ? 1 + Settings(w).TownWatch : 1);

    public static double Defence(GameWorld w, Faction f, Town t, int siegeDays) => Defence(w, t, f.Strength * Garrison(f, t), t.Population, siegeDays);

    /// <summary>The defence as far as the player knows it.</summary>
    public static Estimate KnownDefence(GameWorld w, Faction f, Town t, int siegeDays)
    {
        var known = FactionLore.Report(w, f);
        var people = known.Towns[f.Towns.IndexOf(t)];
        var garrison = Garrison(f, t);
        return new(Math.Round(Defence(w, t, known.Strength.Low * garrison, people.Low, siegeDays)), Math.Round(Defence(w, t, known.Strength.High * garrison, people.High, siegeDays)));
    }

    // ----- Allies -----

    public static int MenOf(GameWorld w, Faction ally) => (int)Math.Min(ally.Strength / w.Defs.Diplomacy.StrengthPerWarrior, Math.Round(ally.Strength * Settings(w).AllyShare / w.Defs.Diplomacy.StrengthPerWarrior));

    /// <summary>An ally goes against those it is on bad terms with, if it has warriors to spare and the odds are not hopeless.</summary>
    public static AllyRefusal Refuses(GameWorld w, Faction ally, Faction target, double others, double defence)
    {
        if (!ally.Alliance || ally.Stance != Stance.Peace) return AllyRefusal.NoAlliance;
        if (ally.AtWarWith is { } war && war != target.Id) return AllyRefusal.OtherWar;
        if (ally.AtWarWith != target.Id && ally.Relations.GetValueOrDefault(target.Id) > Settings(w).AllyBelow) return AllyRefusal.GoodTerms;
        if (MenOf(w, ally) is var men && men < 1) return AllyRefusal.NoWarriors;
        return others + men * w.Defs.Diplomacy.StrengthPerWarrior < defence * Settings(w).AllyDares ? AllyRefusal.Afraid : AllyRefusal.None;
    }

    // ----- Setting out -----

    public static double DaysAway(GameWorld w, Town t, int siegeDays) =>
        2 * WorldMapRules.DaysToPlayer(w, t) + siegeDays + Settings(w).StormDays + w.Defs.Diplomacy.Embassy.SpareDays;

    /// <summary>Why a campaign cannot set out now; None = it can.</summary>
    public static PlacementError Check(GameWorld w, Faction f, Town? town, IReadOnlyList<Settler> people, int siegeDays, CampaignAim aim)
    {
        if (f.Stance != Stance.War || town is null || people.Count < 1 || people.Distinct().Count() != people.Count || !people.All(s => MayMarch(w, s))
            || siegeDays < 0 || siegeDays > Settings(w).MaxSiegeDays || w.SettlerCount - people.Count < w.Defs.Diplomacy.Embassy.StayHome
            || aim == CampaignAim.Tribute && town.TributeUntil >= 0 || w.Diplomacy.Embassies.Any(e => e.Campaign && e.Faction == f.Id)) return PlacementError.NotAvailable;
        return EmbassyRules.Provisions(w, people, DaysAway(w, town, siegeDays)) is null ? PlacementError.NotEnoughResources : PlacementError.None;
    }

    /// <summary>Coins a taken town pays every season.</summary>
    public static int TownTribute(GameWorld w, Town t) => Math.Max(1, (int)Math.Round(t.Population * Settings(w).TributePerPerson));

    // ----- The end of a faction -----

    /// <summary>
    /// The capital is taken: the faction is no more. Its people on the roads go home or scatter, prisoners are
    /// free, its debts and wars end, its friends and foes remember who did it, and some of its folk ask for a new home.
    /// </summary>
    internal static void Fall(GameWorld w, Faction f, int homeless)
    {
        var d = w.Diplomacy;
        d.Factions.Remove(f);
        d.Fallen.Add(f);
        (f.FallenDay, f.Stance, f.StanceSince) = (w.Day, Stance.Peace, w.Day);
        // Those who live for mercy take no revenge.
        if (Avengers(w, f) > 0) f.RevengeDay = w.Day + Settings(w).RevengeDays;
        (f.Alliance, f.TradeAgreement, f.Protects, f.Loan, f.AtWarWith, f.TheftDay) = (false, false, false, null, null, 0);
        d.Requests.RemoveAll(r => r.Faction == f.Id || r.Against == f.Id);
        d.Offers.RemoveAll(o => o.Faction == f.Id);
        d.Journeys.RemoveAll(j => j.Faction == f.Id || j.Target == f.Id);
        foreach (var p in d.Parties.Where(p => p.Faction == f.Id || p.Target == f.Id))
        {
            (p.Phase, p.Path) = (PartyPhase.Returning, null);
            (p.Request, p.Offer) = (null, null);
        }
        foreach (var raid in w.Raids.Where(r => r.Faction == f.Id))
        {
            raid.Phase = Military.RaidPhase.Leaving;
            foreach (var e in raid.Members.Select(w.GetEnemy).OfType<Military.Enemy>()) e.Leaving = true;
        }
        foreach (var e in d.Embassies.Where(e => e.Faction == f.Id && !e.Campaign)) TurnBack(e);
        foreach (var other in d.Factions)
        {
            if (other.AtWarWith == f.Id) other.AtWarWith = null;
            var change = -Settings(w).FallReaction * other.Relations.GetValueOrDefault(f.Id) / 100;
            other.Relations.Remove(f.Id);
            if (Math.Abs(change) >= 0.5) FactionLore.Remember(w, other, change < 0 ? DeedKind.FriendFell : DeedKind.FoeFell, change, f.Id);
        }
        if (homeless > 0)
            d.Requests.Add(new DiplomaticRequest { Id = d.NextId++, Faction = f.Id, Kind = RequestKind.Refugees, Amount = homeless, Until = w.Day + w.Defs.Diplomacy.RequestDays });
        w.Log(LogEntry.Diplomacy, $"{f.Capital.Name} у ваших руках! Фракції «{DiplomacyRules.Name(w, f.Id)}» більше немає."
            + (homeless > 0 ? $" Її люди шукають нового дому: {homeless}." : ""), DiplomacyRules.RoadPlace(w, f.Id), major: true);
    }

    /// <summary>How many kinsmen of a fallen faction would come to avenge it.</summary>
    public static int Avengers(GameWorld w, Faction f) =>
        DiplomacyRules.Def(w, f).Merciful ? 0 : Math.Min(Settings(w).RevengeMax, (int)Math.Ceiling(f.Population * Settings(w).RevengeShare));

    /// <summary>The settlement feasts a victory; nobody does in a famine.</summary>
    public static bool Feasts(GameWorld w, double days) => !w.Famine && days < w.Diplomacy.FeastUntil;

    /// <summary>Whoever is on the way to a place, or in it, goes home.</summary>
    internal static void TurnBack(Embassy e)
    {
        if (e.Phase == EmbassyPhase.Gathering) e.Recalled = true;
        else if (e.Phase is EmbassyPhase.Going or EmbassyPhase.Staying or EmbassyPhase.Held)
        {
            if (e.Phase != EmbassyPhase.Going) e.End = e.Start; // the whole way home lies before them
            e.Phase = EmbassyPhase.TurningBack;
        }
    }
}
