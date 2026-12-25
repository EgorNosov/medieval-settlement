using Settlement.Simulation.Buildings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// Rendering benchmark: a creative-mode town of about 70 buildings and 90 settlers, measured close
/// up and with the whole map in view. Started with: godot --path game -- --bench --seed=N.
/// Prints "BENCH ..." lines and quits. Numbers are only comparable on the same machine.
/// </summary>
public partial class Bench : Node
{
    private Main _main = null!;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        _ = Run();
    }

    private async Task Run()
    {
        GD.Print($"BENCH on {RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetVideoAdapterVendor()}), window {GetWindow().Size}");
        await Frames(5);
        _main.StartNewGame(777, creative: true);
        var sim = _main.Sim;
        var world = sim.World;
        sim.Enqueue(new SetInfiniteResourcesCommand(true));
        sim.Enqueue(new ChangePopulationCommand(80));
        sim.StepOnce();

        // Fill a spiral around the start with a mix of buildings.
        var kinds = new[] { "house", "house", "woodshed", "bakery", "smithy", "tavern", "storehouse", "house", "well", "field" };
        var placed = 0;
        var start = world.Map.StartPosition;
        for (var r = 14.0; r < 120 && placed < 70; r += 7)
        for (var a = 0.0; a < Math.Tau && placed < 70; a += 9.0 / r)
        {
            var p = start + new Vec2(Math.Cos(a), Math.Sin(a)) * r;
            var def = kinds[placed % kinds.Length];
            var rotation = placed * Math.PI / 12;
            if (world.CheckBuildingPlacement(def, p, rotation) != PlacementError.None) continue;
            sim.Enqueue(new PlaceBuildingCommand(def, p, rotation));
            sim.StepOnce();
            placed++;
        }
        // Roads: rings and spokes between the buildings, where they fit.
        var road = world.Defs.Roads[0].Id;
        for (var r = 10.0; r < 120; r += 14)
        for (var a = 0.0; a < Math.Tau; a += 12.0 / r)
        {
            var p0 = start + new Vec2(Math.Cos(a), Math.Sin(a)) * r;
            var p1 = start + new Vec2(Math.Cos(a + 12.0 / r), Math.Sin(a + 12.0 / r)) * r;
            var p2 = start + new Vec2(Math.Cos(a), Math.Sin(a)) * (r + 14);
            foreach (var end in new[] { p1, p2 })
                if (world.CheckRoadPlacement(road, p0, end) == PlacementError.None)
                {
                    sim.Enqueue(new PlaceRoadCommand(road, p0, end));
                    sim.StepOnce();
                }
        }
        sim.Enqueue(new FinishAllConstructionCommand());
        sim.StepOnce();
        // --season=<id>: the same scenes in a fixed season (stage R7; winter with its mid-winter snow).
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--season=")) is { } seasonArg)
        {
            var id = seasonArg["--season=".Length..];
            var index = world.Defs.Seasons.ToList().FindIndex(x => x.Id == id);
            if (index < 0) GD.PrintErr($"BENCH unknown season '{id}'");
            else
            {
                sim.Enqueue(new SetSeasonCommand(index));
                sim.Enqueue(new SetSnowCommand(id == "winter" ? 0.75 : null));
                sim.StepOnce();
            }
        }
        // --time=day|night (stage R8): the time of day of the scenes (day by default, comparable with
        // the earlier stages); the night scenes are measured in every run as well.
        var baseTime = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--time="))?["--time=".Length..] == "night"
            ? Settlement.Core.Defs.DayPhase.Night : Settlement.Core.Defs.DayPhase.Day;
        sim.Enqueue(new SetTimeOfDayCommand(baseTime));
        sim.StepOnce();
        GD.Print($"BENCH season: {world.Season.Id}, snow {world.Climate.Snow:0.00}, ice {world.Climate.Ice:0.00}, time {baseTime}");
        GD.Print($"BENCH scene: {world.BuildingCount} buildings, {world.SettlerCount} settlers, {world.RoadCount} roads");
        GD.Print($"BENCH terrain bake: {_main.WorldView.Terrain.BakeMilliseconds:0} ms for {_main.WorldView.Terrain.TextureSize} texels");
        var flora = _main.WorldView.Flora;
        _main.WorldView.Flora.Flush();
        GD.Print($"BENCH flora: {flora.InstanceCount} plants ({flora.StandingCount} standing, {flora.GroundCount} ground), " +
                 $"atlas {flora.AtlasMilliseconds:0} ms, scatter {flora.ScatterMilliseconds:0} ms (last flush with shadow bake {flora.ShadowBakeMilliseconds:0} ms); water bake {_main.WorldView.Water.BakeMilliseconds:0} ms");

        sim.Clock.SetSpeed(1);
        sim.Clock.Resume();
        _main.Camera.Zoom = Vector2.One;
        _main.Camera.CenterOn(Units.ToScreen(start));
        await Measure("close (zoom 1)");

        var wv = _main.WorldView;
        // --compare-only (stage R12g): the plain frame at four zooms; the same block in an older version
        // tells whether a stage made the frame longer.
        if (OS.GetCmdlineUserArgs().Contains("--compare-only"))
        {
            foreach (var (view, zoom) in new[] { ("near", 2f), ("close", 1f), ("far", 0.5f), ("whole map", _main.Camera.MinZoom) })
            {
                _main.Camera.Zoom = new Vector2(zoom, zoom);
                await Measure($"compare {view}", 60);
            }
            GetTree().Quit(0);
            return;
        }
        // --quality-only (stage R12e): the levels in turn, close, near and over the whole map; two rounds,
        // and the interface shown against hidden.
        if (OS.GetCmdlineUserArgs().Contains("--quality-only"))
        {
            foreach (var (view, zoom) in new[] { ("near", 2f), ("close", 1f), ("far", 0.5f), ("whole map", _main.Camera.MinZoom) })
            {
                _main.Camera.Zoom = new Vector2(zoom, zoom);
                var sums = new Dictionary<string, double>();
                for (var round = 0; round < 2; round++)
                {
                    foreach (var level in wv.Visuals.Graphics.Levels)
                    {
                        wv.Quality = level;
                        sums[level.Id] = sums.GetValueOrDefault(level.Id) + await Measure($"{view} {level.Id}", 40) / 2;
                    }
                    wv.Quality = wv.Visuals.Graphics.Levels[0];
                    _main.ShowInterface(false);
                    sums["high without interface"] = sums.GetValueOrDefault("high without interface") + await Measure($"{view} without interface", 40) / 2;
                    _main.ShowInterface(true);
                }
                var best = sums[wv.Visuals.Graphics.Levels[0].Id];
                foreach (var (name, ms) in sums) GD.Print($"BENCH SUM {view} {name}: {ms:0.00} ms ({(ms / best - 1) * 100:+0;-0;0} %)");
            }
            GetTree().Quit(0);
            return;
        }
        // --weather-only (stage R10d): each weather against a clear day, in turn, at two zooms.
        if (OS.GetCmdlineUserArgs().Contains("--weather-only"))
        {
            async Task<double> With(string id, string view, bool air = true)
            {
                wv.Weather.ShowAir = air;
                sim.Enqueue(new SetWeatherCommand(world.Defs.Weather.ToList().FindIndex(x => x.Id == id)));
                sim.Enqueue(new SetWeatherStrengthCommand(1));
                sim.Enqueue(new SetWindCommand(-0.4, 0.8)); // the same wind in all: only what falls differs
                var settle = (int)(world.Defs.Climate.Fronts.CreativeTransitionSeconds * sim.Clock.TicksPerSecond) + 2;
                for (var i = 0; i < settle; i++) sim.StepOnce();
                // The ground fully soaked in rain, dry in the baseline (stage R10e).
                for (var i = 0; i < 3000 && (id == "clear" ? world.Climate.Wet > 0 : world.WetChangePerDay > 1 && world.Climate.Wet < 1); i++) sim.StepOnce();
                await Frames(5);
                return await Measure($"{view} {id}{(air ? "" : " (nothing drawn)")}");
            }
            foreach (var (view, zoom) in new[] { ("close", 1f), ("whole map", _main.Camera.MinZoom) })
            {
                _main.Camera.Zoom = new Vector2(zoom, zoom);
                _main.Camera.CenterOn(Units.ToScreen(zoom < 1 ? new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2) : start));
                // --weathers=thunder,fog: only those.
                var chosen = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--weathers="))?["--weathers=".Length..].Split(',');
                foreach (var id in chosen ?? ["clear", "fog", "thunder", "blizzard"]) // clouds' shadows, fog, the thickest rain and snow
                {
                    var (dry, wet) = (0.0, 0.0);
                    for (var k = 0; k < 2; k++) { dry += await With("clear", view, air: false); wet += await With(id, view); }
                    GD.Print($"BENCH weather {view} {id}: clear {dry / 2:0.00} ms, {id} {wet / 2:0.00} ms ({(wet / dry - 1) * 100:+0.0;-0.0} %)");
                }
            }
            GetTree().Quit(0);
            return;
        }
        // --condition-only (stage R9a): what a change of a building's condition costs: the
        // building's own rebuild, the decor plan of the whole map and the flora flush after it.
        if (OS.GetCmdlineUserArgs().Contains("--condition-only"))
        {
            static double Ms(long t0) => (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var ids = world.Buildings.Where(b => world.IsComplete(b.Id)).Select(b => b.Id).ToList();
            var t = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var id in ids) wv.SetConditionOverride(id, Settlement.Simulation.Buildings.BuildingCondition.Worn);
            var rebuild = Ms(t);
            await Frames(3);
            t = System.Diagnostics.Stopwatch.GetTimestamp();
            flora.Flush();
            GD.Print($"BENCH condition: {ids.Count} buildings rebuilt in {rebuild:0.0} ms ({rebuild / Math.Max(1, ids.Count):0.00} ms each), "
                + $"decor plan {wv.DecorMilliseconds:0.0} ms, flora flush {Ms(t):0.0} ms");
            foreach (var id in ids) wv.SetConditionOverride(id, null);
            await Frames(3);
            flora.Flush();
            await Measure("condition steady (zoom 1)");
            // One building changes every 10 frames: the frames around the change.
            var frames = new List<double>();
            for (var k = 0; k < 12; k++)
            {
                var id = ids[k * 7 % ids.Count];
                var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                wv.SetConditionOverride(id, k % 2 == 0 ? Settlement.Simulation.Buildings.BuildingCondition.Damaged : null);
                await Frames(1);
                await Frames(1);
                frames.Add(Ms(t0));
                GD.Print($"BENCH condition change {k}: rebuild + two frames {Ms(t0):0.0} ms, decor plan {wv.DecorMilliseconds:0.0} ms");
                await Frames(8);
            }
            GD.Print($"BENCH condition change: two frames after a change avg {frames.Average():0.0} ms, max {frames.Max():0.0} ms");
            GetTree().Quit(0);
            return;
        }
        // --rooms-only (stage R11e): a frame with an opened room against the same view closed, in turn.
        if (OS.GetCmdlineUserArgs().Contains("--rooms-only"))
        {
            foreach (var (def, zoom) in new[] { ("house", 4f), ("tavern", 4f), ("storehouse", 4f), ("smithy", 4f), ("tavern", 1f), ("tavern", _main.Camera.MinZoom) })
            {
                var b = world.Buildings.Where(x => x.DefId == def && world.IsComplete(x.Id)).OrderBy(x => x.Position.DistanceTo(start)).ThenBy(x => x.Id.Value).First();
                var view = wv.GetBuildingView(b.Id)!;
                _main.Camera.Zoom = new Vector2(zoom, zoom);
                _main.Camera.CenterOn(Units.ToScreen(b.Position));
                var (closed, open, rebuilt, walks) = (0.0, 0.0, 0, 0);
                for (var k = 0; k < 2; k++)
                {
                    wv.SetSelected(null);
                    for (var i = 0; i < 400 && view.Open > 0; i++) await Frames(1);
                    closed += await Measure($"rooms {def} x{zoom:0.0} closed", 60);
                    wv.SetSelected(b.Id);
                    for (var i = 0; i < 400 && view.Open < 1; i++) await Frames(1);
                    var before = view.Rebuilds;
                    open += await Measure($"rooms {def} x{zoom:0.0} open", 60);
                    rebuilt += view.Rebuilds - before;
                    if (view.Walk is not null) walks++;
                }
                GD.Print($"BENCH rooms {def} x{zoom:0.0}: closed {closed / 2:0.00} ms, open {open / 2:0.00} ms ({(open / closed - 1) * 100:+0.0;-0.0} %), "
                    + $"{view.FaceCount(Settlement.Presentation.Buildings.FaceKind.Furniture)} faces, {view.People.Count} people, {rebuilt} rebuilds in 180 frames, somebody walking {walks}/2");
                wv.SetSelected(null);
            }
            // What building an opened room anew costs: its first and every later time.
            var tavern = wv.GetBuildingView(world.Buildings.First(x => x.DefId == "tavern").Id)!;
            wv.SetSelected(world.Buildings.First(x => x.DefId == "tavern").Id);
            for (var i = 0; i < 400 && tavern.Open < 1; i++) await Frames(1);
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < 40; i++) tavern.Lit = !tavern.Lit;
            GD.Print($"BENCH rooms: building an open tavern anew {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 40:0.00} ms");
            GetTree().Quit(0);
            return;
        }
        // --condition-mix (stage R9f): every finished building in another condition, wear and soot
        // stage, a third under scaffolding, against the same village as new; in turn, three times.
        if (OS.GetCmdlineUserArgs().Contains("--condition-mix"))
        {
            var ids = world.Buildings.Where(b => world.IsComplete(b.Id) && !world.Defs.Building(b.DefId).Field).Select(b => b.Id).ToList();
            BuildingCondition[] conditions = [BuildingCondition.Intact, BuildingCondition.Worn, BuildingCondition.Damaged, BuildingCondition.Ruin];
            async Task Mix(bool on)
            {
                for (var k = 0; k < ids.Count; k++)
                {
                    wv.SetStagesOverride(ids[k], on ? new ConditionStages(conditions[k % 4], k % 4, k / 4 % 4, 3, 3) : null);
                    if (on && k % 3 == 0 && k % 4 != 3) wv.ForcedScaffold.Add(ids[k]); else wv.ForcedScaffold.Remove(ids[k]);
                }
                await Frames(5);
                flora.Flush();
                await Frames(5);
            }
            var scenes = new (string Name, float Zoom, Vec2 At)[]
            {
                ("close (zoom 1)", 1f, start),
                ("near (zoom 2.5)", 2.5f, start),
                ("whole map (min zoom)", _main.Camera.MinZoom, new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)),
            };
            var results = scenes.ToDictionary(s => s.Name, _ => (New: new List<double>(), Mixed: new List<double>()));
            for (var round = 0; round < 3; round++)
                foreach (var (name, zoom, at) in scenes)
                {
                    _main.Camera.Zoom = new Vector2(zoom, zoom);
                    _main.Camera.CenterOn(Units.ToScreen(at));
                    await Mix(false);
                    results[name].New.Add(await Measure($"{name} new"));
                    await Mix(true);
                    results[name].Mixed.Add(await Measure($"{name} mixed"));
                    var scaffolds = ids.Sum(id => wv.GetBuildingView(id)?.ScaffoldPieces > 0 ? 1 : 0);
                    GD.Print($"BENCH condition mix {name}: {ids.Count} buildings, {scaffolds} with scaffolding, {Settlement.Game.View.BuildingView.MaterialCount} building materials");
                }
            foreach (var (name, (fresh, mixed)) in results)
                GD.Print($"BENCH condition mix {name}: new {fresh.Average():0.00} ms, mixed {mixed.Average():0.00} ms ({(mixed.Average() / fresh.Average() - 1) * 100:+0.0;-0.0} %)");
            await Mix(false);
            GetTree().Quit(0);
            return;
        }
        // The night on the same scenes (stage R8): the scene light, lit windows, pools, smoke, torches, stars.
        async Task MeasureNight(string name)
        {
            sim.Enqueue(new SetTimeOfDayCommand(Settlement.Core.Defs.DayPhase.Night));
            sim.StepOnce();
            await Frames(5);
            await Measure(name);
            var lit = world.Buildings.Count(b => wv.GetBuildingView(b.Id)?.Lit == true);
            var torches = world.Settlers.Count(s => wv.GetSettlerView(s.Id)?.Torch == true);
            GD.Print($"BENCH {name}: {lit} lit buildings, {wv.LightPools.Count} pools, {wv.Smoke.Count} smoke columns, {torches} torches");
            sim.Enqueue(new SetTimeOfDayCommand(baseTime));
            sim.StepOnce();
            await Frames(5);
        }
        await MeasureNight("night close (zoom 1)");
        // --night-only: day and night measured in turn, three times each, on the same scenes (the
        // difference is a few per cent, about the noise of one measure), and what each light costs.
        if (OS.GetCmdlineUserArgs().Contains("--night-only"))
        {
            async Task<double> At(Settlement.Core.Defs.DayPhase phase, string name)
            {
                sim.Enqueue(new SetTimeOfDayCommand(phase));
                sim.StepOnce();
                await Frames(5);
                var ms = await Measure(name);
                if (phase == Settlement.Core.Defs.DayPhase.Night)
                    GD.Print($"BENCH {name}: {world.Buildings.Count(b => wv.GetBuildingView(b.Id)?.Lit == true)} lit buildings, {wv.LightPools.Count} pools, "
                        + $"{wv.Smoke.Count} smoke columns, {world.Settlers.Count(s => wv.GetSettlerView(s.Id)?.Torch == true)} torches");
                return ms;
            }
            var only = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--night-scene="))?["--night-scene=".Length..];
            async Task Compare(string scene, Action? off = null, Action? on = null)
            {
                if (only is not null && !only.Split('|').Any(scene.StartsWith)) return;
                off?.Invoke();
                double day = 0, night = 0;
                for (var k = 0; k < 3; k++)
                {
                    day += await At(Settlement.Core.Defs.DayPhase.Day, $"{scene} day {k + 1}");
                    night += await At(Settlement.Core.Defs.DayPhase.Night, $"{scene} night {k + 1}");
                }
                on?.Invoke();
                GD.Print($"BENCH {scene}: day {day / 3:0.00} ms, night {night / 3:0.00} ms, night costs {(night - day) / day * 100:+0.0;-0.0} %");
            }
            // The village lives a day first: homes burn firewood (in winter), people go in and out.
            var perDay = (int)(world.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
            for (var i = 0; i < perDay; i++) sim.StepOnce();
            GD.Print($"BENCH after a day: {world.Buildings.Count(b => world.HearthBurns(b.Id, sim.Clock.CurrentTick))} hearths burning");
            _main.Camera.Zoom = Vector2.One;
            _main.Camera.CenterOn(Units.ToScreen(start));
            await Compare("close (zoom 1)");
            _main.Camera.Zoom = new Vector2(2.5f, 2.5f);
            await Compare("near (zoom 2.5)");
            await Compare("near without pools", () => wv.LightPoolsEnabled = false, () => wv.LightPoolsEnabled = true);
            await Compare("near without torches", () => wv.TorchesEnabled = false, () => wv.TorchesEnabled = true);
            await Compare("near without pools or torches", () => { wv.LightPoolsEnabled = false; wv.TorchesEnabled = false; },
                () => { wv.LightPoolsEnabled = true; wv.TorchesEnabled = true; });
            await Compare("near without lit windows", () => wv.WindowsEnabled = false, () => wv.WindowsEnabled = true);
            await Compare("near without stars", () => wv.Atmosphere.StarsEnabled = false, () => wv.Atmosphere.StarsEnabled = true);
            _main.Camera.Zoom = new Vector2(_main.Camera.MinZoom, _main.Camera.MinZoom);
            _main.Camera.CenterOn(Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)));
            await Compare("whole map (min zoom)");
            await Compare("whole map without stars", () => wv.Atmosphere.StarsEnabled = false, () => wv.Atmosphere.StarsEnabled = true);
            await Compare("whole map without pools or torches", () => { wv.LightPoolsEnabled = false; wv.TorchesEnabled = false; },
                () => { wv.LightPoolsEnabled = true; wv.TorchesEnabled = true; });
            await Compare("whole map without smoke", () => wv.SmokeEnabled = false, () => wv.SmokeEnabled = true);
            await Compare("whole map without lit windows", () => wv.WindowsEnabled = false, () => wv.WindowsEnabled = true);
            // A crowd (300 more people): many walk, so many torches.
            foreach (var race in world.Defs.Races)
                for (var k = 0; k < 100; k += world.Defs.Creative.MaxSettlersPerCommand)
                    sim.Enqueue(new ChangePopulationCommand(Math.Min(world.Defs.Creative.MaxSettlersPerCommand, 100 - k), race.Id));
            sim.StepOnce();
            _main.Camera.Zoom = Vector2.One;
            _main.Camera.CenterOn(Units.ToScreen(start));
            await Compare("crowd close (zoom 1)");
            GetTree().Quit(0);
            return;
        }
        // --enemies-only: a great raid (stage В5) against the same scene without it.
        if (OS.GetCmdlineUserArgs().Contains("--enemies-only"))
        {
            await MeasureEnemies(start);
            GetTree().Quit(0);
            return;
        }
        // --crowd-only: just the stage R6 crowd scenes (quick comparisons of the people's cost).
        if (!OS.GetCmdlineUserArgs().Contains("--crowd-only"))
        {
        // Cost of each new layer at zoom 1: measured with it switched off.
        wv.Water.Visible = false;
        await Measure("close without water layer");
        wv.Water.Visible = true;
        wv.Flora.SetLayersVisible(standing: true, ground: true, shadows: false);
        await Measure("close without plant shadows");
        wv.Flora.SetLayersVisible(standing: true, ground: false, shadows: true);
        await Measure("close without ground flora");
        wv.Flora.SetLayersVisible(standing: false, ground: false, shadows: false);
        await Measure("close without plants");
        wv.Flora.SetLayersVisible(standing: true, ground: true, shadows: true);
        // What the seasons cost in the shaders (stage R7): plants and ground drawn as painted.
        wv.Flora.SetSeasonal(false);
        wv.Terrain.SetSeasonal(false);
        await Measure("close without seasonal shading");
        wv.Flora.SetSeasonal(true);
        wv.Terrain.SetSeasonal(true);
        // What the plants cost and where (stage R4 study): culling, wind, transparency, count.
        wv.Flora.SetWind(false);
        await Measure("close without wind");
        wv.Flora.SetWind(true);
        wv.Flora.SetAlphaTest(true);
        await Measure("close with alpha test instead of blending");
        wv.Flora.SetAlphaTest(false);
        wv.Flora.SetDensity(0.5f);
        await Measure("close with half the plants");
        wv.Flora.SetDensity(0.25f);
        await Measure("close with a quarter of the plants");
        wv.Flora.SetDensity(0.02f);
        await Measure("close with 2% of the plants (draw calls kept)");
        wv.Flora.SetDensity(1f);
        wv.Flora.SetMinPixels(100000f);
        await Measure("close with every plant collapsed (vertices only)");
        wv.Flora.SetMinPixels(2f);
        wv.Flora.SetLayersVisible(standing: false, ground: true, shadows: true);
        await Measure("close without standing plants");
        wv.Flora.SetLayersVisible(standing: true, ground: true, shadows: true);
        // Closer still: grass and flowers are drawn, trees fill the screen.
        _main.Camera.Zoom = new Vector2(2.5f, 2.5f);
        await Measure("near (zoom 2.5)");
        await MeasureNight("night near (zoom 2.5)");
        var forest = world.Defs.TerrainIndexOf("forest");
        var woods = Enumerable.Range(0, world.Map.Width * world.Map.Height)
            .Select(i => (X: i % world.Map.Width, Y: i / world.Map.Width))
            .Where(c => c.X > 20 && c.Y > 20 && c.X < world.Map.Width - 20 && c.Y < world.Map.Height - 20)
            .FirstOrDefault(c => world.Map.TerrainAt(c.X, c.Y) == forest && world.Map.TerrainAt(c.X + 6, c.Y + 6) == forest && world.Map.TerrainAt(c.X - 6, c.Y - 6) == forest);
        _main.Camera.Zoom = new Vector2(1.5f, 1.5f);
        _main.Camera.CenterOn(Units.ToScreen(world.Map.CellCenter(woods.X, woods.Y)));
        await Measure("forest (zoom 1.5)");
        _main.Camera.CenterOn(Units.ToScreen(start));
        _main.Camera.Zoom = new Vector2(_main.Camera.MinZoom, _main.Camera.MinZoom);
        _main.Camera.CenterOn(Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)));
        await Measure("whole map (min zoom)");
        await MeasureNight("night whole map (min zoom)");
        wv.Flora.SetLayersVisible(standing: false, ground: false, shadows: false);
        await Measure("whole map without plants");
        wv.Flora.SetLayersVisible(standing: true, ground: true, shadows: true);
        _main.Camera.Zoom = new Vector2(0.6f, 0.6f);
        await Measure("far (zoom 0.6)");
        }

        // Stage R6: a crowd of every race (300 more settlers) in the middle of the town.
        foreach (var race in world.Defs.Races)
            for (var k = 0; k < 100; k += world.Defs.Creative.MaxSettlersPerCommand)
                sim.Enqueue(new ChangePopulationCommand(Math.Min(world.Defs.Creative.MaxSettlersPerCommand, 100 - k), race.Id));
        sim.StepOnce();
        await Frames(10);
        GD.Print($"BENCH crowd: {world.SettlerCount} settlers ({string.Join(", ", world.Defs.Races.Select(r => $"{r.Id} {world.Settlers.Count(s => s.RaceId == r.Id)}"))})");
        // Figures redrawn per frame (a figure redraws only when its pose, frame or facing changes).
        int Redraws() => world.Settlers.Sum(s => wv.GetSettlerView(s.Id)?.Redraws ?? 0);
        async Task MeasureCrowd(string name)
        {
            var before = Redraws();
            var frames = Engine.GetProcessFrames();
            var (sync, layout, hidden) = (wv.PeopleSyncMs, wv.CrowdLayoutMs, wv.HiddenPeopleMs);
            var (sound, shots) = (_main.Sound.TotalMs, _main.Sound.Started.Values.Sum());
            await Measure(name);
            var n = (double)Math.Max(1, Engine.GetProcessFrames() - frames);
            GD.Print($"BENCH {name}: {(Redraws() - before) / n:0.0} figures redrawn per frame, "
                + $"{wv.VisibleSettlerCount} visible, {wv.XRay.Count} silhouettes, {wv.CrowdSpread} spread; CPU per frame: "
                + $"people sync {(wv.PeopleSyncMs - sync) / n:0.00} ms (crowd layout {(wv.CrowdLayoutMs - layout) / n:0.00}, hidden people {(wv.HiddenPeopleMs - hidden) / n:0.00}), "
                + $"sound {(_main.Sound.TotalMs - sound) / n:0.000} ms ({_main.Sound.Started.Values.Sum() - shots} started)");
        }
        _main.Camera.Zoom = Vector2.One;
        _main.Camera.CenterOn(Units.ToScreen(start));
        await MeasureCrowd("crowd close (zoom 1)");
        sim.Enqueue(new SetTimeOfDayCommand(Settlement.Core.Defs.DayPhase.Night));
        sim.StepOnce();
        await Frames(5);
        await MeasureCrowd("night crowd close (zoom 1)");
        GD.Print($"BENCH night crowd close (zoom 1): {world.Settlers.Count(s => wv.GetSettlerView(s.Id)?.Torch == true)} torches, {wv.LightPools.Count} pools");
        sim.Enqueue(new SetTimeOfDayCommand(baseTime));
        sim.StepOnce();
        await Frames(5);
        _main.Camera.Zoom = new Vector2(2.5f, 2.5f);
        await MeasureCrowd("crowd near (zoom 2.5)");
        _main.Camera.Zoom = new Vector2(_main.Camera.MinZoom, _main.Camera.MinZoom);
        _main.Camera.CenterOn(Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)));
        await MeasureCrowd("crowd whole map (min zoom)");
        GetTree().Quit(0);
    }

    /// <summary>What enemies cost: each view is measured before the raid and with it, on a paused clock and with everybody moving.</summary>
    private async Task MeasureEnemies(Vec2 start)
    {
        var (sim, wv, cam) = (_main.Sim, _main.WorldView, _main.Camera);
        var world = sim.World;
        var before = new Dictionary<string, double>();
        async Task Views(string label, Vec2 at)
        {
            foreach (var (view, zoom) in new[] { ("close", 1f), ("near", 2.5f), ("whole map", cam.MinZoom) })
            {
                cam.Zoom = new Vector2(zoom, zoom);
                cam.CenterOn(Units.ToScreen(zoom < 0.5f ? new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2) : at));
                var ms = await Measure($"{label}, {view}", 150);
                if (label == "no enemies") before[view] = ms;
                else GD.Print($"BENCH {label}, {view}: {world.EnemyCount} enemies, {wv.XRay.Foes.Count} hidden, {wv.Fallen.Count} bodies, {(ms / before[view] - 1) * 100:+0.0;-0.0} %");
            }
        }
        await Views("no enemies", start);
        for (var i = 0; i < 4; i++)
        {
            foreach (var id in new[] { "wolves", "bandits", "troll" }) sim.Enqueue(new TriggerEventCommand(id));
            for (var t = 0; t < 40; t++) sim.StepOnce();
        }
        // Let them come up to the town.
        for (var t = 0; t < 600 && world.EnemyCount > 0 && world.Enemies.Min(e => e.Position.DistanceTo(start)) > 40; t++) sim.StepOnce();
        await Frames(5);
        if (world.EnemyCount == 0) { GD.PrintErr("BENCH no enemies came"); return; }
        var one = world.Enemies.OrderBy(e => e.Position.DistanceTo(start)).First();
        await Views("a great raid", one.Position);
    }

    private async Task<double> Measure(string name, int frames = 300)
    {
        await Frames(30); // warm-up
        var times = new List<double>();
        var last = Time.GetTicksUsec();
        for (var i = 0; i < frames; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var now = Time.GetTicksUsec();
            times.Add((now - last) / 1000.0);
            last = now;
        }
        times.Sort();
        var avg = times.Average();
        var shots = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--shots="));
        if (shots is not null)
        {
            var dir = shots["--shots=".Length..];
            System.IO.Directory.CreateDirectory(dir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"bench_{name.Split(' ')[0]}.png"));
        }
        GD.Print($"BENCH {name}: avg {1000 / avg:0.0} fps ({avg:0.00} ms), p95 {times[(int)(times.Count * 0.95)]:0.00} ms");
        return avg;
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
