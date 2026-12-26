using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>What children do by themselves (realism stage С3): play about the house, small chores, run to their own in danger.</summary>
public sealed partial class SettlerSystem
{
    /// <summary>A chore now and then, else play; false = stays at home.</summary>
    private static bool PlanChildhood(SimContext c, Settler s)
    {
        var w = c.World;
        var seconds = c.Tick * c.Dt;
        if (!ChildhoodRules.MayBeOut(w, s, seconds)) return false;
        var now = seconds / w.Defs.Calendar.SecondsPerDay;
        if (PlanLesson(w, s, now)) return true;
        if (ChildhoodRules.MayHelp(w, s, now) && (PlanWaterForHome(w, s) || PlanForage(w, s)))
        {
            s.NextChoreAt = now + ChildhoodRules.Settings(w).ChorePauseDays;
            return true;
        }
        return PlanPlay(c, s);
    }

    /// <summary>To its master's work for a lesson.</summary>
    private static bool PlanLesson(GameWorld w, Settler s, double now)
    {
        if (now < s.NextLessonAt || s.Teacher is not { } id || w.GetSettler(new SettlerId(id)) is not { } master || !SkillRules.IsPupil(w, s)) return false;
        if (SkillRules.Teaches(w, master) is not { } skill || master is not { Disease: null, Wound: null } || SkillRules.LessonPlace(w, master, skill) is not { } place) return false;
        if (ReachableAccess(w, s, place) is not { } door) return false;
        s.NextLessonAt = now + w.Defs.Skills.LessonPauseDays;
        s.Plan.Add(Move(door, SettlerActivity.Learning));
        s.Plan.Add(new TaskStep(StepKind.Learn) { Building = place, Resource = skill.Id, Duration = w.Defs.Skills.LessonTime, Activity = SettlerActivity.Learning });
        return true;
    }

    private static bool ExecuteLearn(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        var w = c.World;
        var days = step.Duration / w.Defs.Calendar.SecondsPerDay * w.Defs.Skills.LessonWorth
            * (s.Teacher is { } id && w.GetSettler(new SettlerId(id)) is { } master ? AgeRules.Teaching(w, master) : 1);
        if (w.Defs.Skill(step.Resource!) is not null && SkillRules.Practise(w, s, step.Resource!, days) is { } level) c.Events.Publish(new SkillRaised(s.Id, step.Resource!, level));
        return Advance(s);
    }

    /// <summary>A bucket from the well for those at home, if somebody there is thirsty.</summary>
    private static bool PlanWaterForHome(GameWorld w, Settler s)
    {
        var rules = ChildhoodRules.Settings(w);
        if (s.Home is not { } home || !w.IsComplete(home) || ReachableAccess(w, s, home) is not { } door) return false;
        var need = w.Defs.NeedIndex(rules.WaterNeed);
        if (!w.GetState(home)!.Residents.Select(w.GetSettler).OfType<Settler>().Any(r => !r.Nursed && r.Needs[need] < 1 - rules.WaterBrought)) return false;
        var well = w.Buildings.Where(b => w.Defs.Building(b.DefId) is { WaterSource: true } def && def.Services.ContainsKey(rules.WaterNeed) && w.IsComplete(b.Id) && b.Position.DistanceTo(door) <= rules.ChoreRadius)
            .OrderBy(b => b.Position.DistanceTo(door)).ThenBy(b => b.Id.Value).FirstOrDefault(b => ReachableAccess(w, s, b.Id) is not null);
        if (well is null) return false;
        s.Plan.Add(Move(ReachableAccess(w, s, well.Id)!.Value, SettlerActivity.CarryingWater));
        s.Plan.Add(new TaskStep(StepKind.FetchWater) { Building = well.Id, Duration = w.Defs.Building(well.DefId).ServiceTime, Activity = SettlerActivity.CarryingWater });
        s.Plan.Add(Move(door, SettlerActivity.CarryingWater));
        s.Plan.Add(new TaskStep(StepKind.BringWater) { Building = home, Need = rules.WaterNeed, Value = rules.WaterBrought, Activity = SettlerActivity.CarryingWater });
        return true;
    }

    private static bool ExecuteBringWater(GameWorld w, Settler s, TaskStep step)
    {
        foreach (var id in w.GetState(step.Building!.Value)!.Residents)
            if (w.GetSettler(id) is { } r) Satisfy(w, r, step.Need!, step.Value);
        return Advance(s);
    }

    /// <summary>A handful of berries not far from home; nobody lets children go when beasts come out of the forest.</summary>
    private static bool PlanForage(GameWorld w, Settler s)
    {
        var rules = ChildhoodRules.Settings(w);
        if (s.Home is not { } home || w.GetBuilding(home) is not { } house || AlarmRules.BeastSeason(w) || w.IsHarvestBlocked(rules.Forage)) return false;
        if (!w.Storages().Any(x => w.RoomFor(x.Storage, rules.Forage) >= rules.ForageAmount)) return false;
        if (FindDeposit(w, house.Position, rules.ChoreRadius, rules.Forage, s.Position) is not { } cell) return false;
        w.Map.Deposits.Reserve(cell.X, cell.Y);
        s.Reservations.Add(new Reservation(ReservationKind.Deposit) { CellX = cell.X, CellY = cell.Y });
        s.Plan.Add(Move(w.Map.CellCenter(cell.X, cell.Y), SettlerActivity.Foraging));
        s.Plan.Add(new TaskStep(StepKind.Harvest)
        {
            CellX = cell.X, CellY = cell.Y, Resource = rules.Forage, Amount = rules.ForageAmount, Duration = rules.ForageTime, Activity = SettlerActivity.Foraging,
        });
        return true;
    }

    /// <summary>Runs to a spot about the playground and plays there for a moment.</summary>
    private static bool PlanPlay(SimContext c, Settler s)
    {
        var w = c.World;
        var rules = ChildhoodRules.Settings(w);
        if (ChildhoodRules.PlayGround(w, s) is not { } ground) return false;
        var rng = new DeterministicRng(w.Seed ^ (0xD6E8FEB86659FD93UL * (ulong)(c.Tick + 1)) ^ (0x9E3779B97F4A7C15UL * (ulong)s.Id.Value));
        var region = w.Nav.RegionOf(s.Position);
        for (var i = 0; i < 4; i++)
        {
            var (angle, far) = (rng.NextDouble() * 2 * Math.PI, (0.3 + 0.7 * rng.NextDouble()) * rules.PlayRadius);
            var spot = ground + new Vec2(Math.Cos(angle), Math.Sin(angle)) * far;
            if (!w.Nav.IsWalkable(spot) || w.Nav.RegionOf(spot) != region) continue;
            s.Plan.Add(Move(spot, SettlerActivity.Playing));
            s.Plan.Add(new TaskStep(StepKind.Play) { Duration = rules.PlayTime * (0.5 + rng.NextDouble()), Need = rules.PlayNeed, Value = rules.PlayValue, Activity = SettlerActivity.Playing });
            return true;
        }
        return false;
    }

    private static bool ExecutePlay(SimContext c, Settler s, TaskStep step)
    {
        if (!s.StepStarted) { s.Timer = step.Duration; s.StepStarted = true; }
        s.Timer -= c.Dt;
        if (s.Timer > 1e-9) return false;
        Satisfy(c.World, s, step.Need!, step.Value);
        return Advance(s);
    }

    /// <summary>Where a frightened child runs: to the shelter of the one who looks after it, if that is near enough.</summary>
    private static Building? CarersShelter(GameWorld w, Settler s) =>
        FamilyRules.IsChild(w, s) && FamilyRules.CarerOf(w, s) is { } carer && ChildhoodRules.ShelterOf(carer) is { } id && w.GetBuilding(id) is { } b
        && b.Position.DistanceTo(s.Position) <= ChildhoodRules.Settings(w).RunToCarer && ReachableAccess(w, s, id) is not null ? b : null;

    /// <summary>With no roof to hide under a child runs to a grown-up: an armed one if there is one.</summary>
    private static bool PlanRunToGrownUp(GameWorld w, Settler s)
    {
        if (!FamilyRules.IsChild(w, s)) return false;
        var region = w.Nav.RegionOf(s.Position);
        var who = w.Settlers.Where(o => !FamilyRules.IsChild(w, o) && !o.Sheltered && w.Nav.RegionOf(o.Position) == region && o.Position.DistanceTo(s.Position) <= ChildhoodRules.Settings(w).RunToCarer)
            .OrderBy(o => o.IsSoldier ? 0 : 1).ThenBy(o => o.Position.DistanceTo(s.Position)).ThenBy(o => o.Id.Value).FirstOrDefault();
        if (who is null || who.Position.DistanceTo(s.Position) < 1.5) return false;
        s.Plan.Add(Move(who.Position, SettlerActivity.Hiding));
        return true;
    }
}
