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
        _ => null,
    };

    public static bool Offers(GameWorld w, Faction f, EmbassyPurpose purpose) =>
        DealOf(purpose) is not { } deal || DiplomacyRules.Def(w, f).Deals.Contains(deal);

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
            _ => DiplomacyRules.MinAttitude,
        };
    }

    public static bool Agrees(GameWorld w, Faction f, EmbassyPurpose purpose, double bonus) =>
        f.Stance == Stance.Peace && Offers(w, f, purpose) && f.Attitude + bonus >= From(w, purpose) && Free(w, f, purpose, w.Day);

    /// <summary>Whether nothing stands in the way of the deal but the attitude, on the day the embassy arrives.</summary>
    public static bool Free(GameWorld w, Faction f, EmbassyPurpose purpose, long day) => purpose switch
    {
        EmbassyPurpose.Fair => day >= NextFair(w, f),
        EmbassyPurpose.Loan => f.Loan is null,
        EmbassyPurpose.Protection => Protector(w) is null,
        EmbassyPurpose.Learn => !w.Settlers.Any(s => s.Herbalist),
        _ => true,
    };

    public static long NextFair(GameWorld w, Faction f) => f.LastFairDay + Settings(w).FairEveryDays;

    /// <summary>Coins the embassy has to bring.</summary>
    public static int Price(GameWorld w, EmbassyPurpose purpose, string? product, int wanted) => purpose switch
    {
        EmbassyPurpose.Protection => Settings(w).ProtectionPay,
        EmbassyPurpose.Learn => Settings(w).LearnPrice,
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

    // ----- Guests -----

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
