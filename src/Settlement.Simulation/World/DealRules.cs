using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>
/// What single factions deal in besides gifts and treaties (factions stage Ф4): fairs, loans, protection,
/// orders, lessons, and the specialists friendly factions send. Shared by the commands, the systems and the
/// window. All numbers: diplomacy.json, "deals".
/// </summary>
public static class DealRules
{
    private static DealSettings Settings(GameWorld w) => w.Defs.Diplomacy.Deals;

    /// <summary>The deal an errand is about; null for gifts and treaties, which every faction takes.</summary>
    public static string? DealOf(EmbassyPurpose purpose) => purpose switch
    {
        EmbassyPurpose.Fair => DealKinds.Fair,
        EmbassyPurpose.Loan => DealKinds.Loan,
        EmbassyPurpose.Protection => DealKinds.Protection,
        EmbassyPurpose.Order => DealKinds.Order,
        EmbassyPurpose.Learn => DealKinds.Learn,
        EmbassyPurpose.Marriage => DealKinds.Marriage,
        EmbassyPurpose.Truce => DealKinds.Truce,
        EmbassyPurpose.Atone => DealKinds.Atone,
        EmbassyPurpose.Invite => Invitation,
        _ => null,
    };

    /// <summary>Not one of the faction's "deals": whoever has a specialist can be asked to send them.</summary>
    private const string Invitation = "invite";

    public static bool Offers(GameWorld w, Faction f, EmbassyPurpose purpose) =>
        purpose != EmbassyPurpose.Assault && (DealOf(purpose) is not { } deal ? DiplomacyRules.Def(w, f).Trades || purpose is EmbassyPurpose.Gift or EmbassyPurpose.Peace
        : deal == Invitation ? DiplomacyRules.Def(w, f).Specialist is not null : DiplomacyRules.Def(w, f).Deals.Contains(deal));

    /// <summary>The least attitude the faction deals at.</summary>
    public static double From(GameWorld w, EmbassyPurpose purpose)
    {
        var s = Settings(w);
        return purpose switch
        {
            EmbassyPurpose.Fair => s.FairFrom,
            EmbassyPurpose.Loan => s.LoanFrom,
            EmbassyPurpose.Protection => s.ProtectionFrom,
            EmbassyPurpose.Order => s.OrderFrom,
            EmbassyPurpose.Learn => s.LearnFrom,
            EmbassyPurpose.Marriage => s.MarriageFrom,
            EmbassyPurpose.Truce => s.TruceFrom,
            EmbassyPurpose.Atone => w.Defs.Diplomacy.Fame.AtoneFrom,
            EmbassyPurpose.Invite => s.InviteFrom,
            _ => DiplomacyRules.MinAttitude,
        };
    }

    public static bool Agrees(GameWorld w, Faction f, EmbassyPurpose purpose, double bonus) =>
        f.Stance == Stance.Peace && Offers(w, f, purpose) && f.Attitude + bonus + FameRules.TreatyBonus(w, f) >= From(w, purpose) && Free(w, f, purpose, w.Day);

    /// <summary>Whether nothing stands in the way of the deal but the attitude, on the day the embassy arrives.</summary>
    public static bool Free(GameWorld w, Faction f, EmbassyPurpose purpose, long day) => purpose switch
    {
        EmbassyPurpose.Fair => day >= NextFair(w, f),
        EmbassyPurpose.Loan => f.Loan is null,
        EmbassyPurpose.Protection => Protector(w) is null,
        EmbassyPurpose.Learn => !w.Settlers.Any(s => s.Herbalist),
        EmbassyPurpose.Marriage => f.Kin is null,
        EmbassyPurpose.Truce => day > f.TruceUntil,
        EmbassyPurpose.Atone => FameRules.Sin(w) is not null,
        EmbassyPurpose.Invite => !GuestUnderway(w, f),
        _ => true,
    };

    public static long NextFair(GameWorld w, Faction f) => f.LastFairDay + Settings(w).FairEveryDays;

    /// <summary>Coins the embassy has to bring.</summary>
    public static int Price(GameWorld w, EmbassyPurpose purpose, string? product, int wanted) => purpose switch
    {
        EmbassyPurpose.Protection => Settings(w).ProtectionPay,
        EmbassyPurpose.Learn => Settings(w).LearnPrice,
        EmbassyPurpose.Marriage => Settings(w).MarriagePrice,
        EmbassyPurpose.Truce => Settings(w).TrucePrice,
        EmbassyPurpose.Atone => w.Defs.Diplomacy.Fame.AtonePrice,
        EmbassyPurpose.Invite => Settings(w).InvitePrice,
        EmbassyPurpose.Order when product is not null && w.Defs.HasResource(product) => (int)Math.Ceiling(OrderPrice(w, product) * wanted - 1e-9),
        _ => 0,
    };

    /// <summary>Coins for one thing made to order.</summary>
    public static double OrderPrice(GameWorld w, string product) => w.Defs.Resource(product).Price * Settings(w).OrderPrice;

    /// <summary>Coins for one unit sold at the fair; a good speaker gets a tenth more, a poor one a tenth less.</summary>
    public static double FairPrice(GameWorld w, Faction f, string resource, double tact) =>
        w.Defs.Resource(resource).Price * Settings(w).FairPrice * (DiplomacyRules.Def(w, f).Wants.Contains(resource) ? Settings(w).FairWanted : 1) * (0.9 + 0.2 * tact);

    /// <summary>What a loan of so many coins has to be paid back with.</summary>
    public static double Debt(GameWorld w, int coins) => Math.Ceiling(coins * (1 + Settings(w).LoanInterest) - 1e-9);

    /// <summary>Whether the cargo and the wish fit the errand (a deal of this faction).</summary>
    internal static bool Fits(GameWorld w, Faction f, EmbassyPurpose purpose, int people, string? resource, int amount, string? product, int wanted)
    {
        var s = Settings(w);
        if (!Offers(w, f, purpose) || !Free(w, f, purpose, w.Day + WorldMapRules.DaysToPlayer(w, f.Capital))) return false;
        switch (purpose)
        {
            case EmbassyPurpose.Fair:
                return resource is not null && resource != w.Defs.Trade.Currency && w.Defs.HasResource(resource) && w.Defs.Resource(resource).Price > 0
                       && amount >= 1 && amount <= s.FairCargo * people;
            case EmbassyPurpose.Loan:
                return amount == 0 && wanted >= 1 && wanted <= s.LoanMax;
            case EmbassyPurpose.Order when product is null || !DiplomacyRules.Def(w, f).Crafts.Contains(product) || wanted < 1 || wanted > s.OrderMax:
                return false;
            default:
                return resource == w.Defs.Trade.Currency && amount == Price(w, purpose, product, wanted);
        }
    }

    // ----- Loan -----

    /// <summary>Days the debt is past due; 0 or less = in time.</summary>
    public static long Overdue(GameWorld w, Faction f) => f.Loan is { } loan ? w.Day - loan.Due : 0;

    public static int Owed(Faction f) => f.Loan is { } loan ? (int)Math.Ceiling(loan.Owed - 1e-9) : 0;

    /// <summary>Whether its caravans stay away because of an unpaid debt.</summary>
    public static bool KeepsCaravans(GameWorld w, Faction f) => f.Loan is not null && Overdue(w, f) >= Settings(w).NoCaravansAfter;

    // ----- Protection -----

    public static Faction? Protector(GameWorld w) => w.Diplomacy.Factions.FirstOrDefault(f => f.Protects);

    internal static void StartProtection(GameWorld w, Faction f)
    {
        var s = Settings(w);
        f.Protects = true;
        f.NextProtectionPay = w.Day + s.ProtectionEveryDays;
        w.Diplomacy.Requests.RemoveAll(r => r.Faction == f.Id && r.Kind == RequestKind.Tribute);
        FactionLore.Remember(w, f, DeedKind.Protection, 0);
        foreach (var foe in w.Diplomacy.Factions.Where(o => o != f && o.Relations.GetValueOrDefault(f.Id) <= s.ProtectorEnemyBelow))
            FactionLore.Remember(w, foe, DeedKind.ProtectedByFoe, s.ProtectorEnemyAttitude, f.Id);
        w.Log(Threats.LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} бере поселення під захист: {s.ProtectionPay} монет кожні {s.ProtectionEveryDays} дн.", major: true);
    }

    /// <summary>Coins demanded as tribute: more from a bigger settlement.</summary>
    public static int Tribute(GameWorld w) => (int)Math.Round(Settings(w).TributeCoins + Settings(w).TributePerSettler * w.SettlerCount);

    // ----- The horde (Ф5) -----

    /// <summary>What the horde demands of the harvest: more from a bigger settlement.</summary>
    public static int HordeDemand(GameWorld w) => (int)Math.Round(Settings(w).HordeBase + Settings(w).HordePerSettler * (w.SettlerCount + w.AwayCount));

    /// <summary>What a tribute can be paid with: what was asked for, or (the horde haggles) other goods worth somewhat more.</summary>
    public static List<(string Resource, int Amount)> TributeChoices(GameWorld w, DiplomaticRequest r)
    {
        var list = new List<(string, int)> { (r.Resource!, r.Amount) };
        if (w.Diplomacy.Get(r.Faction) is not { } f || !DiplomacyRules.Def(w, f).Horde) return list;
        double Price(string id) => id == w.Defs.Trade.Currency ? 1 : w.Defs.Resource(id).Price;
        var worth = r.Amount * Price(r.Resource!) * Settings(w).HordeSubstitute;
        foreach (var id in Settings(w).HordeAccepts.Where(id => id != r.Resource)) list.Add((id, Math.Max(1, (int)Math.Ceiling(worth / Price(id) - 1e-9))));
        return list;
    }

    /// <summary>A tribute paid: the horde leaves the settlement in peace for a year, and stands by it.</summary>
    internal static void PayTribute(GameWorld w, Faction f)
    {
        FactionLore.Remember(w, f, DeedKind.TributePaid, Settings(w).TributePaidAttitude);
        if (!DiplomacyRules.Def(w, f).Horde) return;
        f.TributeUntil = w.Day + w.Defs.Calendar.DaysPerYear;
        w.Log(Threats.LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} задоволена: рік не нападатиме й прийде на поміч, якщо нападуть інші.", major: true);
    }

    /// <summary>A tribute refused, or not answered in time: resented, and the horde comes for it.</summary>
    internal static void RefuseTribute(GameWorld w, Faction f)
    {
        var s = Settings(w);
        FactionLore.Remember(w, f, DeedKind.TributeRefused, s.TributeRefusedAttitude);
        if (!DiplomacyRules.Def(w, f).Horde || !w.ThreatsEnabled || f.Stance == Stance.War) return;
        var count = Math.Min((int)Math.Round((s.HordeBand + w.SettlerCount / Math.Max(1, s.HordeBandPerSettlers)) * w.Difficulty.RaidSize, MidpointRounding.AwayFromZero), (int)(f.Strength / w.Defs.Diplomacy.StrengthPerWarrior));
        if (count < 1) return;
        var from = WorldMapRules.NearestToPlayer(w, f);
        var journey = new Journey
        {
            Faction = f.Id, Kind = PartyKind.Band, Count = count, From = from.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
            StartDay = w.Day, ArrivesDay = w.Day + WorldMapRules.DaysToPlayer(w, from),
        };
        w.Diplomacy.Journeys.Add(journey);
        w.Log(Threats.LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} іде забрати своє силою: воїнів {count}, днів дороги: {journey.ArrivesDay - w.Day}.",
            DiplomacyRules.RoadPlace(w, f.Id), bad: true, major: true);
    }

    // ----- The brotherhood (Ф5) -----

    /// <summary>Whether the brotherhood goes stealing and raiding: strong enough, not paid off, no friend.</summary>
    public static bool Prowls(GameWorld w, Faction f) => w.Day > f.TruceUntil && f.Attitude < Settings(w).GuestFrom && !Beaten(w, f);

    public static bool Beaten(GameWorld w, Faction f) => f.Strength < DiplomacyRules.PeacetimeStrength(w, f) * Settings(w).BrigandsBeaten;

    // ----- Kin (Ф5) -----

    /// <summary>Lives under one roof with its wife or husband.</summary>
    public static bool HomeTogether(GameWorld w, Settler s) =>
        s is { Spouse: { } id, Home: { } home } && (w.GetSettler(new SettlerId(id)) ?? w.GetAway(new SettlerId(id)))?.Home == home;

    /// <summary>Has a living wife or husband.</summary>
    public static bool Married(GameWorld w, Settler s) => s.Spouse is { } id && (w.GetSettler(new SettlerId(id)) ?? w.GetAway(new SettlerId(id))) is not null;

    // ----- Guests -----

    public static bool GuestUnderway(GameWorld w, Faction f) =>
        w.Diplomacy.Parties.Any(p => p.Faction == f.Id && p.Kind == PartyKind.Guest) || w.Diplomacy.Journeys.Any(j => j.Faction == f.Id && j.Kind == PartyKind.Guest);

    internal static void SendGuest(GameWorld w, Faction f)
    {
        f.LastGuestDay = w.Day;
        w.Diplomacy.Journeys.Add(new Journey
        {
            Faction = f.Id, Kind = PartyKind.Guest, Count = 1, From = f.Capital.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
            StartDay = w.Day, ArrivesDay = w.Day + WorldMapRules.DaysToPlayer(w, f.Capital),
        });
    }

    /// <summary>The craft a settler learnt from a guest: a share of what the guest itself is worth (1 = none).</summary>
    public static double CraftFactor(GameWorld w, Settler s, BuildingId? at)
    {
        if (s.Craft is null || CraftOf(w, s) is not { } craft) return 1;
        var speed = 1.0;
        if (at is not { } id) speed = craft.Work.GetValueOrDefault("construction", 1);
        else if (w.GetBuilding(id) is { } b)
        {
            var def = w.Defs.Building(b.DefId);
            speed = craft.Work.TryGetValue(def.Id, out var own) ? own : craft.Work.GetValueOrDefault(def.Category, 1);
        }
        return 1 + (speed - 1) * Settings(w).CraftShare;
    }

    public static double CraftAttack(GameWorld w, Settler s) => s.Craft is not null && CraftOf(w, s) is { } craft ? 1 + (craft.SoldierAttack - 1) * Settings(w).CraftShare : 1;

    public static SpecialistDef? CraftOf(GameWorld w, Settler s) => w.Defs.Factions.FirstOrDefault(f => f.Id == s.Craft)?.Specialist;

    /// <summary>
    /// A guest fed every day says thank you: teaches one of the people its craft, those who can use it first,
    /// or leaves a present. Returns what is told about it.
    /// </summary>
    internal static string Thanks(GameWorld w, Party p, SpecialistDef guest)
    {
        var s = Settings(w);
        var rng = new Core.Randomness.DeterministicRng(w.Seed ^ ((ulong)(p.Id + 1) * 0x9E6C63D0876A9A47UL) ^ ((ulong)w.Day << 20) ^ 0x7A4Bul);
        var (teaches, pick) = (rng.NextDouble() < s.GuestTeaches || guest.Gift.Count == 0, rng.NextDouble());
        var crafty = guest.Work.Count > 0 || guest.SoldierAttack > 1;
        if (teaches && (crafty || guest.Herbalist && !w.Settlers.Any(x => x.Herbalist)))
        {
            bool Useful(Settler x) => crafty && (guest.SoldierAttack > 1 && x.IsSoldier
                || x.Workplace is { } at && w.GetBuilding(at) is { } b && (guest.Work.ContainsKey(b.DefId) || guest.Work.ContainsKey(w.Defs.Building(b.DefId).Category)));
            var pupils = w.Settlers.Where(x => !FamilyRules.IsChild(w, x) && (!crafty || x.Craft is null)).ToList();
            if (pupils.Where(Useful).ToList() is { Count: > 0 } useful) pupils = useful;
            if (pupils.Count > 0)
            {
                var pupil = pupils[Math.Min(pupils.Count - 1, (int)(pick * pupils.Count))];
                if (crafty) pupil.Craft = p.Faction;
                else pupil.Herbalist = true;
                return $"навчає свого ремесла: {pupil.Name}";
            }
        }
        var left = new List<string>();
        foreach (var (resource, n) in guest.Gift.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            left.Add($"{w.Defs.Resource(resource).Name} {n}");
            if (w.AddToStorages(resource, n, p.Position) is > 0 and var lost) w.LogLost(resource, lost, p.Position);
        }
        return left.Count == 0 ? "" : $"лишає подарунок: {string.Join(", ", left)}";
    }


    /// <summary>What the specialists staying in the settlement now are good at.</summary>
    public static IEnumerable<SpecialistDef> Guests(GameWorld w) =>
        w.Diplomacy.Parties.Where(p => p is { Kind: PartyKind.Guest, Phase: PartyPhase.Staying })
            .Select(p => w.Defs.Factions.FirstOrDefault(f => f.Id == p.Faction)?.Specialist).OfType<SpecialistDef>();

    /// <summary>How much faster people work at the building thanks to guests.</summary>
    public static double WorkFactor(GameWorld w, BuildingId? at)
    {
        if (w.Diplomacy.Parties.Count == 0 || at is not { } id || w.GetBuilding(id) is not { } b) return 1;
        var def = w.Defs.Building(b.DefId);
        return Guests(w).Aggregate(1.0, (x, g) => x * (g.Work.TryGetValue(def.Id, out var own) ? own : g.Work.GetValueOrDefault(def.Category, 1)));
    }

    public static double ConstructionFactor(GameWorld w) => Guests(w).Aggregate(1.0, (x, g) => x * g.Work.GetValueOrDefault("construction", 1));

    public static double SoldierAttack(GameWorld w) => Guests(w).Aggregate(1.0, (x, g) => x * g.SoldierAttack);

    /// <summary>Whether somebody in the settlement knows the herbs: one of its own people at home, or a guest.</summary>
    public static bool HasHerbalist(GameWorld w) => w.Settlers.Any(s => s.Herbalist) || Guests(w).Any(g => g.Herbalist);

    /// <summary>Where a guest is to be found today: at one of the places of its trade, another each day; null = nowhere special.</summary>
    internal static Vec2? PlaceOf(GameWorld w, Party p)
    {
        if (w.Defs.Factions.FirstOrDefault(f => f.Id == p.Faction)?.Specialist is not { } guest) return null;
        var region = w.Nav.RegionOf(p.Position);
        bool Trade(Building b)
        {
            var def = w.Defs.Building(b.DefId);
            if (w.GetState(b.Id)!.ActiveSite is not null && guest.Work.ContainsKey("construction")) return true;
            return w.IsComplete(b.Id) && (guest.Work.ContainsKey(def.Id) || guest.Work.ContainsKey(def.Category)
                || guest.Herbalist && def.Healing is not null || guest.SoldierAttack > 1 && def.Barracks is not null);
        }
        var places = w.Buildings.Where(Trade).Select(b => w.AccessPoint(b.Id)).OfType<Vec2>().Where(a => region >= 0 && w.Nav.RegionOf(a) == region).ToList();
        return places.Count == 0 ? null : places[(int)((w.Day + p.Id) % places.Count)];
    }
}
