using Settlement.Core.Geometry;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Factions' parties on the map (stage 8), every tick:
/// <list type="number">
/// <item>a party of a faction at war with the player, or one the player attacked, turns into a raid of enemies;</item>
/// <item>an ally at peace sends reinforcements while the settlement is under attack;</item>
/// <item>parties of factions at war with each other fight when they meet, by the rules of combat; every
/// warrior lost is the faction's strength lost;</item>
/// <item>reinforcements fight the attackers, and the attackers strike back;</item>
/// <item>the rest walk: an envoy hands its request or offer over at the settlement, an army hits the enemy
/// faction's town beyond the map, then everyone goes home.</item>
/// </list>
/// </summary>
public sealed class PartySystem : ISimulationSystem
{
    private const double RepathSeconds = 2.0;
    private const double ArriveDistance = 2.0;

    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (!w.Defs.Diplomacy.Enabled) return;
        TurnHostile(c);
        SendReinforcements(c);
        var parties = w.Diplomacy.Parties;
        if (parties.Count == 0) return;

        foreach (var p in parties.ToList())
        {
            if (!parties.Contains(p)) continue;
            p.PreviousPosition = p.Position;
            foreach (var m in p.Members) m.Cooldown = Math.Max(0, m.Cooldown - c.Dt);
        }
        foreach (var p in parties.ToList())
        {
            if (!parties.Contains(p)) continue;
            if (Battle(c, p)) continue;
            if (p.Kind == PartyKind.Reinforcement && p.Phase == PartyPhase.Going && Defend(c, p)) continue;
            Walk(c, p);
        }
    }

    private static void TurnHostile(SimContext c)
    {
        var w = c.World;
        foreach (var p in w.Diplomacy.Parties.ToList())
        {
            var f = w.Diplomacy.Get(p.Faction);
            if (f is { Stance: Stance.War } && p is { Kind: PartyKind.Guest, Phase: not PartyPhase.Returning }) Leave(w, p);
            if (f is null || !(p.Hostile || (f.Stance == Stance.War && p.Kind is not (PartyKind.Envoy or PartyKind.Guest)))) continue;
            var raid = PartyRules.ToRaid(w, p, c.Tick * c.Dt);
            c.Events.Publish(new PartyRemoved(p.Id));
            foreach (var id in raid.Members) c.Events.Publish(new EnemySpawned(w.GetEnemy(id)!));
            c.Events.Publish(new RaidArrived(raid.Id, raid.EventId, raid.Enemy, raid.Members.Count));
            if (p.AttackedBySquad is { } sq && w.Squads.GetValueOrDefault(sq) is { } squad && raid.Members.Count > 0)
                squad.Order = new SquadOrder(OrderKind.Attack) { Point = p.Position, Enemy = raid.Members[0] };
            w.Log(raid.EventId, $"Загін «{DiplomacyRules.Name(w, p.Faction)}» тепер ворожий!", new EventPlace(p.Position, Raid: raid.Id), bad: true);
        }
    }

    private static void SendReinforcements(SimContext c)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (d.MaxReinforcement <= 0 || !w.Raids.Any(r => r.Phase == RaidPhase.Attacking && r.Members.Count > 0 && w.Defs.Enemy(r.Enemy).Behavior != Core.Defs.EnemyBehavior.Thief)) return;
        foreach (var f in w.Diplomacy.Factions)
        {
            if (!(f.Alliance || f.Protects || f.TributeUntil >= w.Day) || w.Raids.Any(r => r.Faction == f.Id) || f.Stance != Stance.Peace || w.Day - f.LastReinforcementDay < d.ReinforcementCooldownDays) continue;
            if (w.Diplomacy.Parties.Any(p => p.Faction == f.Id && p.Kind == PartyKind.Reinforcement)) continue;
            var count = Math.Min(d.MaxReinforcement, (int)(f.Strength * d.ReinforcementShare / d.StrengthPerWarrior));
            if (count < 1) continue;
            f.LastReinforcementDay = w.Day;
            var party = PartyRules.Spawn(w, f, PartyKind.Reinforcement, count);
            c.Events.Publish(new PartySpawned(party.Id));
            w.Log(LogEntry.Diplomacy, $"{(f.Alliance ? "Союзник" : f.Protects ? "Захисник" : "Данину сплачено не дарма:")} «{DiplomacyRules.Name(w, f.Id)}» шле на допомогу {count} воїнів.", new EventPlace(party.Position));
        }
    }

    /// <summary>Fights a party of a faction at war with this one, if one is close. True while fighting.</summary>
    private static bool Battle(SimContext c, Party p)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (p.Kind == PartyKind.Guest) return false; // specialists fight nobody, and nobody fights them
        var foe = w.Diplomacy.Parties
            .Where(o => o != p && o.Kind != PartyKind.Guest && PartyRules.AtWar(w, p.Faction, o.Faction) && o.Position.DistanceTo(p.Position) <= d.EngageRadius)
            .OrderBy(o => o.Position.DistanceTo(p.Position)).ThenBy(o => o.Id)
            .FirstOrDefault();
        p.Fighting = foe?.Id;
        if (foe is null) return false;

        var unit = PartyRules.Unit(w);
        // Close in to striking distance, then each member strikes when ready (the foe's first standing member).
        if (foe.Position.DistanceTo(p.Position) > w.InSight(unit.Range) + 0.5)
        {
            MoveTo(c, p, foe.Position);
            return true;
        }
        var attack = PartyRules.Attack(w, p.Faction);
        foreach (var m in p.Members)
        {
            if (m.Cooldown > 0 || foe.Members.Count == 0) continue;
            m.Cooldown = unit.Cooldown;
            var target = foe.Members[0];
            target.Hp -= Combat.Damage(attack, unit.Defense, 1, w.Defs.Military.MinDamage);
            if (target.Hp > 0) continue;
            foe.Members.RemoveAt(0);
            foe.Lost++;
            if (w.Diplomacy.Get(foe.Faction) is { } lost) lost.Strength = Math.Max(0, lost.Strength - d.StrengthPerKill);
        }
        if (foe.Members.Count == 0)
        {
            w.Diplomacy.Parties.Remove(foe);
            c.Events.Publish(new PartyRemoved(foe.Id));
            c.Events.Publish(new FactionBattle(p.Faction, foe.Faction, p.Lost, foe.Lost));
            w.Log(LogEntry.Battle, $"Бій на карті: загін «{DiplomacyRules.Name(w, p.Faction)}» розбив загін «{DiplomacyRules.Name(w, foe.Faction)}» " +
                            $"(втрати {p.Lost} проти {foe.Lost}).", new EventPlace(p.Position));
            p.Fighting = null;
        }
        return true;
    }

    /// <summary>Reinforcements fight the attackers nearest to them. False when there is no one left to fight.</summary>
    private static bool Defend(SimContext c, Party p)
    {
        var w = c.World;
        var raiders = w.Raids.Where(r => r.Phase == RaidPhase.Attacking).SelectMany(r => r.Members).ToHashSet();
        var target = w.Enemies
            .Where(e => raiders.Contains(e.Id) && !e.Leaving)
            .OrderBy(e => e.Position.DistanceTo(p.Position)).ThenBy(e => e.Id)
            .FirstOrDefault();
        if (target is null)
        {
            p.Phase = PartyPhase.Returning;
            return false;
        }
        var unit = PartyRules.Unit(w);
        if (target.Position.DistanceTo(p.Position) > w.InSight(unit.Range) + 0.5)
        {
            MoveTo(c, p, target.Position);
            return true;
        }

        var attack = PartyRules.Attack(w, p.Faction);
        var enemyDefense = w.Defs.Enemy(target.DefId).Defense;
        foreach (var m in p.Members)
        {
            if (m.Cooldown > 0 || target.Hp <= 0) continue;
            m.Cooldown = unit.Cooldown;
            target.Hp -= Combat.Damage(attack, enemyDefense, w.CoverAt(target.Position), w.Defs.Military.MinDamage);
        }
        if (target.Hp <= 0) EnemyDeaths.Kill(c, target);

        // The attackers close by strike back at the reinforcements.
        foreach (var e in w.Enemies.Where(e => raiders.Contains(e.Id) && e.Cooldown <= 0 && e.Position.DistanceTo(p.Position) <= w.Defs.Enemy(e.DefId).Range + 0.5).ToList())
        {
            if (p.Members.Count == 0) break;
            e.Cooldown = w.Defs.Enemy(e.DefId).Cooldown;
            var victim = p.Members[0];
            victim.Hp -= Combat.Damage(w.EnemyAttack(e), unit.Defense, 1, w.Defs.Military.MinDamage);
            if (victim.Hp > 0) continue;
            p.Members.RemoveAt(0);
            p.Lost++;
            if (w.Diplomacy.Get(p.Faction) is { } f) f.Strength = Math.Max(0, f.Strength - w.Defs.Diplomacy.StrengthPerKill);
        }
        if (p.Members.Count == 0)
        {
            w.Diplomacy.Parties.Remove(p);
            c.Events.Publish(new PartyRemoved(p.Id));
            w.Log(LogEntry.Diplomacy, $"Підмога «{DiplomacyRules.Name(w, p.Faction)}» полягла в бою.", new EventPlace(p.Position), bad: true);
        }
        return true;
    }

    private static void Walk(SimContext c, Party p)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (p.Phase == PartyPhase.Staying) { Stay(c, p); return; }
        var stuck = w.Day - p.StartDay >= d.PartyMaxDays;
        if (p.Phase == PartyPhase.Going && stuck) p.Phase = PartyPhase.Returning;

        var goal = p.Phase == PartyPhase.Returning ? p.Home : Goal(w, p);
        var arrive = p.Phase == PartyPhase.Going && p.Kind is PartyKind.Envoy or PartyKind.Guest ? d.EnvoyArrivalRadius : ArriveDistance;
        if (p.Position.DistanceTo(goal) <= arrive || (stuck && p.Phase == PartyPhase.Returning && w.Day - p.StartDay >= 2 * d.PartyMaxDays))
        {
            Arrive(c, p);
            return;
        }
        MoveTo(c, p, goal);
    }

    private static Vec2 Goal(GameWorld w, Party p) => p.Kind switch
    {
        // An army turns towards the enemy's army when it comes within the intercept radius (the two
        // roads may run far apart and the armies would pass each other unseen), otherwise it marches
        // off the map by the road to the enemy. The radius keeps it from chasing an army across the whole map.
        PartyKind.Army when p.Target is { } t && EnemyArmy(w, p, t) is { } foe => foe.Position,
        PartyKind.Army when p.Target is { } t && w.Diplomacy.Get(t) is { } target => target.Home,
        PartyKind.Army => p.Home,
        _ => w.SettlementHeart(),
    };

    /// <summary>The nearest marching army of the target faction within the intercept radius (ties: by id).</summary>
    private static Party? EnemyArmy(GameWorld w, Party p, string target) =>
        w.Diplomacy.Parties
            .Where(o => o.Faction == target && o.Kind == PartyKind.Army && o.Phase == PartyPhase.Going
                        && o.Position.DistanceTo(p.Position) <= w.Defs.Diplomacy.ArmyInterceptRadius)
            .OrderBy(o => o.Position.DistanceTo(p.Position)).ThenBy(o => o.Id)
            .FirstOrDefault();

    private static void Arrive(SimContext c, Party p)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (p.Phase == PartyPhase.Returning)
        {
            w.Diplomacy.Parties.Remove(p);
            c.Events.Publish(new PartyRemoved(p.Id));
            return;
        }
        p.Phase = PartyPhase.Returning;
        p.Path = null;
        var f = w.Diplomacy.Get(p.Faction);
        switch (p.Kind)
        {
            case PartyKind.Guest when f is not null && w.Defs.Factions.First(x => x.Id == p.Faction).Specialist is { } guest:
                p.Phase = PartyPhase.Staying;
                p.Until = w.Day + d.Deals.GuestStayDays;
                p.FedDay = w.Day;
                if (guest.Scout) foreach (var other in w.Diplomacy.Factions) FactionLore.Learn(w, other);
                w.Log(LogEntry.Diplomacy, $"{guest.Name} ({DiplomacyRules.Name(w, f.Id)}) гостює у вас до дня {p.Until + 1}: {guest.Does}.", new EventPlace(p.Position), major: true);
                c.Events.Publish(new DiplomacyChanged());
                break;
            case PartyKind.Envoy when f is not null:
                Deliver(c, p, f);
                break;
            case PartyKind.Army when f is not null && p.Target is { } t && w.Diplomacy.Get(t) is { } target && PartyRules.AtWar(w, p.Faction, t):
                DiplomacySystem.LogStrike(w, f, target, p.Members.Count);
                c.Events.Publish(new DiplomacyChanged());
                break;
        }
    }

    /// <summary>A guest goes to the places of its trade, eats from the stores and leaves when its days are over.</summary>
    private static void Stay(SimContext c, Party p)
    {
        var w = c.World;
        if (w.Day >= p.Until)
        {
            // Whoever went hungry has left already: this one was fed every day.
            var guest = w.Defs.Factions.First(f => f.Id == p.Faction).Specialist;
            var thanks = guest is null ? "" : DealRules.Thanks(w, p, guest);
            w.Log(LogEntry.Diplomacy, $"{guest?.Name} дякує за гостину" + (thanks.Length == 0 ? "" : $", {thanks}") + " і вирушає додому.", new EventPlace(p.Position), major: thanks.Length > 0);
            Leave(w, p);
            return;
        }
        if (w.Day > p.FedDay)
        {
            p.FedDay = w.Day;
            var need = w.Defs.Needs[w.Defs.NeedIndex(w.Defs.NeedSettings.FoodNeed)].DecayPerDay;
            if (EmbassyRules.Food(w, need) is { } food)
                foreach (var (resource, n) in food) w.TakeFromStorages(resource, n, p.Position);
            else
            {
                if (w.Diplomacy.Get(p.Faction) is { } f) FactionLore.Remember(w, f, DeedKind.GuestHungry, w.Defs.Diplomacy.Deals.GuestHungryAttitude);
                w.Log(LogEntry.Diplomacy, $"Гостя не нагодували: {DiplomacyRules.Name(w, p.Faction)} ображається.", new EventPlace(p.Position), bad: true, major: true);
                Leave(w, p);
                return;
            }
        }
        if (DealRules.PlaceOf(w, p) is { } place && p.Position.DistanceTo(place) > ArriveDistance) MoveTo(c, p, place);
    }

    private static void Leave(GameWorld w, Party p)
    {
        p.Phase = PartyPhase.Returning;
        p.StartDay = w.Day;
        p.Path = null;
    }

    /// <summary>The envoy hands its message over: from now on the player can answer it.</summary>
    private static void Deliver(SimContext c, Party p, Faction f)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (p.Request is { } request && f.Stance == Stance.Peace
            && (request.Kind != RequestKind.Support || (request.Against is { } a && f.AtWarWith == a)))
        {
            request.Id = w.Diplomacy.NextId++;
            request.Until = w.Day + (request.Kind == RequestKind.Tribute && DiplomacyRules.Def(w, f).Horde ? d.Deals.HordeAnswerDays : d.RequestDays);
            w.Diplomacy.Requests.Add(request);
            w.Log(LogEntry.Diplomacy, DiplomacyRules.RequestText(w, request), DiplomacyRules.RoadPlace(w, f.Id));
            c.Events.Publish(new RequestReceived(request.Id));
            c.Events.Publish(new DiplomacyChanged());
        }
        if (p.Offer is { } offer && (offer.Kind == OfferKind.Peace) == (f.Stance == Stance.War))
        {
            offer.Id = w.Diplomacy.NextId++;
            offer.Until = w.Day + d.OfferDays;
            w.Diplomacy.Offers.Add(offer);
            w.Log(LogEntry.Diplomacy, DiplomacyRules.OfferText(w, offer), DiplomacyRules.RoadPlace(w, f.Id));
            c.Events.Publish(new OfferReceived(offer.Id));
            c.Events.Publish(new DiplomacyChanged());
        }
        p.Request = null;
        p.Offer = null;
    }

    private static void MoveTo(SimContext c, Party p, Vec2 goal)
    {
        var w = c.World;
        p.RepathTimer -= c.Dt;
        if (p.Path is null || p.RepathTimer <= 0 && goal.DistanceTo(p.PathGoal) > 2)
        {
            p.Path = Pathfinder.FindPath(w.Nav, p.Position, goal);
            p.PathIndex = 0;
            p.PathGoal = goal;
            p.RepathTimer = RepathSeconds;
            if (p.Path is null)
            {
                // Cannot get there (walled in, water): give up and go home; if home is cut off too, vanish.
                if (p.Phase == PartyPhase.Staying) return;
                if (p.Phase == PartyPhase.Going) p.Phase = PartyPhase.Returning;
                else
                {
                    w.Diplomacy.Parties.Remove(p);
                    c.Events.Publish(new PartyRemoved(p.Id));
                }
                return;
            }
        }
        (p.Position, p.PathIndex) = Walker.Walk(w.Nav, p.Position, p.Path, p.PathIndex, PartyRules.Speed(w, p.Faction) * c.Dt);
    }
}
