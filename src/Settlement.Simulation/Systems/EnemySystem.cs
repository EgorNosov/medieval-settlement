using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Military;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Enemy behaviour. Every enemy first fights any settler or soldier within its aggro radius that it
/// can reach (hidden settlers and garrisoned soldiers cannot be reached). Otherwise:
///   raiders walk to the nearest storage with goods, fill their sacks and run back to the map edge;
///   predators hunt the nearest settler they can reach, lonely ones first, and never dare a large company;
///   monsters smash the nearest building;
///   thieves sneak to the nearest storage, fill a sack for long and go; they fight and scare nobody.
/// Walls and closed gates are not walkable for enemies: when the goal is behind them, they attack the
/// wall or gate that is closest to their way. A raid runs away when its strength falls below the
/// enemy's <c>fleeBelow</c> share or after <c>maxStaySeconds</c>; enemies that reach the edge leave.
/// </summary>
public sealed class EnemySystem : ISimulationSystem
{
    private const double RepathSeconds = 1.0;
    private const double ExitDistance = 2.0;

    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (w.Raids.Count == 0) return;
        var now = c.Tick * c.Dt;

        foreach (var raid in w.Raids.ToList())
        {
            var alive = raid.Members.Select(w.GetEnemy).OfType<Enemy>().ToList();
            if (alive.Count == 0)
            {
                w.Raids.Remove(raid);
                var escaped = raid.InitialCount - raid.Killed;
                if (w.Defs.Enemy(raid.Enemy).Behavior == EnemyBehavior.Thief) { TheftOver(c, raid); continue; }
                var stolen = raid.Stolen.Count == 0 ? "нічого" : string.Join(", ", raid.Stolen.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"));
                w.Log(raid.EventId, $"Напад відбито: вбито {raid.Killed}, втекло {escaped}, вкрадено: {stolen}.");
                c.Events.Publish(new RaidEnded(raid.Id, raid.Killed, escaped, raid.Stolen));
                continue;
            }
            if (raid.Phase == RaidPhase.Leaving) continue;
            var def = w.Defs.Enemy(raid.Enemy);
            if (def.Behavior == EnemyBehavior.Thief && raid.StartSeconds + (def.MaxStaySeconds > 0 ? def.MaxStaySeconds : w.Defs.Threats.MaxStaySeconds) >= now) continue; // each goes home by itself
            var strength = alive.Sum(e => e.Hp) / (raid.InitialCount * w.EnemyMaxHp(alive[0]));
            var looted = def.Loot > 0 && alive.All(e => e.LootAmount > 0);
            var maxStay = def.MaxStaySeconds > 0 ? def.MaxStaySeconds : w.Defs.Threats.MaxStaySeconds;
            if (strength < def.FleeBelow || now - raid.StartSeconds > maxStay || looted)
            {
                raid.Phase = RaidPhase.Leaving;
                foreach (var e in alive) e.Leaving = true;
            }
        }

        foreach (var e in w.Enemies.ToList()) Act(c, e);
    }

    /// <summary>The last thief of a night is caught (what they had went back to the stores) or away.</summary>
    private static void TheftOver(SimContext c, Raid raid)
    {
        var w = c.World;
        var gang = raid.Faction is { } id ? DiplomacyRules.Name(w, id) : "";
        if (raid.Stolen.Count > 0 && raid.Faction is { } robbed && w.Diplomacy.Get(robbed) is { } rich)
            rich.Wealth += raid.Stolen.Sum(kv => kv.Value * (kv.Key == w.Defs.Trade.Currency ? 1 : w.Defs.Resource(kv.Key).Price));
        if (raid.Stolen.Count > 0)
            w.Log(LogEntry.Theft, $"Злодій утік. Обікрали склад: {string.Join(", ", raid.Stolen.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"))} ({gang}).", new EventPlace(raid.Exit), bad: true, major: true);
        else if (raid.Killed > 0)
        {
            if (raid.Faction is { } f && w.Diplomacy.Get(f) is { } faction) FactionLore.Remember(w, faction, Diplomacy.DeedKind.ThievesCaught, 0);
            w.Log(LogEntry.Theft, $"Злодія спіймано, крадене повернуто ({gang}).", major: true);
        }
        else w.Log(LogEntry.Theft, $"Злодій пішов ні з чим ({gang}).");
        c.Events.Publish(new RaidEnded(raid.Id, raid.Killed, raid.InitialCount - raid.Killed, raid.Stolen));
    }

    private static void Act(SimContext c, Enemy e)
    {
        var w = c.World;
        var def = w.Defs.Enemy(e.DefId);
        var raid = w.Raids.FirstOrDefault(r => r.Id == e.Raid);
        e.PreviousPosition = e.Position;
        e.Cooldown = Math.Max(0, e.Cooldown - c.Dt);
        e.TargetSettler = null;
        e.TargetBuilding = null;

        if (e.Leaving || raid is null)
        {
            var exit = raid?.Exit ?? e.Position;
            if (e.Position.DistanceTo(exit) <= ExitDistance || raid is null)
            {
                if (raid is not null && e.LootResource is { } res)
                    raid.Stolen[res] = raid.Stolen.GetValueOrDefault(res) + e.LootAmount;
                w.RemoveEnemy(e.Id);
                c.Events.Publish(new EnemyRemoved(e.Id));
                return;
            }
            MoveTo(c, e, def, exit);
            return;
        }

        // 1. Fight whoever is close.
        var region = w.EnemyNav.RegionOf(e.Position);
        var sight = w.InSight(def.AggroRadius); // fog hides people from them too
        var hunts = def.Behavior == EnemyBehavior.Predator;
        // Predators hunt anyone they can reach, however far, but shun company.
        var victim = def.Behavior == EnemyBehavior.Thief ? null : hunts
            ? AlarmRules.Prey(w, w.Settlers.Where(s => !EmbassyRules.LetsPass(w, e, s) && !s.Sheltered && w.EnemyNav.RegionOf(s.Position) == region), e.Position)
            : w.Settlers.Where(s => !EmbassyRules.LetsPass(w, e, s) && !s.Sheltered && s.Position.DistanceTo(e.Position) <= sight && w.EnemyNav.RegionOf(s.Position) == region)
            .OrderBy(s => FamilyRules.IsChild(w, s)) // children are never the first they go for (С3)
            .ThenBy(s => s.Position.DistanceTo(e.Position)).ThenBy(s => s.Id.Value)
            .FirstOrDefault();
        // Everybody out there keeps together: the beast prowls and waits for a lonely one.
        if (victim is null && hunts && w.Settlers.Any(s => !EmbassyRules.LetsPass(w, e, s) && !s.Sheltered && w.EnemyNav.RegionOf(s.Position) == region))
        {
            e.Stealing = 0;
            return;
        }
        if (victim is not null)
        {
            e.TargetSettler = victim.Id;
            e.Stealing = 0;
            if (victim.Position.DistanceTo(e.Position) <= w.InSight(def.Range)) HitSettler(c, e, def, victim);
            else MoveTo(c, e, def, victim.Position);
            return;
        }

        // 2. Raiders loot, monsters smash.
        Building? goal = def.Behavior switch
        {
            EnemyBehavior.Raider or EnemyBehavior.Thief => w.Storages()
                .Where(x => x.Storage.Total > 0)
                .Select(x => x.Building)
                .OrderBy(b => b.Position.DistanceTo(e.Position)).ThenBy(b => b.Id.Value)
                .FirstOrDefault(),
            EnemyBehavior.Monster => w.Buildings
                .Where(b => !w.Defs.Building(b.DefId).Walkable)
                .OrderBy(b => b.Position.DistanceTo(e.Position)).ThenBy(b => b.Id.Value)
                .FirstOrDefault(),
            _ => null,
        };
        if (goal is null)
        {
            // Nothing to do here (predator with nobody to hunt, raider with nothing to steal).
            e.Leaving = true;
            return;
        }

        var target = goal;
        if (w.EnemyApproach(goal.Id, e.Position) is null)
        {
            if (def.Behavior == EnemyBehavior.Thief) { e.Leaving = true; return; } // no way in: walls are good against thieves
            // Behind walls: break through the barrier that is closest to the way.
            target = w.Buildings
                .Where(b => w.Defs.Building(b.DefId) is { Wall: true } or { Gate: true } && w.EnemyApproach(b.Id, e.Position) is not null)
                .OrderBy(b => b.Position.DistanceTo(e.Position) + b.Position.DistanceTo(goal.Position)).ThenBy(b => b.Id.Value)
                .FirstOrDefault();
            if (target is null) { e.Leaving = true; return; }
        }
        e.TargetBuilding = target.Id;

        if (w.DistanceToBuilding(target, e.Position) > def.Range + 0.5)
        {
            e.Stealing = 0;
            if (w.EnemyApproach(target.Id, e.Position) is { } approach)
            {
                var from = e.Position;
                MoveTo(c, e, def, approach);
                // A slow monster stays among the houses as long as its data says: the way there is not counted,
                // or it would turn back halfway (a stuck one still leaves in time).
                if (def.Behavior == EnemyBehavior.Monster && e.Position != from && w.DistanceToBuilding(target, from) > def.AggroRadius)
                    raid.StartSeconds += c.Dt;
            }
            return;
        }

        if (target == goal && def.Behavior is EnemyBehavior.Raider or EnemyBehavior.Thief) Steal(c, e, def, goal);
        else HitBuilding(c, e, def, target);
    }

    private static void HitSettler(SimContext c, Enemy e, EnemyDef def, Settler victim)
    {
        if (e.Cooldown > 0) return;
        var w = c.World;
        e.Cooldown = def.Cooldown;
        var defense = w.StatsOf(victim)?.Defense ?? 0;
        if (w.HurtSettler(victim, Combat.Damage(w.EnemyAttack(e), defense, w.CoverAt(victim.Position), w.Defs.Military.MinDamage), def.Id))
            c.Events.Publish(new SettlerWounded(victim.Id, def.Id));
        if (victim.Health <= 0)
        {
            // Dead (the needs system removes it); a predator has had enough and goes.
            if (def.LeavesAfterKill) e.Leaving = true;
            return;
        }
        // A civilian strikes back with whatever is at hand (soldiers fight in the military system).
        if (victim.Soldier is null && w.Defs.Military.CivilianAttack > 0)
        {
            e.Hp -= Combat.Damage(w.AttackOf(victim), def.Defense, w.CoverAt(e.Position), w.Defs.Military.MinDamage);
            if (e.Hp <= 0) EnemyDeaths.Kill(c, e, victim);
        }
    }

    private static void HitBuilding(SimContext c, Enemy e, EnemyDef def, Building b)
    {
        if (e.Cooldown > 0) return;
        var w = c.World;
        e.Cooldown = def.Cooldown;
        var damage = Combat.Damage(w.EnemyAttack(e) * def.BuildingDamage, 0, 1, w.Defs.Military.MinDamage);
        if (!w.DamageBuilding(b.Id, damage)) return;
        var ruin = w.WreckBuilding(b.Id, def.Id);
        c.Events.Publish(new BuildingDestroyed(b.Id, b.DefId, def.Id));
        c.Events.Publish(new BuildingRemoved(b.Id));
        if (ruin is not null) c.Events.Publish(new RuinAppeared(b.Id)); // a wrecked wall is a breach now
    }

    private static void Steal(SimContext c, Enemy e, EnemyDef def, Building storage)
    {
        var w = c.World;
        e.Stealing += c.Dt;
        if (e.Stealing < (def.StealTime > 0 ? def.StealTime : w.Defs.Threats.StealTime)) return;
        var stock = w.GetState(storage.Id)!.Storage!;
        // The resource the storage holds most of (ties: definition order).
        var best = w.Defs.Resources
            .Select(r => (r.Id, Amount: stock.Available(r.Id)))
            .Where(x => x.Amount > 0)
            .OrderByDescending(x => x.Amount)
            .FirstOrDefault();
        if (best.Id is null) { e.Stealing = 0; return; }
        var taken = stock.TakeUnreserved(best.Id, def.Behavior == EnemyBehavior.Thief ? Math.Min(def.Loot, (int)Math.Ceiling(best.Amount * w.Defs.Diplomacy.Deals.TheftShare)) : def.Loot);
        e.LootResource = best.Id;
        e.LootAmount = taken;
        e.Leaving = true;
    }

    private static void MoveTo(SimContext c, Enemy e, EnemyDef def, Vec2 goal)
    {
        var w = c.World;
        e.RepathTimer -= c.Dt;
        if (e.Path is null || e.RepathTimer <= 0 || goal.DistanceTo(e.PathGoal) > 2)
        {
            e.Path = Pathfinder.FindPath(w.EnemyNav, e.Position, goal);
            e.PathIndex = 0;
            e.PathGoal = goal;
            e.RepathTimer = RepathSeconds;
            if (e.Path is null) return;
        }
        var budget = w.Defs.Population.WalkSpeed * w.EnemySpeed(e) * w.WalkSpeedFactor * c.Dt;
        (e.Position, e.PathIndex) = Walker.Walk(w.EnemyNav, e.Position, e.Path, e.PathIndex, budget);
    }
}
