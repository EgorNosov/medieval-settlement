using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>
/// Rules of the player's embassies (factions stage Ф3), shared by the commands, the system and the window:
/// who may go, what they need, how well they speak and what a faction answers. All numbers: diplomacy.json, "embassy".
/// </summary>
public static class EmbassyRules
{
    private static EmbassySettings Settings(GameWorld w) => w.Defs.Diplomacy.Embassy;

    /// <summary>A settler's gift of speech, 0..1: born with it (it follows from the seed and the id), and grown with every journey.</summary>
    public static double Eloquence(GameWorld w, Settler s) => Math.Min(1,
        new DeterministicRng(w.Seed ^ ((ulong)s.Id.Value * 0xD6E8FEB86659FD93UL) ^ 0xE10Cul).NextDouble() + Practice(w, s));

    public static double Practice(GameWorld w, Settler s) => Math.Min(Settings(w).MaxPractice, s.Journeys * Settings(w).PracticePerJourney);

    /// <summary>How well a settler would speak for the settlement, 0..1: half the gift, half the mood.</summary>
    public static double Tact(GameWorld w, Settler s) => (Eloquence(w, s) + Math.Clamp(s.Mood, 0, 1)) / 2;

    /// <summary>The best speaker speaks for all.</summary>
    public static double Tact(GameWorld w, IEnumerable<Settler> people) => people.Select(s => Tact(w, s)).DefaultIfEmpty(0).Max();

    /// <summary>What a gift brings, times its usual effect.</summary>
    public static double GiftFactor(GameWorld w, double tact) => Settings(w).TactLow + (Settings(w).TactHigh - Settings(w).TactLow) * tact;

    /// <summary>By how much a good speaker lowers (a poor one raises) the attitude needed for a treaty.</summary>
    public static double TreatyBonus(GameWorld w, double tact) => (tact * 2 - 1) * Settings(w).TactAttitude;

    /// <summary>Coins a peace costs with this speaker: a good one haggles.</summary>
    public static int PeacePrice(GameWorld w, Faction f, double tact) =>
        (int)Math.Ceiling(DiplomacyRules.PeaceTribute(w, f) * (1 - Math.Max(0, tact * 2 - 1) * Settings(w).Haggle));

    /// <summary>Well, at home, no soldier and not chosen for another embassy.</summary>
    public static bool MayGo(GameWorld w, Settler s) => FamilyRules.CanLeave(w, s) && s is { IsSoldier: false, Disease: null, Wound: null, Embassy: null } && s.Health > 0.5;

    /// <summary>Days away from home: both ways, the stay and some to spare.</summary>
    public static double DaysAway(GameWorld w, Faction f, EmbassyPurpose purpose = EmbassyPurpose.Gift) =>
        2 * WorldMapRules.DaysToPlayer(w, f.Capital) + StayDays(w, purpose) + Settings(w).SpareDays;

    /// <summary>Days in the capital: things to order take time to make, and herbs time to learn.</summary>
    public static double StayDays(GameWorld w, EmbassyPurpose purpose) => purpose switch
    {
        EmbassyPurpose.Order => w.Defs.Diplomacy.Deals.OrderDays,
        EmbassyPurpose.Learn => w.Defs.Diplomacy.Deals.LearnDays,
        _ => Settings(w).StayDays,
    };

    /// <summary>Food for the journey, the most filling first; null when the stores have too little.</summary>
    public static List<(string Resource, int Amount)>? Provisions(GameWorld w, IReadOnlyCollection<Settler> people, double days)
    {
        var need = w.Defs.NeedSettings.FoodNeed;
        return Food(w, days * w.Defs.Needs[w.Defs.NeedIndex(need)].DecayPerDay * people.Sum(s => w.NeedFactor(s, need)));
    }

    /// <summary>Food worth so much of the need, the most filling first; null when the stores have too little.</summary>
    internal static List<(string Resource, int Amount)>? Food(GameWorld w, double left)
    {
        var need = w.Defs.NeedSettings.FoodNeed;
        var list = new List<(string, int)>();
        foreach (var r in w.Defs.Resources.Where(r => r.Needs.ContainsKey(need)).OrderByDescending(r => r.Needs[need]).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            if (left <= 1e-9) break;
            var n = Math.Min(w.Storages().Sum(x => x.Storage.Available(r.Id)), (int)Math.Ceiling(left / r.Needs[need] - 1e-9));
            if (n <= 0) continue;
            list.Add((r.Id, n));
            left -= n * r.Needs[need];
        }
        return left <= 1e-9 ? list : null;
    }

    /// <summary>Whether the attitude (with the treaties there are, and the player's fame) allow a treaty, with so much on top for a good speaker.</summary>
    public static bool Agrees(GameWorld w, Faction f, Treaty treaty, double bonus) => f.Stance == Stance.Peace && treaty switch
    {
        Treaty.TradeAgreement => !f.TradeAgreement && f.Attitude + bonus + FameRules.TreatyBonus(w, f) >= w.Defs.Diplomacy.TradeAgreementFrom,
        _ => f.TradeAgreement && !f.Alliance && f.Attitude + bonus + FameRules.TreatyBonus(w, f) >= w.Defs.Diplomacy.AllianceFrom,
    };

    /// <summary>Hands over a gift; returns by how much the attitude grew.</summary>
    internal static double Give(GameWorld w, Faction f, string resource, int amount, double factor)
    {
        var before = f.Attitude;
        FactionLore.Remember(w, f, DeedKind.Gift, DiplomacyRules.GiftAttitude(w, f, resource, amount) * factor, resource, amount);
        f.Wealth += DiplomacyRules.Value(w, f, resource, amount);
        return f.Attitude - before;
    }

    internal static void Sign(GameWorld w, Faction f, Treaty treaty)
    {
        if (treaty == Treaty.TradeAgreement) f.TradeAgreement = true;
        else f.Alliance = true;
        FactionLore.Remember(w, f, treaty == Treaty.TradeAgreement ? DeedKind.TradeAgreement : DeedKind.Alliance, 0);
        w.Diplomacy.Offers.RemoveAll(o => o.Faction == f.Id && o.Kind == (treaty == Treaty.TradeAgreement ? OfferKind.TradeAgreement : OfferKind.Alliance));
        w.Log(Threats.LogEntry.Diplomacy, treaty == Treaty.TradeAgreement
            ? $"Укладено торговий договір: {DiplomacyRules.Name(w, f.Id)}."
            : $"Укладено союз: {DiplomacyRules.Name(w, f.Id)}.", major: true);
    }

    /// <summary>A faction's warriors let those pass who go to their lord to ask for peace: a village under attack can still end the war.</summary>
    public static bool LetsPass(GameWorld w, Military.Enemy enemy, Settler s) =>
        s.Embassy is { } id && w.Diplomacy.Embassies.FirstOrDefault(e => e.Id == id) is { Purpose: EmbassyPurpose.Peace } embassy
        && w.Raids.FirstOrDefault(r => r.Id == enemy.Raid)?.Faction == embassy.Faction;

    /// <summary>The settlers of an embassy, wherever they are.</summary>
    public static List<Settler> People(GameWorld w, Embassy e) =>
        e.People.Select(id => w.GetAway(new SettlerId(id)) ?? w.GetSettler(new SettlerId(id))).OfType<Settler>().ToList();

    /// <summary>How far from home they are, 0..1 of the way to the capital, at a time in game days.</summary>
    public static double Reached(Embassy e, double days)
    {
        var t = Math.Clamp((days - e.Start) / Math.Max(1e-9, e.End - e.Start), 0, 1);
        return e.Phase switch
        {
            EmbassyPhase.Gathering => 0,
            EmbassyPhase.Going or EmbassyPhase.TurningBack => t,
            EmbassyPhase.Returning => 1 - t,
            _ => 1,
        };
    }

    /// <summary>Coins to set the people of a held embassy free.</summary>
    public static int Ransom(GameWorld w, Embassy e) => e.People.Count * Settings(w).RansomPerPerson;

    /// <summary>War with people in the enemy's hands: they are held until a peace or a ransom, what they had is gone.</summary>
    internal static void Seize(GameWorld w, Embassy e, Faction f)
    {
        e.Phase = EmbassyPhase.Held;
        e.End = e.Start; // the whole way home lies before them
        (e.Resource, e.Amount, e.Weapons) = (null, 0, 0);
        (e.Product, e.Unsold, e.Learner, e.Betrothed) = (null, 0, null, null);
        w.Log(Threats.LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} тримає ваше посольство в полоні! Викуп — {Ransom(w, e)} монет.", bad: true, major: true);
    }

    /// <summary>Why an embassy cannot set out now; None = it can.</summary>
    public static PlacementError Check(GameWorld w, Faction f, EmbassyPurpose purpose, IReadOnlyList<Settler> people, string? resource, int amount, bool armed, string? product = null, int wanted = 0)
    {
        var s = Settings(w);
        if (people.Count < 1 || people.Count > s.MaxPeople || people.Distinct().Count() != people.Count || !people.All(p => MayGo(w, p))
            || w.SettlerCount - people.Count < s.StayHome || w.Diplomacy.Embassies.Any(e => e.Faction == f.Id && !e.Campaign && e.Phase != EmbassyPhase.Held))
            return PlacementError.NotAvailable;
        if (purpose == EmbassyPurpose.Assault) return PlacementError.NotAvailable; // see CampaignRules
        // Peace is all one can speak of in a war, and only then.
        if ((f.Stance == Stance.War) != (purpose == EmbassyPurpose.Peace)) return PlacementError.NotAvailable;
        if (purpose == EmbassyPurpose.TradeAgreement && f.TradeAgreement || purpose == EmbassyPurpose.Alliance && (f.Alliance || !f.TradeAgreement)) return PlacementError.NotAvailable;
        if (!DealRules.Offers(w, f, purpose) || purpose == EmbassyPurpose.Marriage && people.All(p => !FamilyRules.MayMarry(w, p))) return PlacementError.NotAvailable;
        if (DealRules.DealOf(purpose) is not null)
        {
            if (!DealRules.Fits(w, f, purpose, people.Count, resource, amount, product, wanted)) return PlacementError.NotAvailable;
        }
        else if (amount < 0 || amount > s.MaxCargo && purpose != EmbassyPurpose.Peace || purpose == EmbassyPurpose.Gift && amount == 0
            || amount > 0 && (resource is null || !w.Defs.HasResource(resource)) || purpose == EmbassyPurpose.Peace && resource != w.Defs.Trade.Currency)
            return PlacementError.NotAvailable;
        // Cargo, weapons and food together: the same loaf cannot be both a gift and a supper.
        if (Provisions(w, people, DaysAway(w, f, purpose)) is not { } food) return PlacementError.NotEnoughResources;
        var load = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (r, n) in food) load[r] = n;
        if (amount > 0) load[resource!] = load.GetValueOrDefault(resource!) + amount;
        if (armed) load[s.Weapon] = load.GetValueOrDefault(s.Weapon) + people.Count;
        return load.All(kv => DiplomacyRules.HasGoods(w, kv.Key, kv.Value)) ? PlacementError.None : PlacementError.NotEnoughResources;
    }
}
