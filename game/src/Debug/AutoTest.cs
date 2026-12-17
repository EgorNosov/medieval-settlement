using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Controls;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// End-to-end check of the running game. Drives it only through real input events
/// (keys, mouse moves, clicks on map and on HUD buttons) and asserts on simulation and view
/// state. Started with: godot --path game -- --autotest --seed=N [--shots=DIR]
/// Exit code 0 = all checks passed.
/// </summary>
public partial class AutoTest : Node
{
    private Main _main = null!;
    private int _passed;
    private int _failed;
    private string _shotsDir = "";
    private Vec2 _s;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        var shots = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--shots="));
        _shotsDir = shots is null ? ProjectSettings.GlobalizePath("user://autotest") : shots["--shots=".Length..];
        Directory.CreateDirectory(_shotsDir);
        _ = Run();
    }

    private async Task Run()
    {
        try
        {
            await Steps();
        }
        catch (Exception ex)
        {
            Fail("exception", ex.ToString());
        }
        GD.Print($"AUTOTEST RESULT: {_passed} passed, {_failed} failed");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Steps()
    {
        await Frames(5);
        var sim = _main.Sim;
        var world = sim.World;
        _s = world.Map.StartPosition;

        Check("map generated", world.Map.Width > 0 && world.BuildingCount == 0, $"{world.Map.Width}x{world.Map.Height}");
        Check("start area buildable", world.CheckBuildingPlacement("storehouse", _s, 0) == PlacementError.None);
        await Shot("01_start");

        // ---------- Camera ----------
        var cam = _main.Camera;
        var p0 = cam.Position;
        await HoldKey(Key.D, 30);
        Check("camera pans right with D", cam.Position.X > p0.X + 50, $"{p0.X:0} -> {cam.Position.X:0}");
        p0 = cam.Position;
        await HoldKey(Key.W, 30);
        Check("camera pans up with W", cam.Position.Y < p0.Y - 50, $"{p0.Y:0} -> {cam.Position.Y:0}");

        var centre = GetViewport().GetVisibleRect().Size / 2;
        var cursor = centre + new Vector2(200, 100);
        var worldUnderCursor = _main.Tools.ScreenToWorld(cursor);
        for (var i = 0; i < 5; i++) await Wheel(cursor, MouseButton.WheelUp);
        Check("wheel zooms in", cam.Zoom.X > 1.9f, $"zoom {cam.Zoom.X:0.00}");
        var after = _main.Tools.ScreenToWorld(cursor);
        Check("zoom keeps point under cursor", after.DistanceTo(worldUnderCursor) < 0.5, $"{worldUnderCursor} vs {after}");
        await Wheel(cursor, MouseButton.WheelDown);
        Check("wheel zooms out", cam.Zoom.X < 1.9f, $"zoom {cam.Zoom.X:0.00}");

        p0 = cam.Position;
        await MiddleDrag(centre, new Vector2(-120, 0));
        Check("middle-drag pans camera", Math.Abs(cam.Position.X - (p0.X + 120 / cam.Zoom.X)) < 2, $"{p0.X:0} -> {cam.Position.X:0}");

        cam.CenterOn(Bridge.Units.ToPixels(_s));
        await Frames(2);

        // ---------- Placement ----------
        await ClickButton("build:house");
        Check("build button selects house tool", _main.Tools.Mode == ToolMode.PlaceBuilding && _main.Tools.BuildingDefId == "house");
        await MoveTo(At(-8, -8));
        Check("ghost valid on free land", _main.Tools.GhostError == PlacementError.None, _main.Tools.GhostError.ToString());
        await ClickWorld(At(-8, -8));
        Check("house placed", world.BuildingCount == 1 && _main.WorldView.BuildingViewCount == 1);
        var house = world.Buildings.First();
        Check("house at clicked point", house.Position.DistanceTo(At(-8, -8)) < 0.3, house.Position.ToString());

        await MoveTo(At(-6, -7));
        Check("ghost invalid over building", _main.Tools.GhostError == PlacementError.OverlapsBuilding, _main.Tools.GhostError.ToString());
        await Shot("02_ghost_invalid");
        await ClickWorld(At(-6, -7));
        Check("overlapping placement rejected", world.BuildingCount == 1);
        Check("rejection shown to player", _main.Hud.StatusLabel.Text.Contains("Перетинається"), _main.Hud.StatusLabel.Text);

        await TapKey(Key.E);
        await TapKey(Key.E);
        Check("E rotates ghost by 2 x 15°", Math.Abs(_main.Tools.GhostRotation - Math.PI / 6) < 1e-6, $"{_main.Tools.GhostRotation:0.000}");
        await ClickWorld(At(4, -8));
        var rotated = world.Buildings.Last();
        Check("rotated house placed", world.BuildingCount == 2 && Math.Abs(rotated.Rotation - Math.PI / 6) < 1e-6);

        await ClickButton("build:storehouse");
        await ClickWorld(At(-6, 10));
        await ClickButton("build:well");
        await ClickWorld(At(10, 10));
        await ClickButton("build:watchtower");
        await ClickWorld(At(14, -14));
        await ClickButton("build:woodcutter");
        await ClickWorld(At(-15, 12));
        Check("all five test building types placed", world.BuildingCount == 6 && world.Buildings.Select(b => b.DefId).Distinct().Count() == 5,
            string.Join(",", world.Buildings.Select(b => b.DefId)));
        Check("views match simulation", _main.WorldView.BuildingViewCount == world.BuildingCount);

        // ---------- Roads ----------
        await ClickButton("tool:road");
        await ClickWorld(At(-18, 2));
        await MoveTo(At(16, 2));
        Check("road ghost valid", _main.Tools.GhostError == PlacementError.None, _main.Tools.GhostError.ToString());
        await ClickWorld(At(16, 2));
        Check("road placed", world.RoadCount == 1 && _main.WorldView.RoadViewCount == 1);
        await ClickWorld(At(16, -4));
        Check("road continues from previous end", world.RoadCount == 2 && world.Roads.Last().Start.DistanceTo(At(16, 2)) < 0.3);
        await ClickWorld(At(0, 0), MouseButton.Right);
        Check("right click ends road chain", _main.Tools.Mode == ToolMode.Road && _main.Tools.RoadStart is null);

        await ClickButton("build:house");
        await MoveTo(At(0, 2));
        Check("building on road shows invalid", _main.Tools.GhostError == PlacementError.OverlapsRoad, _main.Tools.GhostError.ToString());
        await ClickWorld(At(0, 2));
        Check("building on road rejected", world.BuildingCount == 6);
        await Shot("03_built");

        // ---------- Terrain ----------
        var water = FindNearest(world, t => world.Defs.Terrain(t).Water);
        if (water is { } w)
        {
            cam.CenterOn(Bridge.Units.ToPixels(w));
            await Frames(2);
            await MoveTo(w);
            Check("ghost invalid on water", _main.Tools.GhostError == PlacementError.BlockedTerrain, _main.Tools.GhostError.ToString());
            await Shot("04_water_ghost");
            await ClickWorld(w);
            Check("placement on water rejected", world.BuildingCount == 6 && _main.Hud.StatusLabel.Text.Contains("Непридатна"), _main.Hud.StatusLabel.Text);
            cam.CenterOn(Bridge.Units.ToPixels(_s));
            await Frames(2);
        }
        else Fail("water test", "no water on this map; choose another seed");

        // ---------- Select, move, demolish ----------
        await ClickButton("tool:select");
        await ClickWorld(At(-8, -8));
        Check("click selects building", _main.Tools.Selected == house.Id && _main.Hud.InfoPanel.Visible);
        await Shot("05_selected");

        await ClickButton("move");
        Check("move mode", _main.Tools.Mode == ToolMode.MoveBuilding);
        await ClickWorld(At(-8, -16));
        var moved = world.GetBuilding(house.Id)!;
        Check("building moved", moved.Position.DistanceTo(At(-8, -16)) < 0.3 && _main.Tools.Mode == ToolMode.Select, moved.Position.ToString());

        await ClickButton("demolish_selected");
        Check("demolish from info panel", world.GetBuilding(house.Id) is null && world.BuildingCount == 5);

        await ClickButton("tool:demolish");
        await ClickWorld(At(10, 10));
        Check("demolish tool removes building", world.BuildingCount == 4 && _main.WorldView.BuildingViewCount == 4);
        await ClickWorld(At(-10, 2));
        Check("demolish tool removes road", world.RoadCount == 1 && _main.WorldView.RoadViewCount == 1);

        // ---------- Time ----------
        await TapKey(Key.Space);
        Check("space pauses", sim.Clock.IsPaused);
        var tick = sim.Clock.CurrentTick;
        await Frames(20);
        Check("no ticks while paused", sim.Clock.CurrentTick == tick);
        await TapKey(Key.Key3);
        Check("3 sets speed x3 and resumes", !sim.Clock.IsPaused && Math.Abs(sim.Clock.Speed - 3) < 1e-9);
        await Frames(20);
        Check("time runs again", sim.Clock.CurrentTick > tick);

        await TapKey(Key.Key1);
        var g0 = sim.GameSeconds;
        var r0 = Time.GetTicksMsec();
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        var realSeconds = (Time.GetTicksMsec() - r0) / 1000.0;
        var gameSeconds = sim.GameSeconds - g0;
        Check("game time follows real time at x1", Math.Abs(gameSeconds - realSeconds) < 0.25, $"real {realSeconds:0.00}s, game {gameSeconds:0.00}s");

        await TapKey(Key.Escape);
        Check("escape returns to select mode", _main.Tools.Mode == ToolMode.Select);
        await Shot("06_final");

        // ---------- New map ----------
        var oldSeed = world.Seed;
        await ClickButton("newmap");
        await Frames(3);
        Check("new map generated", _main.Sim.World.Seed != oldSeed && _main.Sim.World.BuildingCount == 0 && _main.WorldView.BuildingViewCount == 0);
        await Shot("07_new_map");
    }

    // ---------- Helpers ----------

    private Vec2 At(double dx, double dy) => new(_s.X + dx, _s.Y + dy);

    private static Vec2? FindNearest(GameWorld world, Func<int, bool> predicate)
    {
        var map = world.Map;
        var (cx, cy) = map.CellOf(map.StartPosition);
        for (var r = 1; r < Math.Max(map.Width, map.Height); r++)
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = cx + dx, y = cy + dy;
            // Require a 3x3 block so the 6 m house is surely over water.
            if (x < 2 || y < 2 || x >= map.Width - 2 || y >= map.Height - 2) continue;
            var ok = true;
            for (var j = -1; j <= 1 && ok; j++)
            for (var i = -1; i <= 1 && ok; i++)
                ok = predicate(map.TerrainAt(x + i, y + j));
            if (ok) return map.CellCenter(x, y);
        }
        return null;
    }

    private void Check(string name, bool ok, string detail = "")
    {
        if (ok) { _passed++; GD.Print($"  PASS  {name}"); }
        else Fail(name, detail);
    }

    private void Fail(string name, string detail)
    {
        _failed++;
        GD.PrintErr($"  FAIL  {name}  {detail}");
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Shot(string name)
    {
        await Frames(2);
        if (DisplayServer.GetName() == "headless") return;
        var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(_shotsDir, name + ".png"));
    }

    private async Task HoldKey(Key key, int frames)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(frames);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(2);
    }

    private async Task TapKey(Key key) => await HoldKey(key, 1);

    private async Task MoveTo(Vec2 world) => await MoveScreen(_main.Tools.WorldToScreen(world));

    private async Task MoveScreen(Vector2 screen, MouseButtonMask mask = 0, Vector2 relative = default)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = screen, GlobalPosition = screen, ButtonMask = mask, Relative = relative });
        await Frames(2);
    }

    private async Task ClickScreen(Vector2 screen, MouseButton button = MouseButton.Left)
    {
        await MoveScreen(screen);
        var mask = button == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right;
        Input.ParseInputEvent(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = button, Pressed = true, ButtonMask = mask });
        await Frames(1);
        Input.ParseInputEvent(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = button, Pressed = false });
        await Frames(3);
    }

    private async Task ClickWorld(Vec2 world, MouseButton button = MouseButton.Left) =>
        await ClickScreen(_main.Tools.WorldToScreen(world), button);

    private async Task ClickButton(string key)
    {
        if (!_main.Hud.Buttons.TryGetValue(key, out var button) || !button.IsVisibleInTree())
        {
            Fail($"button '{key}'", "not found or hidden");
            return;
        }
        await ClickScreen(button.GetGlobalRect().GetCenter());
    }

    private async Task Wheel(Vector2 screen, MouseButton wheel)
    {
        await MoveScreen(screen);
        Input.ParseInputEvent(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = wheel, Pressed = true, Factor = 1 });
        Input.ParseInputEvent(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = wheel, Pressed = false, Factor = 1 });
        await Frames(2);
    }

    private async Task MiddleDrag(Vector2 from, Vector2 delta)
    {
        await MoveScreen(from);
        Input.ParseInputEvent(new InputEventMouseButton { Position = from, GlobalPosition = from, ButtonIndex = MouseButton.Middle, Pressed = true, ButtonMask = MouseButtonMask.Middle });
        await Frames(1);
        await MoveScreen(from + delta, MouseButtonMask.Middle, delta);
        Input.ParseInputEvent(new InputEventMouseButton { Position = from + delta, GlobalPosition = from + delta, ButtonIndex = MouseButton.Middle, Pressed = false });
        await Frames(2);
    }
}
