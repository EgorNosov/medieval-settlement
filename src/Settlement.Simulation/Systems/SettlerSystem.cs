using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.Research;
using Settlement.Simulation.Resources;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Settler behaviour. Each settler follows a plan (list of steps). When the plan is empty a new
/// one is chosen, in priority order:
///   1. unload anything carried into a storage;
///   2. satisfy an urgent need (eat, drink, warm up at home, get clothes, have fun);
///      the wounded lie at home; the badly wounded are carried to the healer, the dead to a cemetery (stage С2);
///      on the day of memory everybody visits the graves;
///   3. a worker works for its workplace (harvest or recipe), fetching tools first if needed;
///   4. a free settler hauls materials to, or works on, a construction site;
///   5. otherwise rest at home (or wait).
/// Every claim (stock, space, deposit, site slot) is reserved while planning and released if the
/// plan fails, so settlers never compete for the same units.
/// </summary>
public sealed partial class SettlerSystem : ISimulationSystem
{
    private const int MaxStepsPerTick = 4;

    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var bells = AlarmRules.Tolling(c.World);
        foreach (var s in c.World.Settlers)
        {
            if (s.Carrier is not null)
            {
                BeCarried(c, s);
                continue;
            }
            if (s.Nursed)
            {
                BeNursed(c.World, s);
                continue;
            }
            // Soldiers on duty are moved by the military system.
            if (s.Soldier is { OnDuty: true }) continue;
            s.PreviousPosition = s.Position;
            if (!s.IsSoldier) React(c, s, bells);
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
        // Standing inside something built on top of us: nothing counts as reachable from a blocked
        // cell (and A* cannot leave a blocked area), so first walk straight out to the nearest free cell.
        if (!c.World.Nav.IsWalkable(s.Position) && NearestFreeCell(c.World, s.Position) is { } exit)
        {
            s.Plan.Add(Move(exit, SettlerActivity.Idle));
            s.Path = [exit];
            s.PathIndex = 0;
            s.StepStarted = true;
            return;
        }
        if (s.HasCargo)
        {
            if (PlanUnload(c, s)) return;
            if (!NeedsFreeHands(c.World, s))
            {
                // It drinks and eats with the load on its back, and waits for a place in the stores between.
                if (!PlanUrgentNeed(c, s)) Wait(c, s, SettlerActivity.Waiting);
                return;
            }
            DropCargo(s, s.CargoAmount); // nowhere to put it, and life is dearer: the load is lost
        }
        if (s.Embassy is { } embassy && c.World.Diplomacy.Embassies.FirstOrDefault(e => e.Id == embassy) is { } errand)
        {
            // To the end of the faction's road; the embassy system takes it from there.
            var road = c.World.Diplomacy.Find(errand.Faction)!.Home;
            if (s.Position.DistanceTo(road) > 1) s.Plan.Add(Move(road, SettlerActivity.Departing));
            else Wait(c, s, SettlerActivity.Departing);
            return;
        }
        // Somebody is on the way to carry it: it does not walk off.
        if (WoundRules.AwaitsBearer(c.World, s)) { Wait(c, s, SettlerActivity.AwaitingHelp); return; }
        if (WoundRules.NeedsHealer(s) && PlanTreatment(c, s)) return;
        var works = FamilyRules.CanWork(c.World, s);
        if (works && PlanRescue(c, s)) return;
        if (PlanUrgentNeed(c, s)) return;
        if (WoundRules.IsBedridden(s)) { PlanIdle(c, s, SettlerActivity.Recovering); return; }
        if (AgeRules.IsFading(s)) { PlanIdle(c, s, SettlerActivity.Fading); return; }
        if (FamilyRules.LiesIn(c.World, s)) { PlanIdle(c, s, SettlerActivity.LyingIn); return; }
        if (PlanFarewell(c, s)) return;
        if (PlanWedding(c, s)) return;
        if (PlanMemorial(c, s)) return;
        if (!works)
        {
            if (!PlanChildhood(c, s)) PlanIdle(c, s); // children stay about the house
            return;
        }
        if (c.World.BodyCount > 0 && s.Disease is null && PlanBurial(c, s)) return;

        if (s.Workplace is { } wp && c.World.IsComplete(wp))
        {
            PlanWork(c, s, wp);
            return;
        }

        if (s.Workplace is null && !s.IsSoldier && PlanConstruction(c, s)) return;
        PlanIdle(c, s);
    }

    /// <summary>Whether something cannot wait and cannot be done with a load in hand: to lie down, or to warm the home.</summary>
    private static bool NeedsFreeHands(GameWorld w, Settler s)
    {
        if (WoundRules.IsBedridden(s) || WoundRules.NeedsHealer(s) || AgeRules.IsFading(s) || FamilyRules.LiesIn(w, s)) return true;
        if (s.Home is not { } home || !w.IsComplete(home)) return false;
        for (var i = 0; i < w.Defs.Needs.Count; i++)
        {
            var need = w.Defs.Needs[i];
            if (need is { Kind: NeedKind.Consume, AtHome: true } && s.Needs[i] < need.SeekBelow
                && w.Defs.Resources.Any(r => r.Needs.ContainsKey(need.Id) && w.StockTotal(r.Id) > 0)) return true;
        }
        return false;
    }

    private static bool PlanUnload(SimContext c, Settler s)
    {
        var w = c.World;
        foreach (var (b, storage) in w.StoragesFor(s.CargoResource!, s.Position))
        {
            if (w.RoomFor(storage, s.CargoResource!) < s.CargoAmount) continue;
            if (ReachableAccess(w, s, b.Id) is not { } access) continue;
            storage.ReserveIn(s.CargoAmount);
            s.Reservations.Add(new Reservation(ReservationKind.StorageIn) { Building = b.Id, Resource = s.CargoResource, Amount = s.CargoAmount });
            s.Plan.Add(Move(access, SettlerActivity.CarryingToStorage));
            s.Plan.Add(new TaskStep(StepKind.Store) { Building = b.Id, Resource = s.CargoResource, Amount = s.CargoAmount, Activity = SettlerActivity.CarryingToStorage });
            if (s.Workplace is { } wp && w.GetState(wp) is { } ws && ws.Status == WorkStatus.StorageFull) ws.Status = WorkStatus.Ok;
            return true;
        }
        if (s.Workplace is { } workplace && w.GetState(workplace) is { } state) state.Status = WorkStatus.StorageFull;
        return false;
    }

    // ---------- Needs ----------

    /// <summary>Acts on the lowest active need that is below its threshold and can be satisfied now.</summary>
    private static bool PlanUrgentNeed(SimContext c, Settler s)
    {
        var needs = c.World.Defs.Needs;
        var order = Enumerable.Range(0, needs.Count)
            .Where(i => needs[i].Kind is NeedKind.Consume or NeedKind.Visit && s.Needs[i] < needs[i].SeekBelow
                && !(s.HasCargo && needs[i].AtHome)) // hands are full: nothing can be carried home
            .OrderBy(i => s.Needs[i]).ThenBy(i => i);
        foreach (var i in order)
            if (needs[i].Kind == NeedKind.Consume ? PlanConsume(c, s, needs[i]) : PlanVisit(c, s, needs[i]))
                return true;
        return false;
    }

    private static bool PlanConsume(SimContext c, Settler s, NeedDef need)
    {
        var w = c.World;
        Vec2? homeAccess = null;
        if (need.AtHome)
        {
            if (s.Home is not { } home || !w.IsComplete(home) || ReachableAccess(w, s, home) is not { } h) return false;
            homeAccess = h;
        }

        foreach (var (b, storage) in w.StoragesByDistance(s.Position))
        {
            // What goes bad first is eaten first; of what keeps, the most satisfying.
            ResourceDef? best = null;
            foreach (var r in w.Defs.Resources)
                if (r.Needs.TryGetValue(need.Id, out var v) && storage.Available(r.Id) > 0
                    && (best is null || (SpoilRules.Haste(w, r.Id), v).CompareTo((SpoilRules.Haste(w, best.Id), best.Needs[need.Id])) > 0))
                    best = r;
            if (best is null) continue;
            if (ReachableAccess(w, s, b.Id) is not { } access) continue;

            var value = best.Needs[need.Id];
            var time = w.Defs.Population.ConsumeTime;
            // What is used at home is carried by the armful, enough to fill the need: a log at a time, winter left no hour for work.
            var amount = homeAccess is null ? 1
                : Math.Clamp((int)Math.Ceiling((1 - s.Needs[w.Defs.NeedIndex(need.Id)]) / value), 1, Math.Min(storage.Available(best.Id), w.Defs.Population.CarryCapacity));
            storage.ReserveOut(best.Id, amount);
            s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = b.Id, Resource = best.Id, Amount = amount });
            s.Plan.Add(Move(access, SettlerActivity.GettingSupplies));
            if (homeAccess is { } ha)
            {
                s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = b.Id, Resource = best.Id, Amount = amount, Activity = SettlerActivity.GettingSupplies });
                s.Plan.Add(Move(ha, SettlerActivity.GoingHome));
                s.Plan.Add(new TaskStep(StepKind.UseCargo) { Building = s.Home, Need = need.Id, Value = value, Duration = time, Activity = SettlerActivity.Resting });
            }
            else
            {
                s.Plan.Add(new TaskStep(StepKind.Consume)
                {
                    Building = b.Id, Resource = best.Id, Amount = 1, Need = need.Id, Value = value, Duration = time,
                    Activity = SettlerActivity.Eating,
                });
            }
            return true;
        }
        return false;
    }

    private static bool PlanVisit(SimContext c, Settler s, NeedDef need)
    {
        var w = c.World;
        var place = w.Buildings
            .Where(b => w.Defs.Building(b.DefId).Services.ContainsKey(need.Id) && w.IsComplete(b.Id))
            .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value)
            .FirstOrDefault(b => ReachableAccess(w, s, b.Id) is not null);
        if (place is null) return false;
        var def = w.Defs.Building(place.DefId);
        s.Plan.Add(Move(ReachableAccess(w, s, place.Id)!.Value, SettlerActivity.Visiting));
        s.Plan.Add(new TaskStep(StepKind.Visit)
        {
            Building = place.Id, Need = need.Id, Value = def.Services[need.Id], Duration = def.ServiceTime,
            Activity = SettlerActivity.Visiting,
        });
        return true;
    }

    // ---------- Work ----------

    private static void PlanWork(SimContext c, Settler s, BuildingId workplaceId)
    {
        var w = c.World;
        var building = w.GetBuilding(workplaceId)!;
        var def = w.Defs.Building(building.DefId);
        var state = w.GetState(workplaceId)!;
        if (state.Paused || w.IsStockLimitReached(workplaceId)) { Wait(c, s, SettlerActivity.Waiting); return; }

        // Tools: required ones are a must; elsewhere a worker takes one if any are spare.
        if (!s.HasTools && (def.Harvest is not null || def.Farming is not null || w.Defs.RecipeFor(def.Id) is not null))
        {
            if ((def.ToolsRequired || SpareTools(w) > 0) && PlanEquip(c, s)) return;
            if (def.ToolsRequired)
            {
                state.Status = WorkStatus.NoTools;
                Wait(c, s, SettlerActivity.Waiting);
                return;
            }
        }

        if (def.Harvest is { } harvest) PlanHarvest(c, s, workplaceId, building, state, harvest);
        else if (def.Farming is { } farming) PlanFarming(c, s, building, state, farming);
        else if (def.Research is { } research) PlanResearch(c, s, building, state, research);
        else if (def.Healing is { } healing) PlanHealer(c, s, building, state, healing);
        else if (w.Defs.RecipeFor(def.Id) is { } recipe) PlanProduction(c, s, building, state, recipe);
        else PlanIdle(c, s);
    }

    /// <summary>
    /// Tools in storage beyond what workers of tool-only buildings still need: only these may be
    /// taken just for the speed bonus.
    /// </summary>
    private static int SpareTools(GameWorld w)
    {
        var tool = w.Defs.Population.ToolResource;
        var needed = w.Buildings
            .Where(b => w.Defs.Building(b.DefId).ToolsRequired && w.IsComplete(b.Id))
            .Sum(b => w.GetState(b.Id)!.Workers.Count(id => w.GetSettler(id) is { HasTools: false }));
        return w.Storages().Sum(x => x.Storage.Available(tool)) - needed;
    }

    private static bool PlanEquip(SimContext c, Settler s)
    {
        var w = c.World;
        var tool = w.Defs.Population.ToolResource;
        foreach (var (b, storage) in w.StoragesByDistance(s.Position))
        {
            if (storage.Available(tool) <= 0 || ReachableAccess(w, s, b.Id) is not { } access) continue;
            storage.ReserveOut(tool, 1);
            s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = b.Id, Resource = tool, Amount = 1 });
            s.Plan.Add(Move(access, SettlerActivity.GettingSupplies));
            s.Plan.Add(new TaskStep(StepKind.Equip) { Building = b.Id, Resource = tool, Amount = 1, Activity = SettlerActivity.GettingSupplies });
            return true;
        }
        return false;
    }

    private static void PlanHarvest(SimContext c, Settler s, BuildingId workplaceId, Building building, BuildingState state, HarvestDef harvest)
    {
        var w = c.World;
        // The first of them looks after the marked grove; the others too when there is nothing else to do.
        var planter = state.Workers.Count > 0 && state.Workers[0] == s.Id;
        if (planter && PlanPlanting(w, s, workplaceId, building, state, harvest)) return;
        if (w.IsHarvestBlocked(harvest.Resource))
        {
            state.Status = WorkStatus.OutOfSeason;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }
        if (!w.Storages().Any(x => w.RoomFor(x.Storage, harvest.Resource) >= harvest.AmountPerTrip))
        {
            if (PlanPlanting(w, s, workplaceId, building, state, harvest)) return;
            state.Status = WorkStatus.StorageFull;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }

        // In the season of beasts next to a mate already on the way, else the nearest.
        var cell = FindDeposit(w, building.Position, harvest.Radius, harvest.Resource, s.Position, MateAt(w, s, state));
        if (cell is not { } target)
        {
            if (PlanPlanting(w, s, workplaceId, building, state, harvest)) return;
            state.Status = WorkStatus.NoDeposits;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }

        state.Status = WorkStatus.Ok;
        if (WaitForCompany(c, s, building, state)) return;
        w.Map.Deposits.Reserve(target.X, target.Y);
        s.Reservations.Add(new Reservation(ReservationKind.Deposit) { CellX = target.X, CellY = target.Y });
        s.Plan.Add(Move(w.Map.CellCenter(target.X, target.Y), SettlerActivity.GoingToWork));
        s.Plan.Add(new TaskStep(StepKind.Harvest)
        {
            Building = workplaceId, CellX = target.X, CellY = target.Y, Resource = harvest.Resource,
            Amount = Math.Min(harvest.AmountPerTrip + w.Combos.BonusOf(workplaceId).Carry, w.CarryCapacityOf(workplaceId)),
            Duration = harvest.WorkTime, Activity = SettlerActivity.Harvesting,
        });
    }

    /// <summary>Goes to plant the nearest bare cell of a marked grove (factions stage Ф5); false when there is none.</summary>
    private static bool PlanPlanting(GameWorld w, Settler s, BuildingId workplaceId, Building building, BuildingState state, HarvestDef harvest)
    {
        var deposits = w.Map.Deposits;
        if (deposits.Grove.Count == 0 || w.Regrowth(harvest.Resource) is not { } rule) return false;
        var region = w.Nav.RegionOf(s.Position);
        var target = deposits.Grove.Select(i => (X: i % deposits.Width, Y: i / deposits.Width))
            .Where(p => !deposits.HasSapling(p.X, p.Y) && !deposits.HasDeposit(p.X, p.Y) && !deposits.IsReserved(p.X, p.Y) && region >= 0 && w.Nav.RegionOf(p.X, p.Y) == region)
            .Select(p => (p.X, p.Y, At: w.Map.CellCenter(p.X, p.Y))).Where(p => p.At.DistanceTo(building.Position) <= harvest.Radius)
            .OrderBy(p => p.At.DistanceTo(s.Position)).ThenBy(p => p.Y).ThenBy(p => p.X)
            .Cast<(int X, int Y, Vec2 At)?>().FirstOrDefault(p => w.IsFreeOf(p!.Value.X, p.Value.Y, rule));
        if (target is not { } cell) return false;
        state.Status = WorkStatus.Ok;
        deposits.Reserve(cell.X, cell.Y);
        s.Reservations.Add(new Reservation(ReservationKind.Deposit) { CellX = cell.X, CellY = cell.Y });
        s.Plan.Add(Move(cell.At, SettlerActivity.GoingToWork));
        s.Plan.Add(new TaskStep(StepKind.Plant)
        {
            Building = workplaceId, CellX = cell.X, CellY = cell.Y, Resource = harvest.Resource, Duration = rule.PlantTime, Activity = SettlerActivity.Sowing,
        });
        return true;
    }

    /// <summary>
    /// Farm work on the fields within the farm radius: reap a ripe field first (the harvest goes to
    /// storage on the next plan), otherwise sow a fallow one if its crop may be sown this season.
    /// </summary>
    private static void PlanFarming(SimContext c, Settler s, Building farm, BuildingState state, FarmingDef farming)
    {
        var w = c.World;
        var carry = w.CarryCapacityOf(farm.Id);
        var fields = w.Buildings
            .Where(b => w.GetState(b.Id)?.Field is { Claimed: false } && b.Position.DistanceTo(farm.Position) <= farming.Radius)
            .OrderBy(b => b.Position.DistanceTo(farm.Position)).ThenBy(b => b.Id.Value)
            .ToList();
        bool Room(string resource) => w.Storages().Any(x => w.RoomFor(x.Storage, resource) >= carry);
        var storageFull = false;

        Building? target = null;
        TaskStep? work = null;
        foreach (var b in fields)
        {
            var field = w.GetState(b.Id)!.Field!;
            if (field.Stage != FieldStage.Ripe || ReachableAccess(w, s, b.Id) is null) continue;
            var crop = w.Defs.Crop(field.Growing!);
            if (!Room(crop.Resource)) { storageFull = true; continue; }
            target = b;
            work = new TaskStep(StepKind.Reap)
            {
                Building = b.Id, Resource = crop.Resource, Amount = Math.Min(carry, field.Remaining),
                Duration = crop.HarvestWork, Activity = SettlerActivity.Reaping,
            };
            break;
        }
        if (target is null)
        {
            var season = w.Season.Id;
            bool? enoughFood = null;
            foreach (var b in fields)
            {
                var field = w.GetState(b.Id)!.Field!;
                if (field.Stage != FieldStage.Fallow || field.Resting || ReachableAccess(w, s, b.Id) is null) continue;
                var crop = w.Defs.Crop(field.Crop);
                if (!crop.SowSeasons.Contains(season)) continue;
                // Stock limit: no new sowing of a crop the settlement already holds enough of.
                // A farm left to itself sows food by what the people need until next year's harvest.
                if (state.AutoLimit && w.Defs.FoodWorth(crop.Resource) > 0)
                {
                    if (enoughFood ??= FoodOutlookRules.HasEnoughSown(w)) continue;
                }
                else if (state.StockLimit is { } limit && w.StockTotal(crop.Resource) >= limit) continue;
                // What the winter would kill unripe is not worth the seed.
                if (!FoodOutlookRules.WouldRipen(w, crop)) continue;
                target = b;
                work = new TaskStep(StepKind.Sow)
                {
                    Building = b.Id, Resource = crop.Id, Duration = crop.SowWork * field.AreaM2 / 100, Amount = SoilRules.SeedFor(w.Defs, crop, field.AreaM2),
                    Activity = SettlerActivity.Sowing,
                };
                break;
            }
        }
        if (target is null || work is null)
        {
            state.Status = storageFull ? WorkStatus.StorageFull : WorkStatus.NoFieldWork;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }

        state.Status = WorkStatus.Ok;
        w.GetState(target.Id)!.Field!.Claimed = true;
        s.Reservations.Add(new Reservation(ReservationKind.FieldWork) { Building = target.Id });
        if (work is { Kind: StepKind.Sow, Amount: > 0 }) FetchSeed(w, s, target, w.Defs.Crop(work.Resource!).Resource, work.Amount);
        s.Plan.Add(Move(w.AccessPoint(target.Id)!.Value, SettlerActivity.GoingToWork));
        s.Plan.Add(work);
    }

    /// <summary>The sower fetches the seed on the way (stage С1): all of it from the nearest store that has it, else what the fullest one has.</summary>
    private static void FetchSeed(GameWorld w, Settler s, Building field, string resource, int amount)
    {
        var stores = w.StoragesByDistance(field.Position)
            .Select(x => (x.Building, x.Storage, Amount: Math.Min(amount, x.Storage.Available(resource)), Access: ReachableAccess(w, s, x.Building.Id)))
            .Where(x => x.Amount > 0 && x.Access is not null).OrderByDescending(x => x.Amount).ToList(); // stable: the nearest of equals
        if (stores.Count == 0) return;
        var (store, storage, take, access) = stores[0];
        storage.ReserveOut(resource, take);
        s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = store.Id, Resource = resource, Amount = take });
        s.Plan.Add(Move(access!.Value, SettlerActivity.Sowing));
        s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = store.Id, Resource = resource, Amount = take, Activity = SettlerActivity.Sowing });
    }

    /// <summary>A research cycle at the school for the selected technology.</summary>
    private static void PlanResearch(SimContext c, Settler s, Building school, BuildingState state, ResearchDef research)
    {
        var w = c.World;
        if (w.Research.Current is null)
        {
            state.Status = WorkStatus.NoResearch;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }
        if (ReachableAccess(w, s, school.Id) is not { } access) { Wait(c, s, SettlerActivity.Waiting); return; }
        state.Status = WorkStatus.Ok;
        s.Plan.Add(Move(access, SettlerActivity.GoingToWork));
        s.Plan.Add(new TaskStep(StepKind.Research)
        {
            Building = school.Id, Duration = research.WorkTime, Value = research.PointsPerCycle,
            Activity = SettlerActivity.Researching,
        });
    }

    /// <summary>
    /// One production job: carry products out when they pile up, otherwise work a cycle if the
    /// inputs are there, otherwise fetch the scarcest input, otherwise carry out what is left.
    /// </summary>
    private static void PlanProduction(SimContext c, Settler s, Building building, BuildingState state, RecipeDef recipe)
    {
        var w = c.World;
        var carry = w.CarryCapacityOf(building.Id);
        var input = state.Input!;
        var output = state.Output!;
        var outSum = recipe.Outputs.Values.Sum();
        if (ReachableAccess(w, s, building.Id) is not { } access) { Wait(c, s, SettlerActivity.Waiting); return; }

        if ((output.FreeSpace < outSum || output.Contents.Sum(kv => output.Available(kv.Key)) >= carry) && PlanCarryOut(c, s, building, state, access))
            return;

        var inputsReady = recipe.Inputs.All(kv => input.Available(kv.Key) >= kv.Value);
        if (inputsReady && output.FreeSpace >= outSum)
        {
            foreach (var (res, n) in recipe.Inputs)
            {
                input.ReserveOut(res, n);
                s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = building.Id, Resource = res, Amount = n, Buffer = BufferKind.Input });
            }
            output.ReserveIn(outSum);
            s.Reservations.Add(new Reservation(ReservationKind.StorageIn) { Building = building.Id, Amount = outSum, Buffer = BufferKind.Output });
            state.Status = WorkStatus.Ok;
            s.Plan.Add(Move(access, SettlerActivity.GoingToWork));
            s.Plan.Add(new TaskStep(StepKind.Produce) { Building = building.Id, Duration = recipe.WorkTime, Activity = SettlerActivity.Producing });
            return;
        }

        if (!inputsReady && PlanFetchInput(c, s, building, state, recipe, access)) return;
        if (PlanCarryOut(c, s, building, state, access)) return;

        // Only "no inputs" when nobody is already bringing them.
        if (!inputsReady && recipe.Inputs.All(kv => Incoming(w, building.Id, kv.Key) == 0)) state.Status = WorkStatus.NoInputs;
        Wait(c, s, SettlerActivity.Waiting);
    }

    private static bool PlanCarryOut(SimContext c, Settler s, Building building, BuildingState state, Vec2 access)
    {
        var w = c.World;
        var output = state.Output!;
        var resource = output.Contents.Select(kv => kv.Key).OrderByDescending(output.Available).ThenBy(r => r, StringComparer.Ordinal).FirstOrDefault();
        if (resource is null) return false;
        var amount = Math.Min(output.Available(resource), w.CarryCapacityOf(building.Id));
        if (amount <= 0) return false;

        foreach (var (store, storage) in w.StoragesFor(resource, building.Position))
        {
            if (w.RoomFor(storage, resource) < amount || ReachableAccess(w, s, store.Id) is not { } storeAccess) continue;
            output.ReserveOut(resource, amount);
            storage.ReserveIn(amount);
            s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = building.Id, Resource = resource, Amount = amount, Buffer = BufferKind.Output });
            s.Reservations.Add(new Reservation(ReservationKind.StorageIn) { Building = store.Id, Resource = resource, Amount = amount });
            s.Plan.Add(Move(access, SettlerActivity.CarryingOutputs));
            s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = building.Id, Resource = resource, Amount = amount, Buffer = BufferKind.Output, Activity = SettlerActivity.CarryingOutputs });
            s.Plan.Add(Move(storeAccess, SettlerActivity.CarryingOutputs));
            s.Plan.Add(new TaskStep(StepKind.Store) { Building = store.Id, Resource = resource, Amount = amount, Activity = SettlerActivity.CarryingOutputs });
            return true;
        }
        state.Status = WorkStatus.StorageFull;
        return false;
    }

    private static bool PlanFetchInput(SimContext c, Settler s, Building building, BuildingState state, RecipeDef recipe, Vec2 access)
    {
        var w = c.World;
        var input = state.Input!;
        // Scarcest input first, counting what other workers are already bringing.
        var candidates = recipe.Inputs
            .Select(kv => (Resource: kv.Key, Need: kv.Value, Have: input.Amount(kv.Key) + Incoming(w, building.Id, kv.Key)))
            .Where(x => x.Have < Target(x.Resource, x.Need))
            .OrderBy(x => (double)x.Have / x.Need).ThenBy(x => x.Resource, StringComparer.Ordinal);

        // Keep two cycles in stock. When goods are plentiful fetch a full load per trip, but never
        // hoard more than half of what is left, so other workshops using it are not starved.
        int Target(string res, int need) =>
            Math.Max(need * 2, Math.Min(w.Defs.Population.CarryCapacity, w.Storages().Sum(x => x.Storage.Available(res)) / 2));

        foreach (var (res, need, have) in candidates)
        {
            var wanted = Math.Min(Math.Min(Target(res, need) - have, w.CarryCapacityOf(building.Id)), input.FreeSpace);
            // Grain for the next sowing stays in the stores (stage С1).
            if (SoilRules.SeedKept(w, res) is > 0 and var seed) wanted = Math.Min(wanted, w.Storages().Sum(x => x.Storage.Available(res)) - seed);
            if (wanted <= 0) continue;
            foreach (var (store, storage) in w.StoragesByDistance(building.Position))
            {
                var amount = Math.Min(wanted, storage.Available(res));
                if (amount <= 0 || ReachableAccess(w, s, store.Id) is not { } storeAccess) continue;
                storage.ReserveOut(res, amount);
                input.ReserveIn(amount);
                s.Reservations.Add(new Reservation(ReservationKind.StorageOut) { Building = store.Id, Resource = res, Amount = amount });
                s.Reservations.Add(new Reservation(ReservationKind.StorageIn) { Building = building.Id, Resource = res, Amount = amount, Buffer = BufferKind.Input });
                s.Plan.Add(Move(storeAccess, SettlerActivity.FetchingInputs));
                s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = store.Id, Resource = res, Amount = amount, Activity = SettlerActivity.FetchingInputs });
                s.Plan.Add(Move(access, SettlerActivity.FetchingInputs));
                s.Plan.Add(new TaskStep(StepKind.Store) { Building = building.Id, Resource = res, Amount = amount, Buffer = BufferKind.Input, Activity = SettlerActivity.FetchingInputs });
                return true;
            }
        }
        return false;
    }

    private static int Incoming(GameWorld w, BuildingId building, string resource) =>
        w.Settlers.Sum(o => o.Reservations
            .Where(r => r.Kind == ReservationKind.StorageIn && r.Buffer == BufferKind.Input && r.Building == building && r.Resource == resource)
            .Sum(r => r.Amount));

    /// <summary>Nearest unclaimed walkable deposit of the resource within the radius of the workplace.</summary>
    private static (int X, int Y)? FindDeposit(GameWorld w, Vec2 centre, double radius, string resourceId, Vec2 from, Vec2? near = null)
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
            var dist = p.DistanceTo(near ?? from);
            if (dist < bestDistance) { bestDistance = dist; best = (x, y); }
        }
        return best;
    }

    // ---------- Construction and idling ----------

    private static bool PlanConstruction(SimContext c, Settler s)
    {
        var w = c.World;
        var pop = w.Defs.Population;
        // Building sites and ruins being cleared (stage R9d); urgent and high repairs first (stage R9c),
        // then the nearest site.
        var sites = w.ConstructionSites()
            .Select(x => (x.Building.Id, x.Building.Position, x.Site, Rank: GameWorld.SiteRank(w.GetState(x.Building.Id)!)))
            .Concat(w.Ruins.Where(r => r.Clearing is not null).Select(r => (r.Id, r.Position, Site: r.Clearing!, Rank: 0)))
            .OrderByDescending(x => x.Rank)
            .ThenBy(x => x.Position.DistanceTo(s.Position)).ThenBy(x => x.Id.Value)
            .ToList();

        foreach (var (id, _, site, _) in sites)
        {
            var state = w.GetState(id); // null for a ruin
            if (state is not null && state.Burning && site == state.Repair) continue; // put the fire out first
            var reachable = ReachableAccess(w, s, id);
            if (state is not null) state.Unreachable = reachable is null;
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
                        s.Reservations.Add(new Reservation(ReservationKind.SiteDelivery) { Building = id, Resource = resource, Amount = amount });
                        s.Plan.Add(Move(storageAccess, SettlerActivity.FetchingMaterials));
                        s.Plan.Add(new TaskStep(StepKind.PickUp) { Building = storageBuilding.Id, Resource = resource, Amount = amount, Activity = SettlerActivity.FetchingMaterials });
                        s.Plan.Add(Move(siteAccess, SettlerActivity.DeliveringMaterials));
                        s.Plan.Add(new TaskStep(StepKind.Deliver) { Building = id, Resource = resource, Amount = amount, Activity = SettlerActivity.DeliveringMaterials });
                        return true;
                    }
                }
                continue; // materials missing everywhere; try another site
            }

            var builders = w.Settlers.Count(o => o.Reservations.Any(r => r.Kind == ReservationKind.SiteBuilder && r.Building == id));
            if (builders >= pop.MaxBuildersPerSite) continue;
            s.Reservations.Add(new Reservation(ReservationKind.SiteBuilder) { Building = id });
            s.Plan.Add(Move(siteAccess, SettlerActivity.Building));
            s.Plan.Add(new TaskStep(StepKind.Build) { Building = id, Activity = SettlerActivity.Building });
            return true;
        }
        return false;
    }

    private static void PlanIdle(SimContext c, Settler s, SettlerActivity activity = SettlerActivity.Resting)
    {
        var w = c.World;
        if (s.Home is { } home && w.IsComplete(home) && ReachableAccess(w, s, home) is { } access)
        {
            if (s.Position.DistanceTo(access) > w.Defs.Population.InteractDistance)
                s.Plan.Add(Move(access, SettlerActivity.GoingHome));
            s.Plan.Add(new TaskStep(StepKind.Wait) { Duration = w.Defs.Population.IdleWait, Activity = activity });
            return;
        }
        Wait(c, s, activity == SettlerActivity.Resting ? SettlerActivity.Idle : activity);
    }

    // =====================================================================
    // Burial (realism stage С2)
    // =====================================================================

    /// <summary>
    /// Carries the nearest body nobody has come for to a cemetery with a free grave. Free hands go at
    /// once; those with a job (and soldiers off duty) when it has lain for a while.
    /// </summary>
    private static bool PlanBurial(SimContext c, Settler s)
    {
        var w = c.World;
        var rules = w.Defs.Threats.Burial;
        var free = s.Workplace is null && !s.IsSoldier;
        var now = c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay;
        var region = w.Nav.RegionOf(s.Position);
        if (region < 0) return false;
        var body = w.Bodies.Where(b => b.Bearer is null && (free || now - b.DiedAt >= rules.WorkersAfterDays) && w.Nav.RegionOf(b.Position) == region)
            .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value).FirstOrDefault();
        if (body is null) return false;
        var cemetery = w.Buildings.Where(b => w.Defs.Building(b.DefId).Graves > 0 && BurialRules.FreePlaces(w, b.Id) > 0 && ReachableAccess(w, s, b.Id) is not null)
            .OrderBy(b => b.Position.DistanceTo(body.Position)).ThenBy(b => b.Id.Value).FirstOrDefault();
        if (cemetery is null) return false;
        var def = w.Defs.Building(cemetery.DefId);
        var spot = BurialRules.GraveSpot(def, cemetery.Footprint, def.Graves - BurialRules.FreePlaces(w, cemetery.Id));
        if (w.Nav.RegionOf(spot) != region) spot = cemetery.Position;
        body.Bearer = s.Id;
        s.Reservations.Add(new Reservation(ReservationKind.Burial) { Building = cemetery.Id, Amount = body.Id.Value });
        s.Plan.Add(Move(body.Position, SettlerActivity.FetchingBody));
        s.Plan.Add(new TaskStep(StepKind.LiftBody) { Amount = body.Id.Value, Activity = SettlerActivity.FetchingBody });
        s.Plan.Add(Move(spot, SettlerActivity.CarryingBody));
        s.Plan.Add(new TaskStep(StepKind.Bury) { Building = cemetery.Id, Amount = body.Id.Value, Duration = rules.DigTime, Activity = SettlerActivity.Burying });
        return true;
    }

    private static bool ExecuteLiftBody(SimContext c, Settler s, TaskStep step)
    {
        if (c.World.GetBody(new SettlerId(step.Amount)) is not { } body || body.Bearer != s.Id) return Fail(c, s);
        body.Carried = true;
        return Advance(s);
    }

    private static bool ExecuteBury(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        if (w.GetBody(new SettlerId(step.Amount)) is not { } body || body.Bearer != s.Id || w.GetState(id) is not { } state) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt * s.Efficiency;
        if (s.Timer > 1e-9) return false;
        state.Graves.Add(new Grave(body.Id.Value, body.Name, w.Day, body.Cause, body.Age));
        w.RemoveBody(body.Id);
        Consume(w, s, ReservationKind.Burial, id, null);
        // The mourning is shorter for one laid to rest.
        foreach (var m in w.Settlers.Concat(w.Away))
            if (m.GriefFor == body.Id.Value) m.Grief = Math.Min(m.Grief, w.Defs.Threats.Burial.BuriedGriefDays);
        c.Events.Publish(new SettlerBuried(body.Id, body.Name, id));
        return Advance(s);
    }

    // =====================================================================
    // Threats (stage 5): hiding from enemies, firefighting, treatment
    // =====================================================================

    /// <summary>
    /// Interrupts a civilian's plan when something urgent happens: an enemy close by or a bell (hide) or a fire
    /// nearby that needs more hands (fetch water and put it out). Fires are checked once a second.
    /// </summary>
    private static void React(SimContext c, Settler s, IReadOnlyList<Building> bells)
    {
        var w = c.World;
        if (IsHiding(s)) return;
        var alarm = w.InSight(w.Defs.Threats.AlarmRadius);
        if (w.EnemyCount > 0 && (s.Embassy is null && AlarmRules.Hears(w, bells, s.Position)
            || w.Enemies.Any(e => AlarmRules.Frightens(w, e) && e.Position.DistanceTo(s.Position) <= alarm && !EmbassyRules.LetsPass(w, e, s))))
        {
            w.AbortPlan(s);
            PlanHide(c, s);
            return;
        }
        if ((c.Tick + s.Id.Value) % 10 != 0 || s.HasCargo || s.Disease is not null || s.Wound is not null || s.Embassy is not null || !FamilyRules.CanWork(w, s)) return;
        if (s.Reservations.Any(r => r.Kind == ReservationKind.Firefighting)) return;
        if (FindFire(w, s) is not { } fire) return;
        w.AbortPlan(s);
        PlanFirefighting(c, s, fire.Fire, fire.FireAccess, fire.Water, fire.WaterAccess);
    }

    private static bool IsHiding(Settler s) => s.Plan.Skip(s.StepIndex).Any(p => p.Kind == StepKind.Hide);

    /// <summary>Nearest burning building that still needs firefighters and has water close enough.</summary>
    private static (BuildingId Fire, Vec2 FireAccess, BuildingId Water, Vec2 WaterAccess)? FindFire(GameWorld w, Settler s)
    {
        var settings = w.Defs.Threats.Fire;
        foreach (var b in w.Buildings
                     .Where(b => w.GetState(b.Id)!.Burning && b.Position.DistanceTo(s.Position) <= settings.AlarmRadius)
                     .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value))
        {
            var helpers = w.Settlers.Count(o => o.Reservations.Any(r => r.Kind == ReservationKind.Firefighting && r.Building == b.Id));
            if (helpers >= settings.Firefighters) continue;
            if (ReachableAccess(w, s, b.Id) is not { } fireAccess) continue;
            var water = w.Buildings
                .Where(x => w.Defs.Building(x.DefId).WaterSource && w.IsComplete(x.Id) && x.Position.DistanceTo(b.Position) <= settings.WaterRadius)
                .OrderBy(x => x.Position.DistanceTo(b.Position)).ThenBy(x => x.Id.Value)
                .FirstOrDefault(x => ReachableAccess(w, s, x.Id) is not null);
            if (water is null) continue;
            return (b.Id, fireAccess, water.Id, ReachableAccess(w, s, water.Id)!.Value);
        }
        return null;
    }

    private static void PlanFirefighting(SimContext c, Settler s, BuildingId fire, Vec2 fireAccess, BuildingId water, Vec2 waterAccess)
    {
        var settings = c.World.Defs.Threats.Fire;
        s.Reservations.Add(new Reservation(ReservationKind.Firefighting) { Building = fire });
        s.Plan.Add(Move(waterAccess, SettlerActivity.FetchingWater));
        s.Plan.Add(new TaskStep(StepKind.FetchWater) { Building = water, Duration = settings.FetchTime, Activity = SettlerActivity.FetchingWater });
        s.Plan.Add(Move(fireAccess, SettlerActivity.Extinguishing));
        s.Plan.Add(new TaskStep(StepKind.Extinguish) { Building = fire, Value = settings.ExtinguishPerTrip, Activity = SettlerActivity.Extinguishing });
    }

    private static bool ExecuteExtinguish(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        if (w.GetState(id) is { Burning: true } state)
        {
            state.Fire = Math.Max(0, state.Fire - step.Value);
            if (!state.Burning)
            {
                SkillRules.Did(w, s, "fire");
                c.Events.Publish(new FireOut(id));
            }
        }
        Consume(w, s, ReservationKind.Firefighting, id, null);
        return Advance(s);
    }

    /// <summary>
    /// Run to a shelter (own home if it is away from the enemies, else the nearest house or storage
    /// away from them, else the nearest one) and stay inside while enemies are near.
    /// </summary>
    private static void PlanHide(SimContext c, Settler s)
    {
        var w = c.World;
        var alarm = w.InSight(w.Defs.Threats.AlarmRadius);
        bool Safe(Buildings.Building b) => !w.Enemies.Any(e => AlarmRules.Frightens(w, e) && e.Position.DistanceTo(b.Position) <= alarm);
        var shelters = w.Buildings
            .Where(b => w.IsComplete(b.Id) && (w.BedsOf(b.Id) > 0 || w.GetState(b.Id)!.Storage is not null))
            .Where(b => ReachableAccess(w, s, b.Id) is not null)
            .OrderBy(b => b.Id == s.Home ? 0 : 1).ThenBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value)
            .ToList();
        var shelter = CarersShelter(w, s) ?? shelters.FirstOrDefault(Safe) ?? shelters.OrderBy(b => b.Position.DistanceTo(s.Position)).FirstOrDefault();
        if (shelter is null)
        {
            if (!PlanRunToGrownUp(w, s)) Wait(c, s, SettlerActivity.Hiding);
            return;
        }
        s.Plan.Add(Move(ReachableAccess(w, s, shelter.Id)!.Value, SettlerActivity.Hiding));
        s.Plan.Add(new TaskStep(StepKind.Hide) { Building = shelter.Id, Duration = w.Defs.Population.IdleWait, Activity = SettlerActivity.Hiding });
    }

    private static bool ExecuteHide(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        s.Hiding = true;
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        // Come out only when no enemy is around any more.
        var clear = w.InSight(w.Defs.Threats.AlarmRadius) * 1.5;
        if (s.Embassy is null && AlarmRules.Hears(w, AlarmRules.Tolling(w, AlarmRules.AllClear), s.Position)
            || w.Enemies.Any(e => AlarmRules.Frightens(w, e) && e.Position.DistanceTo(s.Position) <= clear && !EmbassyRules.LetsPass(w, e, s))) { s.Timer = step.Duration; return false; }
        s.Hiding = false;
        return Advance(s);
    }

    /// <summary>A sick or wounded settler goes to a staffed healer to be cured or have the wound dressed.</summary>
    private static bool PlanTreatment(SimContext c, Settler s)
    {
        var w = c.World;
        if (FindHealer(w, s) is not { } healer) return false;
        var healing = w.Defs.Building(healer.DefId).Healing!;
        s.Plan.Add(Move(ReachableAccess(w, s, healer.Id)!.Value, SettlerActivity.BeingTreated));
        s.Plan.Add(new TaskStep(StepKind.Treat) { Building = healer.Id, Duration = healing.TreatTime, Activity = SettlerActivity.BeingTreated });
        return true;
    }

    /// <summary>The nearest healer's house with somebody at work in it.</summary>
    private static Building? FindHealer(GameWorld w, Settler s) => w.Buildings
        .Where(b => w.Defs.Building(b.DefId).Healing is not null && w.IsComplete(b.Id) && w.GetState(b.Id)!.Workers.Count > 0)
        .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value)
        .FirstOrDefault(b => ReachableAccess(w, s, b.Id) is not null);

    private static bool ExecuteTend(SimContext c, Settler s, TaskStep step)
    {
        Practise(c, s, step.Building);
        return ExecuteWait(c, s, step);
    }

    private static bool ExecuteTreat(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (w.GetState(step.Building!.Value) is not { Workers.Count: > 0 }) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt * SkillRules.BestSpeed(w, step.Building.Value);
        if (s.Timer > 1e-9) return false;
        if (w.Cure(s)) c.Events.Publish(new SettlerRecovered(s.Id, Treated: true));
        if (w.DressWound(s)) c.Events.Publish(new WoundDressed(s.Id));
        return Advance(s);
    }

    // =====================================================================
    // Neighbours: carrying the wounded, going together, the day of memory (ideas after С2)
    // =====================================================================

    /// <summary>In somebody's arms: goes where the bearer goes.</summary>
    private static void BeCarried(SimContext c, Settler s)
    {
        s.PreviousPosition = s.Position;
        if (c.World.GetSettler(s.Carrier!.Value) is not { } bearer || !WoundRules.Rescues(bearer, s.Id)) { s.Carrier = null; return; }
        s.Position = bearer.Position;
        s.Activity = SettlerActivity.BeingCarried;
    }

    /// <summary>Goes to the nearest badly wounded neighbour nobody has come for, to carry them to a healer.</summary>
    private static bool PlanRescue(SimContext c, Settler s)
    {
        var w = c.World;
        var rules = w.Defs.Threats.Wounds;
        if (rules.CarryBelow <= 0 || s.IsSoldier || s.Wound is not null || s.Disease is not null
            || s.Workplace is { } job && w.GetBuilding(job) is { } at && w.Defs.Building(at.DefId).Healing is not null) return false;
        var region = w.Nav.RegionOf(s.Position);
        if (region < 0) return false;
        var wounded = w.Settlers.Where(o => o.Id != s.Id && WoundRules.CannotWalk(w, o) && !o.Sheltered && o.Carrier is null && o.Soldier is not { OnDuty: true }
                && o.CurrentStep?.Kind != StepKind.Treat && !IsHiding(o)
                && o.Position.DistanceTo(s.Position) <= rules.CarryRadius && w.Nav.RegionOf(o.Position) == region && !WoundRules.AwaitsBearer(w, o))
            .OrderBy(o => o.Position.DistanceTo(s.Position)).ThenBy(o => o.Id.Value).FirstOrDefault();
        if (wounded is null || FindHealer(w, wounded) is not { } healer) return false;
        var door = ReachableAccess(w, wounded, healer.Id)!.Value;
        if (wounded.Position.DistanceTo(door) <= rules.CarryBeyond) return false;
        w.AbortPlan(wounded); // it lies down and waits
        s.Reservations.Add(new Reservation(ReservationKind.Rescue) { Amount = wounded.Id.Value });
        s.Plan.Add(Move(wounded.Position, SettlerActivity.FetchingWounded));
        s.Plan.Add(new TaskStep(StepKind.LiftWounded) { Amount = wounded.Id.Value, Activity = SettlerActivity.FetchingWounded });
        s.Plan.Add(Move(door, SettlerActivity.CarryingWounded));
        s.Plan.Add(new TaskStep(StepKind.LayWounded) { Amount = wounded.Id.Value, Activity = SettlerActivity.CarryingWounded });
        return true;
    }

    private static bool ExecuteLiftWounded(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (w.GetSettler(new SettlerId(step.Amount)) is not { } wounded || !WoundRules.CannotWalk(w, wounded) || wounded.Sheltered || wounded.Carrier is not null
            || wounded.Position.DistanceTo(s.Position) > w.Defs.Population.InteractDistance) return Fail(c, s);
        w.AbortPlan(wounded);
        wounded.Carrier = s.Id;
        return Advance(s);
    }

    private static bool ExecuteLayWounded(SimContext c, Settler s, TaskStep step)
    {
        var id = new SettlerId(step.Amount);
        if (c.World.GetSettler(id) is not { } wounded || wounded.Carrier != s.Id) return Fail(c, s);
        wounded.Position = s.Position;
        wounded.Carrier = null;
        Consume(c.World, s, ReservationKind.Rescue, null, null);
        SkillRules.Did(c.World, s, "rescue");
        c.Events.Publish(new WoundedCarried(id, s.Id));
        return Advance(s);
    }

    /// <summary>Where a workmate is cutting or gathering now, in the season of beasts.</summary>
    private static Vec2? MateAt(GameWorld w, Settler s, BuildingState state)
    {
        if (w.Defs.Threats.Company.Wait <= 0 || !AlarmRules.BeastSeason(w)) return null;
        foreach (var id in state.Workers)
            if (id != s.Id && w.GetSettler(id) is { } mate && mate.Reservations.FirstOrDefault(r => r.Kind == ReservationKind.Deposit) is { } claim)
                return w.Map.CellCenter(claim.CellX, claim.CellY);
        return null;
    }

    /// <summary>In the season of beasts one waits a little for a workmate on the way back, to set out together.</summary>
    private static bool WaitForCompany(SimContext c, Settler s, Building building, BuildingState state)
    {
        var w = c.World;
        var wait = w.Defs.Threats.Company.Wait;
        if (wait <= 0 || s.Activity == SettlerActivity.Gathering || state.Workers.Count < 2 || !AlarmRules.BeastSeason(w)) return false;
        if (!state.Workers.Any(id => Returning(w, s, id))) return false;
        s.Plan.Add(new TaskStep(StepKind.Gather) { Building = building.Id, Duration = wait, Activity = SettlerActivity.Gathering });
        return true;
    }

    private static bool Returning(GameWorld w, Settler s, SettlerId mate) =>
        mate != s.Id && w.GetSettler(mate) is { Hiding: false } m && m.HasCargo && m.Activity == SettlerActivity.CarryingToStorage;

    private static bool ExecuteGather(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9 && c.World.GetState(step.Building!.Value) is { } state && state.Workers.Any(id => Returning(c.World, s, id))) return false;
        return Advance(s);
    }

    /// <summary>On the day of memory: a place by the graves, everybody one of their own.</summary>
    private static bool PlanMemorial(SimContext c, Settler s)
    {
        var w = c.World;
        if (s.Disease is not null || MemorialRules.Remembered(w, s) || !MemorialRules.Gathers(w)) return false;
        var yard = MemorialRules.Graveyards(w).Where(b => ReachableAccess(w, s, b.Id) is not null)
            .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value).FirstOrDefault();
        if (yard is null) return false;
        var def = w.Defs.Building(yard.DefId);
        var spot = BurialRules.GraveSpot(def, yard.Footprint, (s.Id.Value * 7) % def.Graves);
        if (w.Nav.RegionOf(spot) != w.Nav.RegionOf(s.Position)) spot = ReachableAccess(w, s, yard.Id)!.Value;
        s.Plan.Add(Move(spot, SettlerActivity.Remembering));
        s.Plan.Add(new TaskStep(StepKind.Remember) { Building = yard.Id, Duration = w.Defs.Threats.Memorial.Time, Activity = SettlerActivity.Remembering });
        return true;
    }

    private static bool ExecuteRemember(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        s.MemorialDay = c.World.Day;
        return Advance(s);
    }

    // ----- Families (С3) -----

    /// <summary>To the bed of a dying one of the family, once.</summary>
    private static bool PlanFarewell(SimContext c, Settler s)
    {
        var w = c.World;
        if (ElderRules.ToSee(w, s) is not { } elder || ReachableAccess(w, s, elder.Home!.Value) is not { } door) return false;
        s.Plan.Add(Move(door, SettlerActivity.SayingGoodbye));
        s.Plan.Add(new TaskStep(StepKind.SayGoodbye) { Building = elder.Home, Amount = elder.Id.Value, Duration = AgeRules.Settings(w).FarewellTime, Activity = SettlerActivity.SayingGoodbye });
        return true;
    }

    private static bool ExecuteSayGoodbye(SimContext c, Settler s, TaskStep step)
    {
        if (c.World.GetSettler(new SettlerId(step.Amount)) is not { } elder) return Fail(c, s); // too late
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        if (!elder.Farewells.Contains(s.Id.Value)) elder.Farewells.Add(s.Id.Value);
        return Advance(s);
    }

    /// <summary>A baby lies in the cradle at home; without a home it is in the arms of whoever looks after it.</summary>
    private static void BeNursed(GameWorld w, Settler s)
    {
        var at = s.Home is { } home && w.IsComplete(home) ? w.AccessPoint(home) : null;
        s.Position = s.PreviousPosition = at ?? FamilyRules.CarerOf(w, s)?.Position ?? s.Position;
        s.Activity = SettlerActivity.Nursed;
    }

    /// <summary>Goes to today's wedding: a place of one's own around the couple.</summary>
    private static bool PlanWedding(SimContext c, Settler s)
    {
        var w = c.World;
        if (s.Disease is not null || !FamilyRules.Invited(w, s)) return false;
        var day = w.Wedding!;
        var couple = day.Couples.IndexOf(s.Id.Value);
        var (angle, far) = couple >= 0 ? (couple * Math.PI / Math.Max(1, day.Couples.Count / 2), 0.7) : (s.Id.Value * 2.39996, 2.2 + s.Id.Value % 4 * 0.9);
        var spot = day.Place + new Vec2(Math.Cos(angle), Math.Sin(angle)) * far;
        var region = w.Nav.RegionOf(s.Position);
        if (region < 0) return false;
        if (!w.Nav.IsWalkable(spot) || w.Nav.RegionOf(spot) != region) spot = day.Place;
        if (w.Nav.RegionOf(spot) != region) return false;
        s.Plan.Add(Move(spot, SettlerActivity.Celebrating));
        s.Plan.Add(new TaskStep(StepKind.Celebrate) { Duration = w.Defs.Population.Family.WeddingTime, Activity = SettlerActivity.Celebrating });
        return true;
    }

    /// <summary>At a feast every guest eats from the stores, whatever tastes best.</summary>
    private static bool ExecuteCelebrate(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        var w = c.World;
        s.CelebratedDay = w.Day;
        var need = w.Defs.NeedSettings.FoodNeed;
        if (w.Wedding is { Feast: true } && w.Defs.Resources.Where(r => r.Needs.ContainsKey(need) && w.Storages().Any(x => x.Storage.Available(r.Id) > 0))
                .OrderByDescending(r => r.Needs[need]).ThenBy(r => r.Id, StringComparer.Ordinal).FirstOrDefault() is { } dish)
        {
            w.TakeFromStorages(dish.Id, 1, s.Position);
            w.Stats.Consumed(dish.Id, 1);
            Satisfy(w, s, need, dish.Needs[need]);
        }
        return Advance(s);
    }

    /// <summary>The healer stays at work while anyone is sick or has a wound to dress.</summary>
    private static void PlanHealer(SimContext c, Settler s, Building building, BuildingState state, HealingDef healing)
    {
        var w = c.World;
        if (!w.Settlers.Any(WoundRules.NeedsHealer))
        {
            state.Status = WorkStatus.NoPatients;
            Wait(c, s, SettlerActivity.Waiting);
            return;
        }
        if (ReachableAccess(w, s, building.Id) is not { } access) { Wait(c, s, SettlerActivity.Waiting); return; }
        state.Status = WorkStatus.Ok;
        s.Plan.Add(Move(access, SettlerActivity.GoingToWork));
        s.Plan.Add(new TaskStep(StepKind.Tend) { Building = building.Id, Duration = healing.WorkTime, Activity = SettlerActivity.Treating });
    }

    /// <summary>The building's entrance if the settler can walk there (same connected area), else null.</summary>
    private static Vec2? ReachableAccess(GameWorld w, Settler s, BuildingId id)
    {
        if (w.AccessPoint(id) is not { } access) return null;
        var region = w.Nav.RegionOf(s.Position);
        return region >= 0 && w.Nav.RegionOf(access) == region ? access : null;
    }

    /// <summary>Centre of the walkable cell nearest to a point (rings of growing radius), or null if none is near.</summary>
    internal static Vec2? NearestFreeCell(GameWorld w, Vec2 from, int maxRadius = 40)
    {
        var nav = w.Nav;
        var (cx, cy) = nav.CellOf(from);
        for (var r = 1; r <= maxRadius; r++)
        {
            Vec2? best = null;
            var bestD = double.MaxValue;
            for (var y = cy - r; y <= cy + r; y++)
            for (var x = cx - r; x <= cx + r; x++)
            {
                if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) != r || !nav.IsGround(x, y)) continue;
                var p = w.Map.CellCenter(x, y);
                var d = p.DistanceTo(from);
                if (d < bestD) (best, bestD) = (p, d);
            }
            if (best is not null) return best;
        }
        return null;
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
            StepKind.Produce => AtBuilding(c, s, step) && ExecuteProduce(c, s, step),
            StepKind.Consume => AtBuilding(c, s, step) && ExecuteConsume(c, s, step),
            StepKind.UseCargo => AtBuilding(c, s, step) && ExecuteUseCargo(c, s, step),
            StepKind.Visit => AtBuilding(c, s, step) && ExecuteVisit(c, s, step),
            StepKind.Equip => AtBuilding(c, s, step) && ExecuteEquip(c, s, step),
            StepKind.Sow => ExecuteSow(c, s, step),
            StepKind.Reap => ExecuteReap(c, s, step),
            StepKind.Research => AtBuilding(c, s, step) && ExecuteResearch(c, s, step),
            StepKind.Hide => AtBuilding(c, s, step) && ExecuteHide(c, s, step),
            StepKind.FetchWater => AtBuilding(c, s, step) && ExecuteWait(c, s, step),
            StepKind.Extinguish => AtBuilding(c, s, step) && ExecuteExtinguish(c, s, step),
            StepKind.Plant => ExecutePlant(c, s, step),
            StepKind.LiftBody => ExecuteLiftBody(c, s, step),
            StepKind.Bury => ExecuteBury(c, s, step),
            StepKind.Gather => ExecuteGather(c, s, step),
            StepKind.LiftWounded => ExecuteLiftWounded(c, s, step),
            StepKind.LayWounded => ExecuteLayWounded(c, s, step),
            StepKind.Remember => ExecuteRemember(c, s, step),
            StepKind.Celebrate => ExecuteCelebrate(c, s, step),
            StepKind.SayGoodbye => AtBuilding(c, s, step) && ExecuteSayGoodbye(c, s, step),
            StepKind.Play => ExecutePlay(c, s, step),
            StepKind.BringWater => AtBuilding(c, s, step) && ExecuteBringWater(c.World, s, step),
            StepKind.Tend => AtBuilding(c, s, step) && ExecuteTend(c, s, step),
            StepKind.Learn => AtBuilding(c, s, step) && ExecuteLearn(c, s, step),
            StepKind.Treat => AtBuilding(c, s, step) && ExecuteTreat(c, s, step),
            _ => Fail(c, s),
        };
    }

    private static bool ExecuteMove(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        // The one in its arms died or was taken away.
        if (step.Activity == SettlerActivity.CarryingWounded && !w.Settlers.Any(o => o.Carrier == s.Id)) return Fail(c, s);
        if (!s.StepStarted || s.Path is null || NextWaypointBlocked(w.Nav, s))
        {
            s.Path = Pathfinder.FindPath(w.Nav, s.Position, step.Point);
            s.PathIndex = 0;
            s.StepStarted = true;
            if (s.Path is null) return Fail(c, s);
        }

        var race = w.Defs.Race(s.RaceId);
        var budget = w.Defs.Population.WalkSpeed * race.SpeedMultiplier * w.WalkSpeedFactor * WoundRules.WalkSpeed(w, s) * AgeRules.WalkSpeed(w, s) * c.Dt;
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

    /// <summary>A tick of work at a trade makes one better at it (null = on a building site).</summary>
    private static void Practise(SimContext c, Settler s, BuildingId? workplace)
    {
        var w = c.World;
        if (SkillRules.Of(w, workplace) is not { } skill || SkillRules.IsMaster(w, s, skill.Id)) return;
        var days = c.Dt / w.Defs.Calendar.SecondsPerDay * SkillRules.LearningPace(w, s, skill.Id, workplace);
        if (SkillRules.Practise(w, s, skill.Id, days) is { } level) c.Events.Publish(new SkillRaised(s.Id, skill.Id, level));
    }

    /// <summary>
    /// Work done per game second at a workplace: mood efficiency, plus the tool bonus where tools
    /// are optional. Wears the tool down.
    /// </summary>
    private static double WorkProgress(SimContext c, Settler s, BuildingId? workplace)
    {
        var w = c.World;
        var speed = s.Efficiency * (workplace is { } wp ? w.WorkSpeedOf(wp) : 1) * w.RaceWorkFactor(s.RaceId, workplace) * DealRules.WorkFactor(w, workplace) * DealRules.CraftFactor(w, s, workplace) * SkillRules.SpeedFactor(w, s, workplace);
        Practise(c, s, workplace);
        if (s.HasTools)
        {
            var required = workplace is { } id && w.GetBuilding(id) is { } b && w.Defs.Building(b.DefId).ToolsRequired;
            if (!required) speed *= 1 + w.Defs.Population.ToolBonus;
            s.ToolLife = Math.Max(0, s.ToolLife - c.Dt);
        }
        return c.Dt * speed;
    }

    private static bool ExecuteHarvest(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (!w.Map.Deposits.HasDeposit(step.CellX, step.CellY)) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, step.Building);
        if (s.Timer > 1e-9) return false;

        var (taken, changed) = w.HarvestDeposit(step.CellX, step.CellY, step.Amount);
        Consume(w, s, ReservationKind.Deposit, null, null, x: step.CellX, y: step.CellY);
        if (taken > 0)
        {
            s.CargoResource = step.Resource;
            s.CargoAmount += taken;
            w.Stats.Produced(step.Resource!, taken);
        }
        if (changed)
        {
            c.Events.Publish(new CellChanged(step.CellX, step.CellY));
            // Told to look after the forest, it plants where it felled the last tree.
            if (step.Building is { } wp && w.GetState(wp) is { Replant: true } && w.Regrowth(step.Resource!) is { } rule)
                s.Plan.Insert(s.StepIndex + 1, step with { Kind = StepKind.Plant, Duration = rule.PlantTime, Activity = SettlerActivity.Sowing });
        }
        return Advance(s);
    }

    private static bool ExecutePlant(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (w.Regrowth(step.Resource!) is not { } rule) return Advance(s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, step.Building);
        if (s.Timer > 1e-9) return false;
        Consume(w, s, ReservationKind.Deposit, null, null, x: step.CellX, y: step.CellY);
        if (w.PlantForest(step.CellX, step.CellY, rule, c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay)) c.Events.Publish(new CellChanged(step.CellX, step.CellY));
        return Advance(s);
    }

    private static bool ExecuteProduce(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        var state = w.GetState(id);
        var recipe = w.GetBuilding(id) is { } b ? w.Defs.RecipeFor(b.DefId) : null;
        if (state?.Input is null || state.Output is null || recipe is null) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, id);
        if (s.Timer > 1e-9) return false;

        foreach (var (res, n) in recipe.Inputs)
        {
            state.Input.TakeReserved(res, n);
            Consume(w, s, ReservationKind.StorageOut, id, res, BufferKind.Input);
            w.Stats.Consumed(res, n);
        }
        foreach (var (res, n) in recipe.Outputs)
        {
            state.Output.StoreReserved(res, n);
            w.Stats.Produced(res, n);
        }
        Consume(w, s, ReservationKind.StorageIn, id, null, BufferKind.Output);
        // The secret of the family's trade: now and then one more of the same goods.
        if (SkillRules.SecretBonus(w, s, id) is > 0 and var bonus && recipe.Outputs.OrderBy(o => o.Key, StringComparer.Ordinal).First() is var (made, count))
        {
            s.SecretWork += count * bonus;
            var more = state.Output.Add(made, Math.Min((int)(s.SecretWork + 1e-9), Math.Max(0, state.Output.FreeSpace)));
            s.SecretWork = Math.Min(1, s.SecretWork - more); // a full shed does not save it up for later
            w.Stats.Produced(made, more);
        }
        return Advance(s);
    }

    private static bool ExecutePickUp(SimContext c, Settler s, TaskStep step)
    {
        var stock = c.World.GetState(step.Building!.Value)?.Buffer(step.Buffer);
        if (stock is null) return Fail(c, s);
        stock.TakeReserved(step.Resource!, step.Amount);
        Consume(c.World, s, ReservationKind.StorageOut, step.Building, step.Resource, step.Buffer);
        s.CargoResource = step.Resource;
        s.CargoAmount += step.Amount;
        return Advance(s);
    }

    private static bool ExecuteStore(SimContext c, Settler s, TaskStep step)
    {
        var stock = c.World.GetState(step.Building!.Value)?.Buffer(step.Buffer);
        if (stock is null || !s.HasCargo) return Fail(c, s);
        stock.StoreReserved(s.CargoResource!, step.Amount);
        Consume(c.World, s, ReservationKind.StorageIn, step.Building, null, step.Buffer);
        DropCargo(s, step.Amount);
        return Advance(s);
    }

    private static bool ExecuteDeliver(SimContext c, Settler s, TaskStep step)
    {
        var site = c.World.GetState(step.Building!.Value)?.ActiveSite;
        if (site is null || !s.HasCargo) return Fail(c, s);
        site.Deliver(step.Resource!, step.Amount);
        Consume(c.World, s, ReservationKind.SiteDelivery, step.Building, step.Resource);
        c.World.Stats.Consumed(step.Resource!, step.Amount);
        DropCargo(s, step.Amount);
        return Advance(s);
    }

    private static bool ExecuteBuild(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        var state = w.GetState(id);
        if (state is null) return ExecuteClear(c, s, id);
        if (state.ActiveSite is not { } site) // somebody else finished it
        {
            Consume(w, s, ReservationKind.SiteBuilder, id, null);
            return Advance(s);
        }
        if (!site.AllDelivered) return Fail(c, s);

        Practise(c, s, null);
        if (site.AddWork(c.Dt * s.Efficiency * DealRules.ConstructionFactor(w) * DealRules.CraftFactor(w, s, null) * SkillRules.SpeedFactor(w, s, null)))
        {
            if (state.Site is not null)
            {
                w.CompleteConstruction(id);
                c.Events.Publish(new BuildingCompleted(id));
            }
            else if (state.Upgrade is not null)
            {
                w.CompleteUpgrade(id);
                c.Events.Publish(new BuildingUpgraded(id, state.Level));
            }
            else
            {
                w.CompleteRepair(id);
                c.Events.Publish(new BuildingRepaired(id));
            }
            Consume(w, s, ReservationKind.SiteBuilder, id, null);
            return Advance(s);
        }
        return false;
    }

    /// <summary>Works on clearing a ruin (stage R9d); the ruin is removed when the work is done.</summary>
    private static bool ExecuteClear(SimContext c, Settler s, BuildingId id)
    {
        var w = c.World;
        if (w.GetRuin(id) is not { Clearing: { } site }) // cleared by others, cancelled or restored
        {
            Consume(w, s, ReservationKind.SiteBuilder, id, null);
            return Advance(s);
        }
        if (!site.AddWork(c.Dt * s.Efficiency)) return false;
        w.CompleteClearing(id, s.Id);
        c.Events.Publish(new RuinCleared(id));
        c.Events.Publish(new RuinRemoved(id));
        Consume(w, s, ReservationKind.SiteBuilder, id, null);
        return Advance(s);
    }

    private static bool ExecuteConsume(SimContext c, Settler s, TaskStep step)
    {
        var stock = c.World.GetState(step.Building!.Value)?.Storage;
        if (stock is null) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        stock.TakeReserved(step.Resource!, step.Amount);
        Consume(c.World, s, ReservationKind.StorageOut, step.Building, step.Resource);
        c.World.Stats.Consumed(step.Resource!, step.Amount);
        Satisfy(c.World, s, step.Need!, step.Value);
        return Advance(s);
    }

    private static bool ExecuteUseCargo(SimContext c, Settler s, TaskStep step)
    {
        if (!s.HasCargo) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        var (used, amount) = (s.CargoResource!, s.CargoAmount);
        c.World.Stats.Consumed(used, amount);
        DropCargo(s, amount);
        // Fuel used at home keeps its hearth burning for a while (smoke and glow; no effect on the game).
        if (c.World.Defs.TryGetResource(used, out var fuel) && fuel.BurnDays > 0
            && step.Building is { } hearth && c.World.GetState(hearth) is { } home)
            home.HearthUntil = Math.Max(home.HearthUntil,
                c.Tick + (long)Math.Ceiling(fuel.BurnDays * amount * c.World.Defs.Calendar.SecondsPerDay / c.Dt));
        Satisfy(c.World, s, step.Need!, step.Value * amount);
        return Advance(s);
    }

    private static bool ExecuteVisit(SimContext c, Settler s, TaskStep step)
    {
        if (!c.World.IsComplete(step.Building!.Value)) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        Satisfy(c.World, s, step.Need!, step.Value);
        return Advance(s);
    }

    private static bool ExecuteEquip(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var stock = w.GetState(step.Building!.Value)?.Storage;
        if (stock is null) return Fail(c, s);
        stock.TakeReserved(step.Resource!, 1);
        Consume(w, s, ReservationKind.StorageOut, step.Building, step.Resource);
        w.Stats.Consumed(step.Resource!, 1);
        s.ToolLife = w.Defs.Population.ToolLifetime;
        return Advance(s);
    }

    /// <summary>EventId of a field sown with too little seed.</summary>
    public const string PoorSeed = "poor_seed";

    private static bool ExecuteSow(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        if (w.GetState(id)?.Field is not { Stage: FieldStage.Fallow } field) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, s.Workplace);
        if (s.Timer > 1e-9) return false;

        field.Stage = FieldStage.Growing;
        field.Growing = step.Resource;
        field.Growth = 0;
        field.Health = 1;
        if (step.Amount > 0)
        {
            var seed = s.HasCargo ? Math.Min(s.CargoAmount, step.Amount) : 0;
            field.Sown = SoilRules.YieldOfSeed(w.Defs.Soil, (double)seed / step.Amount);
            if (seed > 0)
            {
                w.Stats.Consumed(s.CargoResource!, seed);
                DropCargo(s, seed);
            }
            if (seed < step.Amount)
                w.Log(PoorSeed, $"Бракує насіння: поле засіяно абияк, урожай буде {field.Sown * 100:0}%", new Threats.EventPlace(w.GetBuilding(id)!.Position, id), bad: true, join: true);
        }
        Consume(w, s, ReservationKind.FieldWork, id, null);
        return Advance(s);
    }

    private static bool ExecuteReap(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        var id = step.Building!.Value;
        if (w.GetState(id)?.Field is not { Stage: FieldStage.Ripe } field) return Fail(c, s);
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, s.Workplace);
        if (s.Timer > 1e-9) return false;

        var taken = Math.Min(step.Amount, field.Remaining);
        field.Remaining -= taken;
        if (field.Remaining <= 0)
        {
            var reaped = w.Defs.Crop(field.Growing!);
            field.Soil = SoilRules.AfterHarvest(w.Defs.Soil, field.Soil, reaped, field.LastCrop);
            field.LastCrop = reaped.Id;
            field.Clear();
        }
        if (taken > 0)
        {
            s.CargoResource = step.Resource;
            s.CargoAmount += taken;
            w.Stats.Produced(step.Resource!, taken);
        }
        Consume(w, s, ReservationKind.FieldWork, id, null);
        return Advance(s);
    }

    private static bool ExecuteResearch(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        if (w.Research.Current is null) return Advance(s); // finished by someone else
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= WorkProgress(c, s, step.Building);
        if (s.Timer > 1e-9) return false;

        if (w.AddResearchPoints(step.Value) is { } done) c.Events.Publish(new TechResearched(done));
        return Advance(s);
    }

    private static void Satisfy(GameWorld w, Settler s, string need, double value)
    {
        var i = w.Defs.NeedIndex(need);
        s.Needs[i] = Math.Min(1, s.Needs[i] + value);
    }

    private static void DropCargo(Settler s, int amount)
    {
        s.CargoAmount -= amount;
        if (s.CargoAmount <= 0) { s.CargoAmount = 0; s.CargoResource = null; }
    }

    /// <summary>
    /// Building steps need the settler at the entrance. If the building moved or the settler was
    /// pushed away, a walk is inserted first.
    /// </summary>
    private static bool AtBuilding(SimContext c, Settler s, TaskStep step)
    {
        var w = c.World;
        // Builders also work on ruins (clearing, stage R9d).
        if (step.Building is not { } id || (w.GetBuilding(id) is null && (step.Kind != StepKind.Build || w.GetRuin(id) is null)))
        {
            Fail(c, s);
            return false;
        }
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
    private static void Consume(GameWorld w, Settler s, ReservationKind kind, BuildingId? building, string? resource,
        BufferKind buffer = BufferKind.Storage, int x = 0, int y = 0)
    {
        var index = s.Reservations.FindIndex(r => r.Kind == kind
            && (building is null || r.Building == building)
            && (resource is null || r.Resource == resource)
            && (kind is not (ReservationKind.StorageIn or ReservationKind.StorageOut) || r.Buffer == buffer)
            && (kind != ReservationKind.Deposit || (r.CellX == x && r.CellY == y)));
        if (index < 0) return;
        if (kind == ReservationKind.Deposit) w.Map.Deposits.Release(x, y);
        if (kind == ReservationKind.FieldWork) w.Release(s.Reservations[index]); // the field is free again
        s.Reservations.RemoveAt(index);
    }
}
