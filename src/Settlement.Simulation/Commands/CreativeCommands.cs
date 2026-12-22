using Settlement.Simulation.Buildings;
using Settlement.Core.Geometry;
using Settlement.Simulation.Creative;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Commands;

// Creative mode tools (GDD §13). Every command here is rejected with NotAvailable in ordinary games.

public sealed record SettlerRemoved(SettlerId Id) : Core.Events.IDomainEvent;

internal static class CreativeGuard
{
    public static bool Allowed(CommandContext c, IGameCommand command)
    {
        if (c.World.Creative.Enabled) return true;
        c.Reject(command, PlacementError.NotAvailable);
        return false;
    }

    public static void Changed(CommandContext c) => c.Events.Publish(new CreativeChanged());
}

/// <summary>Storages are kept full (true) or work normally (false).</summary>
public sealed record SetInfiniteResourcesCommand(bool On) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        var w = c.World;
        w.Creative.InfiniteResources = On;
        if (!On)
        {
            // Back to normal capacities (a storage never shrinks below what it holds).
            foreach (var b in w.Buildings)
                if (w.GetState(b.Id) is { Storage: { } storage } state)
                    storage.Resize(GameWorld.StorageCapacityOf(w.Defs.Building(b.DefId), state.Level));
        }
        CreativeGuard.Changed(c);
    }
}

/// <summary>Fixes the season (index into climate.json seasons) or returns it to the calendar (null).</summary>
public sealed record SetSeasonCommand(int? Season) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Season is { } s && (s < 0 || s >= c.World.Defs.Seasons.Count)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        c.World.Creative.Season = Season;
        c.World.Climate.Replan = true; // the climate system applies it on the next tick
        CreativeGuard.Changed(c);
    }
}

/// <summary>Fixes the weather (index into climate.json weather) or lets it change daily again (null).</summary>
public sealed record SetWeatherCommand(int? Weather) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Weather is { } x && (x < 0 || x >= c.World.Defs.Weather.Count)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        c.World.Creative.Weather = Weather;
        c.World.Climate.Replan = true;
        CreativeGuard.Changed(c);
    }
}

/// <summary>Fixes the strength of the weather (0..1, stage R10) or returns it to the spell's own (null).</summary>
public sealed record SetWeatherStrengthCommand(double? Intensity) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Intensity is { } x && (double.IsNaN(x) || x <= 0 || x > 1)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        c.World.Creative.Intensity = Intensity;
        c.World.Climate.Replan = true;
        CreativeGuard.Changed(c);
    }
}

/// <summary>
/// Fixes the wind (stage R10): the direction it blows towards (radians, world) and its strength
/// 0..1; null for either returns it to the weather's own.
/// </summary>
public sealed record SetWindCommand(double? Angle, double? Strength) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Strength is { } x && (double.IsNaN(x) || x < 0 || x > 1) || Angle is { } a && !double.IsFinite(a))
        {
            c.Reject(this, PlacementError.UnknownDefinition);
            return;
        }
        c.World.Creative.WindAngle = Angle is { } angle ? Math.IEEERemainder(angle, Math.Tau) : null;
        c.World.Creative.Wind = Strength;
        c.World.Climate.Replan = true;
        CreativeGuard.Changed(c);
    }
}

/// <summary>
/// Fixes the snow cover (0..1) or returns it to the climate (null). It shows only in seasons where
/// snow can lie (DefDatabase.SnowCanLie): no snow on a summer meadow.
/// </summary>
public sealed record SetSnowCommand(double? Cover) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Cover is { } s && (double.IsNaN(s) || s < 0 || s > 1)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        c.World.Creative.Snow = Cover;
        c.World.Climate.Replan = true;
        CreativeGuard.Changed(c);
    }
}

/// <summary>
/// Fixes the time of day at a phase (dawn, day, dusk, night of the current season) or lets it follow
/// the clock again (null). Only the look of the world: nothing in the game depends on the hour.
/// </summary>
public sealed record SetTimeOfDayCommand(Settlement.Core.Defs.DayPhase? Phase) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        if (Phase is { } p && !Enum.IsDefined(p)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        c.World.Creative.TimeOfDay = Phase;
        CreativeGuard.Changed(c);
    }
}

/// <summary>Random events and raids on or off.</summary>
public sealed record SetThreatsCommand(bool On) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        c.World.ThreatsEnabled = On;
        CreativeGuard.Changed(c);
    }
}

/// <summary>Adds (positive) or removes (negative) goods in the storages nearest to the start.</summary>
public sealed record AddResourceCommand(string Resource, int Amount) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        var w = c.World;
        if (!w.Defs.TryGetResource(Resource, out _)) { c.Reject(this, PlacementError.UnknownDefinition); return; }
        var amount = Math.Clamp(Amount, -w.Defs.Creative.MaxResourcePerCommand, w.Defs.Creative.MaxResourcePerCommand);
        if (amount == 0) { c.Reject(this, PlacementError.NotAvailable); return; }
        var origin = w.Map.StartPosition;
        if (amount > 0)
        {
            var left = w.AddToStorages(Resource, amount, origin);
            if (left == amount) { c.Reject(this, w.Storages().Any() ? PlacementError.NotAvailable : PlacementError.NotFound); return; }
        }
        else if (w.TakeFromStorages(Resource, -amount, origin) == 0)
        {
            c.Reject(this, PlacementError.NotEnoughResources);
            return;
        }
        CreativeGuard.Changed(c);
    }
}

/// <summary>Adds settlers at the main storehouse (positive) or removes the newest ones (negative).</summary>
/// <param name="Race">Race of the new settlers (creative mode, showcases, benchmarks); null = the player's race.</param>
public sealed record ChangePopulationCommand(int Count, string? Race = null) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        var w = c.World;
        if (Race is not null && w.Defs.Races.All(r => r.Id != Race)) { c.Reject(this, PlacementError.NotFound); return; }
        var count = Math.Clamp(Count, -w.Defs.Creative.MaxSettlersPerCommand, w.Defs.Creative.MaxSettlersPerCommand);
        if (count > 0)
        {
            var spot = w.StoragesByDistance(w.Map.StartPosition).Select(x => w.AccessPoint(x.Building.Id)).FirstOrDefault(p => p is not null)
                       ?? w.Map.StartPosition;
            var race = Race ?? w.PlayerRace;
            for (var i = 0; i < count; i++)
            {
                var s = w.AddSettler(race, spot + new Vec2(i % 5 * 0.8, i / 5 * 0.8));
                if (!w.Nav.IsWalkable(s.Position)) s.Position = s.PreviousPosition = spot;
                c.Events.Publish(new SettlerSpawned(s));
            }
        }
        else if (count < 0)
        {
            var victims = w.Settlers.OrderByDescending(s => s.Id.Value).Take(-count).Select(s => s.Id).ToList();
            if (victims.Count == 0) { c.Reject(this, PlacementError.NoOneAvailable); return; }
            foreach (var id in victims)
            {
                w.RemoveSettler(id);
                c.Events.Publish(new SettlerRemoved(id));
            }
        }
        else
        {
            c.Reject(this, PlacementError.NotAvailable);
            return;
        }
        CreativeGuard.Changed(c);
    }
}

/// <summary>Finishes every technology at once (testing buildings that need research).</summary>
public sealed record ResearchAllCommand : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        foreach (var t in c.World.Defs.Techs)
            if (!c.World.Research.IsDone(t.Id))
            {
                c.World.CompleteResearch(t.Id);
                c.Events.Publish(new Research.TechResearched(t.Id));
            }
        CreativeGuard.Changed(c);
    }
}

/// <summary>Finishes every construction site and upgrade at once (sites placed before creative tools were used).</summary>
public sealed record FinishAllConstructionCommand : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        var w = c.World;
        foreach (var (b, _) in w.ConstructionSites().ToList())
        {
            var state = w.GetState(b.Id)!;
            if (state.Site is { } site)
            {
                foreach (var (res, amount) in site.Required) site.Deliver(res, Math.Max(0, amount - site.DeliveredAmount(res)));
                site.AddWork(site.WorkRequired);
                if (w.CompleteConstruction(b.Id)) c.Events.Publish(new BuildingCompleted(b.Id));
            }
            else if (w.FinishUpgradeNow(b.Id)) c.Events.Publish(new BuildingUpgraded(b.Id, state.Level));
        }
        CreativeGuard.Changed(c);
    }
}

/// <summary>What the creative condition tool does to a building (stage R9e).</summary>
public enum ConditionTool
{
    /// <summary>Wear up to the next wear stage of condition.json.</summary>
    Age,
    /// <summary>Takes creative.json damageStep of the hit points; at none left the building is a ruin.</summary>
    Damage,
    /// <summary>Soot up to the next soot stage of condition.json.</summary>
    Soot,
    /// <summary>As new: no wear, full hit points, no soot, no repair open.</summary>
    Renew,
}

/// <summary>
/// Creative tool (stage R9e): ages, damages, soots or renews a finished building, so every
/// condition, its look and its repair can be tried by hand. The usual rules then take over (a
/// repair site opens on the next tick as it would for any worn building).
/// </summary>
public sealed record ChangeConditionCommand(BuildingId Id, ConditionTool Tool) : IGameCommand
{
    public const string Cause = "creative";

    public void Execute(CommandContext c)
    {
        if (!CreativeGuard.Allowed(c, this)) return;
        var w = c.World;
        if (w.GetBuilding(Id) is not { } b || w.GetState(Id) is not { IsComplete: true } state || !Enum.IsDefined(Tool))
        {
            c.Reject(this, PlacementError.NotFound);
            return;
        }
        var def = w.Defs.Building(b.DefId);
        var settings = w.Defs.Condition;
        switch (Tool)
        {
            case ConditionTool.Age:
                state.Wear = NextStage(state.Wear, settings.WearStages);
                break;
            case ConditionTool.Soot:
                state.Scorch = NextStage(state.Scorch, settings.SootStages);
                break;
            case ConditionTool.Damage:
                state.Hp = Math.Max(0, state.Hp - def.Hp * w.Defs.Creative.DamageStep);
                if (state.Hp <= 1e-9)
                {
                    var ruin = w.DestroyBuilding(Id, Cause);
                    c.Events.Publish(new Threats.BuildingDestroyed(Id, b.DefId, Cause));
                    c.Events.Publish(new BuildingRemoved(Id));
                    if (ruin is not null) c.Events.Publish(new RuinAppeared(Id));
                    return;
                }
                break;
            case ConditionTool.Renew:
                w.CancelRepair(Id);
                state.Wear = 0;
                state.Hp = def.Hp;
                state.Scorch = 0;
                break;
        }
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }

    /// <summary>The first stage above the value (the last one when it is past them all).</summary>
    private static double NextStage(double value, IReadOnlyList<double> stages) =>
        stages.FirstOrDefault(s => s > value + 1e-9, stages[^1]);
}
