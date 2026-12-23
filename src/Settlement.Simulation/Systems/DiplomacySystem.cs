using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// The outside world (GDD §9), once a game day:
/// <list type="number">
/// <item>unanswered requests and offers run out (an ignored request costs attitude);</item>
/// <item>factions live on without the player: they grow, get richer, rebuild their army, their
/// attitude drifts back to their temper and their relations with each other shift;</item>
/// <item>wars between factions start when relations are bad and wear both sides down; one side may
/// ask the player for support;</item>
/// <item>a faction may ask for goods, offer a treaty or (at war) offer peace: it sends an envoy, and the
/// player sees the message only when the envoy arrives (<see cref="PartySystem"/>);</item>
/// <item>factions at war with each other send armies against each other's camps; a war ends when a side
/// is worn out, or on its day;</item>
/// <item>an aggressive faction that hates the player declares war; factions at war send war bands from their camps.</item>
/// </list>
/// Every draw comes from the seed and the day, so a loaded game goes on exactly the same way.
/// </summary>
public sealed class DiplomacySystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var state = w.Diplomacy;
        if (!w.Defs.Diplomacy.Enabled || state.Factions.Count == 0 || state.LastDay == w.Day) return;
        state.LastDay = w.Day;
        if (w.Day == 0) return;

        var rng = new DeterministicRng(w.Seed ^ (0xA24BAED4963EE407UL * (ulong)(w.Day + 1)) ^ 0xD1F10UL);
        var changed = Expire(w);
        Live(w, rng);
        changed |= FactionWars(c, rng);
        changed |= Requests(c, rng);
        changed |= Offers(c, rng);
        changed |= Wars(c, rng);
        if (changed) c.Events.Publish(new DiplomacyChanged());
    }

    private static bool Expire(GameWorld w)
    {
        var d = w.Defs.Diplomacy;
        var state = w.Diplomacy;
        var changed = false;
        foreach (var r in state.Requests.Where(r => r.Until < w.Day).ToList())
        {
            state.Requests.Remove(r);
            if (state.Get(r.Faction) is { } f)
            {
                DiplomacyRules.ChangeAttitude(f, d.RequestExpiredAttitude);
                w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)}: відповіді на прохання не дочекались.");
            }
            changed = true;
        }
        changed |= state.Offers.RemoveAll(o => o.Until < w.Day) > 0;
        return changed;
    }

    private static void Live(GameWorld w, DeterministicRng rng)
    {
        var d = w.Defs.Diplomacy;
        foreach (var f in w.Diplomacy.Factions)
        {
            var def = DiplomacyRules.Def(w, f);
            var atWar = f.Stance == Stance.War || f.AtWarWith is not null;
            if (!atWar) f.Population *= 1 + d.GrowthPerDay;
            f.Wealth += f.Population * d.WealthPerPersonPerDay;
            if (!atWar)
            {
                var peacetime = DiplomacyRules.PeacetimeStrength(w, f);
                f.Strength += (peacetime - f.Strength) * d.StrengthRecoveryPerDay;
            }
            if (f.Stance == Stance.Peace) f.Attitude += (def.BaseAttitude - f.Attitude) * d.AttitudeDriftPerDay;

            // Relations with others drift toward their old terms, with a little daily noise.
            foreach (var other in f.Relations.Keys.ToList())
            {
                if (string.CompareOrdinal(f.Id, other) > 0) continue; // each pair once, kept symmetric
                var start = def.Relations.GetValueOrDefault(other, w.Defs.Factions.First(x => x.Id == other).Relations.GetValueOrDefault(f.Id));
                var value = f.Relations[other];
                value += (start - value) * d.RelationDriftPerDay + (rng.NextDouble() * 2 - 1) * d.RelationNoisePerDay;
                SetRelation(w, f.Id, other, value);
            }
        }
    }

    private static void SetRelation(GameWorld w, string a, string b, double value)
    {
        value = Math.Clamp(value, DiplomacyRules.MinAttitude, DiplomacyRules.MaxAttitude);
        if (w.Diplomacy.Get(a) is { } fa) fa.Relations[b] = value;
        if (w.Diplomacy.Get(b) is { } fb) fb.Relations[a] = value;
    }

    private static bool FactionWars(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        var factions = w.Diplomacy.Factions;
        var changed = false;

        // Ongoing wars wear both sides down; they end once a side is exhausted, or on their day.
        foreach (var f in factions.Where(f => f.AtWarWith is not null && string.CompareOrdinal(f.Id, f.AtWarWith) < 0).ToList())
        {
            var enemy = w.Diplomacy.Get(f.AtWarWith!)!;
            f.Strength *= 1 - d.FactionWarLossPerDay;
            enemy.Strength *= 1 - d.FactionWarLossPerDay;
            bool Exhausted(Faction x) => x.Strength < DiplomacyRules.PeacetimeStrength(w, x) * d.WarExhaustedBelow;
            if (w.Day < f.WarUntil && !Exhausted(f) && !Exhausted(enemy))
            {
                SendArmy(c, f, enemy);
                SendArmy(c, enemy, f);
                continue;
            }
            f.AtWarWith = enemy.AtWarWith = null;
            SetRelation(w, f.Id, enemy.Id, d.WarBelow / 2);
            w.Diplomacy.Requests.RemoveAll(r => r.Kind == RequestKind.Support && (r.Faction == f.Id || r.Faction == enemy.Id));
            // Armies still marching turn back.
            foreach (var p in w.Diplomacy.Parties.Where(p => p.Kind == PartyKind.Army && (p.Faction == f.Id || p.Faction == enemy.Id)))
                p.Phase = PartyPhase.Returning;
            var loser = Exhausted(f) && (!Exhausted(enemy) || f.Strength <= enemy.Strength) ? f : Exhausted(enemy) ? enemy : null;
            w.Log(LogEntry.Diplomacy, loser is null
                ? $"{DiplomacyRules.Name(w, f.Id)} і {DiplomacyRules.Name(w, enemy.Id)} уклали мир."
                : $"{DiplomacyRules.Name(w, loser.Id)} виснажена війною і просить миру в {DiplomacyRules.Name(w, (loser == f ? enemy : f).Id)}.");
            changed = true;
        }

        // A new war: the pair on the worst terms, if bad enough and both free.
        if (rng.NextDouble() >= d.FactionWarChancePerDay) return changed;
        (Faction A, Faction B, double Relation)? worst = null;
        foreach (var a in factions)
        foreach (var b in factions)
        {
            if (string.CompareOrdinal(a.Id, b.Id) >= 0 || a.AtWarWith is not null || b.AtWarWith is not null) continue;
            var relation = a.Relations.GetValueOrDefault(b.Id);
            if (relation <= d.WarBelow && (worst is null || relation < worst.Value.Relation)) worst = (a, b, relation);
        }
        if (worst is not { } pair) return changed;
        var days = rng.NextInt(d.FactionWarMinDays, d.FactionWarMaxDays + 1);
        pair.A.AtWarWith = pair.B.Id;
        pair.B.AtWarWith = pair.A.Id;
        pair.A.WarUntil = pair.B.WarUntil = w.Day + days;
        w.Log(LogEntry.Diplomacy, $"Війна між фракціями: {DiplomacyRules.Name(w, pair.A.Id)} проти {DiplomacyRules.Name(w, pair.B.Id)}.", major: true);

        // The side that likes the player more asks for support (if it is not at war with the player).
        var asker = pair.A.Attitude >= pair.B.Attitude ? pair.A : pair.B;
        var other = asker == pair.A ? pair.B : pair.A;
        if (asker.Stance == Stance.Peace)
            AddRequest(c, asker, new DiplomaticRequest { Faction = asker.Id, Kind = RequestKind.Support, Against = other.Id });
        SendArmy(c, pair.A, pair.B);
        SendArmy(c, pair.B, pair.A);
        return true;
    }

    /// <summary>A faction at war with another sends an army at its camp, one at a time, every armyEveryDays.</summary>
    private static void SendArmy(SimContext c, Faction f, Faction enemy)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (w.Day - f.LastArmyDay < d.ArmyEveryDays) return;
        if (w.Diplomacy.Parties.Any(p => p.Faction == f.Id && p.Kind == PartyKind.Army)) return;
        var count = Math.Min(d.MaxArmy, (int)Math.Round(f.Strength * d.ArmyShare / d.StrengthPerWarrior));
        if (count < 1) return;
        f.LastArmyDay = w.Day;
        var army = PartyRules.Spawn(w, f, PartyKind.Army, count, enemy.Id);
        c.Events.Publish(new PartySpawned(army.Id));
        w.Log(LogEntry.Battle, $"{DiplomacyRules.Name(w, f.Id)} шле {count} воїнів на {DiplomacyRules.Name(w, enemy.Id)}.");
    }

    /// <summary>The request goes out with an envoy: the player sees it when the envoy arrives.</summary>
    private static void AddRequest(SimContext c, Faction f, DiplomaticRequest request)
    {
        var envoy = PartyRules.Spawn(c.World, f, PartyKind.Envoy, 1);
        envoy.Request = request;
        c.Events.Publish(new PartySpawned(envoy.Id));
    }

    private static bool Requests(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (rng.NextDouble() >= d.RequestChancePerDay) return false;
        var askers = w.Diplomacy.Factions
            .Where(f => f.Stance == Stance.Peace && DiplomacyRules.Def(w, f).Wants.Count > 0 && w.Diplomacy.Requests.All(r => r.Faction != f.Id)
                        && !DiplomacyRules.EnvoyUnderway(w, f.Id))
            .ToList();
        if (askers.Count == 0) return false;
        var f = askers[rng.NextInt(0, askers.Count)];
        var wants = DiplomacyRules.Def(w, f).Wants;
        var resource = wants[rng.NextInt(0, wants.Count)];
        var amount = Math.Max(1, (int)Math.Round(f.Population / 10 * d.RequestAmountPer10));
        AddRequest(c, f, new DiplomaticRequest { Faction = f.Id, Kind = RequestKind.Goods, Resource = resource, Amount = amount });
        return true;
    }

    private static bool Offers(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (rng.NextDouble() >= d.OfferChancePerDay) return false;
        var candidates = new List<DiplomaticOffer>();
        foreach (var f in w.Diplomacy.Factions.Where(f => w.Diplomacy.Offers.All(o => o.Faction != f.Id) && !DiplomacyRules.EnvoyUnderway(w, f.Id)))
        {
            if (f.Stance == Stance.War)
            {
                var tired = w.Day - f.StanceSince >= d.PeaceOfferAfterDays
                            || f.Strength < DiplomacyRules.PeacetimeStrength(w, f) * d.PeaceOfferBelowStrength;
                if (tired) candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.Peace });
            }
            else if (!f.TradeAgreement && f.Attitude >= d.TradeAgreementFrom)
                candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.TradeAgreement });
            else if (f.TradeAgreement && !f.Alliance && f.Attitude >= d.AllianceFrom)
                candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.Alliance });
        }
        if (candidates.Count == 0) return false;
        var offer = candidates[rng.NextInt(0, candidates.Count)];
        var envoy = PartyRules.Spawn(w, w.Diplomacy.Get(offer.Faction)!, PartyKind.Envoy, 1);
        envoy.Offer = offer;
        c.Events.Publish(new PartySpawned(envoy.Id));
        return true;
    }

    private static bool Wars(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        var changed = false;
        foreach (var f in w.Diplomacy.Factions)
        {
            if (f.Stance == Stance.Peace)
            {
                var aggression = DiplomacyRules.Def(w, f).Aggression;
                if (aggression > 0 && f.Attitude <= d.WarBelow && rng.NextDouble() < aggression)
                {
                    DiplomacyRules.DeclareWar(w, f, byPlayer: false);
                    c.Events.Publish(new WarDeclared(f.Id, ByPlayer: false));
                    changed = true;
                }
                continue;
            }
            if (!w.ThreatsEnabled || w.Day - f.StanceSince < d.WarFirstRaidDays) continue;
            if (f.LastWarRaidDay >= 0 && w.Day - f.LastWarRaidDay < d.WarRaidEveryDays) continue;
            if (w.Raids.Any(r => r.Faction == f.Id)) continue;
            var count = Math.Min(d.MaxWarBand, (int)(f.Strength / d.StrengthPerWarrior));
            if (count < 1 || !w.Buildings.Any()) continue;
            // The war band sets out from the faction's camp.
            var heart = w.SettlementHeart();
            var region = w.Nav.RegionOf(heart);
            var camp = PartyRules.Camp(w, f);
            var entry = w.EnemyNav.IsGround(camp) && (region < 0 || w.Nav.RegionOf(camp) == region) ? camp : w.EdgeEntry(heart);
            if (entry is not { } at) continue;
            f.LastWarRaidDay = w.Day;
            var raid = w.StartRaid(LogEntry.War + f.Id, d.WarEnemy, at, count, c.Tick * c.Dt, f.Id);
            foreach (var id in raid.Members) c.Events.Publish(new EnemySpawned(w.GetEnemy(id)!));
            c.Events.Publish(new RaidArrived(raid.Id, raid.EventId, d.WarEnemy, count));
            w.Log(raid.EventId, $"Загін «{DiplomacyRules.Name(w, f.Id)}» іде на поселення!", new EventPlace(at, Raid: raid.Id), bad: true);
            changed = true;
        }
        return changed;
    }
}
