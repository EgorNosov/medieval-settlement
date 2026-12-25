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
/// <item>nobody starts a war against a side that is too strong together with its friends (<see cref="DiplomacyRules.DaresToAttack"/>);</item>
/// <item>factions at war with each other send armies against each other's towns; a war ends when a side
/// is worn out, or on its day;</item>
/// <item>an aggressive faction that hates the player declares war if it dares; factions at war send war bands.</item>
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
        if (!w.Defs.Diplomacy.Enabled || state.Factions.Count == 0 && state.Journeys.Count == 0 && state.Fallen.All(f => f.RevengeDay == 0) || state.LastDay == w.Day) return;
        state.LastDay = w.Day;
        if (w.Day == 0) return;

        var rng = new DeterministicRng(w.Seed ^ (0xA24BAED4963EE407UL * (ulong)(w.Day + 1)) ^ 0xD1F10UL);
        var changed = Expire(w);
        FameRules.Forget(w);
        FameRules.Name(w);
        Live(w, rng);
        changed |= Travel(c);
        changed |= FactionWars(c, rng);
        changed |= Requests(c, rng);
        changed |= Offers(c, rng);
        changed |= Wars(c, rng);
        changed |= Revenge(w);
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
                if (r.Kind == RequestKind.Tribute) DealRules.RefuseTribute(w, f);
                else if (r.Kind == RequestKind.Refugees) FactionLore.Remember(w, f, DeedKind.RefugeesRefused, d.Deals.RefugeesRefusedAttitude);
                else if (r.Kind != RequestKind.Song) FactionLore.Remember(w, f, DeedKind.RequestIgnored, d.RequestExpiredAttitude);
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
            if (!atWar)
            {
                var room = Math.Max(0, 1 - f.Population / (def.Population * d.MaxGrowthFactor));
                foreach (var t in f.Towns) t.Population *= 1 + d.GrowthPerDay * room;
            }
            f.Wealth = Math.Max(0, f.Wealth * (1 - d.SpendPerDay) + f.Population * d.WealthPerPersonPerDay - f.Strength * d.UpkeepPerStrength);
            if (!atWar)
            {
                // A rich faction keeps a bigger army; new warriors are paid for out of the treasury.
                var wanted = DiplomacyRules.PeacetimeStrength(w, f) * DiplomacyRules.WealthFactor(w, f);
                var change = (wanted - f.Strength) * d.StrengthRecoveryPerDay;
                f.Strength += change;
                f.Wealth = Math.Max(0, f.Wealth - Math.Max(0, change) * d.CoinsPerStrength);
            }
            if (f.Stance == Stance.Peace)
            {
                f.Attitude += (DiplomacyRules.Temper(w, f) - f.Attitude) * d.AttitudeDriftPerDay;
                foreach (var deed in f.Deeds) deed.Weight *= 1 - d.AttitudeDriftPerDay;
            }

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
            w.Diplomacy.Journeys.RemoveAll(j => j is { Kind: PartyKind.Army, AgainstPlayer: false } && (j.Faction == f.Id || j.Faction == enemy.Id));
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
        (Faction A, Faction B, double Relation)? worst = null; // A attacks B
        foreach (var a in factions)
        foreach (var b in factions)
        {
            if (string.CompareOrdinal(a.Id, b.Id) >= 0 || a.AtWarWith is not null || b.AtWarWith is not null) continue;
            var relation = a.Relations.GetValueOrDefault(b.Id);
            if (relation > d.WarBelow || (worst is not null && relation >= worst.Value.Relation)) continue;
            // The more aggressive side that dares attacks; if neither does, they only hate each other.
            var bold = Attackers(w, a, b).FirstOrDefault();
            if (bold is not null) worst = (bold, bold == a ? b : a, relation);
        }
        if (worst is not { } pair) return changed;
        var days = rng.NextInt(d.FactionWarMinDays, d.FactionWarMaxDays + 1);
        var friends = DiplomacyRules.Friends(w, pair.B, pair.A).ToList();
        pair.A.AtWarWith = pair.B.Id;
        pair.B.AtWarWith = pair.A.Id;
        pair.A.WarUntil = pair.B.WarUntil = w.Day + days;
        w.Log(LogEntry.Diplomacy, $"Війна між фракціями: {DiplomacyRules.Name(w, pair.A.Id)} проти {DiplomacyRules.Name(w, pair.B.Id)}.", major: true);

        // Friends of the attacked side send it warriors and turn against the attacker.
        foreach (var friend in friends)
        {
            var sent = friend.Strength * d.PactHelpShare;
            friend.Strength -= sent;
            pair.B.Strength += sent;
            SetRelation(w, friend.Id, pair.A.Id, friend.Relations.GetValueOrDefault(pair.A.Id) + d.PactAnger);
            w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, friend.Id)} шле воїнів на підмогу: {DiplomacyRules.Name(w, pair.B.Id)}.");
        }

        // The side that likes the player more asks for support (if it is not at war with the player).
        var asker = pair.A.Attitude >= pair.B.Attitude ? pair.A : pair.B;
        var other = asker == pair.A ? pair.B : pair.A;
        if (asker.Stance == Stance.Peace)
            AddRequest(c, asker, new DiplomaticRequest { Faction = asker.Id, Kind = RequestKind.Support, Against = other.Id });
        SendArmy(c, pair.A, pair.B);
        SendArmy(c, pair.B, pair.A);
        return true;
    }

    private static IEnumerable<Faction> Attackers(GameWorld w, Faction a, Faction b) =>
        new[] { (Who: a, Foe: b), (Who: b, Foe: a) }
            .Where(x => DiplomacyRules.Def(w, x.Who).Aggression > 0 && DiplomacyRules.DaresToAttack(w, x.Who, x.Foe))
            .OrderByDescending(x => DiplomacyRules.Def(w, x.Who).Aggression).ThenBy(x => x.Who.Id, StringComparer.Ordinal)
            .Select(x => x.Who);

    /// <summary>People on the roads of the wider world get where they are going: onto the local map, or to an enemy town.</summary>
    private static bool Travel(SimContext c)
    {
        var w = c.World;
        var changed = false;
        foreach (var j in w.Diplomacy.Journeys.Where(j => j.ArrivesDay <= w.Day && j.Kind != PartyKind.Caravan).ToList())
        {
            w.Diplomacy.Journeys.Remove(j);
            if (w.Diplomacy.Find(j.Faction) is not { } f) continue;
            if (j.AgainstPlayer) changed |= StartWarBand(c, f, j);
            else if (j.ToPlayer)
            {
                var party = PartyRules.Spawn(w, f, j.Kind, j.Count, j.Target);
                (party.Request, party.Offer) = (j.Request, j.Offer);
                c.Events.Publish(new PartySpawned(party.Id));
            }
            else if (j.Target is { } t && w.Diplomacy.Get(t) is { } target && f.AtWarWith == t)
            {
                // The town defends itself: the attackers lose the more, the stronger it is.
                var d = w.Defs.Diplomacy;
                var men = j.Count * d.StrengthPerWarrior;
                var lost = Math.Min(j.Count, (int)Math.Round(j.Count * target.Strength / Math.Max(1e-9, target.Strength + men) / 2));
                LogStrike(w, f, target, j.Count);
                f.Strength = Math.Max(0, f.Strength - lost * d.StrengthPerKill);
                changed = true;
            }
        }
        return changed;
    }

    internal static void LogStrike(GameWorld w, Faction f, Faction target, int warriors)
    {
        var (loss, town) = DiplomacyRules.Strike(w, f, target, warriors);
        w.Log(LogEntry.Battle, $"Загін «{DiplomacyRules.Name(w, f.Id)}» дійшов до міста {town.Name} ({DiplomacyRules.Name(w, target.Id)}) і пограбував його (сила −{loss:0}).");
    }

    /// <summary>A faction at war with another sends an army at its nearest town, one at a time, every armyEveryDays.</summary>
    private static void SendArmy(SimContext c, Faction f, Faction enemy)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (w.Day - f.LastArmyDay < d.ArmyEveryDays) return;
        if (w.Diplomacy.Parties.Any(p => p.Faction == f.Id && p.Kind == PartyKind.Army)
            || w.Diplomacy.Journeys.Any(j => j.Faction == f.Id && j is { Kind: PartyKind.Army, AgainstPlayer: false })) return;
        var count = Math.Min(d.MaxArmy, (int)Math.Round(f.Strength * d.ArmyShare / d.StrengthPerWarrior));
        if (count < 1) return;
        f.LastArmyDay = w.Day;
        var (from, to) = (f.Capital.Position, WorldMapRules.NearestTown(enemy, f.Capital.Position).Position);
        // An army whose road runs by the settlement is seen on the local map; the rest march beyond it.
        var passes = WorldMapRules.PassesPlayer(w, from, to);
        if (passes) to = WorldMapRules.PlayerPlace(w.Defs);
        w.Diplomacy.Journeys.Add(new Journey
        {
            Faction = f.Id, Kind = PartyKind.Army, Count = count, Target = enemy.Id, From = from, To = to, ToPlayer = passes,
            StartDay = w.Day, ArrivesDay = w.Day + WorldMapRules.Days(w, from, to),
        });
        // Marches far away are no news; their outcome is.
        if (passes) w.Log(LogEntry.Battle, $"{DiplomacyRules.Name(w, f.Id)} шле {count} воїнів на {DiplomacyRules.Name(w, enemy.Id)}.");
    }

    /// <summary>The request goes out with an envoy: the player sees it when the envoy arrives.</summary>
    private static void AddRequest(SimContext c, Faction f, DiplomaticRequest request) => SendEnvoy(c.World, f).Request = request;

    /// <summary>An envoy sets out from the capital and walks onto the local map days later.</summary>
    internal static Journey SendEnvoy(GameWorld w, Faction f)
    {
        var journey = new Journey
        {
            Faction = f.Id, Kind = PartyKind.Envoy, Count = 1, From = f.Capital.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
            StartDay = w.Day, ArrivesDay = w.Day + WorldMapRules.DaysToPlayer(w, f.Capital),
        };
        w.Diplomacy.Journeys.Add(journey);
        return journey;
    }

    private static bool Requests(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (rng.NextDouble() >= d.RequestChancePerDay) return false;
        var askers = w.Diplomacy.Factions
            .Where(f => f.Stance == Stance.Peace && DiplomacyRules.Def(w, f) is { Trades: true, Wants.Count: > 0 } && w.Diplomacy.Requests.All(r => r.Faction != f.Id)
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
                            || f.Strength < DiplomacyRules.PeacetimeStrength(w, f) * d.PeaceOfferBelowStrength
                            || DiplomacyRules.Power(w, f, null) < DiplomacyRules.PlayerPower(w, f) * d.FearRatio;
                if (tired) candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.Peace });
            }
            else if (!DiplomacyRules.Def(w, f).Trades) { }
            else if (!f.TradeAgreement && f.Attitude >= d.TradeAgreementFrom)
                candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.TradeAgreement });
            else if (f.TradeAgreement && !f.Alliance && f.Attitude >= d.AllianceFrom)
                candidates.Add(new DiplomaticOffer { Faction = f.Id, Kind = OfferKind.Alliance });
        }
        if (candidates.Count == 0) return false;
        var offer = candidates[rng.NextInt(0, candidates.Count)];
        SendEnvoy(w, w.Diplomacy.Get(offer.Faction)!).Offer = offer;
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
                if (aggression > 0 && !f.Protects && f.Kin is null && f.TributeUntil < w.Day && f.Attitude <= d.WarBelow && rng.NextDouble() < aggression && DiplomacyRules.DaresToAttack(w, f, null))
                {
                    DiplomacyRules.DeclareWar(w, f, byPlayer: false);
                    c.Events.Publish(new WarDeclared(f.Id, ByPlayer: false));
                    changed = true;
                }
                else continue;
            }
            if (!w.ThreatsEnabled || w.Raids.Any(r => r.Faction == f.Id) || w.Diplomacy.Journeys.Any(j => j.Faction == f.Id && j.AgainstPlayer)) continue;
            // The band walks for days: it sets out so as to arrive when the next blow is due.
            var from = WorldMapRules.NearestToPlayer(w, f);
            var arrives = w.Day + WorldMapRules.DaysToPlayer(w, from);
            if (arrives - f.StanceSince < d.WarFirstRaidDays || f.LastWarRaidDay >= 0 && arrives - f.LastWarRaidDay < d.WarRaidEveryDays) continue;
            var count = Math.Min(d.MaxWarBand, (int)(f.Strength / d.StrengthPerWarrior));
            if (count < 1 || !w.Buildings.Any()) continue;
            // Too weak to attack: it sits behind its walls (and will ask for peace, see Offers).
            if (!DiplomacyRules.DaresToAttack(w, f, null)) continue;
            f.LastWarRaidDay = arrives;
            w.Diplomacy.Journeys.Add(new Journey
            {
                Faction = f.Id, Kind = PartyKind.Army, Count = count, From = from.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
                StartDay = w.Day, ArrivesDay = arrives,
            });
            w.Log(LogEntry.Diplomacy, $"Чутки: загін «{DiplomacyRules.Name(w, f.Id)}» вирушив на поселення, днів дороги: {arrives - w.Day}.", DiplomacyRules.RoadPlace(w, f.Id), bad: true);
            changed = true;
        }
        return changed;
    }

    /// <summary>Kinsmen of a faction whose capital the player took set out from its ruins, once.</summary>
    private static bool Revenge(GameWorld w)
    {
        var changed = false;
        foreach (var f in w.Diplomacy.Fallen.Where(f => f.RevengeDay > 0 && f.RevengeDay <= w.Day))
        {
            f.RevengeDay = 0;
            var count = CampaignRules.Avengers(w, f);
            if (!w.ThreatsEnabled || count == 0) continue;
            var days = WorldMapRules.DaysToPlayer(w, f.Capital);
            w.Diplomacy.Journeys.Add(new Journey
            {
                Faction = f.Id, Kind = PartyKind.Band, Count = count, From = f.Capital.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
                StartDay = w.Day, ArrivesDay = w.Day + days,
            });
            w.Log(LogEntry.Diplomacy, $"Чутки: родичі полеглих ({DiplomacyRules.Name(w, f.Id)}) ідуть мститися. Днів дороги: {days}, їх {count}.", DiplomacyRules.RoadPlace(w, f.Id), bad: true, major: true);
            changed = true;
        }
        return changed;
    }

    /// <summary>A war band reaches the settlement by its faction's road.</summary>
    private static bool StartWarBand(SimContext c, Faction f, Journey j)
    {
        var w = c.World;
        var horde = j.Kind == PartyKind.Band;
        var avengers = w.Diplomacy.Get(f.Id) is null;
        if ((f.Stance != Stance.War && !horde) || !w.ThreatsEnabled || !w.Buildings.Any()) return false; // nobody to fight: it goes home
        var heart = w.SettlementHeart();
        var region = w.Nav.RegionOf(heart);
        var road = f.Home;
        var entry = w.EnemyNav.IsGround(road) && (region < 0 || w.Nav.RegionOf(road) == region) ? road : w.EdgeEntry(heart);
        if (entry is not { } at)
        {
            j.ArrivesDay = w.Day + 1; // no way in today: it waits
            w.Diplomacy.Journeys.Add(j);
            return false;
        }
        var warrior = horde && !avengers ? w.Defs.Diplomacy.Deals.HordeEnemy : w.Defs.Diplomacy.WarEnemy;
        var raid = w.StartRaid(LogEntry.War + f.Id, warrior, at, j.Count, c.Tick * c.Dt, f.Id);
        foreach (var id in raid.Members) c.Events.Publish(new EnemySpawned(w.GetEnemy(id)!));
        c.Events.Publish(new RaidArrived(raid.Id, raid.EventId, warrior, j.Count));
        w.Log(raid.EventId, avengers ? $"Месники йдуть на поселення ({DiplomacyRules.Name(w, f.Id)})!" : $"Загін «{DiplomacyRules.Name(w, f.Id)}» іде на поселення!", new EventPlace(at, Raid: raid.Id), bad: true);
        return true;
    }
}
