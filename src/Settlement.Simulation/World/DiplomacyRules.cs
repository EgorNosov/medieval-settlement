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

    public static void ChangeAttitude(Faction f, double delta) =>
        f.Attitude = Math.Clamp(f.Attitude + delta, MinAttitude, MaxAttitude);

    /// <summary>Strength the faction keeps in peacetime.</summary>
    public static double PeacetimeStrength(GameWorld w, Faction f) => f.Population * Def(w, f).MilitaryShare;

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

    /// <summary>Markup of a faction's merchants: lower with a trade agreement.</summary>
    public static double Markup(GameWorld w, string? faction)
    {
        var markup = w.Defs.Trade.Markup;
        if (faction is not null && w.Diplomacy.Get(faction) is { TradeAgreement: true })
            markup = 1 + (markup - 1) * (1 - w.Defs.Diplomacy.TradeAgreementDiscount);
        return markup;
    }

    /// <summary>Puts the player and the faction at war; drops treaties and the faction's requests and offers.</summary>
    public static void DeclareWar(GameWorld w, Faction f, bool byPlayer)
    {
        var d = w.Defs.Diplomacy;
        f.Stance = Stance.War;
        f.StanceSince = w.Day;
        f.TradeAgreement = false;
        f.Alliance = false;
        f.Attitude = d.WarAttitude;
        f.LastWarRaidDay = -1;
        w.Diplomacy.Requests.RemoveAll(r => r.Faction == f.Id);
        w.Diplomacy.Offers.RemoveAll(o => o.Faction == f.Id);
        if (byPlayer)
        {
            // Friends of the victim take offence, its enemies are pleased.
            foreach (var other in w.Diplomacy.Factions.Where(o => o.Id != f.Id))
                ChangeAttitude(other, -d.WarDeclaredReaction * other.Relations.GetValueOrDefault(f.Id) / 100);
        }
        w.Log(LogEntry.Diplomacy, byPlayer
            ? $"Ви оголосили війну: {Def(w, f).Name}."
            : $"{Def(w, f).Name} оголошує вам війну!", CampPlace(w, f.Id), bad: true, major: true);
    }

    public static void MakePeace(GameWorld w, Faction f)
    {
        f.Stance = Stance.Peace;
        f.StanceSince = w.Day;
        f.Attitude = Math.Max(f.Attitude, w.Defs.Diplomacy.PeaceAttitude);
        w.Diplomacy.Offers.RemoveAll(o => o.Faction == f.Id && o.Kind == OfferKind.Peace);
        w.Log(LogEntry.Diplomacy, $"Укладено мир: {Def(w, f).Name}.", CampPlace(w, f.Id), major: true);
    }

    /// <summary>A faction's camp as the place of an event.</summary>
    public static EventPlace? CampPlace(GameWorld w, string faction) => w.Outposts.TryGetValue(faction, out var camp) ? new EventPlace(camp.Center) : null;

    /// <summary>Journal line for a request handed over by an envoy.</summary>
    public static string RequestText(GameWorld w, DiplomaticRequest r) => r.Kind == RequestKind.Support
        ? $"{Name(w, r.Faction)} просить підтримати її у війні проти: {Name(w, r.Against ?? "")}."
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
        w.Diplomacy.Parties.Any(p => p.Faction == faction && p.Kind == PartyKind.Envoy && (p.Request is not null || p.Offer is not null));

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
