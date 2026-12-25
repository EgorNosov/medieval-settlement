using Settlement.Core.Defs;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Diplomacy;

namespace Settlement.Simulation.World;

/// <summary>
/// Rules of diplomacy shared by the diplomacy commands and systems (GDD §9). All numbers come from
/// diplomacy.json; these functions only apply them to the state.
/// </summary>
public static class DiplomacyRules
{
    public const double MinAttitude = -100, MaxAttitude = 100;

    public static FactionDef Def(GameWorld w, Faction f) => w.Defs.Factions.First(d => d.Id == f.Id);
    public static string Name(GameWorld w, string faction) => w.Defs.Factions.FirstOrDefault(d => d.Id == faction)?.Name ?? faction;

    /// <summary>The attitude the faction drifts back to: its own temper, warmer while its kin lives in the settlement.</summary>
    public static double Temper(GameWorld w, Faction f) => Def(w, f).BaseAttitude + (f.Kin is null ? 0 : w.Defs.Diplomacy.Deals.KinAttitude);

    public static void ChangeAttitude(Faction f, double delta) =>
        f.Attitude = Math.Clamp(f.Attitude + delta, MinAttitude, MaxAttitude);

    /// <summary>Strength the faction keeps in peacetime.</summary>
    public static double PeacetimeStrength(GameWorld w, Faction f) => f.Population * Def(w, f).MilitaryShare;

    /// <summary>How full the treasury is against the starting one: scales the army it keeps and the goods it sends.</summary>
    public static double WealthFactor(GameWorld w, Faction f)
    {
        var d = w.Defs.Diplomacy;
        var start = Def(w, f).Wealth;
        return start <= 0 ? 1 : Math.Clamp(f.Wealth / start, d.PoorFactor, d.RichFactor);
    }

    // ----- Weighing strength (factions stage Ф1) -----

    /// <summary>Factions that stand by this one against <paramref name="against"/> (null = the player): good friends, free of wars, who are not friends of the other side too.</summary>
    public static IEnumerable<Faction> Friends(GameWorld w, Faction f, Faction? against)
    {
        var from = w.Defs.Diplomacy.PactFrom;
        return w.Diplomacy.Factions.Where(o => o != f && o != against && o.AtWarWith is null
            && f.Relations.GetValueOrDefault(o.Id) >= from
            && (against is null ? !o.Alliance && !o.Protects : o.Relations.GetValueOrDefault(against.Id) < from));
    }

    /// <summary>The faction's strength together with what its friends would bring; the player stands by an ally with all they have.</summary>
    public static double Power(GameWorld w, Faction f, Faction? against) =>
        f.Strength + Friends(w, f, against).Sum(o => o.Strength) * w.Defs.Diplomacy.PactShare
        + (against is not null && f.Alliance ? PlayerOwnPower(w) : 0);

    private static double PlayerOwnPower(GameWorld w)
    {
        var d = w.Defs.Diplomacy;
        return w.Settlers.Where(s => !FamilyRules.IsChild(w, s)).Sum(s => s.IsSoldier ? d.StrengthPerWarrior : d.StrengthPerSettler);
    }

    /// <summary>The settlement's own power and its allies'.</summary>
    public static double PlayerPower(GameWorld w, Faction? against = null) =>
        PlayerOwnPower(w) + w.Diplomacy.Factions.Where(o => o != against && o.Stance == Stance.Peace && (o.Alliance || o.Protects)).Sum(o => o.Strength) * w.Defs.Diplomacy.PactShare;

    /// <summary>Whether power <paramref name="own"/> is enough for this faction to start a war against <paramref name="theirs"/>: the bolder, the less it needs.</summary>
    public static bool Dares(GameWorld w, Faction f, double own, double theirs)
    {
        var d = w.Defs.Diplomacy;
        return own >= theirs * (d.CautiousRatio + (d.BoldRatio - d.CautiousRatio) * Def(w, f).Aggression);
    }

    /// <summary>Whether the faction is sure enough of itself to attack another one, or the player (null).</summary>
    public static bool DaresToAttack(GameWorld w, Faction f, Faction? enemy) =>
        Dares(w, f, Power(w, f, enemy), enemy is null ? PlayerPower(w, f) * FameRules.Fear(w, f) : Power(w, enemy, f));

    /// <summary>
    /// Counts the blow of warriors who reached an enemy town (the one nearest to their own capital):
    /// strength and people lost, part of the treasury carried off. Returns the strength taken and the town.
    /// </summary>
    public static (double Loss, Town Town) Strike(GameWorld w, Faction attacker, Faction target, int warriors)
    {
        var d = w.Defs.Diplomacy;
        var town = WorldMapRules.NearestTown(target, attacker.Capital.Position);
        var loss = warriors * d.CampAttackPerWarrior;
        target.Strength = Math.Max(0, target.Strength - loss);
        town.Population *= 1 - Math.Min(1, warriors * d.TownLossPerWarrior);
        var plunder = target.Wealth * Math.Min(1, warriors * d.PlunderPerWarrior);
        target.Wealth -= plunder;
        attacker.Wealth += plunder;
        return (loss, town);
    }

    /// <summary>Coins asked for peace: more for a strong enemy.</summary>
    public static int PeaceTribute(GameWorld w, Faction f) =>
        (int)Math.Ceiling(f.Strength * w.Defs.Diplomacy.PeaceTributePerStrength);

    /// <summary>Value of goods in coins (coins count one each); goods the faction wants count double.</summary>
    public static double Value(GameWorld w, Faction f, string resource, int amount)
    {
        var price = resource == w.Defs.Trade.Currency ? 1 : w.Defs.Resource(resource).Price;
        return price * amount * (Def(w, f).Wants.Contains(resource) ? 2 : 1);
    }

    /// <summary>Attitude a gift would bring.</summary>
    public static double GiftAttitude(GameWorld w, Faction f, string resource, int amount) =>
        Math.Min(w.Defs.Diplomacy.MaxGiftAttitude, Value(w, f, resource, amount) / w.Defs.Diplomacy.GiftValuePerPoint);

    /// <summary>Markup of a faction's merchants: lower with a trade agreement, higher for a settlement of ill fame.</summary>
    public static double Markup(GameWorld w, string? faction)
    {
        var markup = w.Defs.Trade.Markup;
        if (faction is not null && w.Diplomacy.Get(faction) is { TradeAgreement: true })
            markup = 1 + (markup - 1) * (1 - w.Defs.Diplomacy.TradeAgreementDiscount);
        return markup * FameRules.PriceFactor(w, faction is null ? null : w.Diplomacy.Get(faction));
    }

    /// <summary>Puts the player and the faction at war; drops treaties and the faction's requests and offers.</summary>
    public static void DeclareWar(GameWorld w, Faction f, bool byPlayer)
    {
        var d = w.Defs.Diplomacy;
        f.Stance = Stance.War;
        f.StanceSince = w.Day;
        if (byPlayer && (f.TradeAgreement || f.Alliance)) FameRules.Tell(w, TaleKind.TreatyBroken, f);
        f.TradeAgreement = false;
        f.Alliance = false;
        f.Protects = false;
        FactionLore.Remember(w, f, byPlayer ? DeedKind.WarByPlayer : DeedKind.WarByFaction, d.WarAttitude - f.Attitude);
        f.LastWarRaidDay = -1;
        w.Diplomacy.Requests.RemoveAll(r => r.Faction == f.Id);
        w.Diplomacy.Offers.RemoveAll(o => o.Faction == f.Id);
        w.Diplomacy.Journeys.RemoveAll(j => j.Faction == f.Id && j.Kind == PartyKind.Envoy);
        w.Diplomacy.Journeys.RemoveAll(j => j.Faction == f.Id && (j.Kind is PartyKind.Caravan or PartyKind.Guest or PartyKind.Band));
        foreach (var e in w.Diplomacy.Embassies.Where(e => e.Faction == f.Id && e.Purpose is not (EmbassyPurpose.Peace or EmbassyPurpose.Assault)))
            if (e.Phase == EmbassyPhase.Staying) EmbassyRules.Seize(w, e, f);
            else if (e.Phase is EmbassyPhase.Going or EmbassyPhase.Gathering)
                w.Log(LogEntry.Diplomacy, $"Ваше посольство ще йде до «{Name(w, f.Id)}»: відкличте його, бо затримають!", bad: true, major: true);
        if (byPlayer)
        {
            // Friends of the victim take offence, its enemies are pleased.
            foreach (var other in w.Diplomacy.Factions.Where(o => o.Id != f.Id))
            {
                var change = -d.WarDeclaredReaction * other.Relations.GetValueOrDefault(f.Id) / 100;
                if (change != 0) FactionLore.Remember(w, other, change < 0 ? DeedKind.WarOnFriend : DeedKind.WarOnFoe, change, f.Id);
            }
        }
        w.Log(LogEntry.Diplomacy, byPlayer
            ? $"Ви оголосили війну: {Def(w, f).Name}."
            : $"{Def(w, f).Name} оголошує вам війну!", RoadPlace(w, f.Id), bad: true, major: true);
    }

    /// <summary>Two factions' opinion of each other changes; it is the same both ways.</summary>
    internal static void ChangeRelation(Faction a, Faction b, double by) =>
        a.Relations[b.Id] = b.Relations[a.Id] = Math.Clamp(a.Relations.GetValueOrDefault(b.Id) + by, MinAttitude, MaxAttitude);

    public static void MakePeace(GameWorld w, Faction f)
    {
        f.Stance = Stance.Peace;
        f.StanceSince = w.Day;
        FactionLore.Remember(w, f, DeedKind.Peace, Math.Max(0, w.Defs.Diplomacy.PeaceAttitude - f.Attitude));
        w.Diplomacy.Journeys.RemoveAll(j => j.Faction == f.Id && j.AgainstPlayer);
        foreach (var e in w.Diplomacy.Embassies.Where(e => e.Faction == f.Id && e.Phase == EmbassyPhase.Held)) e.Phase = EmbassyPhase.TurningBack;
        foreach (var e in w.Diplomacy.Embassies.Where(e => e.Faction == f.Id && e.Campaign)) CampaignRules.TurnBack(e); // no blow after the peace
        w.Diplomacy.Offers.RemoveAll(o => o.Faction == f.Id && o.Kind == OfferKind.Peace);
        w.Log(LogEntry.Diplomacy, $"Укладено мир: {Def(w, f).Name}.", RoadPlace(w, f.Id), major: true);
    }

    /// <summary>Where the faction's road leaves the local map, as the place of an event.</summary>
    public static EventPlace? RoadPlace(GameWorld w, string faction) => w.Diplomacy.Find(faction) is { } f ? new EventPlace(f.Home) : null;

    /// <summary>Journal line for a request handed over by an envoy.</summary>
    public static string RequestText(GameWorld w, DiplomaticRequest r) => r.Kind == RequestKind.Support
        ? $"{Name(w, r.Faction)} просить підтримати її у війні проти: {Name(w, r.Against ?? "")}."
        : r.Kind == RequestKind.Tribute ? $"{Name(w, r.Faction)} вимагає данину: {w.Defs.Resource(r.Resource!).Name} {r.Amount} (до дня {r.Until + 1}). Відмова їх розгніває."
        : r.Kind == RequestKind.Song ? $"Кобзар просить вечері й заспіває про вас ({Name(w, r.Faction)}, до дня {r.Until + 1})."
        : r.Kind == RequestKind.Refugees ? $"{Name(w, r.Faction)} просить прийняти біженців, людей: {r.Amount} (до дня {r.Until + 1})."
        : $"{Name(w, r.Faction)} просить {r.Amount} од. «{w.Defs.Resource(r.Resource!).Name}» (до дня {r.Until + 1}).";

    /// <summary>Journal line for an offer handed over by an envoy.</summary>
    public static string OfferText(GameWorld w, DiplomaticOffer o) => o.Kind switch
    {
        OfferKind.Peace => $"{Name(w, o.Faction)} пропонує мир.",
        OfferKind.TradeAgreement => $"{Name(w, o.Faction)} пропонує торговий договір.",
        _ => $"{Name(w, o.Faction)} пропонує союз.",
    };

    /// <summary>Whether an envoy of the faction is on its way with a message.</summary>
    public static bool EnvoyUnderway(GameWorld w, string faction) =>
        w.Diplomacy.Parties.Any(p => p.Faction == faction && p.Kind == PartyKind.Envoy && (p.Request is not null || p.Offer is not null))
        || w.Diplomacy.Journeys.Any(j => j.Faction == faction && j.Kind == PartyKind.Envoy);

    /// <summary>
    /// Race of the next newcomer: usually the player's own; with <c>foreignMigrantChance</c> one of the
    /// friendly factions at peace (attitude ≥ <c>migrantAttitudeFrom</c>) sends one of its people.
    /// The draw depends on the seed, the day and the settler id, nothing else.
    /// </summary>
    public static string MigrantRace(GameWorld w)
    {
        var d = w.Defs.Diplomacy;
        if (!d.Enabled) return w.PlayerRace;
        var friends = w.Diplomacy.Factions.Where(f => f.Stance == Stance.Peace && f.Attitude >= d.MigrantAttitudeFrom).ToList();
        if (friends.Count == 0) return w.PlayerRace;
        var rng = new Core.Randomness.DeterministicRng(w.Seed ^ (0x9E3779B97F4A7C15UL * (ulong)(w.Day + 1)) ^ ((ulong)w.NextIds.Settler * 0xBF58476D1CE4E5B9UL));
        if (rng.NextDouble() >= d.ForeignMigrantChance) return w.PlayerRace;
        return Def(w, friends[rng.NextInt(0, friends.Count)]).Race;
    }

    /// <summary>Whether the goods are in storage (not reserved for work).</summary>
    public static bool HasGoods(GameWorld w, string resource, int amount) =>
        w.Storages().Sum(x => x.Storage.Available(resource)) >= amount;
}
