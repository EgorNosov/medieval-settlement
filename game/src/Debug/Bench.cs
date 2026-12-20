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
        GD.Print($"BENCH season: {world.Season.Id}, snow {world.Climate.Snow:0.00}, ice {world.Climate.Ice:0.00}");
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
            await Measure(name);
            var n = (double)Math.Max(1, Engine.GetProcessFrames() - frames);
            GD.Print($"BENCH {name}: {(Redraws() - before) / n:0.0} figures redrawn per frame, "
                + $"{wv.VisibleSettlerCount} visible, {wv.XRay.Count} silhouettes, {wv.CrowdSpread} spread; CPU per frame: "
                + $"people sync {(wv.PeopleSyncMs - sync) / n:0.00} ms (crowd layout {(wv.CrowdLayoutMs - layout) / n:0.00}, hidden people {(wv.HiddenPeopleMs - hidden) / n:0.00})");
        }
        _main.Camera.Zoom = Vector2.One;
        _main.Camera.CenterOn(Units.ToScreen(start));
        await MeasureCrowd("crowd close (zoom 1)");
        _main.Camera.Zoom = new Vector2(2.5f, 2.5f);
        await MeasureCrowd("crowd near (zoom 2.5)");
        _main.Camera.Zoom = new Vector2(_main.Camera.MinZoom, _main.Camera.MinZoom);
        _main.Camera.CenterOn(Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)));
        await MeasureCrowd("crowd whole map (min zoom)");
        GetTree().Quit(0);
    }

    private async Task Measure(string name)
    {
        await Frames(30); // warm-up
        var times = new List<double>();
        var last = Time.GetTicksUsec();
        for (var i = 0; i < 300; i++)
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
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
