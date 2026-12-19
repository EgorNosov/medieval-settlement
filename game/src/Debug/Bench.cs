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
        GD.Print($"BENCH scene: {world.BuildingCount} buildings, {world.SettlerCount} settlers, {world.RoadCount} roads");
        GD.Print($"BENCH terrain bake: {_main.WorldView.Terrain.BakeMilliseconds:0} ms for {_main.WorldView.Terrain.TextureSize} texels");

        sim.Clock.SetSpeed(1);
        sim.Clock.Resume();
        _main.Camera.Zoom = Vector2.One;
        _main.Camera.CenterOn(Units.ToScreen(start));
        await Measure("close (zoom 1)");
        _main.Camera.Zoom = new Vector2(_main.Camera.MinZoom, _main.Camera.MinZoom);
        _main.Camera.CenterOn(Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, world.Map.WorldHeight / 2)));
        await Measure("whole map (min zoom)");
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
