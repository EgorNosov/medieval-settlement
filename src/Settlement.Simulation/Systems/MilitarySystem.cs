using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Military;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Soldiers and towers. A soldier is "on duty" while its squad has an order or an enemy is within
/// its aggro radius; then this system moves it and makes it fight, otherwise it lives like any
/// settler (<see cref="SettlerSystem"/> skips soldiers on duty). Orders:
///   Move — walk to the point ignoring enemies, then Guard it;
///   Guard — fight enemies near the post (within the guard radius), then return to it;
///   Attack — chase one enemy; when it is gone, Guard where the squad stands;
///   Hold — stand still, hit only enemies within weapon range;
///   Retreat — go to the barracks without fighting, then no order;
///   Garrison — enter a tower; towers shoot the nearest enemy in range, damage per soldier inside.
/// Squad members take places in a ring around the order point.
/// </summary>
public sealed class MilitarySystem : ISimulationSystem
{
    private const double RepathSeconds = 1.0;
    private const double ArriveDistance = 1.0;
    private const double SlotSpacing = 1.6;

    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        foreach (var squad in w.Squads.Values)
        {
            for (var i = 0; i < squad.Members.Count; i++)
                if (w.GetSettler(squad.Members[i]) is { Soldier: not null } s)
                    Act(c, s, squad, i);
            // A squad with nothing left to do drops its order (Move becomes Guard on arrival elsewhere).
            if (squad.Order.Kind == OrderKind.Attack && (squad.Order.Enemy is not { } id || w.GetEnemy(id) is null))
                squad.Order = new SquadOrder(OrderKind.Guard) { Point = Centre(w, squad) };
        }
        Towers(c);
    }

    private static Vec2 Centre(GameWorld w, Squad squad)
    {
        var members = squad.Members.Select(w.GetSettler).OfType<Settler>().ToList();
        if (members.Count == 0) return Vec2.Zero;
        return new Vec2(members.Average(s => s.Position.X), members.Average(s => s.Position.Y));
    }

    private static void Act(SimContext c, Settler s, Squad squad, int slot)
    {
        var w = c.World;
        var soldier = s.Soldier!;
        var unit = w.Defs.Unit(soldier.Unit);
        var order = squad.Order;
        soldier.Cooldown = Math.Max(0, soldier.Cooldown - c.Dt);

        if (soldier.GarrisonedIn is { } tower)
        {
            // Inside a tower until the squad gets another order.
            if (order.Kind == OrderKind.Garrison && order.Building == tower && w.GetBuilding(tower) is not null)
            {
                soldier.OnDuty = true;
                s.Activity = SettlerActivity.Garrisoned;
                return;
            }
            LeaveTower(w, s);
        }

        var target = ChooseTarget(w, s, unit, order);
        var onDuty = order.Kind != OrderKind.None || target is not null;
        if (!onDuty)
        {
            soldier.OnDuty = false;
            soldier.Target = null;
            return;
        }
        if (!soldier.OnDuty)
        {
            // Taking over from the settler system: drop whatever the settler was doing.
            w.AbortPlan(s);
            soldier.OnDuty = true;
        }
        s.PreviousPosition = s.Position;
        soldier.Target = target?.Id;

        if (target is not null)
        {
            s.Activity = SettlerActivity.Fighting;
            if (target.Position.DistanceTo(s.Position) <= unit.Range) Hit(c, s, unit, target);
            else if (order.Kind != OrderKind.Hold) MoveTo(c, s, unit, target.Position);
            return;
        }

        switch (order.Kind)
        {
            case OrderKind.Hold:
                s.Activity = SettlerActivity.Waiting;
                break;
            case OrderKind.Move:
            case OrderKind.Guard:
            {
                var spot = Slot(w, order.Point, slot);
                if (s.Position.DistanceTo(spot) > ArriveDistance)
                {
                    s.Activity = SettlerActivity.Marching;
                    MoveTo(c, s, unit, spot);
                }
                else s.Activity = SettlerActivity.Waiting;
                if (order.Kind == OrderKind.Move && Arrived(w, squad)) squad.Order = order with { Kind = OrderKind.Guard };
                break;
            }
            case OrderKind.Retreat:
            {
                var home = w.AccessPoint(squad.Home) ?? order.Point;
                var spot = Slot(w, home, slot);
                if (s.Position.DistanceTo(spot) > ArriveDistance) { s.Activity = SettlerActivity.Marching; MoveTo(c, s, unit, spot); }
                else if (Arrived(w, squad)) squad.Order = SquadOrder.None;
                break;
            }
            case OrderKind.Garrison when order.Building is { } towerId && w.GetBuilding(towerId) is { } towerBuilding:
            {
                var state = w.GetState(towerId)!;
                var def = w.Defs.Building(towerBuilding.DefId);
                if (def.Defense is null || !w.IsComplete(towerId) || state.Garrison.Count >= def.Defense.Garrison)
                {
                    // No room (or no tower): guard the tower instead.
                    var spot = Slot(w, w.AccessPoint(towerId) ?? towerBuilding.Position, slot);
                    if (s.Position.DistanceTo(spot) > ArriveDistance) MoveTo(c, s, unit, spot);
                    s.Activity = SettlerActivity.Waiting;
                    break;
                }
                var door = w.AccessPoint(towerId) ?? towerBuilding.Position;
                if (s.Position.DistanceTo(door) > w.Defs.Population.InteractDistance)
                {
                    s.Activity = SettlerActivity.Marching;
                    MoveTo(c, s, unit, door);
                    break;
                }
                state.Garrison.Add(s.Id);
                soldier.GarrisonedIn = towerId;
                s.Position = s.PreviousPosition = towerBuilding.Position;
                s.Activity = SettlerActivity.Garrisoned;
                break;
            }
            default:
                squad.Order = SquadOrder.None;
                break;
        }
    }

    /// <summary>All members (still alive and not in a tower) stand near their places.</summary>
    private static bool Arrived(GameWorld w, Squad squad)
    {
        var point = squad.Order.Kind == OrderKind.Retreat ? w.AccessPoint(squad.Home) ?? squad.Order.Point : squad.Order.Point;
        for (var i = 0; i < squad.Members.Count; i++)
            if (w.GetSettler(squad.Members[i]) is { Soldier.GarrisonedIn: null } s && s.Position.DistanceTo(Slot(w, point, i)) > ArriveDistance * 2)
                return false;
        return true;
    }

    /// <summary>Place of the member in a ring around the point, nudged onto walkable ground.</summary>
    private static Vec2 Slot(GameWorld w, Vec2 point, int index)
    {
        if (index == 0) return point;
        var ring = 1 + (index - 1) / 6;
        var angle = (index - 1) % 6 * Math.PI / 3 + ring * 0.5;
        var p = point + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (SlotSpacing * ring);
        return w.Map.InWorldBounds(p) && w.Nav.IsWalkable(p) ? p : point;
    }

    private static Enemy? ChooseTarget(GameWorld w, Settler s, UnitDef unit, SquadOrder order)
    {
        switch (order.Kind)
        {
            case OrderKind.Retreat:
            case OrderKind.Move:
            case OrderKind.Garrison:
                return null;
            case OrderKind.Attack:
                return order.Enemy is { } id ? w.GetEnemy(id) : null;
        }
        var reach = order.Kind == OrderKind.Hold ? unit.Range : w.Defs.Military.AggroRadius;
        var region = w.Nav.RegionOf(s.Position);
        return w.Enemies
            .Where(e => e.Position.DistanceTo(s.Position) <= reach)
            .Where(e => order.Kind != OrderKind.Guard || e.Position.DistanceTo(order.Point) <= w.Defs.Military.GuardRadius)
            // Archers shoot over obstacles; others must be able to walk there.
            .Where(e => unit.Range > 3 || w.Nav.RegionOf(e.Position) == region)
            .OrderBy(e => e.Position.DistanceTo(s.Position)).ThenBy(e => e.Id)
            .FirstOrDefault();
    }

    private static void Hit(SimContext c, Settler s, UnitDef unit, Enemy target)
    {
        var soldier = s.Soldier!;
        if (soldier.Cooldown > 0) return;
        soldier.Cooldown = unit.Cooldown;
        var w = c.World;
        var def = w.Defs.Enemy(target.DefId);
        target.Hp -= Combat.Damage(unit.Attack, def.Defense, w.CoverAt(target.Position), w.Defs.Military.MinDamage);
        if (target.Hp <= 0) Kill(c, target);
    }

    /// <summary>Removes a dead enemy; goods it carried go back to the nearest storages.</summary>
    internal static void Kill(SimContext c, Enemy target)
    {
        var w = c.World;
        if (!w.RemoveEnemy(target.Id)) return;
        if (target.LootResource is { } res && target.LootAmount > 0) w.AddToStorages(res, target.LootAmount, target.Position);
        if (w.Raids.FirstOrDefault(r => r.Id == target.Raid) is { } raid) raid.Killed++;
        c.Events.Publish(new EnemyKilled(target.Id, target.DefId));
        c.Events.Publish(new EnemyRemoved(target.Id));
    }

    private static void Towers(SimContext c)
    {
        var w = c.World;
        if (w.EnemyCount == 0) return;
        foreach (var b in w.Buildings)
        {
            if (w.Defs.Building(b.DefId).Defense is not { } defense) continue;
            var state = w.GetState(b.Id)!;
            state.DefenseCooldown = Math.Max(0, state.DefenseCooldown - c.Dt);
            if (state.Garrison.Count == 0 || state.DefenseCooldown > 0 || !w.IsComplete(b.Id)) continue;
            var target = w.Enemies
                .Where(e => e.Position.DistanceTo(b.Position) <= defense.Range)
                .OrderBy(e => e.Position.DistanceTo(b.Position)).ThenBy(e => e.Id)
                .FirstOrDefault();
            if (target is null) continue;
            state.DefenseCooldown = defense.Cooldown;
            var def = w.Defs.Enemy(target.DefId);
            target.Hp -= Combat.Damage(defense.Damage * state.Garrison.Count, def.Defense, w.CoverAt(target.Position), w.Defs.Military.MinDamage);
            if (target.Hp <= 0) Kill(c, target);
        }
    }

    private static void LeaveTower(GameWorld w, Settler s)
    {
        var tower = s.Soldier!.GarrisonedIn!.Value;
        w.GetState(tower)?.Garrison.Remove(s.Id);
        s.Soldier.GarrisonedIn = null;
        s.Position = s.PreviousPosition = w.AccessPoint(tower) ?? s.Position;
    }

    private static void MoveTo(SimContext c, Settler s, UnitDef unit, Vec2 goal)
    {
        var w = c.World;
        var soldier = s.Soldier!;
        soldier.RepathTimer -= c.Dt;
        if (s.Path is null || soldier.RepathTimer <= 0 || goal.DistanceTo(soldier.PathGoal) > 2)
        {
            s.Path = Pathfinder.FindPath(w.Nav, s.Position, goal);
            s.PathIndex = 0;
            soldier.PathGoal = goal;
            soldier.RepathTimer = RepathSeconds;
            if (s.Path is null) return;
        }
        var race = w.Defs.Race(s.RaceId);
        var budget = w.Defs.Population.WalkSpeed * race.SpeedMultiplier * unit.Speed * w.WalkSpeedFactor * c.Dt;
        (s.Position, s.PathIndex) = Walker.Walk(w.Nav, s.Position, s.Path, s.PathIndex, budget);
    }
}
