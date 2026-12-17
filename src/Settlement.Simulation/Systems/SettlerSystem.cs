using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Settler behaviour. Each settler follows a plan (list of steps). When the plan is empty a new
/// one is chosen, in priority order:
///   1. unload anything carried into a storage;
///   2. a worker harvests for its workplace;
///   3. a free settler hauls materials to, or works on, a construction site;
///   4. otherwise rest at home (or wait).
/// Every claim (stock, space, deposit, site slot) is reserved while planning and released if the
/// plan fails, so settlers never compete for the same units.
/// </summary>
public sealed class SettlerSystem : ISimulationSystem
{
    private const int MaxStepsPerTick = 4;

    public int Interval => 1;

    public void Tick(SimContext c)
    {
        foreach (var s in c.World.Settlers)
        {
            s.PreviousPosition = s.Position;
            // A few instant steps (pick up, store…) may follow each other within one tick.
            for (var i = 0; i < MaxStepsPerTick; i++)
            {
                if (s.CurrentStep is null)
                {
                    // Plan finished: every claim should have been used; release any leftovers defensively.
                    c.World.AbortPlan(s);
                    Plan(c, s);
                }
                if (!Execute(c, s)) break;
            }
        }
    }

    // =====================================================================
    // Planning
    // =====================================================================

    private static void Plan(SimContext c, Settler s)
    {
        if (s.HasCargo && PlanUnload(c, s)) return;
        if (s.HasCargo) { Wait(c, s, SettlerActivity.Waiting); return; }

        if (s.Workplace is { } wp && c.World.IsComplete(wp))
        {
            PlanWork(c, s, wp);
            return;
        }

        if (s.Workplace is null && PlanConstruction(c, s)) return;
        PlanIdle(c, s);
    }

    private static bool PlanUnload(SimContext c, Settler s)
    {
        var w = c.World;
        foreach (var (b, storage) in w.StoragesByDistance(s.Position))
        {
            if (storage.FreeSpace < s.CargoAmount) continue;
            if (ReachableAccess(w, s, b.Id) is not { } access) continue;
            storage.ReserveIn(s.CargoAmount);
            s.Reservations.Add(new Reservation(ReservationKind.StorageIn) { Building = b.Id, Amount = s.CargoAmount });
            s.Plan.Add(Move(access, SettlerActivity.CarryingToStorage));
            s.Plan.Add(new TaskStep(StepKind.Store) { Building = b.Id, Resource = s.CargoResource, Amount = s.CargoAmount, Activity = SettlerActivity.CarryingToStorage });
            if (s.Workplace is { } wp && w.GetState(wp) is { } ws && ws.Status == WorkStatus.StorageFull) ws.Status = WorkStatus.Ok;
            return true;
        }
        if (s.Workplace is { } workplace && w.GetState(workplace) is { } state) state.Status = WorkStatus.StorageFull;
        return false;
    }

    private static void PlanWork(SimContext c, Settler s, BuildingId workplaceId)
    {
        var w = c.World;
        var building = w.GetBuilding(workplaceId)!;
        var def = w.Defs.Building(building.DefId);
        var state = w.GetState(workplaceId)!;

        if (def.Harvest is not { } harvest) { PlanIdle(c, s); return; }

        if (!w.Storages().Any(x => x.Storage.FreeSpace >= harvest.AmountPerTrip))
        {
            state.Status = WorkStatus.StorageFull;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }

        var cell = FindDeposit(w, building.Position, harvest.Radius, harvest.Resource, s.Position);
        if (cell is not { } target)
        {
            state.Status = WorkStatus.NoDeposits;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }

        state.Status = WorkStatus.Ok;
        w.Map.Deposits.Reserve(target.X, target.Y);
        s.Reservations.Add(new Reservation(ReservationKind.Deposit) { CellX = target.X, CellY = target.Y });
        s.Plan.Add(Move(w.Map.CellCenter(target.X, target.Y), SettlerActivity.GoingToWork));
        s.Plan.Add(new TaskStep(StepKind.Harvest)
        {
            Building = workplaceId, CellX = target.X, CellY = target.Y, Resource = harvest.Resource,
            Amount = Math.Min(harvest.AmountPerTrip, w.Defs.Population.CarryCapacity),
            Duration = harvest.WorkTime, Activity = SettlerActivity.Harvesting,
        });
    }

    /// <summary>Nearest unclaimed walkable deposit of the resource within the radius of the workplace.</summary>
    private static (int X, int Y)? FindDeposit(GameWorld w, Vec2 centre, double radius, string resourceId, Vec2 from)
    {
        var region = w.Nav.RegionOf(from);
        var resourceIndex = -1;
        for (var i = 0; i < w.Defs.Resources.Count; i++)
            if (w.Defs.Resources[i].Id == resourceId) resourceIndex = i;

        var (x0, y0) = w.Map.CellOf(new Vec2(centre.X - radius, centre.Y - radius));
        var (x1, y1) = w.Map.CellOf(new Vec2(centre.X + radius, centre.Y + radius));
        (int X, int Y)? best = null;
        var bestDistance = double.MaxValue;
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var d = w.Map.Deposits;
            if (!d.HasDeposit(x, y) || d.ResourceAt(x, y) != resourceIndex || d.IsReserved(x, y)) continue;
            if (w.Nav.RegionOf(x, y) != region || region < 0) continue;
            var p = w.Map.CellCenter(x, y);
            if (p.DistanceTo(centre) > radius) continue;
            var dist = p.DistanceTo(from);
            if (dist < bestDistance) { bestDistance = dist; best = (x, y); }
        }
        return best;
    }

    private static bool PlanConstruction(SimContext c, Settler s)
    {
        var w = c.World;
        var pop = w.Defs.Population;
        var sites = w.ConstructionSites()
            .OrderBy(x => x.Building.Position.DistanceTo(s.Position)).ThenBy(x => x.Building.Id.Value)
            .ToList();

        foreach (var (b, site) in sites)
        {
            var reachable = ReachableAccess(w, s, b.Id);
            w.GetState(b.Id)!.Unreachable = reachable is null;
            if (reachable is not { } siteAccess) continue;

            if (!site.AllDelivered)
            {
                foreach (var resource in site.Required.Keys)
                {
                    var wanted = Math.Min(site.Unclaimed(resource), pop.CarryCapacity);
                    if (wanted <= 0) continue;
                    foreach (var (storageBuilding, storage) in w.StoragesByDistance(s.Position))
                    {
                        var amount = Math.Min(wanted, storage.Available(resource));
                        if (amount <= 0) continue;
                        if (ReachableAccess(w, s, storageBuilding.Id) is not { } storageAccess) continue;

                        storage.ReserveOut(resource, amount);
                        site.ReserveDelivery(resource, amount);
                        s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = storageBuilding.Id, Resource = resource, Amount = amount });
                        s.Reservations.Add(new Reservation(ReservationKind.SiteDelivery) { Building = b.Id, Resource = resource, Amount = amount });
                        s.Plan.Add(Move(storageAccess, SettlerActivity.FetchingMaterials));
                        s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = storageBuilding.Id, Resource = resource, Amount = amount, Activity = SettlerActivity.FetchingMaterials });
                        s.Plan.Add(Move(siteAccess, SettlerActivity.DeliveringMaterials));
                        s.Plan.Add(new TaskStep(StepKind.Deliver) { Building = b.Id, Resource = resource, Amount = amount, Activity = SettlerActivity.DeliveringMaterials });
                        return true;
                    }
                }
                continue; // materials missing everywhere; try another site
            }

            var builders = w.Settlers.Count(o => o.Reservations.Any(r => r.Kind == ReservationKind.SiteBuilder && r.Building == b.Id));
            if (builders >= pop.MaxBuildersPerSite) continue;
            s.Reservations.Add(new Reservation(ReservationKind.SiteBuilder) { Building = b.Id });
            s.Plan.Add(Move(siteAccess, SettlerActivity.Building));
            s.Plan.Add(new TaskStep(StepKind.Build) { Building = b.Id, Activity = SettlerActivity.Building });
            return true;
        }
        return false;
    }

    private static void PlanIdle(SimContext c, Settler s)
    {
        var w = c.World;
        if (s.Home is { } home && w.IsComplete(home) && ReachableAccess(w, s, home) is { } access)
        {
            if (s.Position.DistanceTo(access) > w.Defs.Population.InteractDistance)
                s.Plan.Add(Move(access, SettlerActivity.GoingHome));
            s.Plan.Add(new TaskStep(StepKind.Wait) { Duration = w.Defs.Population.IdleWait, Activity = SettlerActivity.Resting });
            return;
        }
        Wait(c, s, SettlerActivity.Idle);
    }

    /// <summary>The building's entrance if the settler can walk there (same connected area), else null.</summary>
    private static Vec2? ReachableAccess(GameWorld w, Settler s, BuildingId id)
    {
        if (w.AccessPoint(id) is not { } access) return null;
        var region = w.Nav.RegionOf(s.Position);
        return region >= 0 && w.Nav.RegionOf(access) == region ? access : null;
    }

    private static void Wait(SimContext c, Settler s, SettlerActivity activity) =>
        s.Plan.Add(new TaskStep(StepKind.Wait) { Duration = c.World.Defs.Population.IdleWait, Activity = activity });

    private static TaskStep Move(Vec2 to, SettlerActivity activity) =>
        new(StepKind.MoveTo) { Point = to, Activity = activity };

    // =====================================================================
    // Execution. Returns true when the step finished this tick and the next may start.
    // =====================================================================

    private static bool Execute(SimContext c, Settler s)
    {
        var step = s.CurrentStep!;
        s.Activity = step.Activity;
        return step.Kind switch
        {
            StepKind.MoveTo => ExecuteMove(c, s, step),
            StepKind.Wait => ExecuteWait(c, s, step),
            StepKind.Harvest => ExecuteHarvest(c, s, step),
            StepKind.PickUp => AtBuilding(c, s, step) && ExecutePickUp(c, s, step),
            StepKind.Store => AtBuilding(c, s, step) && ExecuteStore(c, s, step),
            StepKind.Deliver => AtBuilding(c, s, step) && ExecuteDeliver(c, s, step),
            StepKind.Build => AtBuilding(c, s, step) && ExecuteBuild(c, s, step),
            _ => Fail(c, s),
        };
    }

    private static bool ExecuteMove(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (!s.StepStarted || s.Path is null || NextWaypointBlocked(w.Nav, s))
        {
            s.Path = Pathfinder.FindPath(w.Nav, s.Position, step.Point);
            s.PathIndex = 0;
            s.StepStarted = true;
            if (s.Path is null) return Fail(c, s);
        }

        var race = w.Defs.Race(s.RaceId);
        var budget = w.Defs.Population.WalkSpeed * race.SpeedMultiplier * c.Dt;
        while (budget > 1e-9 && s.PathIndex < s.Path.Count)
        {
            var (cx, cy) = w.Nav.CellOf(s.Position);
            var cost = w.Nav.IsWalkable(cx, cy) ? w.Nav.Cost(cx, cy) : 1f;
            var target = s.Path[s.PathIndex];
            var distance = s.Position.DistanceTo(target);
            var reach = budget / cost;
            if (reach >= distance)
            {
                s.Position = target;
                s.PathIndex++;
                budget -= distance * cost;
            }
            else
            {
                s.Position += (target - s.Position) * (reach / distance);
                budget = 0;
            }
        }

        if (s.PathIndex < s.Path.Count) return false;
        return Advance(s);
    }

    private static bool NextWaypointBlocked(NavGrid nav, Settler s) =>
        s.Path is { } p && s.PathIndex < p.Count && !nav.IsWalkable(p[s.PathIndex]);

    private static bool ExecuteWait(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        return s.Timer <= 1e-9 && Advance(s);
    }

    private static bool ExecuteHarvest(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (!w.Map.Deposits.HasDeposit(step.CellX, step.CellY)) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;

        var (taken, changed) = w.HarvestDeposit(step.CellX, step.CellY, step.Amount);
        Consume(w, s, ReservationKind.Deposit, null, null, step.CellX, step.CellY);
        if (taken > 0)
        {
            s.CargoResource = step.Resource;
            s.CargoAmount += taken;
        }
        if (changed) c.Events.Publish(new CellChanged(step.CellX, step.CellY));
        return Advance(s);
    }

    private static bool ExecutePickUp(SimContext c, Settler s, TaskStep step)
    {
        var storage = c.World.GetState(step.Building!.Value)?.Storage;
        if (storage is null) return Fail(c, s);
        storage.TakeReserved(step.Resource!, step.Amount);
        Consume(c.World, s, ReservationKind.StorageOut, step.Building, step.Resource);
        s.CargoResource = step.Resource;
        s.CargoAmount += step.Amount;
        return Advance(s);
    }

    private static bool ExecuteStore(SimContext c, Settler s, TaskStep step)
    {
        var storage = c.World.GetState(step.Building!.Value)?.Storage;
        if (storage is null || !s.HasCargo) return Fail(c, s);
        storage.StoreReserved(s.CargoResource!, step.Amount);
        Consume(c.World, s, ReservationKind.StorageIn, step.Building, null);
        s.CargoAmount -= step.Amount;
        if (s.CargoAmount <= 0) { s.CargoAmount = 0; s.CargoResource = null; }
        return Advance(s);
    }

    private static bool ExecuteDeliver(SimContext c, Settler s, TaskStep step)
    {
        var site = c.World.GetState(step.Building!.Value)?.Site;
        if (site is null || !s.HasCargo) return Fail(c, s);
        site.Deliver(step.Resource!, step.Amount);
        Consume(c.World, s, ReservationKind.SiteDelivery, step.Building, step.Resource);
        s.CargoAmount -= step.Amount;
        if (s.CargoAmount <= 0) { s.CargoAmount = 0; s.CargoResource = null; }
        return Advance(s);
    }

    private static bool ExecuteBuild(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        var state = w.GetState(id);
        if (state is null) return Fail(c, s);
        if (state.Site is null) // somebody else finished it
        {
            Consume(w, s, ReservationKind.SiteBuilder, id, null);
            return Advance(s);
        }
        if (!state.Site.AllDelivered) return Fail(c, s);

        if (state.Site.AddWork(c.Dt))
        {
            w.CompleteConstruction(id);
            c.Events.Publish(new BuildingCompleted(id));
            Consume(w, s, ReservationKind.SiteBuilder, id, null);
            return Advance(s);
        }
        return false;
    }

    /// <summary>
    /// Building steps need the settler at the entrance. If the building moved or the settler was
    /// pushed away, a walk is inserted first.
    /// </summary>
    private static bool AtBuilding(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (step.Building is not { } id || w.GetBuilding(id) is null) { Fail(c, s); return false; }
        if (w.AccessPoint(id) is not { } access) { Fail(c, s); return false; }
        if (s.Position.DistanceTo(access) <= w.Defs.Population.InteractDistance) return true;

        s.Plan.Insert(s.StepIndex, Move(access, step.Activity));
        s.StepStarted = false;
        s.Path = null;
        return false;
    }

    private static bool Advance(Settler s)
    {
        s.StepIndex++;
        s.StepStarted = false;
        s.Path = null;
        s.Timer = 0;
        return true;
    }

    /// <summary>Abandons the plan (releasing claims) and pauses briefly so failures do not spin.</summary>
    private static bool Fail(SimContext c, Settler s)
    {
        c.World.AbortPlan(s);
        Wait(c, s, SettlerActivity.Waiting);
        return false;
    }

    /// <summary>Removes a fulfilled reservation without releasing it (the goods already moved).</summary>
    private static void Consume(GameWorld w, Settler s, ReservationKind kind, BuildingId? building, string? resource, int x = 0, int y = 0)
    {
        var index = s.Reservations.FindIndex(r => r.Kind == kind
            && (building is null || r.Building == building)
            && (resource is null || r.Resource == resource)
            && (kind != ReservationKind.Deposit || (r.CellX == x && r.CellY == y)));
        if (index < 0) return;
        if (kind == ReservationKind.Deposit) w.Map.Deposits.Release(x, y);
        s.Reservations.RemoveAt(index);
    }
}
