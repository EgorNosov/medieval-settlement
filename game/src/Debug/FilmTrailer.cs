using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// Shots of the trailer: --film --clean --scenes=t_camp,... No titles and no fades, a little longer
/// than needed: words, cuts and music are added by tools/trailer. The villages are set up with the
/// creative tools; what people and enemies then do is the simulation's own.
/// </summary>
public partial class Film
{
    /// <summary>No words on the picture and no darkness between the shots.</summary>
    private bool _clean;

    private Dictionary<string, Func<Task>> TrailerScenes() => new()
    {
        ["t_camp"] = TrailerCamp, ["t_work"] = TrailerWork, ["t_rooms"] = TrailerRooms, ["t_world"] = TrailerWorld, ["t_year"] = TrailerYear,
        ["t_bell"] = TrailerBell, ["t_fight"] = War, ["t_sky"] = TrailerSky, ["t_fire"] = TrailerFire, ["t_troll"] = TrailerTroll,
        ["t_graves"] = TrailerGraves, ["t_end"] = TrailerEnd,
    };

    private async Task Shot(string name, double seconds, Action<double> camera, Func<bool>? until = null)
    {
        Begin(name);
        await Hold(seconds, camera, until);
        await Finish();
    }

    /// <summary>An ordinary new game: eight people, a storehouse, and the first houses.</summary>
    private async Task TrailerCamp()
    {
        _main.StartNewGame(_seed);
        ShowHud(false);
        _main.WorldView.ShowWarnings = false;
        _main.Settings.FollowAlarms = false;
        var sim = _main.Sim;
        _heart = World.Map.StartPosition;
        for (var i = 0; i < 9000 && (i < 100 || World.Weather.Id != "clear" || sim.Clock.CurrentTick % 3000 > 900); i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        sim.Clock.Resume();
        Look(_heart, 2.4f);
        await Shot("t_camp", 8, _ => Lead(_heart + new Vec2(2, 2), 9f, 3.5f));
        // Houses rise faster than in life: the clock of the game at a dozen times its speed.
        var built = new List<Vec2>();
        foreach (var def in new[] { "house", "woodcutter", "house" })
            if (Free(def, _heart, 9, 9.5) is { } at)
            {
                sim.Enqueue(new PlaceBuildingCommand(def, at, 0));
                sim.StepOnce();
                built.Add(at);
            }
        var middle = (_heart + built[0]) * 0.5;
        sim.Clock.SetSpeed(12);
        Look(middle, 3.6f);
        await Shot("t_build", 12, _ => Lead(middle, 6f, 4));
    }

    private async Task TrailerWork()
    {
        await Village("winter", 200);
        Season("spring");
        await Live(100);
        _main.Sim.Clock.SetSpeed(1);
        foreach (var (name, what) in new (string, SettlerActivity[])[]
                 {
                     ("t_sow", [SettlerActivity.Sowing]),
                     ("t_carry", [SettlerActivity.CarryingToStorage, SettlerActivity.CarryingOutputs, SettlerActivity.FetchingInputs]),
                 })
            for (var take = 0; take < 2; take++)
            {
                Settler? who = null;
                for (var i = 0; i < 6000 && (who is null || i < 60 * take); i++)
                {
                    _main.Sim.StepOnce();
                    if (i % 10 == 0) who = World.Settlers.FirstOrDefault(s => what.Contains(s.Activity) && (s.Activity == SettlerActivity.Sowing || !Hidden(s.Position))
                        && (s.Activity is not (SettlerActivity.Harvesting or SettlerActivity.Sowing) || s.CurrentStep?.Kind is StepKind.Harvest or StepKind.Sow && s.Timer > 1));
                }
                if (who is null) { GD.Print($"FILM skip: {name}"); continue; }
                await Frames(3);
                Look(who.Position, 8f);
                await Shot(name, 5, _ => Follow(who, 11f));
            }
    }

    private async Task TrailerRooms()
    {
        await Village();
        foreach (var id in new[] { "flour", "iron", "wood" }) _main.Sim.Enqueue(new AddResourceCommand(id, 40));
        await Live(300);
        var view = _main.WorldView;
        foreach (var def in new[] { "bakery", "smithy", "tavern" })
        {
            Building? found = null;
            for (var i = 0; i < 6000 && found is null; i += 20)
            {
                for (var k = 0; k < 20; k++) _main.Sim.StepOnce();
                await Frames(1);
                found = World.Buildings.FirstOrDefault(b => b.DefId == def && view.PeopleInside(b.Id).Count > 0);
            }
            if (found is null) { GD.Print($"FILM skip: nobody in {def}"); continue; }
            Look(found.Position - new Vec2(1, 1), 9f);
            await Shot("t_" + def, 6, t =>
            {
                if (t > 0.6) view.ShownOpen = found.Id;
                Lead(found.Position - new Vec2(1, 1), 12.5f, 2f);
            });
            view.ShownOpen = null;
        }
    }

    private async Task TrailerWorld()
    {
        await Village();
        await Live(600);
        _main.Sim.Clock.SetSpeed(1);
        ShowHud(true);
        _main.Hud.OpenSide("diplomacy");
        await Frames(40);
        await Shot("t_world", 7, _ => { });
        _main.Hud.OpenSide(null);
        ShowHud(false);
    }

    /// <summary>One place in the autumn and in the winter: the cut between them needs the very same view.</summary>
    private async Task TrailerYear()
    {
        await Village("winter", 200);
        foreach (var (id, ticks) in new[] { ("spring", 2500), ("summer", 9000), ("autumn", 2500), ("winter", 3000) })
        {
            Season(id);
            await Live(ticks);
            _main.Sim.Clock.SetSpeed(1);
            Look(_heart, 2f);
            await Frames(20);
            await Shot("t_" + id, 6, _ => { });
        }
        // The first dusk of winter, then the wind.
        await Hour(15.5);
        _main.Sim.Clock.SetSpeed(World.Defs.Calendar.SecondsPerDay * 0.25 / 8);
        await Shot("t_dusk", 8, _ => { });
    }

    private async Task TrailerBell()
    {
        await Village();
        var sim = _main.Sim;
        Season("autumn");
        await Live(1200);
        if (Free("belfry", _heart, 10, 9) is not { } at) { GD.Print("FILM skip: no belfry"); return; }
        sim.Enqueue(new PlaceBuildingCommand("belfry", at, 0));
        sim.Enqueue(new FinishAllConstructionCommand());
        sim.StepOnce();
        var belfry = World.Buildings.First(b => b.DefId == "belfry");
        sim.Enqueue(new SetThreatsCommand(true));
        sim.Enqueue(new TriggerEventCommand("wolves"));
        for (var i = 0; i < 6000 && !AlarmRules.Tolls(World, belfry.Id); i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        Look(at, 4.5f);
        await Shot("t_bell", 6, _ => Lead(at - new Vec2(2, 2), 9f, 3));
        if (World.Enemies.OrderBy(e => e.Position.DistanceTo(_heart)).FirstOrDefault() is not { } wolf) return;
        var last = wolf.Position;
        Look(last, 8f);
        await Shot("t_wolves", 7, _ =>
        {
            if (World.GetEnemy(wolf.Id) is { } now) last = now.Position;
            Lead(last, 10f, 1.5f);
        });
    }

    private async Task TrailerSky()
    {
        await Village();
        var sim = _main.Sim;
        var settle = (int)(World.Defs.Climate.Fronts.CreativeTransitionSeconds * sim.Clock.TicksPerSecond) + 2;
        foreach (var (id, season, phase) in new[] { ("thunder", "summer", DayPhase.Night), ("blizzard", "winter", DayPhase.Day) })
        {
            Season(season);
            sim.Enqueue(new SetTimeOfDayCommand(phase));
            var index = World.Defs.Weather.ToList().FindIndex(w => w.Id == id);
            sim.Enqueue(new SetWeatherCommand(index));
            sim.Enqueue(new SetWeatherStrengthCommand(1));
            sim.Enqueue(new SetWindCommand(-0.4, World.Defs.Weather[index].Wind[1]));
            await Live(settle, calm: false);
            sim.Clock.SetSpeed(1);
            Look(_heart, 2.4f);
            await Frames(30);
            var struck = 0;
            await Shot("t_" + id, 6, t =>
            {
                if (id == "thunder" && t > 0.8 + struck * 1.6) _main.WorldView.Weather.Strike(_heart + new Vec2(-14 + struck++ * 14, -10));
                Lead(_heart, 3.2f, 5);
            });
        }
    }

    private async Task TrailerFire()
    {
        await Village();
        var sim = _main.Sim;
        Season("summer");
        await Live(600);
        sim.Enqueue(new SetTimeOfDayCommand(DayPhase.Night));
        sim.Enqueue(new SetThreatsCommand(true));
        Building? burning = null;
        for (var i = 0; i < 12000 && burning is null; i++)
        {
            if (i % 50 == 0) sim.Enqueue(new TriggerEventCommand("lightning"));
            sim.StepOnce();
            burning = World.Buildings.FirstOrDefault(b => World.GetState(b.Id)!.Burning && b.Position.DistanceTo(_heart) < 34);
        }
        if (burning is null) { GD.Print("FILM skip: no fire"); return; }
        for (var i = 0; i < 160; i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        Look(burning.Position, 4f);
        await Shot("t_fire", 9, _ => Lead(burning.Position, 6f, 4));
    }

    private async Task TrailerTroll()
    {
        await Village();
        var sim = _main.Sim;
        Season("summer");
        await Live(600);
        sim.Enqueue(new SetThreatsCommand(true));
        sim.Enqueue(new TriggerEventCommand("troll"));
        for (var i = 0; i < 200 && World.EnemyCount == 0; i++) sim.StepOnce();
        if (World.Enemies.FirstOrDefault() is not { } troll) { GD.Print("FILM skip: no troll"); return; }
        var whole = World.Buildings.ToDictionary(b => b.Id, b => World.GetState(b.Id)!.Hp);
        bool Close() => World.Buildings.Any(b => b.Position.DistanceTo(troll.Position) < 17 && !World.Defs.Building(b.DefId).Walkable);
        for (var i = 0; i < 9000 && World.GetEnemy(troll.Id) is not null && !Close(); i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        var last = troll.Position;
        Look(last, 6f);
        await Shot("t_troll", 20, _ =>
        {
            if (World.GetEnemy(troll.Id) is { } now) last = now.Position;
            Lead(last, 7.5f, 2);
        });
        GD.Print($"FILM troll hurt {World.Buildings.Count(b => whole.TryGetValue(b.Id, out var hp) && World.GetState(b.Id)!.Hp < hp)} buildings");
    }

    /// <summary>People stand at the graves in the snow, as they do on the day of memory.</summary>
    private async Task TrailerGraves()
    {
        await Village();
        var sim = _main.Sim;
        if (Free("cemetery", _heart, 26, 14) is not { } at) { GD.Print("FILM skip: no cemetery"); return; }
        sim.Enqueue(new PlaceBuildingCommand("cemetery", at, 0));
        sim.Enqueue(new FinishAllConstructionCommand());
        sim.StepOnce();
        foreach (var s in World.Settlers.OrderBy(s => s.Id.Value).Take(9).ToList()) s.Health = 0;
        for (var i = 0; i < 14000 && (i < 50 || World.BodyCount > 0); i++) sim.StepOnce();
        Season("winter");
        await Live(1500);
        sim.Enqueue(new SetWeatherCommand(World.Defs.Weather.ToList().FindIndex(w => w.Id == "snow")));
        sim.Enqueue(new SetWeatherStrengthCommand(0.6));
        for (var i = 0; i < 200; i++) sim.StepOnce();
        var yard = World.Buildings.First(b => b.DefId == "cemetery");
        var def = World.Defs.Building("cemetery");
        foreach (var s in World.Settlers.Where(s => s.Reservations.Count == 0).OrderBy(s => s.Position.DistanceTo(at)).Take(14).ToList())
        {
            s.Plan.Clear();
            s.Plan.Add(new TaskStep(StepKind.MoveTo) { Point = BurialRules.GraveSpot(def, yard.Footprint, s.Id.Value * 7 % 20), Activity = SettlerActivity.Remembering });
            s.Plan.Add(new TaskStep(StepKind.Remember) { Building = yard.Id, Duration = 300, Activity = SettlerActivity.Remembering });
            (s.StepIndex, s.Path, s.StepStarted, s.Timer) = (0, null, false, 0);
        }
        for (var i = 0; i < 900; i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        Look(at, 6.5f);
        await Frames(20);
        await Shot("t_graves", 9, _ => Lead(at, 4f, 9));
    }

    /// <summary>Spring again, and the evening of the last shot, behind the name of the game.</summary>
    private async Task TrailerEnd()
    {
        await Village("winter", 200);
        Season("spring");
        await Live(2500);
        _main.Sim.Clock.SetSpeed(1);
        Look(_heart, 4f);
        await Shot("t_spring_again", 8, _ => Lead(_heart, 2.4f, 5));
        await Hour(17);
        LightHomes(1);
        _main.Sim.Clock.SetSpeed(World.Defs.Calendar.SecondsPerDay * 0.16 / 14);
        Look(_heart, 2.6f);
        await Shot("t_evening", 14, _ => Lead(_heart, 1.7f, 9));
        LightHomes(0);
    }
}
