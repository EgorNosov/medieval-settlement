using Settlement.Simulation.Buildings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Presentation.Sound;
using Settlement.Presentation.Interface;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Game.UI;
using Settlement.Game.UI.Panels;
using Settlement.Game.View;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.People;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;
using Aabb = Settlement.Core.Geometry.Aabb;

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
    private bool _keepFed;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        var shots = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--shots="));
        _shotsDir = shots is null ? ProjectSettings.GlobalizePath("user://autotest") : shots["--shots=".Length..];
        Directory.CreateDirectory(_shotsDir);
        // Start from empty save slots (the autotest has its own folder, see Main).
        if (Directory.Exists(_main.Saves.Directory)) Directory.Delete(_main.Saves.Directory, true);
        _ = Run();
    }

    private async Task Run()
    {
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--panels")) await PanelTour();
            else if (OS.GetCmdlineUserArgs().Contains("--deals")) await DealsAlone();
            else if (OS.GetCmdlineUserArgs().Contains("--bell")) await BellAlone();
            else
            {
                await CheckScrolling();
                await Steps();
                Check("the panels were looked over in the pictures", _panelLooks > 30, $"{_panelLooks}");
            }
        }
        catch (Exception ex)
        {
            Fail("exception", ex.ToString());
        }
        GD.Print($"AUTOTEST RESULT: {_passed} passed, {_failed} failed");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>Mean lightness of the right side of the window, where no panel of the main menu lies.</summary>
    private float MenuLight()
    {
        var image = GetViewport().GetTexture().GetImage();
        var (sum, n) = (0f, 0);
        for (var x = image.GetWidth() * 7 / 10; x < image.GetWidth(); x += 7)
            for (var y = 0; y < image.GetHeight(); y += 7, n++)
                sum += image.GetPixel(x, y).Luminance;
        return sum / n;
    }

    private async Task Steps()
    {
        await Frames(5);

        // ---------- Main menu ----------
        Check("main menu shown at start", _main.Menus.Current == GameMenus.Screen.Main && !_main.Hud.Visible && !_main.HasGame);
        Check("the main menu tells the version", _main.Menus.Version.IsVisibleInTree() && System.Text.RegularExpressions.Regex.IsMatch(_main.Menus.Version.Text, @"^Версія \d+\.\d+\.\d+$"), _main.Menus.Version.Text);
        var seedArg = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--seed="));
        if (seedArg is not null) Check("seed field filled from --seed", _main.Menus.SeedField.Text == seedArg["--seed=".Length..], _main.Menus.SeedField.Text);
        Check("founders' race defaults to start.json", _main.Menus.ChosenRace == _main.Defs.Start.Race
            && _main.Menus.Buttons["menu:race"].Text.Contains(_main.Defs.Race(_main.Defs.Start.Race).Name), _main.Menus.Buttons["menu:race"].Text);
        // The village behind the menu: evening comes picture by picture, and it covers the window.
        var backdrop = _main.Menus.Backdrop;
        var look = _main.Visuals.Interface.Menu;
        var today = backdrop.Month;
        Check("a village stands behind the main menu", backdrop.IsVisibleInTree() && backdrop.Pictures == look.PicturesOf(today).Count && backdrop.Pictures > 1, $"{backdrop.Pictures} of {look.PicturesOf(today).Count}, month {today}");
        // Each season has its own look; the checks below are made in autumn, whatever the date is.
        var seasonLight = new List<float>();
        foreach (var month in new[] { 1, 4, 7, 10 })
        {
            backdrop.ShowMonth(month);
            await Frames(3);
            seasonLight.Add(MenuLight());
            await Shot($"00a_menu_month_{month:00}");
            Check($"the menu has all its pictures in month {month}", backdrop.Pictures == look.PicturesOf(month).Count && backdrop.Pictures > 1, $"{backdrop.Pictures}");
        }
        Check("the menu is white with snow in winter", seasonLight[0] > seasonLight.Skip(1).Max() + 0.05f, string.Join(" ", seasonLight.Select(l => l.ToString("0.00"))));
        Check("\"continue\" is offered only when something is saved", _main.Menus.Buttons["menu:continue"].Visible == (SaveStore.Latest(_main.Saves.List()) is not null));
        backdrop.ShowAt(0);
        await Frames(3);
        var menuBefore = MenuLight();
        backdrop.ShowAt(look.Hold + look.Turn / 2);
        await Frames(3);
        var turning = backdrop.Turning;
        var night = backdrop.Pictures / 2;
        backdrop.ShowAt((look.Hold + look.Turn) * night);
        await Frames(3);
        var menuNight = MenuLight();
        await Shot("00b_menu_night");
        Check("the evening behind the menu goes on", turning is > 0.1f and < 0.9f && backdrop.Current == night && menuNight < menuBefore - 0.05f,
            $"turning {turning:0.00}, picture {backdrop.Current}, light {menuBefore:0.00} -> {menuNight:0.00}");
        // The notice after a crash; that a crash is noticed is tested in SessionMarkTests.
        _main.Menus.Show(GameMenus.Screen.Crash);
        await Frames(3);
        await Shot("00c_crash");
        Check("the notice after a crash offers the log", _main.Menus.Buttons["crash:folder"].IsVisibleInTree() && !_main.Menus.Buttons["menu:new"].IsVisibleInTree());
        await ClickButton("crash:copy");
        Check("the notice after a crash copies the facts for a message", _main.Menus.Buttons["crash:copy"].Text == GameMenus.CopiedText && DisplayServer.ClipboardGet() == _main.Report().Text(),
            DisplayServer.ClipboardGet().Replace("\n", " | "));
        await ClickButton("crash:close");
        Check("the notice leads on to the main menu", _main.Menus.Current == GameMenus.Screen.Main);
        backdrop.ShowMonth(today);
        var raceTexts = new HashSet<string>();
        for (var i = 0; i < _main.Defs.Races.Count; i++)
        {
            await ClickButton("menu:race");
            raceTexts.Add(_main.Menus.RaceInfo.Text);
        }
        Check("race button cycles through every race and back", _main.Menus.ChosenRace == _main.Defs.Start.Race
            && raceTexts.Count == _main.Defs.Races.Count, $"{_main.Menus.ChosenRace}, {raceTexts.Count} descriptions");
        var levelTexts = new HashSet<string>();
        Check("difficulty defaults to the data's", _main.Menus.ChosenDifficulty == _main.Defs.DefaultDifficulty.Id
            && _main.Menus.Buttons["menu:difficulty"].Text.Contains(_main.Defs.DefaultDifficulty.Name), _main.Menus.Buttons["menu:difficulty"].Text);
        for (var i = 0; i < _main.Defs.Difficulties.Count; i++)
        {
            await ClickButton("menu:difficulty");
            levelTexts.Add(_main.Menus.DifficultyInfo.Text);
        }
        Check("difficulty button cycles through every level and back", _main.Menus.ChosenDifficulty == _main.Defs.DefaultDifficulty.Id
            && levelTexts.Count == _main.Defs.Difficulties.Count, $"{_main.Menus.ChosenDifficulty}, {levelTexts.Count} descriptions");
        // Which factions live in the new world: all, unless some are switched off.
        var allFactions = _main.Defs.Factions.Count;
        await ClickButton("menu:factions");
        var skipped = _main.Defs.Factions[^1].Id;
        await ClickButton("faction:" + skipped);
        await Shot("00a_factions");
        Check("a faction can be left out of the new world", _main.Menus.Factions.Chosen.Count == allFactions - 1 && !_main.Menus.Factions.Chosen.Contains(skipped)
            && _main.Menus.Buttons["menu:factions"].Text.Contains($"{allFactions - 1} з {allFactions}"), _main.Menus.Buttons["menu:factions"].Text);
        await ClickButton("faction:" + skipped);
        await ClickButton("factions:back");
        Check("all factions are in by default", _main.Menus.Factions.Chosen.Count == allFactions && _main.Menus.Buttons["menu:factions"].Text.Contains("усі"));
        await Shot("00_main_menu");
        await ClickButton("menu:new");
        await Frames(5);
        Check("new game starts from the menu", _main.HasGame && !_main.Menus.IsOpen && _main.Hud.Visible && !_main.Sim.World.Creative.Enabled);
        Check("founders are of the chosen race", _main.Sim.World.PlayerRace == _main.Defs.Start.Race
            && _main.Sim.World.Settlers.All(x => x.RaceId == _main.Defs.Start.Race));

        var sim = _main.Sim;
        var world = sim.World;
        _s = world.Map.StartPosition;

        Check("map generated", world.Map.Width > 0, $"{world.Map.Width}x{world.Map.Height}");
        CheckStartCamp(world);
        await Shot("01_start");

        // The layout checks below place buildings by clicks; pause so settlers do not finish
        // (and lock in place) the sites before the move test. Commands still apply on pause.
        await TapKey(Key.Space);
        Check("space pauses", sim.Clock.IsPaused);

        // ---------- Camera ----------
        var cam = _main.Camera;
        var p0 = cam.Position;
        await HoldKeyFor(Key.D, 0.5);
        Check("camera pans right with D", cam.Position.X > p0.X + 50, $"{p0.X:0} -> {cam.Position.X:0}");
        p0 = cam.Position;
        await HoldKeyFor(Key.W, 0.5);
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

        cam.CenterOn(Bridge.Units.ToScreen(_s));
        await Frames(2);

        // ---------- Isometric projection (graphics redesign R1) ----------
        Check("ground layer has the isometric transform", _main.WorldView.Ground.Transform.IsEqualApprox(Units.GroundTransform));
        var o = _main.Tools.WorldToScreen(_s);
        var ex = _main.Tools.WorldToScreen(_s + new Vec2(10, 0));
        var ey = _main.Tools.WorldToScreen(_s + new Vec2(0, 10));
        Check("world axes run diagonally on screen, 2:1", ex.X > o.X && ex.Y > o.Y && ey.X < o.X && ey.Y > o.Y
            && Math.Abs((ex.X - o.X) - 2 * (ex.Y - o.Y)) < 1 && Math.Abs((o.X - ey.X) - 2 * (ey.Y - o.Y)) < 1, $"{o} {ex} {ey}");
        foreach (var zoom in new[] { 0.5f, 1f, 2.5f })
        {
            cam.Zoom = new Vector2(zoom, zoom);
            cam.CenterOn(Bridge.Units.ToScreen(_s));
            await Frames(2);
            var error = new[] { At(-20, 8), At(15, -11), At(3, 3) }
                .Select(p => _main.Tools.ScreenToWorld(_main.Tools.WorldToScreen(p)).DistanceTo(p)).Max();
            Check($"cursor maps back to the same ground point at zoom {zoom}", error < 0.05, $"{error:0.000} m");
        }
        cam.Zoom = Vector2.One;
        cam.CenterOn(Bridge.Units.ToScreen(new Vec2(-80, world.Map.WorldHeight + 80)));
        var camGround = Units.ToWorld(cam.Position);
        Check("camera stays over the map (diamond bounds)", camGround.DistanceTo(new Vec2(0, world.Map.WorldHeight)) < 0.05, camGround.ToString());
        cam.CenterOn(Bridge.Units.ToScreen(_s));
        await Frames(2);

        // ---------- Ground, biomes and the map edge (graphics redesign R2) ----------
        var terrainView = _main.WorldView.Terrain;
        var tpc = _main.Visuals.Terrain.TexelsPerCell;
        Check("ground texture baked finer than the cell grid", terrainView.TextureSize == new Vector2I(world.Map.Width * tpc, world.Map.Height * tpc) && tpc > 1,
            $"{terrainView.TextureSize}, {tpc} texels a cell, {terrainView.BakeMilliseconds:0} ms");
        var fresh = new Settlement.Presentation.Terrain.TerrainPainter(world.Map, world.Defs, _main.Visuals.Terrain, world.Seed);
        var probe = At(7.3, -4.9);
        Check("ground colours follow from the seed alone", fresh.Sample(probe) == terrainView.Painter.Sample(probe));
        Check("ground detail shader on", terrainView.Material is ShaderMaterial);
        Check("map ends in a cut-away diorama edge", _main.WorldView.Edge.FaceCount > 100, $"{_main.WorldView.Edge.FaceCount} faces");

        // ---------- Plants and water (graphics redesign R3) ----------
        var flora = _main.WorldView.Flora;
        Check("the map is planted without a node per plant",
            flora.InstanceCount > 10_000 && flora.StandingCount > 1_000 && flora.BandCount + 2 * flora.TileCount < 2_000,
            $"{flora.InstanceCount} plants ({flora.StandingCount} standing) in {flora.BandCount} bands and {flora.TileCount} tiles");
        var freshFlora = new Settlement.Presentation.Flora.FloraScatter(world.Map, world.Defs, _main.Visuals.Flora, fresh, world.Seed);
        var area = new Aabb(_s.X + 40, _s.Y + 40, _s.X + 72, _s.Y + 72);
        var mine = new List<Settlement.Presentation.Flora.FloraInstance>();
        freshFlora.Scatter(area.MinX, area.MinY, area.MaxX, area.MaxY, mine,
            new Settlement.Presentation.Flora.FloraObstacles(world.Buildings.Select(b => b.Footprint), _main.WorldView.Roads.Shape));
        Check("plants follow from the seed alone", mine.OrderBy(p => p.X).ThenBy(p => p.Y).SequenceEqual(flora.InstancesIn(area).OrderBy(p => p.X).ThenBy(p => p.Y)),
            $"{mine.Count} plants in the probe area");
        var startCamp = world.Buildings.First();
        Check("nothing grows under the start camp",
            !flora.InstancesIn(startCamp.Footprint.Bounds()).Any(p => Settlement.Presentation.Roads.RoadPaving.Distance(startCamp.Footprint, p.Position) < 0.25));
        var zoomBefore = cam.Zoom;
        cam.Zoom = new Vector2(cam.MinZoom, cam.MinZoom);
        await Frames(2);
        var hiddenFar = !flora.GroundFloraVisible;
        cam.Zoom = new Vector2(2.5f, 2.5f);
        await Frames(2);
        Check("grass and flowers drawn only when zoomed in", hiddenFar && flora.GroundFloraVisible);
        cam.Zoom = zoomBefore;
        await Frames(2);
        var waterView = _main.WorldView.Water;
        Check("water bodies told apart", waterView.Bodies.Bodies.Count > 0 && waterView.Material is ShaderMaterial,
            string.Join(", ", waterView.Bodies.Bodies.GroupBy(b => b.Kind).Select(g => $"{g.Count()} {g.Key}")));

        // ---------- Placement ----------
        var b0 = world.BuildingCount; // the start camp
        await ClickButton("build:house");
        Check("build button selects house tool", _main.Tools.Mode == ToolMode.PlaceBuilding && _main.Tools.BuildingDefId == "house");
        Check("build grid shown while placing", _main.Tools.GridVisible);
        await MoveTo(At(-12, -10));
        Check("ghost valid on free land", _main.Tools.GhostError == PlacementError.None, _main.Tools.GhostError.ToString());
        await ClickWorld(At(-12, -10));
        Check("house placed", world.BuildingCount == b0 + 1 && _main.WorldView.BuildingViewCount == b0 + 1);
        var house = world.Buildings.Last();
        Check("house at clicked point", house.Position.DistanceTo(At(-12, -10)) < 0.3, house.Position.ToString());
        await Frames(1);
        var store = world.Storages().First().Building;
        Check("finished storehouse drawn with walls, gable and roof slopes", _main.WorldView.GetBuildingView(store.Id)?.VisibleFaceCount >= 4,
            $"{_main.WorldView.GetBuildingView(store.Id)?.VisibleFaceCount} faces");
        Check("site drawn on the ground without walls yet", _main.WorldView.GetBuildingView(house.Id)?.VisibleFaceCount == 0);

        // Stage R4: architecture, materials and yard decorations.
        var storeView = _main.WorldView.GetBuildingView(store.Id)!;
        var storeLook = _main.WorldView.Visuals.Building(store.DefId);
        Check("building shows one of its architectural variants", storeLook.VariantsAt(storeView.Level).Contains(storeView.Variant), storeView.Variant.Name);
        Check("building drawn with door and windows", storeView.FaceCount(Settlement.Presentation.Buildings.FaceKind.Door)
            + storeView.FaceCount(Settlement.Presentation.Buildings.FaceKind.Window) >= 1,
            $"doors {storeView.FaceCount(Settlement.Presentation.Buildings.FaceKind.Door)}, windows {storeView.FaceCount(Settlement.Presentation.Buildings.FaceKind.Window)}");
        Check("building material shader in use", storeView.Material is ShaderMaterial { Shader: not null });
        var yard = store.Footprint.Bounds();
        var nearStore = _main.WorldView.Flora.DecorIn(new Settlement.Core.Geometry.Aabb(yard.MinX - 4, yard.MinY - 4, yard.MaxX + 4, yard.MaxY + 4)).Count();
        Check("yard decorations around a finished building", nearStore > 0 && _main.WorldView.DecorUpdates > 0, $"{nearStore} props near the storehouse");

        await MoveTo(At(-10, -9));
        Check("ghost invalid over building", _main.Tools.GhostError == PlacementError.OverlapsBuilding, _main.Tools.GhostError.ToString());
        await Shot("02_ghost_invalid");
        await ClickWorld(At(-10, -9));
        Check("overlapping placement rejected", world.BuildingCount == b0 + 1);
        Check("rejection shown to player", _main.Hud.StatusLabel.Text.Contains("Перетинається"), _main.Hud.StatusLabel.Text);

        await TapKey(Key.E);
        await TapKey(Key.E);
        Check("E rotates ghost by 2 x 15°", Math.Abs(_main.Tools.GhostRotation - Math.PI / 6) < 1e-6, $"{_main.Tools.GhostRotation:0.000}");
        await ClickWorld(At(2, -12));
        var rotated = world.Buildings.Last();
        Check("rotated house placed", world.BuildingCount == b0 + 2 && Math.Abs(rotated.Rotation - Math.PI / 6) < 1e-6);

        await ClickButton("build:storehouse");
        await ClickWorld(At(-12, 12));
        await ClickButton("build:well");
        await ClickWorld(At(10, 12));
        await ClickButton("build:watchtower");
        await ClickWorld(At(14, -14));
        await ClickButton("build:woodcutter");
        await ClickWorld(At(2, 14));
        Check("all five test building types placed", world.BuildingCount == b0 + 6 && world.Buildings.Select(b => b.DefId).Distinct().Count() == 5,
            string.Join(",", world.Buildings.Select(b => b.DefId)));
        Check("views match simulation", _main.WorldView.BuildingViewCount == world.BuildingCount + world.RuinCount);

        // ---------- Roads ----------
        await ClickButton("tool:road");
        await ClickWorld(At(-18, 6));
        await MoveTo(At(16, 6));
        Check("road ghost valid", _main.Tools.GhostError == PlacementError.None, _main.Tools.GhostError.ToString());
        await ClickWorld(At(16, 6));
        Check("road placed", world.RoadCount == 1 && _main.WorldView.RoadViewCount == 1);
        await ClickWorld(At(16, -4));
        Check("road continues from previous end", world.RoadCount == 2 && world.Roads.Last().Start.DistanceTo(At(16, 6)) < 0.3);
        await Frames(1);
        var network = _main.WorldView.Roads;
        Check("road chain drawn as one path with a rounded turn", network.Shape is { Paths.Count: 1, Junctions.Count: 0 } shape
            && shape.Paths[0].Points.Count > 4 && !shape.Paths[0].Points.Any(p => p.DistanceTo(At(16, 6)) < 0.5),
            $"{network.Shape?.Paths.Count} paths, {network.Shape?.Junctions.Count} junctions");
        Check("roads in the village are cobbled", network.PavedNear(At(0, 6)) > 0.8, $"{network.PavedNear(At(0, 6)):0.00}");
        Check("roads far from buildings are dirt tracks", network.PavingAt(_s + new Vec2(world.Map.WorldWidth, 0)) == 0);
        await ClickWorld(At(0, 0), MouseButton.Right);
        Check("right click ends road chain", _main.Tools.Mode == ToolMode.Road && _main.Tools.RoadStart is null);

        // A road started beside another one snaps onto it and makes a T-junction.
        var tEnd = new[] { At(-4, 20), At(-4, -8), At(4, 20), At(4, -8) }.FirstOrDefault(e =>
            world.CheckRoadPlacement(world.Defs.Roads[0].Id, _main.Tools.SnapRoadPoint(At(e.X - _s.X, 7.6)), e) == PlacementError.None);
        if (tEnd != default)
        {
            await ClickWorld(new Vec2(tEnd.X, _s.Y + 7.6));
            Check("road start snaps onto the side of a road", _main.Tools.RoadStart is { } snapped && Math.Abs(snapped.Y - At(0, 6).Y) < 1e-6,
                $"{_main.Tools.RoadStart}");
            await ClickWorld(tEnd);
            await Frames(1);
            Check("road ending on another one drawn as a T-junction", world.RoadCount == 3 && network.Shape!.Junctions.Count == 1
                && network.Shape.Junctions[0].Degree == 3, $"{world.RoadCount} roads, {network.Shape!.Junctions.Count} junctions");
            await Shot("03a_road_junction");
            await ClickWorld(At(0, 0), MouseButton.Right);
            await ClickButton("tool:demolish");
            await ClickWorld(new Vec2(tEnd.X, At(0, 6).Y + (tEnd.Y - At(0, 6).Y) * 0.6));
            await Frames(1);
            Check("junction gone with its road", world.RoadCount == 2 && network.Shape!.Junctions.Count == 0, $"{world.RoadCount} roads");
        }
        else Fail("T-junction test", "no free spot for a side road");

        await ClickButton("build:house");
        await MoveTo(At(10, 6));
        Check("building on road shows invalid", _main.Tools.GhostError == PlacementError.OverlapsRoad, _main.Tools.GhostError.ToString());
        await ClickWorld(At(10, 6));
        Check("building on road rejected", world.BuildingCount == b0 + 6);
        await Shot("03_built");

        // ---------- Terrain ----------
        var water = FindNearest(world, t => world.Defs.Terrain(t).Water);
        if (water is { } w)
        {
            cam.CenterOn(Bridge.Units.ToScreen(w));
            await Frames(2);
            await MoveTo(w);
            Check("ghost invalid on water", _main.Tools.GhostError == PlacementError.BlockedTerrain, _main.Tools.GhostError.ToString());
            await Shot("04_water_ghost");
            await ClickWorld(w);
            Check("placement on water rejected", world.BuildingCount == b0 + 6 && _main.Hud.StatusLabel.Text.Contains("Непридатна"), _main.Hud.StatusLabel.Text);
            cam.CenterOn(Bridge.Units.ToScreen(_s));
            await Frames(2);
        }
        else Fail("water test", "no water on this map; choose another seed");

        // Map edge: the corner of the diamond is reachable and the ghost knows it is off the map.
        cam.CenterOn(Bridge.Units.ToScreen(new Vec2(2, 2)));
        await Frames(2);
        await MoveTo(new Vec2(1.5, 1.5));
        Check("ghost invalid at the map edge", _main.Tools.GhostError == PlacementError.OutOfBounds, _main.Tools.GhostError.ToString());
        cam.CenterOn(Bridge.Units.ToScreen(_s));
        await Frames(2);

        // ---------- Select, move, demolish ----------
        await ClickButton("tool:select");
        Check("build grid hidden in select mode", !_main.Tools.GridVisible);
        // The roof of the camp's storehouse: the ground under the click is behind the building.
        var roof = GetViewport().CanvasTransform * Units.ToScreen(store.Position, _main.Visuals.Building(store.DefId).TotalHeight * 0.8);
        var underRoof = _main.Tools.ScreenToWorld(roof);
        await ClickScreen(roof);
        Check("click on a roof selects its building", _main.Tools.Selected == store.Id && world.FindBuildingAt(underRoof)?.Id != store.Id,
            $"selected {_main.Tools.Selected}, ground under the click {underRoof}");
        await ClickWorld(At(-12, -10));
        Check("click selects building", _main.Tools.Selected == house.Id && _main.Hud.InfoPanel.Visible);
        await Shot("05_selected");

        await ClickButton("move");
        Check("move mode", _main.Tools.Mode == ToolMode.MoveBuilding);
        await ClickWorld(At(-12, -16));
        var moved = world.GetBuilding(house.Id)!;
        Check("building moved", moved.Position.DistanceTo(At(-12, -16)) < 0.3 && _main.Tools.Mode == ToolMode.Select, moved.Position.ToString());

        await ClickButton("demolish_selected");
        Check("demolish from info panel", world.GetBuilding(house.Id) is null && world.BuildingCount == b0 + 5);

        await ClickButton("tool:demolish");
        await ClickWorld(At(10, 12));
        Check("demolish tool removes building", world.BuildingCount == b0 + 4 && _main.WorldView.BuildingViewCount == b0 + 4);
        await ClickWorld(At(-10, 6));
        Check("demolish tool removes road", world.RoadCount == 1 && _main.WorldView.RoadViewCount == 1);

        // ---------- Time ----------
        Check("still paused after building", sim.Clock.IsPaused);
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
        Check("new map generated", _main.Sim.World.Seed != oldSeed && _main.WorldView.BuildingViewCount == _main.Sim.World.BuildingCount + _main.Sim.World.RuinCount,
            $"views {_main.WorldView.BuildingViewCount}, buildings {_main.Sim.World.BuildingCount}");
        CheckStartCamp(_main.Sim.World);
        await Shot("07_new_map");

        await Economy();
    }

    /// <summary>
    /// Stage 2 acceptance on a fresh map: place a woodcutter by clicks → settlers carry wood from
    /// the storehouse and build it → workers go there → harvested wood arrives in storage.
    /// </summary>
    private async Task Economy()
    {
        var sim = _main.Sim;
        var world = sim.World;
        var cam = _main.Camera;
        _s = world.Map.StartPosition;
        sim.Clock.Pause();

        // ---- Deposits block placement ----
        var bush = FindDepositSpot(world, r => r != "wood", 200);
        if (bush is { } b)
        {
            cam.CenterOn(Bridge.Units.ToScreen(b));
            await Frames(2);
            await ClickButton("build:well");
            await MoveTo(b);
            Check("ghost invalid on a resource deposit", _main.Tools.GhostError == PlacementError.BlockedByResource, _main.Tools.GhostError.ToString());
            await CancelTool();
        }
        else GD.Print("  SKIP  no stone/berry deposit near start on this seed");

        // ---- Place the woodcutter ----
        var spot = FindWoodcutterSpot(world);
        if (spot is not { } site) { Fail("woodcutter spot", "no buildable spot near forest; choose another seed"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(site));
        await Frames(2);
        var woodBefore = world.StockTotal("wood");
        await ClickButton("build:woodcutter");
        await ClickWorld(site);
        var cutter = world.Buildings.LastOrDefault(x => x.DefId == "woodcutter");
        Check("woodcutter site placed", cutter is not null && !world.IsComplete(cutter.Id));
        if (cutter is null) return;
        Check("site drawn as construction", _main.WorldView.GetBuildingView(cutter.Id)?.SiteProgress is not null);
        await CancelTool();

        // ---- Fast-forward until built ----
        sim.Clock.SetSpeed(20);
        sim.Clock.Resume();
        var cost = world.Defs.Building("woodcutter").Cost["wood"];
        var sawDelivery = false;
        var built = await WaitFor(() =>
        {
            var state = world.GetState(cutter.Id);
            if (state?.Site is { } s && s.DeliveredAmount("wood") > 0) sawDelivery = true;
            return world.IsComplete(cutter.Id);
        }, 60);
        Check("materials were delivered to the site", sawDelivery);
        Check("woodcutter built by settlers", built, $"game time {sim.GameSeconds:0} s");
        Check("its cost left the storehouse", world.StockTotal("wood") == woodBefore - cost,
            $"{woodBefore} -> {world.StockTotal("wood")}, used {world.Stats.TotalConsumed("wood")}, carried {world.Settlers.Where(s => s.CargoResource == "wood").Sum(s => s.CargoAmount)}, storages {world.Storages().Count()}");
        await Frames(2);
        _main.WorldView.Flora.Flush();
        Check("plants cleared under a new building", !_main.WorldView.Flora.InstancesIn(cutter.Footprint.Bounds())
            .Any(p => Settlement.Presentation.Roads.RoadPaving.Distance(cutter.Footprint, p.Position) < 0.25));
        await Shot("08_woodcutter_built");

        // ---- Work and harvest ----
        var hired = await WaitFor(() => world.GetState(cutter.Id)!.Workers.Count > 0, 10);
        Check("settler assigned to the woodcutter", hired);
        var afterBuild = world.StockTotal("wood");
        var harvested = await WaitFor(() => world.StockTotal("wood") > afterBuild, 60);
        Check("harvested wood arrives in storage", harvested, $"{afterBuild} -> {world.StockTotal("wood")}");
        await CheckPeoplePoses(world, cutter.Id);
        await Frames(15);
        // The game runs and the panel follows a fifth of a second behind: a delivery may fall in between.
        Check("HUD shows stock and population", await WaitFor(() => world.Defs.Resources.All(r => _main.Hud.Stock(r.Id).Text == world.StockTotal(r.Id).ToString()), 5)
            && _main.Hud.Stock("wood").Hint.StartsWith("Дерево: ") && _main.Hud.StoreLabel.Text.StartsWith("Склад: ") && _main.Hud.SummaryLabel.Text.Contains($"Мешканці: {world.SettlerCount}"),
            $"{_main.Hud.Stock("wood")} {_main.Hud.StoreLabel.Text} {_main.Hud.SummaryLabel.Text}");
        var depleted = await WaitFor(() => _main.WorldView.CellUpdates > 0, 60);
        Check("exhausted forest cell redrawn", depleted);
        for (var i = 0; i < 90 && _main.WorldView.Terrain.Rebakes == 0; i++) await Frames(1);
        Check("changed cells re-baked into the ground texture", _main.WorldView.Terrain.Rebakes > 0);
        for (var i = 0; i < 30 && _main.WorldView.Flora.TileRebuilds == 0; i++) await Frames(1);
        Check("plants on changed cells re-scattered", _main.WorldView.Flora.TileRebuilds > 0, $"{_main.WorldView.Flora.TileRebuilds} tiles");

        // ---- Inspect by clicking ----
        sim.Clock.Pause();
        sim.Clock.SetSpeed(1);
        await Frames(2);
        var settler = world.Settlers.First(s => s.Workplace == cutter.Id);
        cam.CenterOn(Bridge.Units.ToScreen(settler.Position));
        await Frames(2);
        await ClickButton("tool:select");
        await ClickScreen(_main.WorldView.GetSettlerView(settler.Id)!.GetGlobalTransformWithCanvas().Origin);
        await Frames(15); // HUD refreshes its info text a few times per second
        Check("click selects a settler", _main.Tools.SelectedSettler == settler.Id && _main.Hud.InfoText.Contains("Зараз:"),
            $"{_main.Tools.SelectedSettler} {_main.Hud.InfoText}");
        await Shot("09_settler_selected");
        await CheckForestWarning(world);

        var store = world.Storages().First().Building;
        cam.CenterOn(Bridge.Units.ToScreen(store.Position));
        await Frames(2);
        await ClickWorld(store.Position);
        await Frames(15);
        Check("storehouse panel lists stock", _main.Tools.Selected == store.Id && _main.Hud.InfoText.Contains("Склад:") && !_main.Hud.InfoText.Contains('\r'), _main.Hud.InfoText);
        Check("finished building cannot be moved", !_main.Hud.Buttons["move"].Visible);
        await Shot("10_storehouse");

        await Production();
    }

    /// <summary>
    /// Stage 3: calendar and settlement summary in the top bar, category tabs, a workshop built by
    /// clicks that turns wood into firewood, its labour controls, settler needs and the statistics panel.
    /// </summary>
    private async Task Production()
    {
        var sim = _main.Sim;
        var world = sim.World;
        var cam = _main.Camera;
        var hud = _main.Hud;
        sim.Clock.Pause();
        await Frames(15);
        Check("top bar shows the date", hud.TimeLabel.Text.StartsWith("Рік 1, ") && hud.TimeLabel.Text.Contains("день"), hud.TimeLabel.Text);
        Check("top bar shows food and mood", hud.SummaryLabel.Text.Contains("Їжа:") && hud.SummaryLabel.Text.Contains("Настрій:"), hud.SummaryLabel.Text);
        await CheckInterface(world);

        // ---- Category tabs ----
        await ClickButton("cat:production");
        Check("category tab shows its buildings", hud.OpenCategory == "production"
            && hud.Buttons.TryGetValue("build:woodshed", out var shedButton) && shedButton.IsVisibleInTree()
            && !hud.Buttons.ContainsKey("build:house"));
        await Shot("11_production_tab");

        // ---- Build a woodshed by clicks ----
        var spot = FindFreeSpot(world, "woodshed", world.Storages().First().Building.Position);
        if (spot is not { } at) { Fail("woodshed spot", "no free spot near the storehouse"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(at));
        await Frames(2);
        await ClickButton("build:woodshed");
        await ClickWorld(at);
        var shed = world.Buildings.LastOrDefault(x => x.DefId == "woodshed");
        Check("woodshed site placed", shed is not null);
        if (shed is null) return;
        await CancelTool();

        sim.Clock.SetSpeed(20);
        sim.Clock.Resume();
        var built = await WaitFor(() => world.IsComplete(shed.Id), 60);
        Check("woodshed built", built, $"game time {sim.GameSeconds:0} s, wood {world.StockTotal("wood")}");
        var firewood0 = world.Stats.TotalProduced("firewood");
        var produced = await WaitFor(() => world.Stats.TotalProduced("firewood") > firewood0 && world.StockTotal("firewood") > 0, 60);
        Check("woodshed turns wood into firewood", produced,
            $"made {world.Stats.TotalProduced("firewood") - firewood0}, status {world.GetState(shed.Id)!.Status}");
        Check("settler views follow the population", _main.WorldView.SettlerViewCount == world.SettlerCount,
            $"{_main.WorldView.SettlerViewCount} views, {world.SettlerCount} settlers");

        // ---- Labour controls in the building panel ----
        sim.Clock.Pause();
        sim.Clock.SetSpeed(1);
        cam.CenterOn(Bridge.Units.ToScreen(shed.Position));
        await Frames(2);
        await ClickButton("tool:select");
        await ClickWorld(shed.Position);
        await Frames(15);
        Check("workshop panel shows recipe and buffers", hud.InfoText.Contains("Рецепт:") && hud.InfoText.Contains("Сировина:"), hud.InfoText);
        await Shot("12_workshop_panel");

        var state = world.GetState(shed.Id)!;
        var priority = state.Priority;
        await ClickButton("prio_up");
        await Step();
        Check("priority button raises priority", state.Priority == priority + 1, $"{priority} -> {state.Priority}");
        var limit = state.WorkerLimit;
        await ClickButton("workers_down");
        await Step();
        Check("workers button lowers the job limit", state.WorkerLimit == limit - 1, $"{limit} -> {state.WorkerLimit}");
        await ClickButton("limit_up");
        await Step();
        Check("stock limit button sets a limit", state.StockLimit is not null, $"{state.StockLimit}");
        await ClickButton("pause_building");
        await Step(10); // the labour system reassigns jobs every few ticks
        Check("pause stops the workshop", state.Paused && state.Workers.Count == 0, $"paused {state.Paused}, workers {state.Workers.Count}");
        await Frames(15);
        Check("panel shows the pause", hud.InfoText.Contains("ПРИЗУПИНЕНО"), hud.InfoText);
        await ClickButton("pause_building");
        await Step();
        Check("resume button restarts it", !state.Paused);

        await CheckPanels(world, shed.Id);
        await CheckMap(world);
        await CheckHidingAndBookmarks(world);
        await CheckShow(world);

        // ---- Settler needs ----
        var settler = world.Settlers.First();
        cam.CenterOn(Bridge.Units.ToScreen(settler.Position));
        await Frames(2);
        await ClickScreen(_main.WorldView.GetSettlerView(settler.Id)!.GetGlobalTransformWithCanvas().Origin);
        await Frames(15);
        Check("settler panel shows needs and mood", hud.InfoText.Contains("Потреби:") && hud.InfoText.Contains("Настрій:"), hud.InfoText);
        Check("the panel tells the sex and the age", hud.InfoText.Contains(FamilyText.Who(world, settler)), hud.InfoText);
        Check("hair is as grey as the age asks", world.Settlers.All(s => _main.WorldView.GetSettlerView(s.Id) is not { } v
            || v.Grey == PersonLooks.Greyness(PeopleSprites.Look, world.Seed, s.Id.Value, world.AgeOf(s))));
        await Shot("13_settler_needs");

        // ---- Statistics ----
        await ClickButton("stats");
        await Frames(15);
        Check("statistics panel lists production", hud.StatsPanel.Visible && hud.StatsBody.Text.Contains("Дрова"), hud.StatsBody.Text);
        Check("statistics tell the ages", hud.StatsBody.Text.Contains($"Вік: {world.Settlers.Min(world.AgeOf)}–"), hud.StatsBody.Text);
        await Shot("14_stats");
        await ClickButton("stats");
        Check("statistics panel closes", !hud.StatsPanel.Visible);
        await ClickButton("stats");
        await ClickButton("log");
        Check("another side panel closes the statistics", hud.LogPanel.Visible && !hud.StatsPanel.Visible);
        await ClickButton("log");

        await Combos();
        await Seasons();
    }

    /// <summary>
    /// Stage R5: building combinations. A woodshed placed by clicks next to the woodcutter: the
    /// ghost names the combination and links it on the ground; once built the combination is active,
    /// the shed works faster, a cart of logs stands between them and the building panel explains it.
    /// The overview panel lists every rule. Demolishing the shed ends the combination; a shed site
    /// placed away and then moved next to the woodcutter starts it again once built.
    /// </summary>
    private async Task Combos()
    {
        var sim = _main.Sim;
        var world = sim.World;
        var cam = _main.Camera;
        var hud = _main.Hud;
        var view = _main.WorldView;
        sim.Clock.Pause();
        sim.Clock.SetSpeed(1);
        var cutter = world.Buildings.FirstOrDefault(b => b.DefId == "woodcutter" && world.IsComplete(b.Id));
        if (cutter is null) { Fail("combos: woodcutter", "no finished woodcutter"); return; }
        var rule = world.Defs.Combo("timber_yard");
        if (FindComboSpot(world, "woodshed", cutter, rule.Within) is not { } near) { Fail("combos: spot", "no room for a woodshed by the woodcutter"); return; }
        if (world.StockTotal("wood") < 40) world.Storages().First().Storage.Add("wood", 40); // two sheds to build

        // ---- Ghost names the combination and links it ----
        cam.CenterOn(Bridge.Units.ToScreen(near));
        await Frames(2);
        await ClickButton("cat:production");
        await ClickButton("build:woodshed");
        await MoveTo(near);
        await Frames(3);
        Check("ghost names the combination it would make", _main.Tools.GhostCombos.Contains(rule.Id) && _main.Tools.GhostNote.Contains(rule.Name), _main.Tools.GhostNote);
        Check("ghost links to its partner on the ground", view.ComboLinks.Links.Any(l => l.Kind == ComboLinkKind.Preview), $"{view.ComboLinks.Links.Count} links");
        await Shot("15a_combo_ghost");
        await ClickWorld(near);
        var shed = world.Buildings.LastOrDefault(b => b.DefId == "woodshed");
        Check("combo woodshed placed", shed is not null && shed.Position.DistanceTo(near) < 0.3);
        if (shed is null) return;
        await CancelTool();
        Check("links gone with the ghost", view.ComboLinks.Links.Count == 0, $"{view.ComboLinks.Links.Count}");
        await Step(2);
        Check("a site makes no combination yet", !world.Combos.Of(shed.Id).Any());

        var built = await StepUntil(() => world.IsComplete(shed.Id), 6000);
        await Step(2);
        Check("combo woodshed built", built, $"wood {world.StockTotal("wood")}");
        var active = world.Combos.Of(shed.Id).FirstOrDefault(c => c.Combo == rule.Id);
        Check("combination active once both are built", active is not null && active.A == cutter.Id, string.Join(", ", world.Combos.Active.Select(c => c.Combo)));
        Check("combination bonus applied", world.WorkSpeedOf(shed.Id) > 1 && world.CarryCapacityOf(cutter.Id) > world.Defs.Population.CarryCapacity,
            $"shed speed {world.WorkSpeedOf(shed.Id):0.00}, cutter carry {world.CarryCapacityOf(cutter.Id)}");
        await Frames(3);
        var cartProp = view.Visuals.ComboProp(rule.Id);
        Check("shared prop between the pair", cartProp is { } cp && CountProps(cp, cutter, shed) == 1, $"{(cartProp is { } c2 ? CountProps(c2, cutter, shed) : -1)} carts");

        // ---- Building panel and links of the selected building ----
        cam.CenterOn(Bridge.Units.ToScreen(shed.Position));
        await Frames(2);
        await ClickButton("tool:select");
        await SelectBuilding(world, shed);
        await Frames(15);
        Check("building panel lists the active combination and its bonus", hud.InfoText.Contains(rule.Name) && hud.InfoText.Contains("Разом:"), hud.InfoText);
        Check("active link drawn from the selected building", view.ComboLinks.Links.Any(l => l.Kind == ComboLinkKind.Active), $"{view.ComboLinks.Links.Count} links");
        await Shot("15b_combo_selected");

        // ---- Overview panel ----
        await ClickButton("combos");
        await Frames(10);
        Check("combinations panel lists every rule", hud.CombosPanel.Visible && world.Defs.Combos.All(r => hud.CombosText.Contains(r.Name)), hud.CombosText);
        Check("combinations panel counts the active one", hud.CombosText.Contains($"{rule.Name} (діє: 1)"), hud.CombosText);
        await Shot("15c_combos_panel");
        await ClickButton("combos");
        Check("combinations panel closes", !hud.CombosPanel.Visible);

        // ---- Demolition ends it ----
        await SelectBuilding(world, shed);
        await ClickButton("demolish_selected");
        await Step(2);
        await Frames(3);
        // On some maps the cutter is also within reach of the other woodshed (from the production part):
        // once freed it pairs with that one, so only the demolished pair has to be gone.
        var cutterPairs = world.Combos.Active.Count(c => c.Combo == rule.Id && (c.A == cutter.Id || c.B == cutter.Id));
        Check("demolition ends the combination", world.GetBuilding(shed.Id) is null && !world.Combos.Active.Any(c => c.A == shed.Id || c.B == shed.Id)
            && (cutterPairs > 0 || world.Combos.BonusOf(cutter.Id).IsNone),
            $"shed {(world.GetBuilding(shed.Id) is null ? "gone" : "still there")}, active: "
            + string.Join(", ", world.Combos.Active.Select(c => $"{c.Combo} {c.A.Value}-{c.B.Value}")) + $" (shed {shed.Id.Value}, cutter {cutter.Id.Value})");
        Check("shared prop removed with the combination", cartProp is { } cp2 && CountProps(cp2, cutter, null) == cutterPairs,
            $"{(cartProp is { } cp3 ? CountProps(cp3, cutter, null) : -1)} carts by the cutter, {cutterPairs} pairs left");

        // ---- A site placed away, moved next to the woodcutter ----
        if (FindFreeSpot(world, "woodshed", cutter.Position + new Vec2(0, 30)) is not { } away) { Fail("combos: away spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(away));
        await Frames(2);
        await ClickButton("cat:production");
        await ClickButton("build:woodshed");
        await ClickWorld(away);
        var moving = world.Buildings.LastOrDefault(b => b.DefId == "woodshed");
        await CancelTool();
        if (moving is null || moving.Position.DistanceTo(away) > 0.3) { Fail("combos: away site", "not placed"); return; }
        Check("a far site offers no combination", !ComboRules.Preview(world, "woodshed", away, 0).Any());
        await ClickButton("tool:select");
        await SelectBuilding(world, moving);
        await ClickButton("move");
        cam.CenterOn(Bridge.Units.ToScreen(near));
        await Frames(2);
        await MoveTo(near);
        await Frames(3);
        Check("moving ghost shows the combination too", _main.Tools.GhostCombos.Contains(rule.Id), _main.Tools.GhostNote);
        await ClickWorld(near);
        Check("site moved next to the woodcutter", world.GetBuilding(moving.Id)!.Position.DistanceTo(near) < 0.3, world.GetBuilding(moving.Id)!.Position.ToString());
        var rebuilt = await StepUntil(() => world.IsComplete(moving.Id), 6000);
        await Step(2);
        Check("moved building starts the combination once built", rebuilt && world.Combos.Of(moving.Id).Any(c => c.Combo == rule.Id),
            string.Join(", ", world.Combos.Active.Select(c => c.Combo)));
        await Frames(3);
        await Shot("15d_combo_after_move");
        await CancelTool();
    }

    /// <summary>A spot where a building would stand 1..maxGap metres from the partner's footprint.</summary>
    private static Vec2? FindComboSpot(GameWorld world, string defId, Settlement.Simulation.Buildings.Building partner, double maxGap)
    {
        var def = world.Defs.Building(defId);
        var region = world.Nav.RegionOf(world.Map.StartPosition + new Vec2(0, 6));
        for (var r = 1.0; r <= 12; r += 0.5)
        for (var k = 0; k < 24; k++)
        {
            var a = k * Math.PI / 12;
            var p = partner.Position + new Vec2(Math.Cos(a), Math.Sin(a)) * (r + Math.Max(def.Width, def.Depth) / 2 + 2);
            var gap = world.BuildingFootprint(def, p, 0).GapTo(partner.Footprint);
            if (gap < 2 || gap > maxGap - 0.5) continue;
            if (world.CheckBuildingPlacement(defId, p, 0) != PlacementError.None) continue;
            if (world.Nav.RegionOf(p + new Vec2(0, def.Depth)) != region) continue;
            return p;
        }
        return null;
    }

    /// <summary>Props of one kind near the gap between two buildings (or around the first).</summary>
    private int CountProps(int prop, Settlement.Simulation.Buildings.Building a, Settlement.Simulation.Buildings.Building? b)
    {
        var box = a.Footprint.Bounds();
        if (b is not null)
        {
            var other = b.Footprint.Bounds();
            box = new Settlement.Core.Geometry.Aabb(Math.Min(box.MinX, other.MinX), Math.Min(box.MinY, other.MinY), Math.Max(box.MaxX, other.MaxX), Math.Max(box.MaxY, other.MaxY));
        }
        var area = new Settlement.Core.Geometry.Aabb(box.MinX - 6, box.MinY - 6, box.MaxX + 6, box.MaxY + 6);
        return _main.WorldView.Flora.DecorIn(area).Count(f => f.Species == prop);
    }

    /// <summary>
    /// Stage 4: season and weather in the top bar, a farm and a field built by clicks (fertility
    /// shown while placing, sowing, crop choice, harvest), a school researching the selected
    /// technology that unlocks the trading post, the upgrade button, and a caravan trading by an
    /// order set in the trade panel. Long waits are fast-forwarded tick by tick.
    /// </summary>
    /// <summary>Distance between two positions in the year (wrapping round).</summary>
    private static double YearGap(double a, double b)
    {
        var d = Math.Abs(a - b) % 1;
        return Math.Min(d, 1 - d);
    }

    private async Task Seasons()
    {
        var sim = _main.Sim;
        var world = sim.World;
        var cam = _main.Camera;
        var hud = _main.Hud;
        sim.Clock.Pause();
        await Frames(15);
        Check("top bar shows season and weather", hud.TimeLabel.Text.Contains(world.Season.Name) && hud.Buttons["weather"].Text.Contains(world.Weather.Name),
            hud.TimeLabel.Text + " / " + hud.Buttons["weather"].Text);
        var pausedYear = _main.WorldView.Season.Year;
        var pausedTable = _main.WorldView.Flora.PhenologyTable.ToArray();
        await Frames(20);
        Check("on pause the year stands still", _main.WorldView.Season.Year == pausedYear
            && _main.WorldView.Flora.PhenologyTable.SequenceEqual(pausedTable), $"{pausedYear} -> {_main.WorldView.Season.Year}");
        // Stage R7: the season is in the plants, the ground and the snow, not a tint over the land.
        var seasonNow = _main.WorldView.Season;
        Check("the season is drawn by plants and ground, not a tint",
            _main.WorldView.Terrain.Modulate == Colors.White && YearGap(seasonNow.Year, world.YearPosition(0)) < 0.05
            && Math.Abs(_main.WorldView.Flora.Year - seasonNow.Year) < 1e-4,
            $"modulate {_main.WorldView.Terrain.Modulate}, year {seasonNow.Year:0.000} vs {world.YearPosition(0):0.000}, flora {_main.WorldView.Flora.Year:0.000}");
        var storePos = world.Storages().First().Building.Position;
        var deaths = new System.Collections.Generic.List<string>();
        using var deathLog = sim.Events.Subscribe<Settlement.Simulation.Population.SettlerDied>(e => deaths.Add($"day {world.Day} {e.Cause}"));

        // The UI checks below need a living village for in-game weeks. How fast this test village
        // gets its food going depends on how far the real-time parts got, so the test tops up bread
        // when food runs low (economy balance itself is checked by StartingCampTests).
        _keepFed = true;

        // ---- Room for food: the single storehouse would fill up with wood and firewood ----
        await ClickButton("tool:select");
        foreach (var b in world.Buildings.Where(b => b.DefId is "woodcutter" or "woodshed").ToList())
        {
            cam.CenterOn(Bridge.Units.ToScreen(b.Position));
            await Frames(2);
            await SelectBuilding(world, b);
            var labour = world.GetState(b.Id)!;
            if (b.DefId == "woodshed")
            {
                if (!labour.Paused) await ClickButton("pause_building");
            }
            else
                for (var i = 0; i < 30 && (labour.StockLimit ?? int.MaxValue) > 60; i++)
                {
                    await ClickButton("limit_down");
                    await Step();
                }
            await Step();
        }
        await CancelTool();

        // ---- Gatherer: food for the long fast-forwards below ----
        await ClickButton("cat:agricultural");
        if (FindFreeSpot(world, "gatherer", storePos) is not { } gathererAt) { Fail("gatherer spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(gathererAt));
        await Frames(2);
        await ClickButton("build:gatherer");
        await ClickWorld(gathererAt);
        Check("gatherer site placed", world.Buildings.Any(b => b.DefId == "gatherer"));

        // ---- Farm and field ----
        Check("agricultural tab has farm and field", hud.Buttons.ContainsKey("build:farm") && hud.Buttons.ContainsKey("build:field"));
        if (FindFreeSpot(world, "farm", storePos) is not { } farmAt) { Fail("farm spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(farmAt));
        await Frames(2);
        await ClickButton("build:farm");
        await ClickWorld(farmAt);
        var farm = world.Buildings.LastOrDefault(b => b.DefId == "farm");
        Check("farm site placed", farm is not null);
        if (farm is null) return;

        if (FindFreeSpot(world, "field", farmAt) is not { } fieldAt) { Fail("field spot", "none"); return; }
        await ClickButton("build:field");
        await MoveTo(fieldAt);
        await Frames(3);
        var note = _main.Tools.GhostNote;
        Check("field ghost shows soil fertility", note.StartsWith("Родючість"), note);
        await Shot("15_field_ghost");
        await ClickWorld(fieldAt);
        var field = world.Buildings.LastOrDefault(b => b.DefId == "field");
        Check("field site placed", field is not null);
        if (field is null) return;
        await CancelTool();

        var ready = await StepUntil(() => world.IsComplete(farm.Id) && world.IsComplete(field.Id), 6000);
        Check("farm and field built", ready, $"wood {world.StockTotal("wood")}");
        var sown = await StepUntil(() => world.GetState(field.Id)?.Field?.Stage == Settlement.Simulation.Farming.FieldStage.Growing, 3000);
        // Food balance: the farm reckons by itself until the player sets a number, and may be told to again.
        await SelectBuilding(world, farm);
        var farmState = world.GetState(farm.Id)!;
        Check("a new farm sows by need", farmState.AutoLimit && hud.Buttons["limit_auto"].IsVisibleInTree() && hud.Buttons["limit_auto"].ButtonPressed);
        await ClickButton("limit_down");
        await Step();
        await Frames(15);
        Check("a limit set by hand switches that off", !farmState.AutoLimit && farmState.StockLimit == 290 && !hud.Buttons["limit_auto"].ButtonPressed, $"{farmState.AutoLimit} {farmState.StockLimit}");
        await Shot("16b_farm_limit");
        await ClickButton("limit_auto");
        await Step();
        Check("the farm sows by need again", farmState.AutoLimit);
        await Frames(15);
        Check("top bar tells whether the food lasts until the harvest", hud.SummaryLabel.Text.Contains("до врожаю") && hud.SummaryLabel.TooltipText.Contains("Новий урожай після зими"),
            hud.SummaryLabel.TooltipText);
        await CancelTool();
        Check("farmers sow the field", sown, $"farm {world.GetState(farm.Id)!.Status}, season {world.Season.Id}");

        cam.CenterOn(Bridge.Units.ToScreen(field.Position));
        await Frames(2);
        await ClickButton("tool:select");
        await SelectBuilding(world, field);
        Check("field panel shows crop and soil", hud.InfoText.Contains("Культура:") && hud.InfoText.Contains("Родючість"), hud.InfoText);
        await ClickButton("crop_next");
        await Step();
        Check("crop button changes the next crop", world.GetState(field.Id)!.Field!.Crop == "flax", world.GetState(field.Id)!.Field!.Crop);
        // Stage С1: the soil, the seed, a field left fallow, how food keeps.
        Check("field panel shows the strength of the soil", hud.InfoText.Contains("Сила ґрунту"), hud.InfoText);
        await ClickButton("field_rest");
        await Step();
        await Frames(15);
        Check("a field can be left fallow", world.GetState(field.Id)!.Field!.Resting && hud.Buttons["field_rest"].ButtonPressed, hud.InfoText);
        await Shot("16_field_panel");
        await ClickButton("field_rest");
        await Step();
        Check("and sown again", !world.GetState(field.Id)!.Field!.Resting);
        await ClickButton("res:bread");
        await Frames(15);
        Check("a resource tells how fast it goes bad", hud.ResourcePanel.Visible && hud.ResourcePanel.Text.Contains("Псується") && !hud.Buttons["eat_seed"].Visible, hud.ResourcePanel.Text);
        await ClickButton("res:grain");
        await Frames(15);
        Check("the grain tells about the seed", hud.ResourcePanel.Text.Contains("посів") && hud.Buttons["eat_seed"].IsVisibleInTree(), hud.ResourcePanel.Text);
        await ClickButton("eat_seed");
        await Step();
        await Frames(15);
        Check("the seed may be eaten", world.EatSeed && hud.ResourcePanel.Text.Contains("дозволено"), hud.ResourcePanel.Text);
        await Shot("16c_grain_seed");
        await ClickButton("eat_seed");
        await Step();
        Check("or kept again", !world.EatSeed);
        await ClickButton("res:grain");

        // ---- Research: a school unlocks the trading post ----
        await ClickButton("cat:trade");
        Check("trading post is locked before research", hud.Buttons.TryGetValue("build:trading_post", out var postButton) && postButton.Disabled);
        await ClickButton("research");
        await Frames(15);
        Check("research panel opens", hud.ResearchPanel.Visible && hud.ResearchBody.Text.Contains("Немає школи"), hud.ResearchBody.Text);
        await ClickButton("research");

        await ClickButton("cat:utility");
        if (FindFreeSpot(world, "school", storePos) is not { } schoolAt) { Fail("school spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(schoolAt));
        await Frames(2);
        await ClickButton("build:school");
        await ClickWorld(schoolAt);
        await CancelTool();
        var school = world.Buildings.LastOrDefault(b => b.DefId == "school");
        Check("school site placed", school is not null);
        if (school is null) return;
        var schoolBuilt = await StepUntil(() => world.IsComplete(school.Id), 6000);
        Check("school built", schoolBuilt, $"stone {world.StockTotal("stone")}, wood {world.StockTotal("wood")}, {Activities(world)}");

        await ClickButton("research");
        await Frames(15);
        Check("tech buttons listed, locked ones disabled", hud.Buttons.ContainsKey("tech:commerce") && hud.Buttons["tech:guilds"].Disabled,
            string.Join(",", hud.Buttons.Keys.Where(k => k.StartsWith("tech:"))));
        await ClickButton("tech:commerce");
        await Step();
        Check("tech button selects research", world.Research.Current == "commerce", world.Research.Current ?? "none");
        await Frames(15);
        await Shot("18_research");
        await CheckIndoorWork(world);
        var researched = await StepUntil(() => world.Research.IsDone("commerce"), 30000);
        Check("school researches the technology", researched, $"{world.Research.ProgressOf("commerce"):0} points");
        await ClickButton("research");

        // ---- Upgrade button on the storehouse (needs masonry, not researched) ----
        var store = world.Storages().First().Building;
        cam.CenterOn(Bridge.Units.ToScreen(store.Position));
        await Frames(2);
        await ClickWorld(store.Position);
        await Frames(15);
        Check("locked upgrade is shown but disabled", hud.Buttons["upgrade"].Visible && hud.Buttons["upgrade"].Disabled
            && hud.InfoText.Contains("Рівень: 1") && hud.InfoText.Contains("Потрібна технологія"), hud.InfoText);

        // ---- Trading post, order and caravan ----
        await ClickButton("cat:trade");
        await Frames(15);
        Check("trading post unlocked by research", !hud.Buttons["build:trading_post"].Disabled);
        if (FindFreeSpot(world, "trading_post", storePos) is not { } postAt) { Fail("post spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(postAt));
        await Frames(2);
        await ClickButton("build:trading_post");
        await ClickWorld(postAt);
        await CancelTool();
        var post = world.Buildings.LastOrDefault(b => b.DefId == "trading_post");
        Check("trading post site placed", post is not null);
        if (post is null) return;
        var postBuilt = await StepUntil(() => world.IsComplete(post.Id), 8000);
        Check("trading post built", postBuilt, $"stone {world.StockTotal("stone")}, wood {world.StockTotal("wood")}");

        var grain0 = world.Stats.TotalProduced("grain");
        var harvested = await StepUntil(() => world.Stats.TotalProduced("grain") > grain0, 80000);
        _keepFed = false;
        Check("ripe grain is harvested", harvested,
            $"field {world.GetState(field.Id)?.Field?.Stage} {world.GetState(field.Id)?.Field?.Growth:0.00}, day {world.Day}, farm {world.GetState(farm.Id)!.Status}, {Activities(world)}, storage {world.StorageUsedTotal}/{world.StorageCapacityTotal} ({string.Join(",", world.Defs.Resources.Where(r => world.StockTotal(r.Id) > 0).Select(r => $"{r.Id} {world.StockTotal(r.Id)}"))}), deaths: {string.Join("; ", deaths)}");
        cam.CenterOn(Bridge.Units.ToScreen(field.Position));
        await Frames(5);
        await Shot("17_harvest");

        await ClickButton("trade");
        await Frames(15);
        while (hud.TradeResource != "wood") await ClickButton("trade_next");
        await ClickButton("trade_sell");
        await Step();
        // Keep nothing back: the caravan may buy all the wood.
        var amounts = new List<int?>();
        for (var i = 0; i < 40 && world.TradeOrders.GetValueOrDefault("wood")?.Amount > 0; i++)
        {
            amounts.Add(world.TradeOrders["wood"].Amount);
            // The panel may grow under the mouse, and the click then lands on the neighbour that turns the goods.
            while (hud.TradeResource != "wood") await ClickButton("trade_next");
            await ClickButton("trade_amount_down");
            await Step();
        }
        var order = world.TradeOrders.GetValueOrDefault("wood");
        Check("trade panel sets a sell order", order is { Mode: Settlement.Simulation.Trade.TradeMode.Sell, Amount: 0 }, $"{order} after {string.Join(", ", amounts)}, panel on {hud.TradeResource}");
        var coins0 = world.StockTotal("coins");
        var trade0 = world.LastTrade; // a caravan may already have called while the field ripened
        var came = await StepUntil(() => world.Caravans.Count > 0, 20000);
        Check("caravan comes to the trading post", came && _main.WorldView.CaravanViewCount == 1, $"day {world.Day}, season {world.Season.Id}");
        var traded = await StepUntil(() => world.LastTrade is not null && !ReferenceEquals(world.LastTrade, trade0), 20000);
        Check("caravan trades by the order", traded && world.LastTrade!.Sold.GetValueOrDefault("wood") > 0 && world.StockTotal("coins") > coins0,
            $"{world.LastTrade?.Sold.Count} sold, coins {coins0} -> {world.StockTotal("coins")}, wood {world.StockTotal("wood")}");
        if (world.Caravans.FirstOrDefault() is { } caravan) cam.CenterOn(Bridge.Units.ToScreen(caravan.Position));
        await Frames(15);
        Check("trade panel shows the last caravan", hud.TradePanel.Visible && hud.TradeBody.Text.Contains("Остання каравана"), hud.TradeBody.Text);
        await Shot("19_trade");
        await ClickButton("trade");

        await Threats();
    }

    /// <summary>
    /// Stage 5: barracks and training, squad orders by clicks, a forced wolf raid fought off by an
    /// attack order, fire and disease shown on the map, a wall drawn as a line, a tower garrison,
    /// retreat and disbanding.
    /// </summary>
    private async Task Threats()
    {
        // A fresh map: its start camp holds just enough wood and stone for a barracks and a tower.
        await ClickButton("newmap");
        await Frames(3);
        var sim = _main.Sim;
        var world = sim.World;
        _s = world.Map.StartPosition;
        var cam = _main.Camera;
        var hud = _main.Hud;
        var view = _main.WorldView;
        sim.Clock.Pause();
        await CancelTool();
        var storePos = world.Storages().First().Building.Position;

        await ClickButton("military");
        await Frames(15);
        Check("army panel opens without squads", hud.MilitaryPanel.Visible && hud.MilitaryBody.Text.Contains("Загонів немає"), hud.MilitaryBody.Text);
        await ClickButton("military");

        // ---- Barracks and a tower ----
        if (FindFreeSpot(world, "barracks", storePos) is not { } barracksAt) { Fail("barracks spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(barracksAt));
        await Frames(2);
        await ClickButton("build:barracks");
        await ClickWorld(barracksAt);
        if (FindFreeSpot(world, "watchtower", barracksAt) is not { } towerAt) { Fail("tower spot", "none"); return; }
        cam.CenterOn(Bridge.Units.ToScreen(towerAt));
        await Frames(2);
        await ClickButton("build:watchtower");
        await ClickWorld(towerAt);
        await CancelTool();
        var barracks = world.Buildings.LastOrDefault(b => b.DefId == "barracks");
        var tower = world.Buildings.LastOrDefault(b => b.DefId == "watchtower");
        Check("barracks and tower sites placed", barracks is not null && tower is not null);
        if (barracks is null || tower is null) return;
        var built = await StepUntil(() => world.IsComplete(barracks.Id) && world.IsComplete(tower.Id), 30000);
        Check("barracks and tower built", built, $"wood {world.StockTotal("wood")}, stone {world.StockTotal("stone")}");
        if (!built) return;

        // ---- Training ----
        cam.CenterOn(Bridge.Units.ToScreen(barracks.Position));
        await Frames(2);
        await ClickButton("tool:select");
        await SelectBuilding(world, barracks);
        Check("barracks panel offers units", hud.Buttons["train:militia"].IsVisibleInTree() && hud.InfoText.Contains("Навчити"), hud.InfoText);
        Check("unit needing a technology is disabled", hud.Buttons["train:heavy_infantry"].Disabled);
        for (var i = 0; i < 3; i++) await ClickButton("train:militia");
        await Step();
        var soldiers = world.Settlers.Where(s => s.IsSoldier).ToList();
        Check("three militia trained", soldiers.Count == 3, $"{soldiers.Count}");
        if (soldiers.Count == 0) return;
        await Frames(3);
        Check("soldiers drawn as soldiers", soldiers.All(s => view.GetSettlerView(s.Id)?.Soldier is not null));
        var squad = world.Squads.Values.Single();

        await ClickButton("military");
        await Frames(15);
        Check("army panel lists the squad", hud.MilitaryBody.Text.Contains(squad.Name) && hud.MilitaryBody.Text.Contains("Ополченець ×3"), hud.MilitaryBody.Text);

        // ---- Move order by a click ----
        var post = SpotNear(world, barracks.Position, 14);
        cam.CenterOn(Bridge.Units.ToScreen(post));
        await Frames(2);
        await ClickButton("order_move");
        Check("move order waits for a click", _main.Tools.Mode == ToolMode.SquadOrder);
        await ClickWorld(post);
        await Step();
        Check("move order given", squad.Order.Kind is OrderKind.Move or OrderKind.Guard && squad.Order.Point.DistanceTo(post) < 0.5,
            $"{squad.Order.Kind} {squad.Order.Point}");
        var arrived = await StepUntil(() => squad.Order.Kind == OrderKind.Guard, 3000);
        Check("squad marches and guards the point", arrived && soldiers.All(s => s.Position.DistanceTo(post) < 6),
            string.Join(" ", soldiers.Select(s => s.Position)));
        await Shot("20_squad");

        // ---- A wolf raid (debug panel, F9) ----
        await TapKey(Key.F9);
        Check("F9 opens the debug panel", hud.DebugPanel.Visible);
        await ClickButton("event:wolves");
        await Step(12);
        Check("wolves are drawn as beasts", world.Enemies.All(e => view.GetEnemyView(e.Id) is { Person: null, Beast.Look.Id: "wolf", BeastAction: not null } v
            && (!Settlement.Presentation.People.EnemyLooks.IsMoving(e) || v.BeastAction is "run" or "walk" && v.BeastFacing == Settlement.Presentation.Beasts.BeastLooks.FacingOf(e.Position - e.PreviousPosition, v.BeastFacing))),
            string.Join(", ", world.Enemies.Select(e => $"{e.Id} {view.GetEnemyView(e.Id)?.BeastAction} {view.GetEnemyView(e.Id)?.BeastFacing}")));
        Check("wolves come", world.EnemyCount > 0 && view.EnemyViewCount == world.EnemyCount, $"{world.EnemyCount} / views {view.EnemyViewCount}");
        await Frames(15);
        Check("top bar warns of enemies", hud.AlertLabel.Text.Contains("Вовк"), hud.AlertLabel.Text);
        Check("event message shown", hud.FeedText.Contains("вовча зграя"), hud.FeedText);
        await TapKey(Key.F9);
        if (world.Enemies.FirstOrDefault() is not { } wolf) return;
        var raidLine = hud.Feed.Feed.Items.ToList().FindIndex(m => m.Text.Contains("вовча зграя"));
        // Lines go by real time and the test is slow: point at the line first, then all of them stay.
        await MoveScreen(GetViewport().GetFinalTransform() * hud.Buttons[$"feed:{Math.Max(0, raidLine)}"].GetGlobalRect().GetCenter());
        await Frames(2);
        var left = hud.Feed.Feed.Items.Select(m => m.SecondsLeft).ToList();
        await Frames(5);
        Check("lines under the mouse do not run out", hud.Feed.Held && hud.Feed.Feed.Items.Select(m => m.SecondsLeft).SequenceEqual(left), $"{hud.Feed.Held}, {left.Count} lines");
        raidLine = hud.Feed.Feed.Items.ToList().FindIndex(m => m.Text.Contains("вовча зграя"));
        await ClickButton($"feed:{Math.Max(0, raidLine)}");
        await Frames(3);
        Check("a click on the message shows the place and takes the line away", !hud.FeedText.Contains("вовча зграя")
            && (Bridge.Units.ToScreen(wolf.Position) - cam.GetScreenCenterPosition()).Length() < 60, $"{Bridge.Units.ToScreen(wolf.Position)}, camera {cam.GetScreenCenterPosition()}");
        cam.CenterOn(Bridge.Units.ToScreen(wolf.Position));
        await Frames(3);
        await ClickWorld(wolf.Position);
        await Frames(15);
        Check("click selects an enemy", _main.Tools.SelectedEnemy == wolf.Id && hud.InfoPanel.Visible && hud.InfoText.Contains("Сили"), hud.InfoText);
        await Shot("21_wolves");

        // ---- An arrow leads to enemies out of sight ----
        Check("no arrow to enemies in sight", hud.ThreatArrows.Shown.Count == 0, $"{hud.ThreatArrows.Shown.Count}");
        cam.CenterOn(Bridge.Units.ToScreen(world.Enemies.MaxBy(e => e.Position.DistanceTo(barracks.Position))!.Position is var far && far.X < world.Map.WorldWidth / 2
            ? new Vec2(world.Map.WorldWidth * 0.95, wolf.Position.Y) : new Vec2(world.Map.WorldWidth * 0.05, wolf.Position.Y)));
        await Frames(3);
        Check("an arrow points to enemies out of sight", hud.ThreatArrows.Shown is [{ } arrow] && arrow.Count == world.EnemyCount
            && Math.Sign(arrow.Direction.X) == Math.Sign(Bridge.Units.ToScreen(wolf.Position).X - cam.GetScreenCenterPosition().X), string.Join("; ", hud.ThreatArrows.Shown));
        await Shot("21_threat_arrow");
        if (hud.ThreatArrows.Shown is [{ } lead, ..])
        {
            await ClickScreen(GetViewport().GetFinalTransform() * new Vector2((float)lead.At.X, (float)lead.At.Y));
            var led = world.GetEnemy(lead.Enemy)!;
            for (var i = 0; i < 200 && (Bridge.Units.ToScreen(led.Position) - cam.GetScreenCenterPosition()).Length() >= 2; i++) await Frames(1);
            Check("a click on the arrow shows the enemy", (Bridge.Units.ToScreen(led.Position) - cam.GetScreenCenterPosition()).Length() < 60 && hud.ThreatArrows.Shown.Count == 0,
                $"{Bridge.Units.ToScreen(led.Position)}, camera {cam.GetScreenCenterPosition()}");
        }
        Check("the arrow left the wolf selected", _main.Tools.SelectedEnemy == wolf.Id);
        cam.CenterOn(Bridge.Units.ToScreen(wolf.Position));
        await Frames(3);

        await ClickButton("order_attack");
        await ClickWorld(world.GetEnemy(wolf.Id)?.Position ?? wolf.Position);
        await Step();
        Check("attack order on the clicked wolf", squad.Order is { Kind: OrderKind.Attack } o && o.Enemy == wolf.Id, $"{squad.Order}");
        var killed = 0;
        using (sim.Events.Subscribe<EnemyKilled>(_ => killed++))
        {
            // Right after the first of them is killed: the rest may flee for long.
            for (var i = 0; i < 2000 && killed == 0 && world.EnemyCount > 0; i++) await Step(10);
            await Step(12);
            Check("the killed fall and lie for a while", view.Fallen.Any(f => f.Beast is not null && f.Pose.Height < 1), $"{view.Fallen.Count} bodies, killed {killed}");
            if (view.Fallen.LastOrDefault(f => f.Beast is not null) is { } body)
            {
                cam.CenterOn(body.Position);
                await Shot("21c_fallen");
            }
            var over = await StepUntil(() => world.EnemyCount == 0, 20000);
            Check("raid ends", over && view.EnemyViewCount == 0, $"{world.EnemyCount} left");
        }
        Check("soldiers kill wolves", killed > 0, $"killed {killed}");
        await ClickButton("log");
        await Frames(15);
        Check("event log shows the raid", hud.LogPanel.Visible && hud.LogText.Contains("вовча зграя") && hud.LogText.Contains("Напад відбито"), hud.LogText);
        var told = -1;
        for (var i = 0; i < hud.LogShown.Count && told < 0; i++)
            if (hud.LogShown[i]?.Place is { Raid: null, Settler: null }) told = i;
        if (told < 0) Fail("a line of the history with a place", hud.LogText);
        else
        {
            var place = hud.LogShown[told]!.Place!;
            cam.CenterOn(Bridge.Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, 10)));
            await ClickButton($"log:{told}");
            await Frames(3);
            Check("a click on a line of the history shows its place", _main.Tools.ScreenToWorld(GetViewport().GetVisibleRect().Size / 2).DistanceTo(place.Now(world)) < 3,
                $"{hud.LogShown[told]} at {_main.Tools.ScreenToWorld(GetViewport().GetVisibleRect().Size / 2)}");
        }
        await Shot("21b_history");
        await ClickButton("logf:building");
        await Frames(3);
        Check("the history shows buildings alone", hud.LogText.Contains("Збудовано") && !hud.LogText.Contains("вовча") && !hud.LogText.Contains("Напад"), hud.LogText);
        await ClickButton("logf:trouble");
        await Frames(3);
        Check("and troubles alone, with their end", hud.LogText.Contains("вовча") && hud.LogText.Contains("Напад відбито") && !hud.LogText.Contains("Збудовано"), hud.LogText);
        await ClickButton("logf:all");
        await ClickButton("log");

        // ---- Fire ----
        await ToggleFollow();
        Check("the camera may turn to alarms", hud.FollowAlarms && _main.Settings.FollowAlarms);
        cam.CenterOn(Bridge.Units.ToScreen(new Vec2(world.Map.WorldWidth / 2, 10)));
        await Frames(2);
        await TapKey(Key.F9);
        await ClickButton("event:lightning");
        await Step(12);
        var burning = world.Buildings.FirstOrDefault(b => world.GetState(b.Id)!.Burning);
        Check("lightning sets a building on fire", burning is not null);
        if (burning is not null)
        {
            Check("the camera turns to the fire by itself", await WaitFor(() => cam.Position.DistanceTo(Bridge.Units.ToScreen(burning.Position)) < 60, 15),
                $"{cam.Position} -> {Bridge.Units.ToScreen(burning.Position)}");
            await ToggleFollow();
            Check("and no longer when switched off", !hud.FollowAlarms);
            cam.CenterOn(Bridge.Units.ToScreen(burning.Position));
            await Frames(15);
            Check("fire drawn and announced", view.GetBuildingView(burning.Id)!.Fire > 0 && hud.AlertLabel.Text.Contains("Пожежі"), hud.AlertLabel.Text);
            Check("flames burn over the building", view.GetBuildingView(burning.Id)!.GetNodeOrNull<FlamesView>("Flames") is { Visible: true });
            Check("burning building looks damaged", view.GetBuildingView(burning.Id)!.Condition == Settlement.Simulation.Buildings.BuildingCondition.Damaged);
            CheckConditionsMatch("a fire");
            await Shot("22_fire");
            var settled = await StepUntil(() => world.Buildings.All(b => !world.GetState(b.Id)!.Burning), 20000);
            Check("fire is put out or burns down", settled);
        }

        // ---- Disease ----
        await ClickButton("event:fever");
        await Step(12);
        var sick = world.Settlers.Where(s => s.Disease is not null).ToList();
        await Frames(15);
        Check("fever: sick settlers marked", sick.Count > 0 && sick.All(s => view.GetSettlerView(s.Id)!.Sick) && hud.AlertLabel.Text.Contains("Хворих"),
            $"{sick.Count} sick, alert '{hud.AlertLabel.Text}'");
        await TapKey(Key.F9);

        // ---- Wall line ----
        if (FindWallLine(world, towerAt) is not { } line) { Fail("wall line", "no free line near the tower"); return; }
        var (wallFrom, wallTo) = line;
        cam.CenterOn(Bridge.Units.ToScreen(wallFrom));
        await Frames(2);
        var walls0 = world.Buildings.Count(b => b.DefId == "palisade");
        await ClickButton("build:palisade");
        Check("palisade button starts the wall tool", _main.Tools.Mode == ToolMode.Wall);
        await ClickWorld(wallFrom);
        await MoveTo(wallTo);
        var ghostCells = _main.Tools.WallGhostCells;
        Check("wall ghost shows segments", ghostCells >= 5, $"{ghostCells}");
        await Shot("23_wall_ghost");
        await ClickWorld(wallTo);
        await Step();
        var walls = world.Buildings.Count(b => b.DefId == "palisade") - walls0;
        Check("wall placed along the line, one segment per ghost cell", walls == ghostCells, $"{walls} of {ghostCells} segments");
        await CancelTool();

        // ---- Garrison ----
        cam.CenterOn(Bridge.Units.ToScreen(tower.Position));
        await Frames(2);
        var visible0 = view.VisibleSettlerCount;
        await ClickButton("military");
        await Frames(15);
        await ClickButton("order_garrison");
        await ClickWorld(SpotAwayFromSettlers(world, tower.Position));
        await Step();
        Check("garrison order on the tower", squad.Order is { Kind: OrderKind.Garrison } g && g.Building == tower.Id, $"{squad.Order}");
        var inside = await StepUntil(() => world.GetState(tower.Id)!.Garrison.Count > 0, 5000);
        await Frames(5);
        Check("soldiers enter the tower", inside && view.GetBuildingView(tower.Id)!.Badge.StartsWith(world.GetState(tower.Id)!.Garrison.Count.ToString())
            && view.VisibleSettlerCount < visible0, $"badge '{view.GetBuildingView(tower.Id)?.Badge}', visible {visible0} -> {view.VisibleSettlerCount}");
        await Shot("24_garrison");

        // ---- Retreat and disband ----
        await ClickButton("order_retreat");
        await Step();
        var back = await StepUntil(() => squad.Order.Kind == OrderKind.None, 5000);
        Check("squad retreats to the barracks", back);
        // The soldier drawn farthest from anyone else, so the click on its figure picks exactly it.
        var soldier = squad.Members.Select(world.GetSettler).OfType<Settlement.Simulation.Population.Settler>()
            .OrderByDescending(x => world.Settlers.Where(o => o != x && !o.Sheltered).Select(o => Drawn(o).DistanceTo(Drawn(x))).DefaultIfEmpty(99).Min())
            .ThenBy(x => x.Id.Value)
            .First();
        cam.CenterOn(Bridge.Units.ToScreen(Drawn(soldier)));
        await Frames(2);
        await ClickWorld(Drawn(soldier));
        await Frames(15);
        Check("selected soldier shows unit and squad", _main.Tools.SelectedSettler == soldier.Id && hud.InfoText.Contains("Солдат") && hud.Buttons["disband"].IsVisibleInTree(),
            hud.InfoText);
        var army = world.Settlers.Count(s => s.IsSoldier);
        await ClickButton("disband");
        await Step();
        Check("disband turns the soldier back into a settler", !soldier.IsSoldier && world.Settlers.Count(s => s.IsSoldier) == army - 1,
            $"soldiers {army} -> {world.Settlers.Count(s => s.IsSoldier)}");
        if (!hud.MilitaryPanel.Visible) await ClickButton("military");
        await Frames(15);

        // ---- Call to arms: ordinary settlers take spears from storage ----
        var spears = world.StockTotal("spears");
        await ClickButton("levy_arm");
        await Step();
        var levies = world.Settlers.Count(s => s.Soldier?.Unit == "levy");
        Check("call to arms gives settlers spears", levies > 0 && levies <= spears && world.StockTotal("spears") == spears - levies
            && world.Squads.Values.Any(q => q.Levy), $"spears {spears}, levies {levies}");
        await Frames(15);
        Check("army panel shows the levy", hud.MilitaryBody.Text.Contains("Ополчення") && hud.StatusLabel.Text.Contains("До зброї"), hud.MilitaryBody.Text);
        await Shot("25_levy");
        await ClickButton("levy_disarm");
        await Step();
        Check("stand down returns the spears", world.Settlers.All(s => s.Soldier?.Unit != "levy") && world.StockTotal("spears") == spears,
            $"spears {world.StockTotal("spears")}");
        await Frames(15);
        Check("army panel shows the smaller squad", hud.MilitaryBody.Text.Contains($"Ополченець ×{army - 1}"), hud.MilitaryBody.Text);
        await Shot("26_army");
        await ClickButton("military");

        await Release();
        await Diplomacy();
        await Deals();
        await Parties();
    }

    /// <summary>
    /// Stage 7: faction banners, the diplomacy panel, gifts and a trade agreement, war (and its war band),
    /// peace and an answer to a faction's request or offer. Runs on the game loaded from slot 1.
    /// </summary>
    private async Task Diplomacy()
    {
        var hud = _main.Hud;
        var world = _main.Sim.World;
        var factions = world.Diplomacy.Factions;
        var d = world.Defs.Diplomacy;
        string Name(Faction f) => world.Defs.Factions.First(x => x.Id == f.Id).Name;

        // Factions stage Ф1: they live in towns of the wider world, not on the local map.
        Check("every faction has a capital and towns on the world map", factions.Count == world.Defs.Factions.Count && factions.Count > 1
            && factions.All(f => f.Towns.Count(t => t.Capital) == 1 && f.Towns.Count > 1 && f.Towns.All(t => WorldMapRules.DaysToPlayer(world, t) >= 1)));

        await ClickButton("diplomacy");
        await Frames(15);
        Check("diplomacy panel shows the first faction", hud.DiplomacyPanel.Visible && hud.SelectedFaction == factions[0]
            && hud.Diplomacy.Text.Contains(Name(factions[0])) && factions[0].Towns.All(t => hud.Diplomacy.Text.Contains(t.Name)), hud.Diplomacy.Text);
        // Factions stage Ф2: a window of its own with the map of the world.
        var map = hud.Diplomacy.Map;
        Check("the diplomacy window takes the place of the other panels", !hud.BuildBar.Visible && !hud.Map.Visible && !hud.InfoPanel.Visible && hud.TopBar.Visible
            && map.Size.X > 380 && map.Size.Y > 190, $"map {map.Size}");
        Check("every town is on the world map", factions.All(f => f.Towns.All(t => new Rect2(Vector2.Zero, map.Size).HasPoint(map.At(t.Position)))) && map.NamesFit, $"names fit: {map.NamesFit}");
        await ClickScreen(GetViewport().GetFinalTransform() * (map.GlobalPosition + map.At(factions[^1].Towns[1].Position)));
        await Frames(5);
        Check("a click on a town chooses its faction", hud.SelectedFaction == factions[^1], $"{hud.SelectedFaction?.Id}");
        await TapKey(Key.Escape);
        await Frames(5);
        Check("Esc closes the diplomacy window and nothing else", !hud.DiplomacyPanel.Visible && hud.BuildBar.Visible && hud.Map.Visible && !_main.Menus.IsOpen);
        await ClickButton("diplomacy");
        await Frames(5);
        await ClickButton($"dip:f:{factions[1].Id}");
        await Frames(5);
        Check("next faction", hud.SelectedFaction == factions[1] && hud.Diplomacy.Text.Contains(Name(factions[1])));
        await ClickButton($"dip:f:{factions[0].Id}");
        await Frames(5);

        // Factions stage Ф3: gifts and treaties go with the settlement's own people.
        var friend = factions[0];
        var day = world.Defs.Calendar.SecondsPerDay * 10;
        double Now() => _main.Sim.GameSeconds / world.Defs.Calendar.SecondsPerDay;
        Embassy? Sent(Faction f) => world.Diplomacy.Embassies.FirstOrDefault(e => e.Faction == f.Id);
        // The long road in a moment, for all trips but the first.
        async Task<bool> Hurry(Embassy e, EmbassyPhase phase) => await StepUntil(() =>
        {
            if (e.Phase is EmbassyPhase.Going or EmbassyPhase.Returning) (e.Rolls, e.End) = (99, Math.Min(e.End, Now() + 0.05));
            return e.Phase == phase || !world.Diplomacy.Embassies.Contains(e);
        }, (int)(day * 4)) && e.Phase == phase;

        // The village is hungry after two years of tests: food for the journeys and coins for a ransom and a peace.
        foreach (var (goods, n) in new[] { ("bread", 90), (world.Defs.Trade.Currency, 160) }) world.Storages().First().Storage.Add(goods, n);

        await ClickButton("dip:embassy");
        await Frames(5);
        Check("the embassy page offers people and a gift", hud.Diplomacy.Roster.Count > 0 && hud.Buttons["dip:who0"].IsVisibleInTree() && hud.Buttons["dip:goal:gift"].ButtonPressed
            && hud.Buttons["dip:goal:alliance"].Disabled && hud.Diplomacy.EmbassyText.Contains("Дорога"), hud.Diplomacy.EmbassyText);
        if (friend.Attitude < d.TradeAgreementFrom - 15)
        {
            await ClickButton("dip:goal:trade");
            await Frames(3);
            Check("the page warns of a refusal", hud.Diplomacy.EmbassyText.Contains("відмовлять"), hud.Diplomacy.EmbassyText);
            await ClickButton("dip:goal:gift");
        }
        var best = hud.GiftResource;
        for (var i = 0; i < 30; i++)
        {
            if (hud.GiftResource is { } r && world.StockTotal(r) > world.StockTotal(best ?? r)) best = r;
            await ClickButton("dip:gift_next");
        }
        for (var i = 0; i < 40 && hud.GiftResource != best; i++) await ClickButton("dip:gift_next");
        await ClickButton("dip:more");
        await ClickButton("dip:less");
        if (hud.Diplomacy.Roster.Count > 1) await ClickButton("dip:who1");
        await Frames(3);
        var stock = world.StockTotal(best!);
        var people = world.SettlerCount;
        await Shot("34_embassy");
        await ClickButton("dip:send");
        await Step();
        await Frames(15);
        var trip = Sent(friend);
        Check("an embassy sets out with its gift", trip is { Phase: EmbassyPhase.Gathering, Amount: 10 } && trip.People.Count == Math.Min(2, hud.Diplomacy.Roster.Count)
            && world.StockTotal(best!) <= stock - 10 && hud.Buttons["dip:recall"].IsVisibleInTree(), $"{hud.StatusLabel.Text}; {hud.Diplomacy.EmbassyText}");
        if (trip is not null)
        {
            var gone = await StepUntil(() => trip.Phase == EmbassyPhase.Going, (int)(day * 4));
            await Step((int)(day * 0.6));
            await Frames(15);
            var seat = map.At(WorldMapSketch.Place(world, trip, Now()));
            Check("its people are off the map and on the map of the world", gone && world.AwayCount == trip.People.Count && world.SettlerCount <= people - trip.People.Count
                && trip.People.All(id => _main.WorldView.GetSettlerView(new SettlerId(id)) is null) && map._GetTooltip(seat).Contains("Ваше посольство"), map._GetTooltip(seat));
            await Shot("34a_on_the_road");
            var before = friend.Deeds.Count(x => x.Kind == DeedKind.Gift);
            await Hurry(trip, EmbassyPhase.Staying);
            Check("the gift is given in the capital", friend.Deeds.Count(x => x.Kind == DeedKind.Gift) == before + 1, $"{trip.Phase}");
            await Hurry(trip, EmbassyPhase.Gathering); // that is, until it is gone from the list
            Check("the embassy comes home with news", world.AwayCount == 0 && friend.News is not null && trip.People.All(id => _main.WorldView.GetSettlerView(new SettlerId(id)) is not null));
        }
        // Trust enough for a treaty, whatever happened meanwhile.
        FactionLore.Remember(world, friend, DeedKind.Gift, Math.Max(0, d.TradeAgreementFrom + 15 - friend.Attitude), best, 100);
        await ClickButton("dip:about");
        await ClickButton("dip:embassy");
        await Frames(3);
        await ClickButton("dip:goal:trade");
        await Frames(3);
        await ClickButton("dip:send");
        await Step();
        if (Sent(friend) is { } envoys) await Hurry(envoys, EmbassyPhase.Staying);
        await Frames(15);
        await ClickButton("dip:about");
        await Frames(5);
        Check("trade agreement signed", friend.TradeAgreement && hud.Buttons["dip:trade"].IsVisibleInTree(), $"attitude {friend.Attitude:0.0}");
        await Shot("34_diplomacy");
        await ClickButton("dip:memory");
        await Frames(5);
        Check("the faction remembers the gifts", hud.Diplomacy.ReasonsText.Contains("ваш подарунок") && hud.Diplomacy.ReasonsText.Contains("укладено торговий договір")
            && Math.Abs(FactionWords.Reasons(world, friend).Sum(r => r.Now) - friend.Attitude) < 0.1, hud.Diplomacy.ReasonsText);
        await Shot("34b_memory");
        await ClickButton("dip:about");
        friend.News = null;
        friend.Alliance = false;
        await Frames(15);
        Check("without news there are only rumours", hud.Diplomacy.Text.Contains("Лише чутки") && hud.Diplomacy.Text.Contains("–"), hud.Diplomacy.Text);

        // War on the second faction: its banner turns red, its war band comes.
        var foe = factions[1];
        foe.Strength = Math.Max(foe.Strength, 200); // sure enough of itself to attack whatever we have
        await ClickButton($"dip:f:{foe.Id}");
        // Our people in its capital: hostages as soon as it is war.
        await ClickButton("dip:embassy");
        await Frames(3);
        for (var i = 0; i < 40 && hud.GiftResource != best; i++) await ClickButton("dip:gift_next");
        await ClickButton("dip:send");
        await Step();
        var hostages = Sent(foe);
        var there = hostages is not null && await Hurry(hostages, EmbassyPhase.Staying);
        await ClickButton("dip:about");
        await ClickButton("dip:war");
        await Step();
        await Frames(15);
        await ClickButton("dip:embassy");
        await Frames(5);
        Check("people in the enemy's city are held for a ransom", there && hostages!.Phase == EmbassyPhase.Held && hud.Buttons["dip:ransom"].IsVisibleInTree()
            && hud.Diplomacy.EmbassyText.Contains("у полоні"), $"{hostages?.Phase}, {hud.StatusLabel.Text}: {hud.Diplomacy.EmbassyText}");
        await Shot("34d_hostages");
        if (hostages is not null)
        {
            var money = world.StockTotal(world.Defs.Trade.Currency);
            var ransom = EmbassyRules.Ransom(world, hostages);
            await ClickButton("dip:ransom");
            await Step(10);
            Check("a ransom sets them free, if there are coins for it", hostages.Phase == (money >= ransom ? EmbassyPhase.Returning : EmbassyPhase.Held), $"{money} of {ransom}, {hostages.Phase}");
            if (hostages.Phase == EmbassyPhase.Held) hostages.Phase = EmbassyPhase.TurningBack;
            await Hurry(hostages, EmbassyPhase.Gathering);
        }
        await ClickButton("dip:about");
        await Frames(5);
        Check("war declared", foe.Stance == Stance.War && hud.Diplomacy.Text.Contains("ВІЙНА"));
        world.ThreatsEnabled = true;
        var marching = await StepUntil(() => world.Diplomacy.Journeys.Any(j => j.AgainstPlayer), (int)(world.Defs.Calendar.SecondsPerDay * 10 * 4));
        await Step((int)(world.Defs.Calendar.SecondsPerDay * 4));
        await Frames(15);
        var journey = world.Diplomacy.Journeys.FirstOrDefault(j => j.AgainstPlayer);
        var hint = journey is null ? "" : map._GetTooltip(map.At(WorldMapSketch.Place(journey, _main.Sim.GameSeconds / world.Defs.Calendar.SecondsPerDay)));
        Check("the war band is seen on the road to the settlement", marching && hint.Contains("проти вас") && hud.Diplomacy.Text.Contains("У дорозі"), hint);
        await Shot("34c_war_band_marches");
        await TapKey(Key.Escape);
        var band = await StepUntil(() => world.Raids.Any(r => r.Faction == foe.Id), (int)(world.Defs.Calendar.SecondsPerDay * 10 * (d.WarFirstRaidDays + 5)));
        await Frames(15);
        var warrior = world.Defs.Enemy(d.WarEnemy).Name;
        Check("the enemy's war band arrives", band && hud.AlertLabel.Text.Contains(warrior), hud.AlertLabel.Text);
        var warParty = world.Enemies.Where(e => world.Raids.Any(r => r.Id == e.Raid && r.Faction == foe.Id)).Select(e => _main.WorldView.GetEnemyView(e.Id)?.Person).ToList();
        Check("a war band is drawn as people of its faction's race and colour", warParty.Count > 0 && warParty.All(x => x is { Weapon: not null } && x.Race.Id == world.Defs.Factions.First(f => f.Id == foe.Id).Race
            && x.Tint(Settlement.Presentation.People.TintKey.Faction) == Settlement.Presentation.Colour.Rgb.Parse(world.Defs.Factions.First(f => f.Id == foe.Id).Color)), $"{warParty.Count} of {foe.Id}");
        await Shot("35_war_band");

        foe.Strength = DiplomacyRules.PeacetimeStrength(world, foe);
        var tribute = DiplomacyRules.PeaceTribute(world, foe);
        var coins = world.StockTotal(world.Defs.Trade.Currency);
        await ClickButton("diplomacy");
        await Frames(5);
        await ClickButton("dip:about");
        await ClickButton("dip:embassy"); // a fresh form: peace is all one can ask for in a war
        await Frames(5);
        if (hud.Buttons["dip:send"].Disabled)
            Check("no embassy for peace without the coins", coins < tribute, $"{coins} of {tribute}: {hud.Diplomacy.EmbassyText}");
        else
        {
            await ClickButton("dip:send");
            await Step();
            if (Sent(foe) is { } pleaders) await Hurry(pleaders, EmbassyPhase.Staying);
            Check("peace bought with a tribute", foe.Stance == Stance.Peace && world.StockTotal(world.Defs.Trade.Currency) < coins, $"{coins} of {tribute}, {foe.Stance}");
        }
        await ClickButton("dip:about");

        // Factions write to the player now and then: answer the first appeal.
        var appeal = await StepUntil(() => world.Diplomacy.Requests.Count + world.Diplomacy.Offers.Count > 0, (int)(world.Defs.Calendar.SecondsPerDay * 10 * 20));
        await Frames(15);
        Check("a faction's request or offer is listed", appeal && hud.Appeals.Count > 0 && hud.Buttons["dip:no0"].IsVisibleInTree()
            && hud.Diplomacy.AppealsText.Contains("до дня"), hud.Diplomacy.AppealsText);
        if (hud.Appeals.Count > 0)
        {
            var (id, isOffer) = hud.Appeals[0];
            await Shot("36_appeal");
            await ClickButton("dip:no0");
            await Step();
            Check("answered appeal is gone", isOffer ? world.Diplomacy.Offers.All(o => o.Id != id) : world.Diplomacy.Requests.All(r => r.Id != id));
        }
        await ClickButton("diplomacy");
        Check("diplomacy panel closes", !hud.DiplomacyPanel.Visible);
    }

    /// <summary>
    /// Stage 8: factions' parties on the map — an envoy bringing its message, armies of two factions
    /// fighting, an ally's reinforcements against a raid, and an attack on a peaceful party (confirmed).
    /// </summary>
    private async Task Parties()
    {
        var hud = _main.Hud;
        var sim = _main.Sim;
        var world = sim.World;
        var d = world.Defs.Diplomacy;
        var factions = world.Diplomacy.Factions;
        var parties = world.Diplomacy.Parties;
        var day = (int)(world.Defs.Calendar.SecondsPerDay * 10);
        if (!sim.Clock.IsPaused) await TapKey(Key.Space);

        // ---- An envoy walks to the settlement; its message shows only when it arrives ----
        // Old appeals would run out while waiting and spoil the count.
        world.Diplomacy.Requests.Clear();
        world.Diplomacy.Offers.Clear();
        var seen = 0;
        var sent = await StepUntil(() => parties.Any(p => p.Kind == PartyKind.Envoy && (p.Request is not null || p.Offer is not null)), day * 20);
        var envoy = parties.FirstOrDefault(p => p.Kind == PartyKind.Envoy && (p.Request is not null || p.Offer is not null));
        Check("an envoy sets out with a message", sent && envoy is not null && world.Diplomacy.Requests.Count + world.Diplomacy.Offers.Count == seen);
        if (envoy is not null)
        {
            await Step(20);
            _main.Camera.CenterOn(Units.ToScreen(envoy.Position));
            await Frames(3);
            Check("the envoy is drawn on the map", _main.WorldView.GetPartyView(envoy.Id)?.Caption.StartsWith("Посланець") == true);
            var envoyView = _main.WorldView.GetPartyView(envoy.Id);
            var envoyRace = world.Defs.Factions.First(f => f.Id == envoy.Faction).Race;
            Check("the envoy is a figure of its faction's race", envoyView is { People.Count: > 0 } && envoyView.People.All(x => x.Race.Id == envoyRace),
                $"{envoyView?.People.Count} people, race {envoyRace}");
            await ClickButton("tool:select");
            await ClickWorld(envoy.Position);
            await Frames(15);
            Check("click selects the envoy", _main.Tools.SelectedParty == envoy.Id && hud.InfoText.Contains("несе"), hud.InfoText);
            await Shot("38_envoy");
            await CancelTool();
            var at = double.NaN;
            using (sim.Events.Subscribe<RequestReceived>(_ => at = envoy.Position.DistanceTo(world.SettlementHeart())))
            using (sim.Events.Subscribe<OfferReceived>(_ => at = envoy.Position.DistanceTo(world.SettlementHeart())))
            {
                var delivered = await StepUntil(() => envoy.Request is null && envoy.Offer is null || !parties.Contains(envoy), day * 3);
                Check("the message appears when the envoy reaches the settlement", delivered
                    && world.Diplomacy.Requests.Count + world.Diplomacy.Offers.Count > seen && at <= d.EnvoyArrivalRadius + 2,
                    $"{world.Diplomacy.Requests.Count + world.Diplomacy.Offers.Count} vs {seen}, delivered {at:0.0} m from the settlement");
            }
        }

        // ---- Two factions at war: their armies meet on the map and fight ----
        var (a, b) = (factions[2], factions[3]);
        // Both at peace with us whatever happened earlier in the run: an army of a faction at war
        // with the player turns into a raid on the settlement instead of marching on its enemy.
        a.Stance = b.Stance = Stance.Peace;
        // A clean board: the living world may already have its own wars and armies on the way.
        foreach (var other in factions)
            if (other.AtWarWith is { } enemy && (other == a || other == b || enemy == a.Id || enemy == b.Id)) other.AtWarWith = null;
        parties.RemoveAll(p => p.Kind == PartyKind.Army);
        a.LastArmyDay = b.LastArmyDay = -1000;
        a.AtWarWith = b.Id;
        b.AtWarWith = a.Id;
        a.WarUntil = b.WarUntil = world.Day + 10;
        // Full peacetime strength, so neither side is exhausted (which would end the war at once).
        a.Strength = Math.Max(a.Strength, DiplomacyRules.PeacetimeStrength(world, a));
        b.Strength = Math.Max(b.Strength, DiplomacyRules.PeacetimeStrength(world, b));
        var strength0 = a.Strength + b.Strength;
        // Whether their road crosses our land depends on the world map: here both armies are sent across it.
        world.Diplomacy.Journeys.RemoveAll(j => j.Kind == PartyKind.Army);
        a.LastArmyDay = b.LastArmyDay = world.Day;
        foreach (var (from, to) in new[] { (a, b), (b, a) })
            world.Diplomacy.Journeys.Add(new Journey { Faction = from.Id, Target = to.Id, Kind = PartyKind.Army, Count = 4, ToPlayer = true, StartDay = world.Day, ArrivesDay = world.Day + 1 });
        var marched = await StepUntil(() => parties.Any(p => p.Kind == PartyKind.Army && p.Faction == a.Id && p.Target == b.Id)
            && parties.Any(p => p.Kind == PartyKind.Army && p.Faction == b.Id && p.Target == a.Id), day * 2);
        Check("armies on the road come onto the map", marched, string.Join(", ", parties.Select(p => $"{p.Faction} {p.Kind}")));
        var marchTrace = string.Join("; ", parties.Select(p => $"#{p.Id} {p.Faction} {p.Kind} {p.Phase} -> {p.Target} at {p.Position} x{p.Members.Count}"));
        // The living world may have had battles before: only a new one counts.
        var oldBattles = world.EventLog.Where(e => e.Text.StartsWith("Бій на карті")).ToList();
        var fought = await StepUntil(() => world.EventLog.Any(e => e.Text.StartsWith("Бій на карті") && !oldBattles.Contains(e)), day * 3);
        var army = parties.FirstOrDefault(p => p.Kind == PartyKind.Army);
        if (army is not null)
        {
            _main.Camera.CenterOn(Units.ToScreen(army.Position));
            await Frames(3);
        }
        await Shot("39_faction_battle");
        Check("armies meet and fight; strength falls", fought
            && a.Strength + b.Strength < strength0, $"{a.Id} {a.Strength:0.0}, {b.Id} {b.Strength:0.0}; at the start: {marchTrace}; " +
            $"log: {string.Join(" | ", world.EventLog.TakeLast(5).Select(e => e.Text))}");
        await ClickButton("log");
        await Frames(5);
        Check("the journal tells of the battle", hud.LogText.Contains("Бій на карті"));
        await ClickButton("log");
        a.AtWarWith = b.AtWarWith = null;
        foreach (var p in parties.Where(p => p.Kind == PartyKind.Army)) p.Phase = PartyPhase.Returning;

        // ---- The ally sends reinforcements against a raid ----
        var ally = factions[0];
        ally.Attitude = 80;
        ally.TradeAgreement = ally.Alliance = true;
        ally.Strength = Math.Max(ally.Strength, 60);
        ally.LastReinforcementDay = -1000;
        // Bandits only stay while there is something to steal; how full the stores are here depends
        // on how far the real-time parts of the run got.
        if (world.Storages().Sum(x => x.Storage.Total) < 20) world.Storages().First().Storage.Add("wood", 20);
        var raidTrace = new System.Collections.Generic.List<string>();
        using var raidArrived = sim.Events.Subscribe<RaidArrived>(e => raidTrace.Add($"arrived {e.EventId} x{e.Count} at {sim.GameSeconds:0.0} s"));
        using var raidEnded = sim.Events.Subscribe<RaidEnded>(e => raidTrace.Add($"ended {e.Raid} killed {e.Killed} escaped {e.Escaped} at {sim.GameSeconds:0.0} s"));
        using var impossible = sim.Events.Subscribe<Settlement.Simulation.Threats.ThreatImpossible>(e => raidTrace.Add($"impossible {e.EventId}"));
        await TapKey(Key.F9);
        await ClickButton("event:bandits");
        await TapKey(Key.F9);
        await Step(12);
        await CheckBandits(world);
        var help = parties.FirstOrDefault(p => p.Faction == ally.Id && p.Kind == PartyKind.Reinforcement);
        Check("the ally sends reinforcements", help is not null && help.Members.Count > 0 && world.EventLog.Any(e => e.Text.Contains("на допомогу")),
            string.Join(", ", parties.Select(p => $"{p.Faction} {p.Kind}")) + $"; raids {string.Join(", ", world.Raids.Select(r => $"{r.EventId} {r.Phase} {r.Members.Count}"))}; " +
            $"ally {ally.Id} {ally.Stance} alliance {ally.Alliance} strength {ally.Strength:0}; trace: {string.Join(" | ", raidTrace)}");
        if (help is not null)
        {
            var reached = await StepUntil(() => !parties.Contains(help) || help.Phase == PartyPhase.Returning
                || world.Enemies.Any(e => e.Position.DistanceTo(help.Position) < 4), day);
            _main.Camera.CenterOn(Units.ToScreen(help.Position));
            await Frames(3);
            await Shot("40_reinforcements");
            // Upper bounds from the rules: a raid leaves after its stay, a party is gone by 2 × partyMaxDays.
            var over = await StepUntil(() => world.Raids.All(r => r.Faction is not null), day * 2);
            var home = await StepUntil(() => !parties.Contains(help), day * 2 * Math.Max(1, d.PartyMaxDays));
            Check("reinforcements fight the raiders and go home", reached && over && home,
                $"reached {reached}, raid over {over}, home {home}; help {help.Phase} at {help.Position} x{help.Members.Count}, " +
                $"raids {string.Join(", ", world.Raids.Select(r => $"{r.EventId} {r.Phase} {r.Members.Count}"))}, day {world.Day}");
        }

        // ---- Attacking a peaceful party asks first, then it is war ----
        var squad = world.Squads.Values.FirstOrDefault();
        var target = parties.FirstOrDefault(p => world.Diplomacy.Get(p.Faction)?.Stance == Stance.Peace);
        if (target is null)
        {
            // Nobody is on the way now: wait for the next envoy.
            await StepUntil(() => parties.Any(p => world.Diplomacy.Get(p.Faction)?.Stance == Stance.Peace), day * 10);
            target = parties.FirstOrDefault(p => world.Diplomacy.Get(p.Faction)?.Stance == Stance.Peace);
        }
        Check("a squad and a peaceful party to test the attack", squad is not null && target is not null);
        if (squad is null || target is null) return;
        var victim = world.Diplomacy.Get(target.Faction)!;
        await Step(10);
        _main.Camera.CenterOn(Units.ToScreen(target.Position));
        await Frames(3);
        // The army panel may already be open (the button toggles it): open it, whatever its state.
        for (var i = 0; i < 2 && !hud.Buttons["order_attack"].IsVisibleInTree(); i++) await ClickButton("military");
        while (hud.SelectedSquad != squad) await ClickButton("squad_next");
        await ClickButton("order_attack");
        await ClickWorld(target.Position);
        await Frames(3);
        Check("attack on a peaceful party asks for confirmation", hud.ConfirmPanel.Visible && hud.ConfirmText.Text.Contains("війни")
            && victim.Stance == Stance.Peace, hud.ConfirmText.Text);
        await Shot("41_confirm_attack");
        await ClickButton("confirm:no");
        await Step();
        Check("cancelled: still peace", !hud.ConfirmPanel.Visible && victim.Stance == Stance.Peace && parties.Contains(target));
        await ClickButton("order_attack");
        await ClickWorld(target.Position);
        await Frames(3);
        await ClickButton("confirm:yes");
        await Step(2);
        var band = world.Raids.FirstOrDefault(r => r.Faction == victim.Id);
        Check("confirmed: war, the party turns into enemies and the squad attacks", victim.Stance == Stance.War && !parties.Contains(target)
            && band is not null && squad.Order.Kind == OrderKind.Attack && band.Members.Contains(squad.Order.Enemy ?? -1),
            $"{victim.Stance}, order {squad.Order.Kind} {squad.Order.Enemy}");
        if (hud.Buttons["order_attack"].IsVisibleInTree()) await ClickButton("military");
    }

    private static string StateJson(GameSimulation sim) => SaveFile.ToJson(Snapshot.Capture(sim));

    /// <summary>
    /// Stage 6: game menu, saving to a slot, loading it back (state identical), a damaged save, the
    /// autosave, settings, back to the main menu and a creative game with its panel.
    /// </summary>
    private async Task Release()
    {
        var menus = _main.Menus;
        var hud = _main.Hud;
        var sim = _main.Sim;
        await ClickButton("tool:select");
        await CancelTool();
        if (!sim.Clock.IsPaused) await TapKey(Key.Space);

        // A combination in the saved game: a house built by clicks next to the camp's well.
        if (sim.World.Combos.Active.Count == 0 && sim.World.Buildings.FirstOrDefault(b => b.DefId == "well") is { } well
            && FindComboSpot(sim.World, "house", well, sim.World.Defs.Combo("well_street").Within) is { } houseAt)
        {
            if (sim.World.StockTotal("wood") < 20) sim.World.Storages().First().Storage.Add("wood", 20);
            _main.Camera.CenterOn(Bridge.Units.ToScreen(houseAt));
            await Frames(2);
            await ClickButton("cat:residential");
            await ClickButton("build:house");
            await ClickWorld(houseAt);
            await CancelTool();
            await StepUntil(() => sim.World.Combos.Active.Count > 0, 6000);
        }
        Check("the saved game has a combination", sim.World.Combos.Active.Count > 0, string.Join(", ", sim.World.Combos.Active.Select(c => c.Combo)));
        var clearing = await Ruins();

        // ---------- Save ----------
        await TapKey(Key.Escape);
        Check("Esc with nothing to cancel opens the game menu", menus.Current == GameMenus.Screen.Game && sim.Clock.IsPaused);
        await Shot("27_game_menu");
        await ClickButton("game:save");
        Check("save list shows only manual slots", menus.Current == GameMenus.Screen.Save && menus.Buttons.ContainsKey("slot:slot1")
            && !menus.Buttons.ContainsKey("slot:auto1"));
        var savedJson = StateJson(sim);
        var savedTick = sim.Clock.CurrentTick;
        var savedCombos = sim.World.Combos.Active.ToList();
        var savedLooks = sim.World.Settlers.ToDictionary(x => x.Id, x => LookKey(_main.WorldView.GetSettlerView(x.Id)!.Person));
        await ClickButton("slot:slot1");
        await Frames(2);
        Check("game saved into slot 1", File.Exists(_main.Saves.PathOf("slot1")) && menus.Buttons["slot:slot1"].Text.Contains("мешканців"),
            menus.Buttons.GetValueOrDefault("slot:slot1")?.Text ?? "");
        await Shot("28_saved");
        await ClickButton("slots:back");
        await ClickButton("game:resume");
        Check("resume closes the menu, still paused", !menus.IsOpen && sim.Clock.IsPaused);

        // ---------- Play on, then load ----------
        await TapKey(Key.Key3);
        await Frames(30);
        Check("the game went on after saving", sim.Clock.CurrentTick > savedTick);
        await TapKey(Key.Escape);
        Check("game menu pauses time", menus.Current == GameMenus.Screen.Game && sim.Clock.IsPaused);
        await ClickButton("game:load");
        Check("load list shows autosave slots too", menus.Current == GameMenus.Screen.Load && menus.Buttons.ContainsKey("slot:auto1"));
        await ClickButton("slot:slot1");
        await Frames(3);
        var loaded = _main.Sim;
        Check("loading replaces the running game", loaded != sim && !menus.IsOpen && loaded.Clock.IsPaused);
        Check("loaded game equals the saved one", loaded.Clock.CurrentTick == savedTick && StateJson(loaded) == savedJson);
        Check("combinations restored after loading", savedCombos.Count > 0 && loaded.World.Combos.Active.SequenceEqual(savedCombos),
            $"saved {savedCombos.Count}, loaded {loaded.World.Combos.Active.Count}");
        Check("views rebuilt for the loaded game", _main.WorldView.BuildingViewCount == loaded.World.BuildingCount + loaded.World.RuinCount
            && _main.WorldView.SettlerViewCount == loaded.World.SettlerCount,
            $"buildings {_main.WorldView.BuildingViewCount}/{loaded.World.BuildingCount}, settlers {_main.WorldView.SettlerViewCount}/{loaded.World.SettlerCount}");
        var lookMismatch = loaded.World.Settlers.Count(x => !savedLooks.TryGetValue(x.Id, out var k) || k != LookKey(_main.WorldView.GetSettlerView(x.Id)!.Person));
        Check("people look the same after loading", savedLooks.Count == loaded.World.SettlerCount && lookMismatch == 0,
            $"{lookMismatch} of {savedLooks.Count} differ");
        await Shot("29_loaded");
        if (clearing is { } ruinId)
        {
            var lw = loaded.World;
            Check("a ruin being cleared is restored by loading", lw.GetRuin(ruinId) is { Clearing: not null }
                && _main.WorldView.GetBuildingView(ruinId)?.Condition == BuildingCondition.Ruin);
            var cleared = await StepUntil(() => lw.GetRuin(ruinId) is null, 20000);
            await Frames(2);
            Check("builders clear the ruin; its rubble goes", cleared && _main.WorldView.GetBuildingView(ruinId) is null
                && _main.WorldView.BuildingViewCount == lw.BuildingCount + lw.RuinCount, Activities(lw));
        }

        // ---------- A damaged save ----------
        var bytes = File.ReadAllBytes(_main.Saves.PathOf("slot1"));
        bytes[^50] ^= 0x5A;
        File.WriteAllBytes(_main.Saves.PathOf("slot2"), bytes);
        await TapKey(Key.Escape);
        await ClickButton("game:load");
        await ClickButton("slot:slot2");
        await Frames(2);
        Check("damaged save is refused with a message", _main.Sim == loaded && menus.Note.Text.Contains("пошкоджене"), menus.Note.Text);
        await Shot("30_damaged_save");
        await ClickButton("slots:back");
        await ClickButton("game:resume");

        // ---------- Autosave on a new day ----------
        var world = loaded.World;
        var day = world.Day;
        await StepUntil(() => world.Day > day, (int)(world.Defs.Calendar.SecondsPerDay * loaded.Clock.TicksPerSecond) + 400);
        await Frames(3);
        var auto = _main.LastAutosave;
        Check("autosave written when a day starts", auto is not null && _main.Saves.Info(auto, true).Header?.Day == world.Day,
            $"{auto}, day {world.Day}");

        // ---------- Settings ----------
        await TapKey(Key.Escape);
        await ClickButton("game:settings");
        Check("settings open from the game menu", menus.Current == GameMenus.Screen.Settings && menus.Settings.Text.Contains("Автозбереження: щодня"));
        await ClickButton("set:copy");
        var facts = DisplayServer.ClipboardGet();
        Check("settings copy the facts for a message about a problem", menus.Buttons["set:copy"].Text == GameMenus.CopiedText && facts.Contains($"карта {world.Seed},") && !facts.Contains("user"),
            facts.Replace("\n", " | "));
        await Shot("27a_settings_copy");
        await ClickButton("set:autosave");
        Check("autosave interval changes", _main.Settings.AutosaveDays == 2 && menus.Settings.Text.Contains("кожні 2"), menus.Settings.Text);
        await ClickButton("set:uiscale");
        await Frames(2);
        Check("interface scale changes", Math.Abs(GetTree().Root.ContentScaleFactor - 1.25f) < 1e-3, $"{GetTree().Root.ContentScaleFactor}");
        await Frames(3);
        var canvas = GetViewport().GetVisibleRect().Size;
        var outside = _main.Hud.Buttons.Where(kv => kv.Value.IsVisibleInTree() && !new Rect2(Vector2.Zero, canvas).Grow(0.5f).Encloses(kv.Value.GetGlobalRect())).Select(kv => kv.Key).ToList();
        Check("at a larger interface scale no button runs off the screen", outside.Count == 0, string.Join(", ", outside));
        await Shot("31_settings");
        await CheckSettingsFit();
        await ClickButton("set:uiscale");
        await CheckSettingsFit();
        await ClickButton("set:uiscale");
        await ClickButton("set:camspeed");
        Check("camera speed changes", Math.Abs(_main.Camera.PanSpeed - 1400f) < 1e-3, $"{_main.Camera.PanSpeed}");
        await ClickButton("set:camspeed");
        for (var i = 0; i < 3; i++) await ClickButton("set:autosave");
        Check("settings back to defaults", _main.Settings.AutosaveDays == 1 && Math.Abs(GetTree().Root.ContentScaleFactor - 1f) < 1e-3
            && Math.Abs(_main.Camera.PanSpeed - 600f) < 1e-3, $"{_main.Settings.AutosaveDays}, {GetTree().Root.ContentScaleFactor}, {_main.Camera.PanSpeed}");
        await ClickButton("set:camspeed");
        // Night darkness (stage R8): 100% → 120%; the night gets darker, the noon stays as painted.
        await ClickButton("set:night");
        var visualsLight = _main.Visuals.Light;
        Check("night darkness setting changes the night", Math.Abs(_main.Settings.NightDarkness - 1.2f) < 1e-3
            && Math.Abs(_main.WorldView.NightDarkness - 1.2f) < 1e-3 && menus.Settings.Text.Contains("Темрява ночі: 120%")
            && visualsLight.At(-1, Settlement.Presentation.Colour.Rgb.White, 1.2).Ambient.Luma < visualsLight.At(-1, Settlement.Presentation.Colour.Rgb.White).Ambient.Luma
            && visualsLight.At(1, Settlement.Presentation.Colour.Rgb.White, 1.2).Ambient == Settlement.Presentation.Colour.Rgb.White, menus.Settings.Text);
        for (var i = 0; i < 4; i++) await ClickButton("set:night");
        Check("night darkness back to 100%", Math.Abs(_main.Settings.NightDarkness - 1f) < 1e-3 && Math.Abs(_main.WorldView.NightDarkness - 1f) < 1e-3,
            $"{_main.Settings.NightDarkness}");
        await ClickButton("set:lightning");
        Check("lightning flashes can be softened", _main.WorldView.Weather.FlashStrength is > 0 and < 1 && menus.Settings.Text.Contains("Спалахи блискавки: м'які"), menus.Settings.Text);
        for (var i = 0; i < 2; i++) await ClickButton("set:lightning");
        Check("lightning flashes back to full", _main.WorldView.Weather.FlashStrength == 1f, $"{_main.WorldView.Weather.FlashStrength}");
        await ClickButton("set:interiors");
        Check("interiors can be switched off", !_main.Settings.Interiors && !_main.WorldView.InteriorsEnabled && menus.Settings.Text.Contains("Інтер'єри вибраної будівлі: ні"), menus.Settings.Text);
        await ClickButton("set:interiors");
        Check("and on again", _main.WorldView.InteriorsEnabled);
        await ClickButton("set:volnature");
        var natureBus = AudioServer.GetBusIndex(SoundView.BusOf(SoundGroup.Nature));
        Check("nature can be made quieter", _main.Settings.VolumeNature == 0.75f && AudioServer.GetBusVolumeDb(natureBus) < -3 && !AudioServer.IsBusMute(natureBus)
            && menus.Settings.Text.Contains("Природа: 75%"), menus.Settings.Text);
        for (var i = 0; i < 3; i++) await ClickButton("set:volnature");
        Check("and silent", AudioServer.IsBusMute(natureBus) && menus.Settings.Text.Contains("Природа: вимкнено"), menus.Settings.Text);
        await ClickButton("set:volnature");
        Check("and as loud as before", _main.Settings.VolumeNature == 1f && Math.Abs(AudioServer.GetBusVolumeDb(natureBus)) < 0.01f);
        Check("buttons click", _main.Sound.Started.GetValueOrDefault("click") > 3, $"{_main.Sound.Started.GetValueOrDefault("click")}");
        await ClickButton("set:minimap");
        Check("the small map can be hidden in the settings", !_main.Hud.MinimapShown && menus.Settings.Text.Contains("Мінікарта: ні"), menus.Settings.Text);
        await ClickButton("set:minimap");
        Check("the camera leaves the player alone unless told", !_main.Settings.FollowAlarms && menus.Settings.Text.Contains("напади й пожежі: ні"), menus.Settings.Text);
        await CheckQuality();
        await CheckKeys();
        await ClickButton("set:back");
        Check("settings return to the game menu", menus.Current == GameMenus.Screen.Game);

        // ---------- Main menu → creative game ----------
        await ClickButton("game:mainmenu");
        Check("main menu from the game", menus.Current == GameMenus.Screen.Main && menus.Backdrop.IsVisibleInTree());
        while (menus.ChosenRace != "dwarf") await ClickButton("menu:race");
        while (menus.ChosenDifficulty != "hard") await ClickButton("menu:difficulty");
        await Shot("00b_race_dwarf");
        await ClickButton("menu:creative");
        await Frames(5);
        var creative = _main.Sim;
        world = creative.World;
        _s = world.Map.StartPosition;
        Check("creative game founded by dwarves", world.PlayerRace == "dwarf" && world.Settlers.Any()
            && world.Settlers.All(x => x.RaceId == "dwarf"), string.Join(",", world.Settlers.Select(x => x.RaceId).Distinct()));
        Check("the chosen difficulty is the game's", world.Difficulty.Id == "hard", world.Difficulty.Id);
        if (world.Settlers.FirstOrDefault() is { } founder)
        {
            var wasPaused = creative.Clock.IsPaused;
            creative.Clock.Pause();
            _main.Camera.CenterOn(Bridge.Units.ToScreen(founder.Position));
            await Frames(2);
            await ClickScreen(_main.WorldView.GetSettlerView(founder.Id)!.GetGlobalTransformWithCanvas().Origin);
            await Frames(15);
            Check("settler panel shows the race", _main.Tools.SelectedSettler == founder.Id
                && hud.InfoText.Contains("Раса: " + world.Defs.Race("dwarf").Name), hud.InfoText);
            await TapKey(Key.Escape);
            if (!wasPaused) creative.Clock.Resume();
        }
        Check("creative game started", creative != loaded && world.Creative.Enabled && !world.ThreatsEnabled
            && hud.Buttons["creative"].IsVisibleInTree(), $"creative {world.Creative.Enabled}, threats {world.ThreatsEnabled}");
        await TapKey(Key.Space);
        var wood = world.StockTotal("wood");
        if (FindFreeSpot(world, "barracks", _s) is { } spot)
        {
            _main.Camera.CenterOn(Bridge.Units.ToScreen(spot));
            await Frames(2);
            await ClickButton("build:barracks");
            await ClickWorld(spot);
            await Step();
            var barracks = world.Buildings.LastOrDefault(b => b.DefId == "barracks");
            Check("creative: building finished at once and free", barracks is not null && world.IsComplete(barracks.Id)
                && world.StockTotal("wood") >= wood, $"wood {wood} -> {world.StockTotal("wood")}");
            await CancelTool();
        }
        else Fail("creative building", "no room for a barracks");
        await CheckConditionTools(world);

        await ClickButton("creative");
        Check("creative panel opens", hud.CreativePanel.Visible);
        var settlers = world.SettlerCount;
        await ClickButton("cr:pop_add");
        await Step();
        Check("creative: +5 settlers", world.SettlerCount == settlers + 5 && _main.WorldView.SettlerViewCount == world.SettlerCount);
        await CheckCrowd(world);
        await ClickButton("cr:pop_remove");
        await Step();
        Check("creative: -5 settlers", world.SettlerCount == settlers && _main.WorldView.SettlerViewCount == world.SettlerCount);
        await ClickButton("cr:season");
        await ClickButton("cr:season");
        await Step();
        Check("creative: season chosen", world.Creative.Season == 1 && world.Climate.Season == 1, $"{world.Creative.Season} / {world.Climate.Season}");
        await Frames(15); // the top bar refreshes a few times a second
        Check("creative: top bar shows the chosen season", _main.Hud.TimeLabel.Text.Contains($"{world.Season.Name} (обрано)"), _main.Hud.TimeLabel.Text);
        await ClickButton("cr:weather");
        await Step();
        Check("creative: weather chosen", world.Creative.Weather == 0 && world.Climate.Weather == 0);
        await CheckSeasonLooks(world);
        await CheckWeatherLooks(world);
        await CheckWeatherPanel(world);
        await ClickButton("cr:infinite");
        await Step();
        Check("creative: infinite resources off", !world.Creative.InfiniteResources);
        // By now the storehouses can be full, so take 50 of a stocked resource first, then put it back.
        await ClickButton("cr:res_next");
        for (var i = 0; i < world.Defs.Resources.Count && world.StockTotal(hud.CreativeResource) < 50; i++)
            await ClickButton("cr:res_next");
        var res = hud.CreativeResource;
        var stocked = world.StockTotal(res);
        await ClickButton("cr:res_remove");
        await Step();
        Check("creative: -50 of a resource", world.StockTotal(res) == stocked - 50, $"{res}: {stocked} -> {world.StockTotal(res)}");
        var amount = world.StockTotal(res);
        await ClickButton("cr:res_add");
        await Step();
        Check("creative: +50 of a resource", world.StockTotal(res) == amount + 50, $"{res}: {amount} -> {world.StockTotal(res)}");
        await CheckScarceFood(world);
        await ClickButton("cr:threats");
        await Step();
        Check("creative: threats can be turned on", world.ThreatsEnabled);
        await ClickButton("cr:research_all");
        await Step();
        Check("creative: all technologies", world.Defs.Techs.All(t => world.Research.IsDone(t.Id)));
        await Frames(15);
        Check("creative panel describes the settings", hud.CreativeBody.Text.Contains("Нескінченні ресурси: ні") && hud.CreativeBody.Text.Contains("увімкнено"),
            hud.CreativeBody.Text);
        await Shot("32_creative");
        await ClickButton("creative");
        await CheckPeopleLife(world);
        await CheckDayAndNight(world);
        CheckConditionsMatch("the night");
        await CheckWinterSave();
        await CheckTrend(_main.Sim.World);
        await CheckTheDead(_main.Sim.World);
        await CheckTheBell(_main.Sim.World);
        await CheckFamilies(_main.Sim.World);
        await CheckNightThreats(_main.Sim.World);

        // ---------- Load from the main menu ----------
        await TapKey(Key.Escape);
        await ClickButton("game:mainmenu");
        var latest = SaveStore.Latest(_main.Saves.List());
        Check("the main menu offers to go on with the last save", latest is not null && menus.Buttons["menu:continue"].IsVisibleInTree()
            && menus.Buttons["menu:continue"].Text.Contains($"мешканців {latest.Header!.Population}"), menus.Buttons["menu:continue"].Text);
        await Shot("32_continue");
        await ClickButton("menu:continue");
        await Frames(3);
        Check("\"continue\" opens the last save at once", !menus.IsOpen && latest is not null && _main.Sim.Clock.CurrentTick == latest.Header!.Tick && _main.Sim.Clock.IsPaused,
            $"{latest?.Slot}: {_main.Sim.Clock.CurrentTick}");
        await TapKey(Key.Escape);
        await ClickButton("game:mainmenu");
        await ClickButton("menu:load");
        await ClickButton("slot:slot1");
        await Frames(3);
        Check("load from the main menu returns to the ordinary game", !_main.Sim.World.Creative.Enabled && !hud.Buttons["creative"].IsVisibleInTree()
            && StateJson(_main.Sim) == savedJson);
        await Shot("33_final");
        await CheckYearBook();
    }

    /// <summary>
    /// Stage R7 in the creative panel: a fixed season and the snow button change what the land
    /// shows (plants' table, ground, roofs, roads, fields, clothes), never the simulation's game.
    /// </summary>
    private async Task CheckSeasonLooks(GameWorld world)
    {
        var view = _main.WorldView;
        var visuals = _main.Visuals;
        var summerYear = view.Flora.Year;
        var summerTable = view.Flora.PhenologyTable.ToArray();
        var summerGround = view.Terrain.Ground;
        var oak = visuals.Flora.Find("oak")!.Index;
        var buckets = visuals.Seasons.Buckets;
        double OakLeaf() => view.Flora.PhenologyTable[oak * buckets * 4] / 255.0;
        var summerLeaf = OakLeaf();
        // Summer (1) → autumn → winter.
        await ClickButton("cr:season");
        await ClickButton("cr:season");
        await Step();
        await Frames(3);
        Check("creative: winter chosen", world.Climate.Season == 3 && world.Season.Id == "winter", world.Season.Id);
        Check("creative winter: the plants' year moved", YearGap(view.Flora.Year, summerYear) > 0.3
            && !view.Flora.PhenologyTable.SequenceEqual(summerTable), $"{summerYear:0.000} -> {view.Flora.Year:0.000}");
        Check("creative winter: oaks are bare", summerLeaf > 0.9 && OakLeaf() < 0.1, $"{summerLeaf:0.00} -> {OakLeaf():0.00}");
        Check("creative winter: the ground changed", view.Terrain.Ground != summerGround && view.Terrain.Ground.Turn > summerGround.Turn,
            $"{summerGround} -> {view.Terrain.Ground}");
        Check("creative winter: leafless trees cast thin shadows", view.Terrain.LeafyShadow < 0.5, $"{view.Terrain.LeafyShadow:0.00}");

        // The snow button: 0 → 0.35 → 0.7 (held, since snow can lie in winter).
        await ClickButton("cr:snow");
        await ClickButton("cr:snow");
        await ClickButton("cr:snow");
        await Step();
        await Frames(3);
        var snow = view.Season.Snow;
        Check("creative: snow cover chosen", world.Creative.Snow is { } cs && Math.Abs(cs - 0.7) < 1e-9 && Math.Abs(world.Climate.Snow - 0.7) < 1e-9,
            $"{world.Creative.Snow} / {world.Climate.Snow}");
        Check("snow lies on the land, roofs and roads", snow > 0.6 && BuildingView.Snow > 0.6 && view.Roads.Snow > 0.6,
            $"land {snow:0.00}, roofs {BuildingView.Snow:0.00}, roads {view.Roads.Snow:0.00}");
        Check("snow lies on the small map", _main.Hud.Map.Minimap.Ground.Snow == view.Terrain.Snow && view.Terrain.Snow > 0.3, $"{_main.Hud.Map.Minimap.Ground.Snow:0.00}");
        await Shot("33d_winter_map");
        var fields = world.Buildings.Where(b => world.Defs.Building(b.DefId).Field).Select(b => view.GetBuildingView(b.Id)).Where(v => v is not null).ToList();
        Check("snow lies on the fields", fields.Count == 0 || fields.All(v => v!.FieldSnow > 0.6), $"{fields.Count} fields");
        var winterDressed = world.Settlers.Count(x => view.GetSettlerView(x.Id)?.Winter == true);
        Check("some people put on winter clothes", winterDressed > 0 && winterDressed < world.SettlerCount + 1
            && world.Settlers.Where(x => x.Soldier is not null).All(x => view.GetSettlerView(x.Id)?.Winter != true),
            $"{winterDressed} of {world.SettlerCount}");
        await Shot("32a_creative_winter");
    }

    /// <summary>
    /// Stage R8: the creative time of day, the night light (darker but readable, marks not darkened),
    /// windows lit only where the simulation says someone is in or the hearth burns, smoke over
    /// burning hearths, pools of light, stars; on pause the light stands still.
    /// </summary>
    private async Task CheckDayAndNight(GameWorld world)
    {
        var view = _main.WorldView;
        var atmosphere = view.Atmosphere;
        var hud = _main.Hud;
        if (!hud.CreativePanel.Visible) await ClickButton("creative");
        async Task Phase(Settlement.Core.Defs.DayPhase? phase)
        {
            for (var i = 0; i < 6 && world.Creative.TimeOfDay != phase; i++)
            {
                await ClickButton("cr:time");
                await Step();
            }
            await Frames(3);
        }
        await Phase(Settlement.Core.Defs.DayPhase.Day);
        var day = atmosphere.Light;
        var dayPanels = hud.PanelLight;
        Check("creative: day chosen", world.Creative.TimeOfDay == Settlement.Core.Defs.DayPhase.Day && view.SunHeight > 0.9
            && day.Glow < 0.01 && !view.LightPools.Active && !atmosphere.StarsVisible, $"sun {view.SunHeight:0.00}, glow {day.Glow:0.00}");
        await Frames(15);
        int Hour() => int.Parse(hud.TimeLabel.Text[^5..^3]);
        Check("the clock tells the day by day", Hour() is >= 10 and <= 14, hud.TimeLabel.Text);
        Check("creative panel shows the time of day", _main.Hud.CreativeBody.Text.Contains("Час доби: день"), _main.Hud.CreativeBody.Text);

        // Homes for the founders (built at once in the creative game); the village then lives until
        // some hearth burns (winter: firewood is burnt at home for warmth).
        for (var k = 0; k < 2; k++)
            if (FindFreeSpot(world, "house", _s + new Vec2(-14 + 28 * k, 14)) is { } spot)
            {
                _main.Camera.CenterOn(Units.ToScreen(spot));
                await Frames(2);
                await ClickButton("build:house");
                await ClickWorld(spot);
                await Step();
                await CancelTool();
            }
        var perDay = (int)(world.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond);
        bool AnyHearth() => world.Buildings.Any(b => world.HearthBurns(b.Id, _main.Sim.Clock.CurrentTick));
        for (var i = 0; i < 2 * perDay && !AnyHearth(); i += 50) await Step(50);
        await Phase(Settlement.Core.Defs.DayPhase.Night);
        var night = atmosphere.Light;
        Check("creative: night chosen", world.Creative.TimeOfDay == Settlement.Core.Defs.DayPhase.Night && view.SunHeight < -0.9);
        Check("the night is darker but readable", night.Ambient.Luma < day.Ambient.Luma - 0.3 && night.Ambient.Luma > 0.35
            && night.Ambient.B > night.Ambient.R && atmosphere.Color.IsEqualApprox(Units.ToColor(night.Ambient)),
            $"day {day.Ambient.ToHex()}, night {night.Ambient.ToHex()}");
        await Frames(2);
        Check("the clock tells the night by night", Hour() is >= 21 or <= 3, hud.TimeLabel.Text);
        Check("the panels darken a little by night", hud.PanelLight < 0.99f * dayPanels && hud.PanelLight > 0.6f, $"{dayPanels:0.00} -> {hud.PanelLight:0.00}");
        Check("stars and lights are out by night", night.Glow > 0.9 && atmosphere.StarsVisible && view.LightPools.Active, $"glow {night.Glow:0.00}");
        // Marks are never darkened: everything drawn over the world is unshaded, the HUD is on its own layer.
        var marked = view.Objects.FindChildren("Marks", "", true, false).OfType<Marks>().ToList();
        Check("marks are not darkened by the night", marked.Count > 0 && marked.All(m => m.Material == Marks.Unlit)
            && view.GroundOverlay.GetChildren().OfType<CanvasItem>().All(c => c.Material == Marks.Unlit)
            && (_main.Hud is CanvasLayer || _main.Hud.GetParent() is CanvasLayer), $"{marked.Count} marks");

        // Lit windows and smoke follow the simulation.
        var tick = _main.Sim.Clock.CurrentTick;
        var lit = 0;
        var wrong = new List<string>();
        foreach (var b in world.Buildings)
        {
            if (view.GetBuildingView(b.Id) is not { } bv || world.GetState(b.Id) is not { } st) continue;
            var hearth = st.Site is null && world.HearthBurns(b.Id, tick);
            var someoneIn = view.PeopleInside(b.Id).Count > 0;
            if (bv.Lit) lit++;
            if (bv.Lit && (st.Site is not null || st.Fire > 0 || !(hearth || someoneIn))) wrong.Add($"{b.DefId} lit");
            if (hearth && st.Fire <= 0 && !bv.Lit) wrong.Add($"{b.DefId} with a hearth dark");
        }
        var hearths = world.Buildings.Count(b => world.HearthBurns(b.Id, tick));
        var homes = world.Buildings.Count(b => world.GetState(b.Id)?.Residents.Count > 0);
        Check("windows lit only where someone is in or the hearth burns", wrong.Count == 0 && lit > 0,
            $"{lit} lit, {hearths} hearths, {homes} homes lived in, firewood {world.StockTotal("firewood")}; {string.Join(", ", wrong)}");
        Check("smoke over burning hearths", hearths == 0 ? view.Smoke.Count == 0 : view.Smoke.Count > 0, $"{hearths} hearths, {view.Smoke.Count} columns");
        Check("pools of light by lit buildings", view.LightPools.Count >= lit, $"{view.LightPools.Count} pools, {lit} lit");
        var torches = world.Settlers.Count(s => view.GetSettlerView(s.Id)?.Torch == true);
        Check("only people walking outdoors carry torches", world.Settlers.All(s => view.GetSettlerView(s.Id) is not { Torch: true } sv
            || sv.Visible && s.Position.DistanceTo(s.PreviousPosition) > 1e-6), $"{torches} torches");
        await Shot("32c_creative_night");

        // Stage R11c: beds follow the number of people living in a house.
        var home = world.Buildings.FirstOrDefault(b => b.DefId == "house" && world.GetState(b.Id)?.Residents.Count > 0);
        if (home is null) Fail("a house has a bed for everyone living there", "nobody lives in a house");
        else
        {
            var residents = world.GetState(home.Id)!.Residents.Count;
            var house = view.GetBuildingView(home.Id)!;
            view.SetSelected(home.Id);
            Check("a house has a bed for everyone living there", await WaitFor(() => house.Open >= 1, 5)
                && house.Furniture.Count(f => f.Item.Id == "bed") == residents, $"{string.Join(", ", house.Furniture.Select(f => f.Item.Id))}; {residents} residents");
            await Shot("32d_house_inside");
            // Stage R11d: by night they sleep in their beds, and the fire is that of the simulation.
            var stood = _main.Sim.Clock.IsPaused;
            _main.Sim.Clock.Resume();
            // Stage R12f: they walk to their beds from the door first.
            var asleep = await WaitFor(() => house.Figures.Any(f => f.Place.Use == RoomUseKind.Sleep) && !house.Arrivals.Any(), 60);
            if (stood) _main.Sim.Clock.Pause();
            await Frames(2);
            var resting = house.Figures.Where(f => f.Guest is { Task: RoomTask.Rest, Asleep: true }).ToList();
            Check("people resting at home by night lie in beds of their own", asleep && resting.All(f => f.Place.Use == RoomUseKind.Sleep)
                && resting.Select(f => f.Place).Distinct().Count() == resting.Count, $"{resting.Count} resting, {string.Join(", ", house.Figures.Select(f => f.Place.Use))}");
            Check("the fire burns in the hearth while the simulation burns firewood", house.Burning == world.HearthBurns(home.Id, _main.Sim.Clock.CurrentTick)
                && house.FirePoint is not null == house.Burning, $"burning {house.Burning}");
            await Shot("32e_house_asleep");
            await CheckWarming(world, home.Id, house);
            view.SetSelected(null);
        }
        // The storehouse shows every kind of goods it holds.
        if (world.Buildings.FirstOrDefault(b => world.GetState(b.Id) is { Site: null, Storage.Total: > 0 }) is not { } store) Fail("shelves show the real stock", "no storehouse with goods");
        else
        {
            var shelves = view.GetBuildingView(store.Id)!;
            _main.Camera.CenterOn(Units.ToScreen(store.Position));
            view.SetSelected(store.Id);
            await WaitFor(() => shelves.Open >= 1, 5);
            await Frames(3);
            var kinds = world.GetState(store.Id)!.Storage!.Contents.Select(c => c.Key).Where(r => view.Visuals.Interiors.Goods(r) is not null).Order(StringComparer.Ordinal).ToList();
            var shown = shelves.Goods.Select(g => g.Look.Item.Id).Distinct().Order(StringComparer.Ordinal).ToList();
            Check("shelves show the real stock", kinds.SequenceEqual(shown), $"stored {string.Join(", ", kinds)}; shown {string.Join(", ", shown)}");
            // Stage R11e: nobody lit the storehouse, yet what is in it can be made out.
            await Shot("32f_storehouse_inside");
            var box = GetViewport().GetCanvasTransform() * shelves.RoomRect;
            var image = GetViewport().GetTexture().GetImage();
            var (sum, count) = (0.0, 0);
            for (var y = (int)(box.Position.Y + box.Size.Y * 0.4f); y < box.Position.Y + box.Size.Y * 0.6f; y++)
                for (var x = (int)(box.Position.X + box.Size.X * 0.35f); x < box.Position.X + box.Size.X * 0.65f; x++, count++)
                    if (x >= 0 && y >= 0 && x < image.GetWidth() && y < image.GetHeight()) sum += image.GetPixel(x, y).Luminance;
            Check("an unlit room can be made out by night", !shelves.Lit && sum / Math.Max(1, count) is > 0.17 and < 0.5, $"lit {shelves.Lit}, brightness {sum / Math.Max(1, count):0.00}");
            await CheckCarrying(world, store.Id, shelves);
            view.SetSelected(null);
        }
        // Stage R11e: the arrows in the panel go through the buildings of one kind.
        var houses = world.Buildings.Where(b => b.DefId == "house" && world.IsComplete(b.Id)).OrderBy(b => b.Id.Value).ToList();
        if (houses.Count < 2) Fail("arrows show the rooms of one kind in turn", $"{houses.Count} houses");
        else
        {
            _main.Camera.CenterOn(Units.ToScreen(houses[0].Position));
            await Frames(2);
            await ClickWorld(houses[0].Position);
            await Frames(15);
            await ClickButton("room:next");
            await Frames(15);
            var second = _main.Tools.Selected;
            var seen = GetViewport().GetVisibleRect().HasPoint(_main.Tools.WorldToScreen(houses[1].Position));
            Check("arrows show the rooms of one kind in turn", second == houses[1].Id && seen && await WaitFor(() => view.GetBuildingView(houses[1].Id)!.Open >= 1, 5),
                $"selected {second?.Value}, in view {seen}");
            await Shot("32g_next_house");
            await ClickButton("room:prev");
            await ClickButton("room:prev");
            Check("the arrows go round", _main.Tools.Selected == houses[^1].Id && _main.Tools.RoomsLikeSelected().Count == houses.Count, $"selected {_main.Tools.Selected?.Value}");
            await CancelTool();
        }

        // Far away (simplified people) the small pools at doors and the torches are a few pixels: not drawn.
        var cam = _main.Camera;
        var zoomBefore = cam.Zoom;
        var centre = GetViewport().GetVisibleRect().Size / 2;
        for (var i = 0; i < 30 && cam.Zoom.X >= WorldView.SimplifiedZoom; i++) await Wheel(centre, MouseButton.WheelDown);
        await Frames(3);
        var fires = world.Buildings.Count(b => world.GetState(b.Id)?.Fire > 0);
        Check("far away no small pools or torches", cam.Zoom.X < WorldView.SimplifiedZoom && view.LightPools.Count <= fires
            && world.Settlers.All(s => view.GetSettlerView(s.Id)?.Torch != true) && view.Smoke.Count > 0 == hearths > 0,
            $"zoom {cam.Zoom.X:0.00}, {view.LightPools.Count} pools, {fires} fires");
        for (var i = 0; i < 30 && cam.Zoom.X < zoomBefore.X - 0.01f; i++) await Wheel(centre, MouseButton.WheelUp);
        await Frames(2);

        // The clock again: on pause the light stands still.
        await Phase(null);
        var wasPaused = _main.Sim.Clock.IsPaused;
        if (!wasPaused) await TapKey(Key.Space);
        await Frames(2);
        var paused = (view.DayPosition, atmosphere.Light.Ambient);
        await Frames(20);
        Check("on pause the time of day stands still", _main.Sim.Clock.IsPaused && view.DayPosition == paused.DayPosition
            && atmosphere.Light.Ambient == paused.Ambient, $"{paused.DayPosition:0.0000} -> {view.DayPosition:0.0000}");
        if (!wasPaused) await TapKey(Key.Space);
        await Frames(2);
        if (hud.CreativePanel.Visible) await ClickButton("creative");
    }

    /// <summary>
    /// Stage R10d: the weather chosen with the button comes in on the screen as the simulation says:
    /// rain and snow fall, the light dims, lightning flashes, all of it stops on pause; clear again after.
    /// </summary>
    private async Task CheckWeatherLooks(GameWorld world)
    {
        var view = _main.WorldView;
        var weather = view.Weather;
        var settle = (int)(world.Defs.Climate.Fronts.CreativeTransitionSeconds * _main.Sim.Clock.TicksPerSecond) + 2;
        async Task Choose(string? id)
        {
            for (var i = 0; i <= world.Defs.Weather.Count + 1 && (world.Creative.Weather is { } now ? world.Defs.Weather[now].Id : null) != id; i++)
            {
                await ClickButton("cr:weather");
                await Step();
            }
            await Step(settle);
            await Frames(3);
        }
        async Task Season(int? season)
        {
            for (var i = 0; i <= world.Defs.Seasons.Count + 1 && world.Creative.Season != season; i++)
            {
                await ClickButton("cr:season");
                await Step();
            }
        }
        var seasonBefore = world.Creative.Season;
        var snowBefore = world.Creative.Snow;
        var pausedBefore = _main.Sim.Clock.IsPaused;
        async Task Time(Settlement.Core.Defs.DayPhase? phase)
        {
            for (var i = 0; i < 6 && world.Creative.TimeOfDay != phase; i++)
            {
                await ClickButton("cr:time");
                await Step();
            }
            await Frames(3);
        }
        var timeBefore = world.Creative.TimeOfDay;
        await Time(Settlement.Core.Defs.DayPhase.Day);
        await Choose("clear");
        var clear = view.Atmosphere.Light;
        Check("clear weather: nothing falls", !weather.Rain.Visible && !weather.Snow.Visible && weather.Scene.Lightning == 0);
        Check("clear by day: shadows of clouds over the land, no fog", weather.HighAir.Visible && !weather.LowAir.Visible && weather.Scene.Patches > 0 && weather.Scene.Fog == 0,
            $"{weather.Scene}, shadow {view.Atmosphere.Light.Shadow:0.00}, high {weather.HighAir.Visible}, low {weather.LowAir.Visible}");
        await Time(Settlement.Core.Defs.DayPhase.Night);
        Check("no shadows of clouds by night", !weather.HighAir.Visible);
        await Time(Settlement.Core.Defs.DayPhase.Day);
        // Dry the ground first, so the rain's effect is seen from the start.
        await Step((int)(world.Climate.Wet * 1000));
        await Frames(3);
        Check("in clear weather the ground dries", world.Climate.Wet < 0.05 && weather.Wetness.Puddles == 0, $"wet {world.Climate.Wet:0.00}");
        await Choose("rain");
        var rain = view.Atmosphere.Light;
        Check("rain falls on the screen and dims the light", weather.Rain.Visible && !weather.Snow.Visible && weather.Rain.Amount > 0.2
            && rain.Ambient.Luma < clear.Ambient.Luma - 0.03 && rain.Shadow < clear.Shadow, $"amount {weather.Rain.Amount:0.00}, {clear.Ambient.ToHex()} -> {rain.Ambient.ToHex()}");
        await Step(400);
        await Frames(3);
        Check("rain soaks the ground and fills puddles", world.Climate.Wet > 0.5 && weather.Wetness is { Damp: 1, Puddles: > 0 }, $"wet {world.Climate.Wet:0.00}, {weather.Wetness}");
        await Shot("32e_rain");
        if (_main.Sim.Clock.IsPaused) await TapKey(Key.Space);
        await Frames(3);
        var shift = weather.Rain.Shift;
        await Frames(3);
        Check("the rain moves while the game runs", weather.Rain.Shift != shift);
        await Season(world.Defs.Seasons.ToList().FindIndex(x => x.Id == "summer")); // no thunderstorms in winter
        await Choose("thunder");
        var strikes = weather.Strikes;
        // In a weak storm (the strength is drawn) the longest gap is about 50 s of play, more in real time on a loaded machine.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.Elapsed.TotalSeconds < 150 && weather.Strikes == strikes) await Frames(1);
        await Frames(1);
        Check("lightning flashes in a thunderstorm", weather.Strikes > strikes && weather.Flash > 0, $"{weather.Strikes - strikes} strikes, flash {weather.Flash:0.00}");
        await Shot("32f_thunder");
        await TapKey(Key.Space);
        await Frames(3);
        shift = weather.Rain.Shift;
        await Frames(5);
        Check("on pause the rain hangs and no flash stays", _main.Sim.Clock.IsPaused && weather.Rain.Shift == shift && weather.Flash == 0, $"flash {weather.Flash:0.00}");
        await Season(seasonBefore);
        await Choose("snow");
        Check("snow falls, no rain", weather.Snow.Visible && !weather.Rain.Visible, $"{weather.Snow.Amount:0.00}");
        await Choose("fog");
        Check("fog lies on the ground and over everything", weather.LowAir.Visible && weather.HighAir.Visible && weather.Scene.Fog > 0.3, $"fog {weather.Scene.Fog:0.00}");
        await Shot("32g_fog");
        await Choose("clear");
        Check("the fog lifts", !weather.LowAir.Visible);
        Check("clear again: the light is back", !weather.Rain.Visible && !weather.Snow.Visible
            && weather.Light == Settlement.Presentation.Light.WeatherLight.Clear && world.Creative.Season == seasonBefore && world.Creative.Snow == snowBefore,
            $"{weather.Light}");
        await Time(timeBefore);
        if (_main.Sim.Clock.IsPaused != pausedBefore) await TapKey(Key.Space);
        await Frames(2);
    }

    /// <summary>
    /// Stage R12c, with a workshop selected: sections fold, a pinned panel stays beside the next
    /// selection, a click on a resource tells who makes it and leads there.
    /// </summary>
    private async Task CheckPanels(GameWorld world, BuildingId shed)
    {
        var hud = _main.Hud;
        var low = hud.InfoWordsHeight; // the panel itself may have all its height already
        await ClickButton("fold:about");
        await Frames(3);
        var high = hud.InfoWordsHeight;
        Check("a section unfolds", high > low + 20, $"{low:0} -> {high:0}");
        await ClickButton("fold:about");
        await Frames(3);
        Check("and folds again", Math.Abs(hud.InfoWordsHeight - low) < 1, $"{hud.InfoWordsHeight:0}");

        await ClickButton("pin");
        var store = world.Storages().First().Building;
        await SelectBuilding(world, store);
        await Frames(15);
        Check("a pinned building stays beside the selected one", hud.Pinned.Visible && hud.Pinned.Building == shed && hud.InfoPanel.Visible && _main.Tools.Selected == store.Id
            && hud.Pinned.Info!.Title == world.Defs.Building("woodshed").Name && hud.InfoTitle.Text == world.Defs.Building(store.DefId).Name);
        // With the feed full too, the pinned panel ends above it (it overlapped on a small screen).
        for (var i = 0; i < Settlement.Presentation.Interface.InterfaceLook.Default.FeedLines; i++) hud.Feed.Feed.Add($"test{i}", $"Довга перевірна звістка номер {i + 1}, яка не влазить в один рядок стрічки повідомлень");
        await Frames(5);
        await Shot("12b_pinned");
        await ClickButton("pin:show");
        await Frames(15);
        Check("the pinned building is selected from its panel", _main.Tools.Selected == shed);
        await ClickButton("pin:close");
        await Frames(15);
        Check("and is unpinned", !hud.Pinned.Visible && hud.Pinned.Building is null);

        await ClickButton("info:close");
        await Frames(3);
        Check("the selection closes by its button", !hud.InfoPanel.Visible && _main.Tools.Selected is null);
        await ClickButton("res:firewood");
        await Frames(15);
        Check("a click on a resource tells where it comes from and goes", hud.ResourcePanel.Visible && hud.ResourcePanel.Resource == "firewood"
            && hud.ResourcePanel.Text.Contains("вогнища") && hud.Buttons["res_make:0"].IsVisibleInTree() && hud.Buttons["res_store:0"].IsVisibleInTree(), hud.ResourcePanel.Text);
        await ClickButton("res_make:0");
        await Frames(15);
        Check("its maker is shown on the map", _main.Tools.Selected == shed && hud.InfoPanel.Visible && hud.ResourcePanel.Visible);
        await Shot("12c_resource");
        await ClickButton("res:wood");
        Check("another resource takes its place", hud.ResourcePanel.Visible && hud.ResourcePanel.Resource == "wood");
        await ClickButton("res:wood");
        await Frames(2);
        Check("a second click closes it", !hud.ResourcePanel.Visible);
    }

    /// <summary>Stage R12f: somebody comes in by the door, works in the storehouse and fetches a thing that is really on its shelves.</summary>
    private async Task CheckCarrying(GameWorld world, BuildingId id, BuildingView room)
    {
        var view = _main.WorldView;
        var clock = _main.Sim.Clock;
        var paused = clock.IsPaused;
        var who = world.Settlers.First();
        var person = view.GetSettlerView(who.Id)!.Person;
        var look = PeopleSprites.Look;
        var guest = new RoomGuest(who.Id.Value, Settlement.Presentation.People.RoomTask.Work, 0, false, 1.74, person.Tint(TintKey.Skin), person.Tint(TintKey.Hair));
        var actions = new Dictionary<long, PersonAction> { [who.Id.Value] = new(look.AnimationIndex("idle"), null, null, true) { Room = Settlement.Presentation.People.RoomTask.Work } };
        await WaitFor(() => room.Figures.Count == 0, 10);
        view.RoomOverride = b => b == id ? ([guest], actions, RoomStock.Read(world, id)) : null;
        await Frames(2);
        var arrival = room.Arrivals.FirstOrDefault();
        var door = arrival?.From;
        Check("a newcomer walks from the door", arrival is not null && door!.Y > 1 && Math.Abs(door.X) < 0.1, $"{room.Figures.Count} in the room, from {door?.X:0.0}, {door?.Y:0.0}");
        clock.Resume();
        RoomPersonView? Carrier() => room.People.GetValueOrDefault(who.Id.Value) is { Load: not null, Walked: > 0 } p ? p : null;
        var carried = await WaitFor(() => Carrier() is not null, 60);
        clock.Pause();
        await Frames(2);
        if (Carrier() is { } carrier)
        {
            var stored = world.GetState(id)!.Storage!.Amount(carrier.Load!);
            Check("a thing from the shelf is carried, and only one that is there", carried && stored > 0 && carrier.Action.Cargo is not null
                && carrier.Action.Anim == look.AnimationIndex("carry"), $"{carrier.Load}: {stored} stored");
            await Shot("32g_carrying");
        }
        else Fail("a thing from the shelf is carried, and only one that is there", "nobody carried anything");
        // Out by the door: in the room until they are through it, not outdoors at the same time.
        view.RoomOverride = b => b == id ? ([], actions, RoomStock.Read(world, id)) : null;
        await Frames(2);
        var start = room.People.GetValueOrDefault(who.Id.Value)?.Place;
        Check("whoever leaves walks to the door", room.Leaving.Contains(who.Id.Value) && start is not null && room.Figures.Count == 0, $"{room.Leaving.Count} leaving");
        await Frames(2);
        Check("they are not outdoors yet", view.GetSettlerView(who.Id) is { Visible: false });
        clock.Resume();
        var through = await WaitFor(() => room.Leaving.Count == 0 && view.GetSettlerView(who.Id) is { Presence: > 0 } or { Door.Building: not null }, 20);
        clock.Pause();
        await Frames(2);
        Check("they are gone from the room when through the door", through && !room.People.ContainsKey(who.Id.Value), $"{room.People.Count} in the room");
        view.RoomOverride = null;
        if (!paused) clock.Resume();
        await Frames(2);
    }

    /// <summary>In winter whoever comes in stops at the burning hearth before going to their place.</summary>
    private async Task CheckWarming(GameWorld world, BuildingId id, BuildingView room)
    {
        var view = _main.WorldView;
        var paused = _main.Sim.Clock.IsPaused;
        var who = world.Settlers.First();
        var guest = new RoomGuest(who.Id.Value, Settlement.Presentation.People.RoomTask.Sit, -1, false, 1.74, default, default);
        var actions = new Dictionary<long, PersonAction> { [who.Id.Value] = new(PeopleSprites.Look.AnimationIndex("idle"), null, null, true) { Room = Settlement.Presentation.People.RoomTask.Sit } };
        view.RoomOverride = b => b == id ? ([], actions, RoomStock.Read(world, id)) : null;
        view.ForcedLit.Add(id);
        _main.Sim.Clock.Resume();
        await WaitFor(() => room.Leaving.Count == 0 && room.Figures.Count == 0, 20);
        view.RoomOverride = b => b == id ? ([guest], actions, RoomStock.Read(world, id)) : null;
        await Frames(2);
        var way = room.Arrivals.FirstOrDefault();
        var fire = way is { To.Piece: >= 0 } ? room.Furniture[way.To.Piece].Item : null;
        var stands = await WaitFor(() => room.People.GetValueOrDefault(who.Id.Value) is { Walked: null } p && p.Place.Use == RoomUseKind.Visit, 20);
        await Shot("32e2_warming");
        Check("in winter a newcomer warms at the fire first", view.Season.Cold >= 0.5 && fire?.Flame is not null && stands, $"cold {view.Season.Cold:0.0}, to {fire?.Id}, stands {stands}");
        var seated = await WaitFor(() => !room.Arrivals.Any(), 30);
        Check("and then goes to their place", seated && room.Figures.Count == 1, $"{room.Arrivals.Count()} on the way");
        view.RoomOverride = null;
        view.ForcedLit.Remove(id);
        if (paused) _main.Sim.Clock.Pause();
        await Frames(2);
    }

    /// <summary>The chronicle: opened from the history, and by itself when a year ends.</summary>
    private async Task CheckYearBook()
    {
        var (sim, hud) = (_main.Sim, _main.Hud);
        var w = sim.World;
        sim.Clock.Pause();
        await CancelTool();
        await CancelTool();
        await ClickButton("log");
        await Frames(3);
        await ClickButton("log:years");
        await Frames(15);
        var book = hud.YearPanel;
        Check("the chronicle opens from the history at the present year", book.Visible && !hud.LogPanel.Visible && book.Year == YearBook.YearOf(w.Defs, w.Day)
            && book.Text.Contains("Збудовано") && book.Shown.Count > 0, book.Text);
        await ClickButton("log");
        await ClickButton("log");
        await Frames(3);
        Check("nothing stands open on the left", !book.Visible && !hud.LogPanel.Visible);
        // To the last moment of the year; the day changes by itself.
        var year = YearBook.YearOf(w.Defs, w.Day);
        sim.Clock.RestoreTick((long)(year * (double)w.Defs.Calendar.DaysPerYear * w.Defs.Calendar.SecondsPerDay / sim.Clock.TickDuration) - 1);
        await Step(3);
        await Frames(20);
        Check("the page of the year opens when it is over", book.Visible && book.Year == year && hud.FeedText.Contains($"Минув рік {year}, «{book.NameOf(year)}»")
            && book.PageTitle == $"Рік {year}: {book.NameOf(year)}" && book.NameOf(year).StartsWith("Рік "), $"{book.PageTitle}; year {book.Year}, day {w.Day}; {hud.FeedText}");
        await Shot("34_chronicle");
        await ClickButton("year:newer");
        await Frames(3);
        Check("the pages turn", book.Year == year + 1 && hud.Buttons["year:newer"].Disabled && !hud.Buttons["year:older"].Disabled, $"{book.Year}");
    }

    /// <summary>Stage R12e: no button or line of any tab runs off the screen at the present interface scale.</summary>
    private async Task CheckSettingsFit()
    {
        var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Grow(0.5f);
        foreach (var tab in new[] { "game", "graphics", "sound", "interface", "controls" })
        {
            await ClickButton("tab:" + tab);
            await Frames(3);
            var outside = _main.Menus.Settings.FindChildren("*", "Control", true, false).OfType<Control>()
                .Where(c => c.IsVisibleInTree() && !screen.Encloses(c.GetGlobalRect())).Select(c => c.Name.ToString()).ToList();
            Check($"settings tab '{tab}' fits at {_main.Settings.UiScale * 100:0}%", _main.Menus.Settings.Page == tab && outside.Count == 0, string.Join(", ", outside));
            if (_main.Settings.UiScale > 1.4f) await Shot("31a_settings_" + tab);
        }
    }

    /// <summary>Stage R12e: lower quality draws less and the best one brings everything back.</summary>
    private async Task CheckQuality()
    {
        var view = _main.WorldView;
        var full = view.Flora.GroundCount;
        var standing = view.Flora.StandingCount;
        await ClickButton("set:quality");
        await Frames(2);
        var medium = view.Flora.GroundCount;
        Check("medium quality: less grass, the same trees", view.Quality.Id == "medium" && medium < full * 0.7 && medium > 0 && view.Flora.StandingCount == standing
            && view.Flora.ShadowsEnabled, $"{full} -> {medium}");
        await ClickButton("set:quality");
        await Frames(2);
        Check("low quality: little grass, no plant shadows or silhouettes", view.Quality.Id == "low" && view.Flora.GroundCount < medium && !view.Flora.ShadowsEnabled
            && !view.XRay.Visible && view.Flora.StandingCount == standing && _main.Menus.Settings.Text.Contains("Якість графіки: низька"), $"{view.Flora.GroundCount}");
        _main.Menus.Show(GameMenus.Screen.None);
        await Frames(3);
        await Shot("31b_low_quality");
        _main.Menus.Show(GameMenus.Screen.Settings);
        await ClickButton("set:quality");
        await Frames(2);
        Check("high quality: as before", view.Quality.Id == "high" && view.Flora.GroundCount == full && view.Flora.ShadowsEnabled, $"{view.Flora.GroundCount} of {full}");
    }

    /// <summary>Stage R12e: the player gives an action another key.</summary>
    private async Task CheckKeys()
    {
        var settings = _main.Menus.Settings;
        await ClickButton("key:tool_road");
        Check("a click on a key waits for another", settings.WaitsForKey && settings.Note.Contains("натисніть"), settings.Note);
        await TapKey(Key.Left);
        Check("an arrow cannot be taken", settings.WaitsForKey && settings.Note.Contains("не можна"), settings.Note);
        await TapKey(Key.X);
        Check("two actions change their keys", !settings.WaitsForKey && _main.Menus.Buttons["key:tool_road"].Text == "X" && _main.Menus.Buttons["key:tool_demolish"].Text == "R"
            && _main.Settings.Keys.Count == 2, settings.Note);
        await ClickButton("key:toggle_pause");
        await TapKey(Key.Escape);
        Check("Esc leaves the key as it is", !settings.WaitsForKey && _main.Menus.Buttons["key:toggle_pause"].Text == "Пробіл" && _main.Menus.Current == GameMenus.Screen.Settings);
        await ClickButton("set:back");
        await ClickButton("game:resume");
        await TapKey(Key.X);
        Check("the new key works", _main.Tools.Mode == ToolMode.Road, $"{_main.Tools.Mode}");
        await CancelTool();
        await TapKey(Key.F10);
        await ClickButton("game:settings");
        await ClickButton("keys:reset");
        Check("all keys as at first", _main.Settings.Keys.Count == 0 && _main.Menus.Buttons["key:tool_road"].Text == "R");
    }

    /// <summary>Stage R12e: the bare world, and views the player remembers.</summary>
    /// <summary>The camera walks by itself, tells what it looks at, and any key gives it back.</summary>
    private async Task CheckShow(GameWorld world)
    {
        var (hud, cam, show, speed) = (_main.Hud, _main.Camera, _main.ShowMode, _main.Sim.Clock.Speed);
        var (zoom, at) = (cam.Zoom, cam.Position);
        await TapKey(Key.C);
        await Frames(5);
        Check("the show hides the interface and leads the camera", show.On && !hud.Visible && cam.Led && show.Caption.Length > 0 && _main.Hint.Text == show.Caption, show.Caption);
        var moved = await WaitFor(() => show.Stops >= 2 && show.Stop!.Kind != Settlement.Presentation.Interface.ShowKind.Overview && cam.Position.DistanceTo(at) > 1, 40);
        Check("it goes on to the next place by itself", moved, $"{show.Stops} places, {show.Stop?.Kind}, {show.Caption}");
        await Frames(30);
        await Shot("12i_show");
        await TapKey(Key.Key2);
        await Frames(3);
        Check("any key ends the show and does nothing more", !show.On && hud.Visible && !cam.Led && _main.WorldView.ShownOpen is null && _main.Sim.Clock.Speed == speed && _main.Hint.Text == "");
        await TapKey(Key.F10);
        await ClickButton("game:show");
        await Frames(3);
        Check("the show starts from the menu", show.On && !_main.Menus.IsOpen);
        await TapKey(Key.Escape);
        await Frames(3);
        Check("Esc ends the show and opens no menu", !show.On && !_main.Menus.IsOpen && hud.Visible);
        cam.Zoom = zoom;
        cam.CenterOn(at);
        await Frames(2);
    }

    private async Task CheckHidingAndBookmarks(GameWorld world)
    {
        var hud = _main.Hud;
        var cam = _main.Camera;
        await TapKey(Key.H);
        await Frames(3);
        Check("a key hides the interface and the marks", !hud.Visible && (GetViewport().CanvasCullMask & Marks.Layer) == 0);
        await Shot("12g_hidden");
        await TapKey(Key.Escape);
        await Frames(2);
        Check("Esc brings it back and opens no menu", hud.Visible && (GetViewport().CanvasCullMask & Marks.Layer) != 0 && !_main.Menus.IsOpen);

        var (zoom, at, speed) = (cam.Zoom, cam.Position, _main.Sim.Clock.Speed);
        await TapKey(Key.Key2, shift: true);
        Check("a view that was not remembered says so", cam.Position == at && hud.StatusLabel.Text.Contains("ще немає"), hud.StatusLabel.Text);
        cam.Zoom = new Vector2(1.5f, 1.5f);
        cam.CenterOn(Bridge.Units.ToScreen(new Vec2(world.Map.WorldWidth * 0.4, world.Map.WorldHeight * 0.6)));
        var there = cam.Position;
        await TapKey(Key.Key2, ctrl: true);
        cam.Zoom = zoom;
        cam.CenterOn(at);
        await Shot("12h_bookmark");
        await TapKey(Key.Key2, shift: true);
        Check("a remembered view comes back and the speed stays", cam.Position.DistanceTo(there) < 1 && Math.Abs(cam.Zoom.X - 1.5f) < 1e-3 && _main.Sim.Clock.Speed == speed
            && _main.Settings.Bookmarks.Single().Seed == world.Seed, $"{cam.Position} for {there}");
        cam.Zoom = zoom;
        cam.CenterOn(at);
        await Frames(2);
    }

    private async Task ToggleFollow()
    {
        await TapKey(Key.F10); // Esc would first drop the selection
        await ClickButton("game:settings");
        await ClickButton("set:follow");
        await ClickButton("set:back");
        await ClickButton("game:resume");
        await Frames(3);
    }

    /// <summary>Stage R12d: the small map, the filters, marks seen from afar, idle hands.</summary>
    private async Task CheckMap(GameWorld world)
    {
        var hud = _main.Hud;
        var view = _main.WorldView;
        var cam = _main.Camera;
        var (zoomWas, at) = (cam.Zoom, cam.Position);
        var small = hud.Map.Minimap;
        Vector2 OnSmall(Vec2 p) => GetViewport().GetFinalTransform() * (small.GetGlobalRect().Position + Bridge.Units.ToGodot(small.Projection.ToMap(p)));
        Vec2 Middle() => _main.Tools.ScreenToWorld(GetViewport().GetVisibleRect().Size / 2);

        var goal = new Vec2(world.Map.WorldWidth * 0.6, world.Map.WorldHeight * 0.45);
        await ClickScreen(OnSmall(goal));
        await Frames(3);
        var metre = 1 / small.Projection.Scale;
        Check("a click on the small map moves the camera", Middle().DistanceTo(goal) < 3 * metre, $"{Middle()} for {goal}");
        Check("its frame stands around what the camera shows",
            small.Frame.GetCenter().DistanceTo(Bridge.Units.ToGodot(small.Projection.ToMap(Middle()))) < 1.5f && small.Frame.Size.X > 4, $"{small.Frame}");
        await ClickButton("map:toggle");
        await Frames(3);
        Check("the small map can be hidden", !small.IsVisibleInTree() && !_main.Settings.Minimap && hud.Buttons["filter:wear"].IsVisibleInTree());
        await ClickButton("map:toggle");
        await Frames(3);
        Check("and shown again", small.IsVisibleInTree() && _main.Settings.Minimap);

        cam.Zoom = Vector2.One;
        cam.CenterOn(Bridge.Units.ToScreen(world.Storages().First().Building.Position));
        foreach (var (key, filter) in new[] { ("filter:wear", MapFilter.Wear), ("filter:mood", MapFilter.Mood), ("filter:stock", MapFilter.Stock) })
        {
            await ClickButton(key);
            await Frames(3);
            var wrong = world.Buildings.Where(b => view.GetBuildingView(b.Id)!.FilterColour.HasValue != MapFilters.Of(world, b.Id, filter).HasValue).ToList();
            Check($"{key} colours the buildings it concerns", view.Filter == filter && wrong.Count == 0
                && (filter == MapFilter.Mood || world.Buildings.Any(b => view.FilterColour(b.Id) is not null)), // nobody may have a home yet
               
                $"{view.Filter}, wrong {wrong.Count}");
            await Shot("12d_" + key.Replace(':', '_'));
        }
        await ClickButton("filter:stock");
        await Frames(3);
        Check("a second click takes the colours off", view.Filter == MapFilter.None && world.Buildings.All(b => view.GetBuildingView(b.Id)!.FilterColour is null));

        // From afar: every warning is in some mark, and no two marks lie on each other.
        cam.Zoom = new Vector2(cam.MinZoom, cam.MinZoom);
        await Frames(4);
        var warned = world.Buildings.Count(b => world.GetState(b.Id) is { } st && (st.Site is not null ? st.Unreachable : !Bridge.Units.IsQuiet(st.Status)));
        var marks = view.FarMarks.Warnings;
        Check("from afar near warnings gather into one", view.Far && marks.Sum(m => m.Count) == warned && marks.Count <= warned
            && world.Buildings.All(b => view.GetBuildingView(b.Id)!.Warning == ""), $"{warned} warnings in {marks.Count} marks");
        Check("from afar the ways to the capitals are named", view.FarMarks.Names.Count == world.Diplomacy.Factions.Count
            && world.Diplomacy.Factions.All(f => view.FarMarks.Names.Any(n => n.Text.StartsWith(f.Capital.Name))));
        await Shot("12e_far");
        cam.Zoom = Vector2.One;
        await Frames(4);
        Check("near they are as before", !view.Far && view.FarMarks.Warnings.Count == 0 && view.FarMarks.Names.Count == 0);

        var idle = IdleWatch.People(world);
        if (idle.Count > 0)
        {
            await Frames(15);
            await ClickButton("idle:people");
            var first = _main.Tools.SelectedSettler;
            await Frames(3);
            Check("the button shows somebody without work", first is { } id && idle.Contains(id) && Middle().DistanceTo(world.GetSettler(id)!.Position) < 5, $"{first} of {idle.Count}");
            await ClickButton("idle:people");
            Check("and the next one with the next click", idle.Count == 1 || _main.Tools.SelectedSettler is { } next && next != first, $"{first} -> {_main.Tools.SelectedSettler}");
        }
        else Check("nobody idle, no button", !hud.Buttons["idle:people"].Visible);
        var standing = IdleWatch.Buildings(world);
        if (standing.Count > 0)
        {
            await Frames(15);
            await ClickButton("idle:buildings");
            Check("the button shows a workshop that stands", _main.Tools.Selected is { } b && standing.Contains(b), $"{_main.Tools.Selected}");
        }
        await Shot("12f_idle");
        _main.Tools.ClearSelected();
        cam.Zoom = zoomWas;
        cam.CenterOn(at);
        await Frames(3);
    }

    /// <summary>
    /// Stage R12c: a wrapped line that fits only beside no scroll bar. The bar used to widen the panel, the line
    /// got shorter, the bar went, the line broke again, until the engine ran out of memory within one frame.
    /// </summary>
    private async Task CheckScrolling()
    {
        // Built like the selection panel, about a settler who is given a spear and gives it back.
        var panel = new PanelContainer { Theme = _main.Hud.Art.Theme };
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        panel.GrowHorizontal = Control.GrowDirection.Begin;
        var outer = new VBoxContainer();
        panel.AddChild(outer);
        outer.AddChild(new Label { Text = "Богдан" });
        var scroll = new FitScroll();
        outer.AddChild(scroll);
        var view = new InfoView(new HudShell(_main.Hud.Art), SelectionPanel.TextWidth, named: false);
        scroll.Hold(view);
        var layer = new CanvasLayer(); // the HUD is hidden in the main menu, and hidden panels are not laid out
        AddChild(layer);
        layer.AddChild(panel);

        InfoSection life = new("life", "Побут", "Раса: Люди\nЖитло: Хата\nРобота: різнороб (будівництво)\nІнструменти: є (99%)", []);
        InfoSection spear = new("soldier", "Солдат", "Селянин зі списом (атака 7, захист 1, дальність 2 м)\nЗагін: Загін 2, наказ: охорона", []);
        IReadOnlyList<InfoBar> bars = [InfoBar.Level("Здоров'я", 0.9), InfoBar.Level("Настрій", 0.5)];
        PanelInfo without = new("Богдан", "Зараз: відпочиває", bars, [life]), with = new("Богдан", "Зараз: іде", bars, [spear, life]);

        var changes = 0;
        var worst = 0;
        view.MinimumSizeChanged += () =>
        {
            worst = Math.Max(worst, ++changes);
            if (changes == 2001) scroll.VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways; // let the game go on, the check fails
        };
        var bad = new List<string>();
        for (var width = 330; width < 460; width++)
        {
            view.CustomMinimumSize = new Vector2(width, 0);
            // Little room and the bar shows, then plenty; new words come together with the room or after it.
            foreach (var (info, room) in new[] { (without, 100f), (with, 600f), (without, 600f), (with, 600f), (with, 100f), (with, 600f), (with, 232f), (without, 600f) })
            {
                view.Show(info);
                scroll.Limit = room;
                changes = 0;
                await Frames(1);
                if (changes > 2000) bad.Add($"{width}/{room:0}");
            }
        }
        Check("a wrapped line settles beside the scroll bar", worst is > 0 and < 100, $"{worst} changes at widths {string.Join(", ", bad)}");
        layer.QueueFree();
    }

    /// <summary>Stage R12c: a stock that shrinks for days gets an arrow down. The creative game, left right after.</summary>
    private async Task CheckTrend(GameWorld world)
    {
        var hud = _main.Hud;
        var days = hud.Art.Look.TrendDays;
        var before = world.Stats.History.Count;
        _main.Sim.Clock.Pause();
        if (!hud.CreativePanel.Visible) await ClickButton("creative");
        for (var i = 0; i < world.Defs.Resources.Count && hud.CreativeResource != "stone"; i++) await ClickButton("cr:res_next");
        while (world.StockTotal("stone") < (days + 1) * 50)
        {
            var had = world.StockTotal("stone");
            await ClickButton("cr:res_add");
            await Step();
            if (world.StockTotal("stone") <= had) break;
        }
        for (var day = 0; day <= days; day++)
        {
            var closed = world.Stats.History.LastOrDefault()?.Day;
            await StepUntil(() => world.Stats.History.LastOrDefault()?.Day != closed, 20000);
            // The panel may shift under the mouse as its lines change: a click that missed is made again.
            var had = world.StockTotal("stone");
            for (var i = 0; i < 3 && world.StockTotal("stone") >= had; i++)
            {
                await ClickButton("cr:res_remove");
                await Step();
            }
        }
        await Frames(20);
        Check("an arrow shows a stock that shrinks for days", hud.Stock("stone").Trend == -1 && hud.Stock("stone").Hint.Contains("тане"),
            $"{hud.Stock("stone")}; stocks {string.Join(", ", world.Stats.History.TakeLast(days + 1).Select(d => d.Stock.GetValueOrDefault("stone")))}, {before} days before");
        await Shot("33a_trend");
        await ClickButton("res:stone");
        await Frames(15);
        var chart = hud.ResourcePanel.Chart;
        Check("the stock of the last days is drawn as bars", chart.IsVisibleInTree() && chart.Size.X > 100
            && chart.Days.SequenceEqual(world.Stats.History.Where(d => d.Stock.ContainsKey("stone")).Select(d => (d.Day, d.Stock["stone"]))), string.Join(", ", chart.Days));
        await MoveScreen(GetViewport().GetFinalTransform() * chart.GetGlobalRect().GetCenter());
        await Shot("33b_chart");
        await ClickButton("res:stone");
    }

    /// <summary>No big panel lies on another one or runs off the screen; looked at in every picture taken.</summary>
    private void CheckPanelRoom(string where)
    {
        if (!_main.Hud.Visible || _main.Menus.Current != GameMenus.Screen.None) return;
        var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Grow(0.5f);
        var panels = _main.Hud.OpenPanels.Select(p => (p.Name, Rect: p.GetGlobalRect())).ToList();
        foreach (var (name, rect) in panels)
            if (!screen.Encloses(rect)) Fail($"panels fit the screen in {where}", $"{name} {rect}");
        for (var i = 0; i < panels.Count; i++)
            for (var j = i + 1; j < panels.Count; j++)
                if (panels[i].Rect.Grow(-0.5f).Intersects(panels[j].Rect)) Fail($"panels do not overlap in {where}", $"{panels[i]} and {panels[j]}");
        _panelLooks++;
    }

    private int _panelLooks;

    /// <summary>
    /// Stage R12b: every building has a picture, a hint with its price and, under the mouse, a line
    /// about it; the "?" opens the keys; the panels do not lie on each other.
    /// </summary>
    private async Task CheckInterface(GameWorld world)
    {
        var hud = _main.Hud;
        var screen = GetViewport().GetVisibleRect().Size;
        foreach (var category in world.Defs.Categories.Where(c => world.Defs.Buildings.Any(b => b.Category == c.Id)))
        {
            await ClickButton("cat:" + category.Id);
            await Frames(2);
            var buttons = world.Defs.Buildings.Where(b => b.Category == category.Id).Select(b => (Def: b, Button: hud.Buttons["build:" + b.Id])).ToList();
            var bad = buttons.Where(x => x.Button.Icon is null || !x.Button.TooltipText.StartsWith(x.Def.Name) || x.Button.GetGlobalRect().End.X > screen.X).Select(x => x.Def.Id).ToList();
            Check($"pictures and hints of the buildings: {category.Id}", bad.Count == 0, string.Join(", ", bad));
        }
        await ClickButton("cat:residential");
        await MoveScreen(GetViewport().GetFinalTransform() * hud.Buttons["build:house"].GetGlobalRect().GetCenter());
        await Frames(2);
        Check("a building under the mouse is described", hud.ModeText.StartsWith(world.Defs.Building("house").Name) && hud.ModeText.Contains("Ціна: "), hud.ModeText);
        await MoveScreen(screen / 2);
        await Frames(2);
        Check("away from it the line tells the mode again", hud.ModeText.StartsWith("Режим: "), hud.ModeText);
        await ClickButton("help");
        await Frames(2);
        Check("the ? button shows the keys", hud.HelpPanel.Visible && hud.HelpPanel.GetGlobalRect().Position.Y >= hud.TopBar.GetGlobalRect().End.Y
            && hud.HelpPanel.GetGlobalRect().End.Y <= hud.BuildBar.GetGlobalRect().Position.Y, $"{hud.HelpPanel.GetGlobalRect()}, {hud.TopBar.GetGlobalRect()}");
        await Shot("10b_help");
        await ClickButton("help");
        Check("the keys close", !hud.HelpPanel.Visible);
    }

    /// <summary>Stage R12b, by the creative buttons: food for less than two days is marked, plenty is not.</summary>
    private async Task CheckScarceFood(GameWorld world)
    {
        var hud = _main.Hud;
        var foods = world.Defs.Resources.Where(r => r.Needs.ContainsKey(world.Defs.NeedSettings.FoodNeed)).ToList();
        var taken = new Dictionary<string, int>();
        async Task Choose(string resource)
        {
            for (var i = 0; i < world.Defs.Resources.Count && hud.CreativeResource != resource; i++) await ClickButton("cr:res_next");
        }
        foreach (var r in foods)
        {
            await Choose(r.Id);
            for (; world.StockTotal(r.Id) > 0 && taken.GetValueOrDefault(r.Id) < 40; taken[r.Id] = taken.GetValueOrDefault(r.Id) + 1)
            {
                await ClickButton("cr:res_remove");
                await Step();
            }
        }
        await Frames(15);
        Check("food running out is marked in the top bar", foods.All(r => hud.Stock(r.Id).Scarce && hud.Stock(r.Id).Hint.Contains("Мало!")) && !hud.Stock("stone").Scarce,
            string.Join("; ", foods.Select(r => $"{r.Id} {hud.Stock(r.Id)}")));
        await Shot("31b_scarce_food");
        foreach (var (id, times) in taken.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            await Choose(id);
            for (var i = 0; i < times; i++) { await ClickButton("cr:res_add"); await Step(); }
        }
        await Frames(15);
        var days = Settlement.Presentation.Interface.StockWatch.DaysLeft(world, world.Defs.NeedSettings.FoodNeed);
        Check("the mark goes with the food back", days >= 2 && foods.All(r => !hud.Stock(r.Id).Scarce), $"{days:0.0} days");
    }

    /// <summary>
    /// Stage R10f: the weather button and arrow in the top bar, the panel with what the weather does,
    /// and the creative buttons for its strength and the wind.
    /// </summary>
    private async Task CheckWeatherPanel(GameWorld world)
    {
        var hud = _main.Hud;
        var creative = world.Creative;
        var d = world.Defs.Creative;
        var weatherBefore = creative.Weather;
        var settle = (int)(world.Defs.Climate.Fronts.CreativeTransitionSeconds * _main.Sim.Clock.TicksPerSecond) + 2;
        if (!hud.CreativePanel.Visible) await ClickButton("creative");
        async Task Press(string button, int times = 1)
        {
            for (var i = 0; i < times; i++) { await ClickButton(button); await Step(); }
        }
        while (creative.Weather is not { } now || world.Defs.Weather[now].Id != "rain") await Press("cr:weather");
        await Press("cr:strength");
        await Step(settle);
        Check("creative: strength of the weather", creative.Intensity == d.WeatherSteps[0] && Math.Abs(world.Climate.To.Intensity - d.WeatherSteps[0]) < 1e-9
            && world.Climate.Blend >= 1, $"{creative.Intensity} / {world.Climate.To.Intensity}");
        await Press("cr:wind", d.WindSteps.Count);
        await Press("cr:wind_turn", 3);
        await Step(settle);
        await Frames(20);
        Check("creative: wind and its direction", creative.Wind == d.WindSteps[^1] && Math.Abs(world.Climate.Wind - d.WindSteps[^1]) < 1e-6
            && creative.WindAngle is { } angle && Math.Abs(angle - 2 * d.WindTurn * Math.PI / 180) < 1e-6, $"{creative.Wind} / {world.Climate.Wind}, {creative.WindAngle}");
        var arrow = Settlement.Presentation.Weather.WeatherLook.OnScreen(world.Climate.WindVector);
        Check("the arrow shows the wind as the rain slants", (hud.WindArrow.Shown - new Vector2((float)arrow.X, (float)arrow.Y)).Length() < 1e-3
            && hud.WindArrow.IsVisibleInTree() && Math.Sign(hud.WindArrow.Shown.X) == Math.Sign(_main.WorldView.Weather.Lean), $"{hud.WindArrow.Shown}, lean {_main.WorldView.Weather.Lean:0.00}");
        Check("creative panel shows strength and wind", hud.CreativeBody.Text.Contains("Сила погоди: ") && hud.CreativeBody.Text.Contains("напрям: обрано"), hud.CreativeBody.Text);
        await ClickButton("weather");
        await Frames(20);
        var rain = world.Weather;
        var walk = Math.Round((1 - rain.WalkSpeed) * d.WeatherSteps[0] * 100);
        Check("weather panel opens and tells what the weather does now", hud.WeatherPanel.Visible && !hud.CreativePanel.Visible
            && hud.Buttons["weather"].Text == Settlement.Presentation.Weather.WeatherReport.Short(world) && hud.Buttons["weather"].Text.StartsWith(rain.Name)
            && hud.WeatherText.Contains($"Швидкість ходьби: −{walk:0} %") && hud.WeatherText.Contains("Вітер: буревій") && hud.WeatherText.Contains("Земля: "), hud.WeatherText);
        await Shot("32h_weather_panel");
        await ClickButton("weather");
        var screen = GetViewport().GetVisibleRect().Size;
        Check("the top bar fits the screen", hud.Buttons["menu"].GetGlobalRect().End.X <= screen.X + 0.5f && hud.Buttons["stats"].GetGlobalRect().End.X <= screen.X + 0.5f,
            $"menu ends at {hud.Buttons["menu"].GetGlobalRect().End.X:0}, statistics at {hud.Buttons["stats"].GetGlobalRect().End.X:0} of {screen.X:0}");
        Check("weather panel closes", !hud.WeatherPanel.Visible);
        // Everything back to the weather's own.
        await ClickButton("creative");
        await Press("cr:strength", d.WeatherSteps.Count);
        await Press("cr:wind");
        await Press("cr:wind_turn", (int)Math.Round(360 / d.WindTurn) - 2);
        for (var i = 0; i <= world.Defs.Weather.Count + 1 && creative.Weather != weatherBefore; i++) await Press("cr:weather");
        await Step(settle);
        Check("creative: strength and wind back to the weather's own", creative is { Intensity: null, Wind: null, WindAngle: null } && creative.Weather == weatherBefore,
            $"{creative.Intensity}, {creative.Wind}, {creative.WindAngle}, {creative.Weather}");
    }

    /// <summary>
    /// Stage R9e, by clicks in the creative game: the building panel shows the condition and the
    /// repair priority; the creative tool ages a house stage by stage and soots it, the look follows
    /// the simulation's stages; urgent repair brings builders, scaffolding goes up and comes down;
    /// damage makes a ruin.
    /// </summary>
    private async Task CheckConditionTools(GameWorld world)
    {
        var hud = _main.Hud;
        var view = _main.WorldView;
        if (FindFreeSpot(world, "house", _s + new Vec2(0, -26)) is not { } spot) { Fail("condition tools", "no room for a house"); return; }
        _main.Camera.CenterOn(Bridge.Units.ToScreen(spot));
        await Frames(2);
        await ClickButton("cat:residential");
        await ClickButton("build:house");
        await ClickWorld(spot);
        await Step();
        await CancelTool();
        if (world.FindBuildingAt(spot) is not { } house || world.GetState(house.Id) is not { } state) { Fail("condition tools", "the house was not built"); return; }
        await SelectBuilding(world, house);
        await Frames(15);
        Check("panel shows the condition and the repair priority", hud.InfoText.Contains("Стан: ціла") && hud.Buttons["repair:normal"].IsVisibleInTree()
            && hud.Buttons["repair:normal"].ButtonPressed && !hud.Buttons["repair:urgent"].ButtonPressed && hud.Buttons["cr:age"].IsVisibleInTree(), hud.InfoText);

        // No repairs while the look is tried, so the house keeps its wear.
        await ClickButton("repair:off");
        await Step();
        await Frames(15);
        Check("repair priority set by its button", state.RepairPriority == RepairPriority.Off && hud.Buttons["repair:off"].ButtonPressed
            && !hud.Buttons["repair:normal"].ButtonPressed && hud.InfoText.Contains("Ремонт вимкнено"), hud.InfoText);
        var bv = view.GetBuildingView(house.Id)!;
        var steps = new List<int>();
        for (var k = 0; k < world.Defs.Condition.WearStages.Count; k++)
        {
            await ClickButton("cr:age");
            await Step();
            await Frames(2);
            steps.Add(bv.Stages.Wear);
        }
        await Frames(15);
        Check("creative tool ages a house stage by stage; the look follows", steps.SequenceEqual(Enumerable.Range(1, steps.Count))
            && bv.Stages == world.StagesOf(house.Id) && bv.Condition == BuildingCondition.Worn && hud.InfoText.Contains("Стан: зношена"),
            string.Join(",", steps) + " / " + hud.InfoText);
        await ClickButton("cr:soot");
        await Step();
        await Frames(2);
        Check("creative tool soots it", bv.Stages.Soot == 1 && state.Scorch > 0, $"{bv.Stages}, scorch {state.Scorch}, hp {state.Hp}, wear {state.Wear}");
        await Shot("26c_worn_sooty");

        // Urgent repair: builders bring materials, put up scaffolding, and the house is as new.
        await ClickButton("repair:urgent");
        await Step();
        // Small steps: a house's repair is short, and the view looks at it once a frame.
        for (var t = 0; t < 20000 && !(bv.ScaffoldPieces > 0 || state.Repair is null && state.Wear < 0.01); t += 5)
        {
            for (var i = 0; i < 5; i++) _main.Sim.StepOnce();
            await Frames(1);
        }
        await Frames(2);
        var scaffold = bv.ScaffoldPieces;
        Check("urgent repair: builders come and scaffolding goes up", state.RepairPriority == RepairPriority.Urgent && scaffold > 0, $"{scaffold} pieces");
        if (scaffold > 0) await Shot("26d_repair_scaffolding");
        await StepUntil(() => state.Repair is null && state.Wear < 0.01, 30000);
        await Frames(3);
        Check("repaired: as new, scaffolding down", state.Wear < 0.01 && state.Scorch == 0 && bv.Stages.Wear == 0 && bv.Stages.Soot == 0
            && bv.ScaffoldPieces == 0 && bv.RepairProgress is null, $"wear {state.Wear:0.00}, {bv.Stages}, {bv.ScaffoldPieces} pieces");

        // Damage it down to a ruin.
        for (var k = 0; k < 8 && world.GetBuilding(house.Id) is not null; k++)
        {
            await ClickButton("cr:damage");
            await Step();
        }
        await Frames(15);
        Check("creative damage leaves a ruin; it stays selected", world.GetRuin(house.Id) is { Cause: Settlement.Simulation.Commands.ChangeConditionCommand.Cause }
            && view.GetBuildingView(house.Id) is { Condition: BuildingCondition.Ruin, Selected: true } && _main.Tools.Selected == house.Id
            && hud.InfoTitle.Text.Contains("Руїна"), hud.InfoTitle.Text);
        await Shot("26e_creative_ruin");
        await CancelTool();
    }

    /// <summary>
    /// Ruins (stage R9d), by clicks: the debug tool wrecks a building, its ruin is drawn and
    /// selectable, "Restore" brings the same building back as a site, and on a second ruin "Clear"
    /// starts the builders. Returns the ruin left being cleared (it goes through save and load).
    /// </summary>
    private async Task<BuildingId?> Ruins()
    {
        var sim = _main.Sim;
        var world = sim.World;
        var hud = _main.Hud;
        var view = _main.WorldView;
        // Two houses built by clicks, away from the well (no combination), to be wrecked.
        string[] spared = ["storehouse", "farm", "field", "palisade", "stone_wall", "gate", "barracks"];
        bool Spare(Building b) => !spared.Contains(b.DefId) && world.IsComplete(b.Id)
            && !world.Combos.Active.Any(c => c.A == b.Id || c.B == b.Id);
        var built = new List<BuildingId>();
        for (var k = 0; k < 2 && world.Buildings.Count(Spare) + built.Count < 2; k++)
            if (FindFreeSpot(world, "house", _s + new Vec2(-30 + 60 * k, -24)) is { } spot)
            {
                if (world.StockTotal("wood") < 40) world.Storages().First().Storage.Add("wood", 40);
                _main.Camera.CenterOn(Bridge.Units.ToScreen(spot));
                await Frames(2);
                await ClickButton("cat:residential");
                await ClickButton("build:house");
                await ClickWorld(spot);
                await CancelTool();
                await Step(2);
                if (world.FindBuildingAt(spot) is { } house) built.Add(house.Id);
            }
        await StepUntil(() => built.All(world.IsComplete), 20000);
        // Houses first, then any finished building whose loss does not break the rest of the run
        // (no stores, farms with their fields, walls or barracks).
        var victims = world.Buildings.Where(Spare)
            .OrderBy(b => b.DefId == "house" ? 0 : 1).ThenBy(b => b.Id.Value).Take(2).ToList();
        Check("two buildings to wreck for the ruins", victims.Count == 2,
            string.Join(", ", world.Buildings.Select(b => $"{b.DefId}{(world.IsComplete(b.Id) ? "" : "?")}")));
        if (victims.Count < 2) return null;

        async Task<bool> Wreck(Building b)
        {
            _main.Camera.CenterOn(Bridge.Units.ToScreen(b.Position));
            await Frames(2);
            await ClickWorld(b.Position);
            await Frames(2);
            if (_main.Tools.Selected != b.Id) return false;
            await TapKey(Key.F9);
            await ClickButton("event:wreck_selected");
            await TapKey(Key.F9);
            await Step(2);
            return world.GetRuin(b.Id) is not null;
        }

        // ---- Restore ----
        var first = victims[0];
        Check("a wrecked building leaves a ruin", await Wreck(first) && world.GetBuilding(first.Id) is null);
        var ruinView = view.GetBuildingView(first.Id);
        Check("the ruin is drawn with the ruin look", ruinView is { Condition: BuildingCondition.Ruin } && view.BuildingViewCount == world.BuildingCount + world.RuinCount);
        CheckConditionsMatch("a ruin");
        await ClickWorld(first.Position);
        await Frames(15);
        Check("clicking a ruin shows its panel", _main.Tools.Selected == first.Id && hud.InfoPanel.Visible && hud.InfoTitle.Text.Contains("Руїна")
            && hud.Buttons["ruin_clear"].Visible && hud.Buttons["ruin_restore"].Visible && !hud.Buttons["demolish_selected"].Visible, hud.InfoTitle.Text);
        await Shot("26b_ruin");
        await ClickButton("ruin_restore");
        await Step(2);
        await Frames(15);
        var restored = world.GetBuilding(first.Id);
        Check("restore: the same building comes back as a site on the same spot", restored is not null && restored.Position == first.Position
            && restored.Rotation == first.Rotation && world.GetState(first.Id)?.Site is not null && world.GetRuin(first.Id) is null
            && view.GetBuildingView(first.Id) is { Condition: not BuildingCondition.Ruin } && !hud.InfoTitle.Text.Contains("Руїна"), hud.InfoTitle.Text);

        // ---- Clear ----
        var second = victims[1];
        Check("a second wrecked building leaves a ruin", await Wreck(second));
        await ClickWorld(second.Position);
        await Frames(2);
        await ClickButton("ruin_clear");
        await Step(2);
        await Frames(15);
        Check("clear: builders get the job", world.GetRuin(second.Id) is { Clearing: not null } && hud.Buttons["ruin_clear"].Text == "Не розчищати",
            hud.Buttons["ruin_clear"].Text);
        await CancelTool();
        return second.Id;
    }

    /// <summary>
    /// Stage R9: every building is drawn in the condition the simulation decides, and no condition
    /// is forced in the game (only the showcase and the bench force one).
    /// </summary>
    private void CheckConditionsMatch(string when)
    {
        var world = _main.Sim.World;
        var wrong = world.Buildings
            .Where(b => _main.WorldView.GetBuildingView(b.Id) is not { } v || v.ConditionOverride is not null || v.Condition != world.ConditionOf(b.Id))
            .Select(b => $"{b.DefId}: {_main.WorldView.GetBuildingView(b.Id)?.Condition} vs {world.ConditionOf(b.Id)}")
            .ToList();
        // Ruins (stage R9d) are drawn by building views with the ruin look.
        wrong.AddRange(world.Ruins
            .Where(r => _main.WorldView.GetBuildingView(r.Id) is not { } v || v.ConditionOverride is not null || v.Condition != BuildingCondition.Ruin)
            .Select(r => $"ruin of {r.DefId}: {_main.WorldView.GetBuildingView(r.Id)?.Condition}"));
        Check($"buildings look as the simulation says ({when})", wrong.Count == 0, string.Join(", ", wrong.Take(5)));
    }

    /// <summary>A winter game (stage R7) saved and loaded: the same snow, ice, plants and clothes.</summary>
    private async Task CheckWinterSave()
    {
        var sim = _main.Sim;
        await TapKey(Key.Escape);
        await ClickButton("game:save");
        var json = StateJson(sim);
        var season = _main.WorldView.Season;
        var table = _main.WorldView.Flora.PhenologyTable.ToArray();
        var dressed = sim.World.Settlers.Where(x => _main.WorldView.GetSettlerView(x.Id)?.Winter == true).Select(x => x.Id).ToList();
        var light = _main.WorldView.Atmosphere.Light;
        await ClickButton("slot:slot3");
        await Frames(2);
        await ClickButton("slots:back");
        await ClickButton("game:load");
        await ClickButton("slot:slot3");
        await Frames(4);
        var loaded = _main.Sim;
        var now = _main.WorldView.Season;
        // The state is identical; the view may differ by less than one tick (it is drawn between
        // ticks, and a loaded clock starts at the tick itself).
        Check("winter save loads with the same climate", loaded != sim && StateJson(loaded) == json
            && Math.Abs(now.Snow - season.Snow) < 1e-3 && Math.Abs(now.Ice - season.Ice) < 1e-3 && YearGap(now.Year, season.Year) < 1e-3,
            $"{season} -> {now}");
        Check("winter save: the same plants and clothes", _main.WorldView.Flora.PhenologyTable.SequenceEqual(table)
            && loaded.World.Settlers.Where(x => _main.WorldView.GetSettlerView(x.Id)?.Winter == true).Select(x => x.Id).SequenceEqual(dressed),
            $"{dressed.Count} dressed");
        var lightNow = _main.WorldView.Atmosphere.Light;
        Check("save loads with the same time of day and light", Math.Abs(lightNow.Ambient.Luma - light.Ambient.Luma) < 0.01
            && Math.Abs(lightNow.Glow - light.Glow) < 0.02, $"{light.Ambient.ToHex()} -> {lightNow.Ambient.ToHex()}");
        CheckConditionsMatch("after loading");
        await Shot("32b_winter_loaded");
    }

    /// <summary>A 12 m east-west line near a spot where every palisade segment can stand.</summary>
    private static (Vec2 From, Vec2 To)? FindWallLine(GameWorld world, Vec2 near)
    {
        for (var r = 8.0; r <= 40; r += 4)
        for (var a = 0; a < 16; a++)
        {
            var angle = a * Math.PI / 8;
            var from = near + new Vec2(Math.Cos(angle), Math.Sin(angle)) * r;
            var to = from + new Vec2(12, 0);
            var cells = world.WallCells(from, to).ToList();
            if (cells.Count > 0 && cells.All(p => world.CheckBuildingPlacement("palisade", p, 0) == PlacementError.None)
                && world.Settlers.All(s => cells.All(p => s.Position.DistanceTo(p) > 2)))
                return (from, to);
        }
        return null;
    }

    /// <summary>In a small window a panel may cover the place: a player would move the map.</summary>
    private async Task BringFromUnderPanels(Vec2 place)
    {
        bool Covered(Vector2 at) => _main.Hud.OpenPanels.Any(p => p.GetGlobalRect().Grow(20).HasPoint(at));
        // The point of the canvas where the interface lies, not of the map.
        var screen = GetViewport().GetVisibleRect().Size;
        var now = GetViewport().GetFinalTransform().AffineInverse() * _main.Tools.WorldToScreen(place);
        if (!Covered(now)) return;
        foreach (var share in new[] { 0.5f, 0.35f, 0.65f, 0.2f, 0.12f, 0.8f, 0.9f })
        {
            var free = new Vector2(screen.X * share, screen.Y * 0.45f);
            if (Covered(free)) continue;
            _main.Camera.CenterOn(Bridge.Units.ToScreen(place) + (screen / 2 - free) / _main.Camera.Zoom);
            await Frames(3);
            return;
        }
    }

    /// <summary>A walkable point near a spot, roughly the given distance away, off buildings and roads.</summary>
    private static Vec2 SpotNear(GameWorld world, Vec2 centre, double distance)
    {
        for (var a = 0; a < 16; a++)
        {
            var angle = a * Math.PI / 8;
            var p = centre + new Vec2(Math.Cos(angle), Math.Sin(angle)) * distance;
            if (world.Map.InWorldBounds(p) && world.Nav.IsWalkable(p) && world.FindBuildingAt(p) is null && world.FindRoadAt(p) is null
                && world.CheckBuildingPlacement("palisade", p, 0) == PlacementError.None)
                return p;
        }
        return centre + new Vec2(distance, 0);
    }

    /// <summary>Point inside a building (±2 m of its position, small buildings are 5 m wide) farthest from any settler, so a click selects the building.</summary>
    /// <summary>
    /// A point on a building, away from settlers, where a click picks this very building: the point
    /// must not be covered by another building drawn in front of it.
    /// </summary>
    /// <summary>Selects a building by clicking it, away from walking settlers. Settlers can walk into
    /// the spot during a slow frame and take the click, so it clicks again (up to three times)
    /// until the building is selected.</summary>
    private async Task SelectBuilding(GameWorld world, Settlement.Simulation.Buildings.Building building)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await BringFromUnderPanels(building.Position);
            await ClickWorld(SpotAwayFromSettlers(world, building.Position));
            await Frames(15);
            if (_main.Tools.Selected == building.Id) return;
        }
        GD.Print($"  note: could not select {building.DefId} {building.Id.Value}: selected building {_main.Tools.Selected?.Value}, settler {_main.Tools.SelectedSettler?.Value}");
    }

    private Vec2 SpotAwayFromSettlers(GameWorld world, Vec2 centre)
    {
        var target = world.FindBuildingAt(centre)?.Id;
        var best = centre;
        var bestScore = double.MinValue;
        // Ground points round the centre; those behind it reach the roof, which stands up over them on screen.
        for (var y = -4.0; y <= 4; y += 0.5)
        for (var x = -4.0; x <= 4; x += 0.5)
        {
            var p = new Vec2(centre.X + x, centre.Y + y);
            // Where settlers are drawn (and clicked): a crowd stands spread round its spot.
            var d = world.Settlers.Select(s => Drawn(s).DistanceTo(p)).DefaultIfEmpty(double.MaxValue).Min();
            var picks = target is null || _main.WorldView.BuildingAtCanvas(Units.ToScreen(p))?.Id == target;
            var score = (picks ? 1000 : 0) + Math.Min(d, 100);
            if (score > bestScore) { best = p; bestScore = score; }
        }
        return best;
    }

    /// <summary>"Working×3, Eating×2": what settlers are doing, for failure messages.</summary>
    private static string Activities(GameWorld world) =>
        string.Join(", ", world.Settlers.GroupBy(s => s.Activity).OrderBy(g => g.Key).Select(g => $"{g.Key}×{g.Count()}"));

    /// <summary>Fast-forwards the paused simulation (a few hundred ticks per frame) until the condition holds.</summary>
    private async Task<bool> StepUntil(Func<bool> condition, int maxTicks, int every = 200)
    {
        for (var done = 0; done < maxTicks; done += every)
        {
            if (condition()) return true;
            for (var i = 0; i < every; i++) _main.Sim.StepOnce();
            KeepFed();
            await Frames(1);
        }
        return condition();
    }

    /// <summary>The same for what passes quickly: looks after every tick and stops at once (the picture still follows every 200).</summary>
    private async Task<bool> StepTill(Func<bool> condition, int maxTicks)
    {
        for (var done = 0; done < maxTicks; done++)
        {
            if (condition()) return true;
            _main.Sim.StepOnce();
            if (done % 200 != 199) continue;
            KeepFed();
            await Frames(1);
        }
        return condition();
    }

    /// <summary>Runs one simulation tick while paused so queued commands get applied.</summary>
    private async Task Step(int ticks = 1)
    {
        for (var i = 0; i < ticks; i++) _main.Sim.StepOnce();
        await Frames(2);
    }

    /// <summary>Closest spot to a point where the building can be placed and its entrance is reachable.</summary>
    private static Vec2? FindFreeSpot(GameWorld world, string defId, Vec2 near)
    {
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        var region = world.Nav.RegionOf(world.Map.StartPosition + new Vec2(0, 6));
        for (var y = -40.0; y <= 40; y += 2)
        for (var x = -40.0; x <= 40; x += 2)
        {
            var p = new Vec2(near.X + x, near.Y + y);
            var d = p.DistanceTo(near);
            if (d < 12 || d >= bestDistance) continue;
            if (world.CheckBuildingPlacement(defId, p, 0) != PlacementError.None) continue;
            if (world.Nav.RegionOf(p + new Vec2(0, world.Defs.Building(defId).Depth)) != region) continue;
            best = p;
            bestDistance = d;
        }
        return best;
    }

    private void CheckStartCamp(GameWorld world)
    {
        var start = world.Defs.Start;
        Check("start camp: settlers spawned", world.SettlerCount == start.Settlers && _main.WorldView.SettlerViewCount == start.Settlers,
            $"{world.SettlerCount}/{start.Settlers}");
        Check("start camp: buildings finished", world.BuildingCount == start.Buildings.Count && world.Buildings.All(b => world.IsComplete(b.Id)),
            string.Join(",", world.Buildings.Select(b => $"{b.DefId}:{world.IsComplete(b.Id)}")));
        Check("start camp: goods in storage", start.Resources.All(kv => world.StockTotal(kv.Key) == kv.Value));
    }

    /// <summary>Runs frames until the condition holds or the real-time limit passes.</summary>
    // ---------- Stage R6: people ----------

    /// <summary>While the woodcutter works (time running): the figure shows the task (axe at the tree, the load in the arms).</summary>
    private async Task CheckPeoplePoses(GameWorld world, Settlement.Simulation.Buildings.BuildingId cutter)
    {
        var view = _main.WorldView;
        var cam = _main.Camera;
        var sim = _main.Sim;
        var look = PeopleSprites.Look;
        var chop = look.AnimationIndex("chop");
        var carry = look.AnimationIndex("carry");
        Settlement.Simulation.Population.Settler? chopper = null;
        var chopping = await WaitFor(() =>
        {
            chopper = world.Settlers.FirstOrDefault(x => x.Workplace == cutter && view.GetSettlerView(x.Id) is { Visible: true } v
                && v.Action.Anim == chop && v.Action.Tool?.Kind == "axe");
            return chopper is not null;
        }, 40);
        Check("a woodcutter is drawn chopping with an axe", chopping
            && chopper!.CurrentStep is { Kind: Settlement.Simulation.Population.StepKind.Harvest, Resource: "wood" },
            $"step {chopper?.CurrentStep?.Kind} {chopper?.CurrentStep?.Resource}");
        if (chopper is not null)
        {
            cam.CenterOn(Units.ToScreen(chopper.Position));
            await Frames(2);
            await Shot("09a_woodcutter_chopping");
        }

        var carrying = await WaitFor(() => world.Settlers.Any(x => x.HasCargo && x.Position.DistanceTo(x.PreviousPosition) > 1e-6
            && view.GetSettlerView(x.Id) is { } v && v.Action.Anim == carry && v.Action.Cargo is not null), 40);
        Check("a load is carried in the arms", carrying);
        var wrongCargo = world.Settlers.Count(x => view.GetSettlerView(x.Id) is { } v && (v.Action.Cargo is not null) != (x.HasCargo && !v.Action.Inside));
        Check("only people with cargo hold a load", wrongCargo == 0, $"{wrongCargo} wrong");
    }

    /// <summary>
    /// Stage R11a: the scholar works inside the school — not drawn, the building occupied, no
    /// flicker between work cycles — and is picked from the list in the building's panel.
    /// </summary>
    private async Task CheckIndoorWork(GameWorld world)
    {
        var view = _main.WorldView;
        var hud = _main.Hud;
        bool Studies(Settler s) => s.CurrentStep?.Kind == StepKind.Research && s.Position.DistanceTo(s.PreviousPosition) < 1e-6;
        Settler? scholar = null;
        var at = await StepUntil(() => (scholar = world.Settlers.FirstOrDefault(Studies)) is not null, 6000);
        if (!at || scholar?.Workplace is not { } school) { Fail("the scholar works inside the school", "nobody came to study"); return; }
        // Through a few cycles: once in, never seen at the door while the work goes on. Someone who
        // walked off (a meal, a load) and came back fades in at the door again: that is no flicker.
        var hidden = false;
        var inside = false;
        var seen = 0;
        for (var i = 0; i < 60; i++)
        {
            for (var t = 0; t < 5; t++)
            {
                _main.Sim.StepOnce();
                if (scholar.Position.DistanceTo(scholar.PreviousPosition) > 1e-6) inside = false;
            }
            await Frames(1);
            if (!Studies(scholar)) continue;
            if (!view.GetSettlerView(scholar.Id)!.Visible) hidden = inside = true;
            else if (inside) seen++;
        }
        await StepUntil(() => Studies(scholar), 6000);
        Check("the scholar works inside the school, without flicker", hidden && seen == 0 && view.PeopleInside(school).Contains(scholar.Id), $"hidden {hidden}, seen {seen}");
        await CancelTool();
        await ClickButton("tool:select");
        _main.Camera.CenterOn(Units.ToScreen(world.GetBuilding(school)!.Position));
        await Frames(2);
        await ClickWorld(world.GetBuilding(school)!.Position);
        await Frames(15);
        var slot = hud.Buttons.FirstOrDefault(b => b.Key.StartsWith("inside:") && b.Value.IsVisibleInTree() && b.Value.Text == scholar.Name).Key;
        // Stage R11b: the selected building opens — roof off, near walls down to a sill, its floor seen.
        var room = view.GetBuildingView(school)!;
        Check("the selected building opens", await WaitFor(() => room.Open >= 1, 5) && view.OpenBuilding == school
            && room.FaceCount(FaceKind.Roof) == 0 && room.FaceCount(FaceKind.Floor) == 1 && room.RoomRect.Size.X > 10, $"open {room.Open}, {room.FaceCount(FaceKind.Roof)} roof faces");
        Check("the school's room is furnished", room.Furniture.Count(f => f.Item.Id == "desk") >= 2 && room.FaceCount(FaceKind.Furniture) > 20,
            string.Join(", ", room.Furniture.Select(f => f.Item.Id)));
        Check("the others stay closed", world.Buildings.All(b => b.Id == school || view.GetBuildingView(b.Id)!.Open == 0));
        Check("the building's panel lists who is inside", _main.Tools.Selected == school && slot is not null, $"selected {_main.Tools.Selected?.Value}");
        await Shot("18a_inside_the_school");
        // Stage R11d: the scholar is seen at a place of work in the room and can be clicked there.
        await StepUntil(() => Studies(scholar), 6000);
        await Frames(2);
        var figure = room.Figures.FirstOrDefault(f => f.Guest.Id == scholar.Id.Value);
        var person = room.People.GetValueOrDefault(scholar.Id.Value);
        Check("the scholar is seen at a desk or the lectern", figure?.Place.Use == RoomUseKind.Work && person is { LayerCount: > 0, Visible: true },
            $"{figure?.Place.Use.ToString() ?? "no place"}, {room.Figures.Count} people, {person?.LayerCount} layers");
        Check("everyone inside is in the room", room.Figures.Select(f => (int)f.Guest.Id).Order().SequenceEqual(view.PeopleInside(school).Select(x => x.Value).Order()));
        // Stage R11e: now and then somebody walks to a shelf or another tool and back; on pause nobody moves.
        var clock = _main.Sim.Clock;
        var wasPaused = clock.IsPaused;
        clock.Resume();
        var strolls = await WaitFor(() => room.Walk is { } w && room.People.GetValueOrDefault(w.Id) is { Walked: > 0.3 }, 40);
        clock.Pause();
        await Frames(2);
        if (room.Walk is { } stroll && room.People.GetValueOrDefault(stroll.Id) is { } walker)
        {
            var (from, legs) = (walker.Position, walker.Action.Anim);
            await Frames(10);
            Check("people walk about in the room and stand still on pause", strolls && walker.Position == from && legs == PeopleSprites.Look.AnimationIndex("walk"),
                $"{stroll.From.Use} to {stroll.To.Use}, {stroll.Length:0.0} m");
            await Shot("18b_walking_in_the_school");
        }
        else Fail("people walk about in the room and stand still on pause", "nobody walks");
        if (!wasPaused) clock.Resume();
        person = room.People.GetValueOrDefault(scholar.Id.Value);
        if (person is not null)
        {
            await ClickScreen(GetViewport().GetCanvasTransform() * (room.Position + person.Position + person.Middle));
            await Frames(3);
            Check("a click on somebody in the room selects them", _main.Tools.SelectedSettler == scholar.Id && room.Open >= 1, $"{_main.Tools.SelectedSettler?.Value}");
            await Shot("18b_scholar_clicked_in_the_room");
            await CancelTool();
            await WaitFor(() => room.Open == 0, 5);
            Check("a closed building shows nobody", room.People.Count == 0);
            await ClickWorld(world.GetBuilding(school)!.Position);
            await Frames(15);
            slot = hud.Buttons.FirstOrDefault(b => b.Key.StartsWith("inside:") && b.Value.IsVisibleInTree() && b.Value.Text == scholar.Name).Key;
        }
        if (slot is null) { Fail("the panel lists who is inside again", "no button"); return; }
        await ClickButton(slot);
        await Frames(15);
        Check("a person inside is selected from the panel", _main.Tools.SelectedSettler == scholar.Id && hud.InfoText.Contains("Усередині: Школа"), hud.InfoText);
        Check("it stays open while someone inside is selected", view.OpenBuilding == school && room.Open >= 1);
        await CancelTool();
        Check("it closes with the selection gone", await WaitFor(() => room.Open == 0, 5) && view.OpenBuilding is null && room.FaceCount(FaceKind.Roof) > 0 && room.FaceCount(FaceKind.Floor) == 0);
        view.SetSelected(school);
        view.InteriorsEnabled = false;
        await Frames(10);
        Check("interiors switched off: nothing opens", room.Open == 0 && view.OpenBuilding is null);
        view.InteriorsEnabled = true;
        view.SetSelected(null);
    }

    /// <summary>
    /// In the creative game (time no longer matters to the rest of the test): walkers turn every
    /// way and step through their frames, people resting go in at their door and come out again,
    /// people behind buildings show as silhouettes, paused figures are not redrawn, far away they
    /// are simplified.
    /// </summary>
    private async Task CheckPeopleLife(GameWorld world)
    {
        var view = _main.WorldView;
        var cam = _main.Camera;
        var sim = _main.Sim;
        // A house, so somebody has a home to rest in (creative: built at once).
        if (FindFreeSpot(world, "house", _s) is { } spot)
        {
            cam.CenterOn(Units.ToScreen(spot));
            await Frames(2);
            await ClickButton("build:house");
            await ClickWorld(spot);
            await Step();
            await CancelTool();
        }
        // A woodcutter by the forest, so people work among the trees (for the silhouettes behind trees).
        if (FindWoodcutterSpot(world) is { } wood)
        {
            cam.CenterOn(Units.ToScreen(wood));
            await Frames(2);
            await ClickButton("build:woodcutter");
            await ClickWorld(wood);
            await Step();
            await CancelTool();
        }
        sim.Clock.SetSpeed(20);
        sim.Clock.Resume();
        var facings = new HashSet<Facing>();
        var frames = new HashSet<int>();
        var wrongFacing = 0;
        await WaitFor(() =>
        {
            foreach (var x in world.Settlers)
            {
                var d = x.Position - x.PreviousPosition;
                if (d.Length < 1e-6 || view.GetSettlerView(x.Id) is not { } v) continue;
                facings.Add(v.Facing);
                if (v.Facing != PersonAnimator.FacingOf(d, v.Facing)) wrongFacing++;
                if (x.Id == world.Settlers.First().Id) frames.Add(v.Frame);
            }
            return facings.Count == 4 && frames.Count >= 3;
        }, 30);
        Check("walkers face the way they go, all four ways", facings.Count == 4 && wrongFacing == 0, $"{facings.Count} facings, {wrongFacing} wrong");
        Check("walkers step through their frames", frames.Count >= 3, $"{frames.Count} frames");

        if (world.Settlers.Any(x => x.Home is not null))
        {
            Settlement.Simulation.Population.Settler? resting = null;
            var inside = await WaitFor(() =>
            {
                resting = world.Settlers.FirstOrDefault(x => x.Activity == Settlement.Simulation.Population.SettlerActivity.Resting
                    && x.Position.DistanceTo(x.PreviousPosition) < 1e-6 && view.GetSettlerView(x.Id) is { Visible: false, Presence: 0 });
                return resting is not null;
            }, 60);
            Check("people resting go in at their door", inside);
            if (resting is not null)
            {
                var outAgain = await WaitFor(() => resting.Activity != Settlement.Simulation.Population.SettlerActivity.Resting
                    && view.GetSettlerView(resting.Id) is { Visible: true, Presence: > 0.9 }, 90);
                Check("and come out again for the next task", outAgain, $"activity {resting.Activity}");
            }
        }
        else Fail("people resting go in at their door", "nobody has a house");

        var silhouettes = await WaitFor(() => view.XRay.Count > 0, 40);
        Check("people behind a building show as silhouettes over it", silhouettes
            && view.XRay.People.All(v => v.Visible), $"{view.XRay.Count}");
        if (silhouettes)
        {
            cam.CenterOn(view.XRay.People[0].Position);
            await Frames(2);
            await Shot("32a_silhouette_behind_building");
        }
        // A woodcutter at work in the wood stands behind trees now and then: a silhouette clipped to the crowns.
        var behindTrees = await WaitFor(() => view.XRay.ByPlants > 0, 60);
        Check("people behind trees show as silhouettes", behindTrees, $"{view.XRay.Count} silhouettes, none by trees");
        if (behindTrees)
        {
            var i = Enumerable.Range(0, view.XRay.Count).First(view.XRay.CoveredByPlants);
            var before = cam.Zoom;
            cam.Zoom = new Vector2(3.5f, 3.5f);
            cam.CenterOn(view.XRay.People[i].Position);
            await Frames(2);
            await Shot("32b_silhouette_behind_tree");
            cam.Zoom = before;
            await Frames(2);
        }

        // Paused: nothing changes, nothing is redrawn.
        sim.Clock.Pause();
        await Frames(3);
        var redraws = world.Settlers.Sum(x => view.GetSettlerView(x.Id)!.Redraws);
        await Frames(20);
        var redrawsAfter = world.Settlers.Sum(x => view.GetSettlerView(x.Id)!.Redraws);
        Check("paused figures are not redrawn", redrawsAfter == redraws, $"{redrawsAfter - redraws} redraws");

        // Figures are drawn bigger than true scale (figureScale): a click on the head picks the person.
        // The person whose head stands clearest of everybody else's figure (and of buildings).
        List<SettlerView> figures = [];
        Vector2 Head(SettlerView v) => v.Position - new Vector2(0, v.FigureHeight * 0.85f);
        float Clearance(SettlerView v) => figures.Where(o => o != v).Select(o =>
        {
            var h = Head(v);
            var y = Math.Clamp(h.Y, o.Position.Y - o.FigureHeight * 1.1f, o.Position.Y + 2);
            return new Vector2(h.X, y).DistanceTo(new Vector2(o.Position.X, y)) + Math.Abs(h.Y - y);
        }).DefaultIfEmpty(float.MaxValue).Min();
        SettlerView? lone = null;
        for (var tries = 0; lone is null && tries < 40; tries++)
        {
            if (tries > 0) await Step(20); // everybody is indoors or in one crowd: wait for somebody to walk away
            await Frames(2);
            figures = world.Settlers.Select(x => view.GetSettlerView(x.Id)).OfType<SettlerView>().Where(v => v.Visible && v.Alpha > 0.99f).ToList();
            lone = figures.Where(v => !view.XRay.People.Contains(v) && view.BuildingAtCanvas(Head(v)) is null)
                .OrderByDescending(Clearance).FirstOrDefault(v => Clearance(v) > 3);
        }
        if (lone is not null)
        {
            await ClickButton("tool:select");
            cam.CenterOn(lone.Position);
            await Frames(3);
            var head = GetViewport().GetCanvasTransform() * Head(lone);
            var feetGround = Units.ToWorld(lone.Position);
            var headGround = Units.ToWorld(lone.Position - new Vector2(0, lone.FigureHeight * 0.85f));
            await ClickScreen(head);
            var id = world.Settlers.First(x => view.GetSettlerView(x.Id) == lone).Id;
            Check("a click on a figure's head selects that person", _main.Tools.SelectedSettler == id,
                $"selected {_main.Tools.SelectedSettler?.Value}, wanted {id.Value}; head is {headGround.DistanceTo(feetGround):0.0} m from the feet on the ground");
            await CancelTool();
        }
        else Fail("a click on a figure's head selects that person", "nobody standing clear of the others in the open");

        var zoom = cam.Zoom;
        cam.Zoom = new Vector2(cam.MinZoom, cam.MinZoom);
        await Frames(2);
        var simple = world.Settlers.Select(x => view.GetSettlerView(x.Id)!).Where(v => v.Visible).ToList();
        Check("far away figures are simplified", simple.Count > 0 && simple.All(v => v.Simplified && v.LayerCount <= 4),
            $"{simple.Count(v => !v.Simplified)} full, max layers {simple.Select(v => v.LayerCount).DefaultIfEmpty().Max()}");
        cam.Zoom = zoom;
        await Frames(2);
        Check("close up they are whole again", world.Settlers.All(x => !view.GetSettlerView(x.Id)!.Simplified));
        sim.Clock.Pause();
    }

    /// <summary>
    /// New settlers appear on one spot at the store: their places stand apart, on walkable ground
    /// (the places; figures glide to them as game time runs, so not while paused).
    /// </summary>
    private async Task CheckCrowd(GameWorld world)
    {
        var view = _main.WorldView;
        await Frames(30);
        var placed = world.Settlers.Where(x => view.GetSettlerView(x.Id) is { Visible: true })
            .Select(x => (x, Ground: x.Position + view.GetSettlerView(x.Id)!.TargetOffset)).ToList();
        var still = placed.Where(p => p.x.Position.DistanceTo(p.x.PreviousPosition) < 1e-6).ToList();
        var overlaps = 0;
        for (var i = 0; i < still.Count; i++)
            for (var j = i + 1; j < still.Count; j++)
                if (still[i].Ground.DistanceTo(still[j].Ground) < 0.3) overlaps++;
        Check("people standing together do not stand in one another", view.CrowdSpread > 0 && overlaps == 0,
            $"spread {view.CrowdSpread}, overlaps {overlaps} among {still.Count}");
        Check("nobody is drawn on unwalkable ground", placed.All(p => p.Ground.DistanceTo(p.x.Position) < 1e-6 || world.Nav.IsWalkable(p.Ground)));
    }

    /// <summary>Where a settler's figure stands (a crowd stands spread round its spot).</summary>
    private Vec2 Drawn(Settlement.Simulation.Population.Settler s) =>
        _main.WorldView.GetSettlerView(s.Id) is { LastGround: { } at } v ? at + v.Offset : s.Position;

    /// <summary>What a person looks like, as text (race, build, clothes, colours, size).</summary>
    private static string LookKey(PersonLook p) =>
        $"{p.Race.Id}/{p.Appearance}/{string.Join(",", p.Parts.Select(x => x.Id))}/{string.Join(",", p.Tints.Select(t => t.ToString()))}/{p.HeightScale:0.0000}/{p.WidthScale:0.0000}";

    private async Task<bool> WaitFor(Func<bool> condition, double realSeconds)
    {
        var until = Time.GetTicksMsec() + (ulong)(realSeconds * 1000);
        while (!condition())
        {
            if (Time.GetTicksMsec() > until) return false;
            KeepFed();
            await Frames(1);
        }
        return true;
    }

    /// <summary>While <see cref="_keepFed"/>: bread into the store when less than two days of food are left.</summary>
    private void KeepFed()
    {
        if (!_keepFed || _main.Sim is not { } sim) return;
        var w = sim.World;
        var settings = w.Defs.NeedSettings;
        var need = w.Defs.Needs[w.Defs.NeedIndex(settings.FoodNeed)];
        if (w.SettlerCount == 0 || w.StockValueFor(settings.FoodNeed) / (w.SettlerCount * need.DecayPerDay) >= 2) return;
        if (w.Storages().FirstOrDefault() is { Storage: { } store }) store.Add("bread", 20);
    }

    /// <summary>Centre of the deposit cell (of a matching resource) nearest to the start.</summary>
    private static Vec2? FindDepositSpot(GameWorld world, Func<string, bool> resource, int maxRadius, bool buildableOnly = true)
    {
        var map = world.Map;
        var d = map.Deposits;
        var (cx, cy) = map.CellOf(map.StartPosition);
        for (var r = 1; r < maxRadius; r++)
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = cx + dx, y = cy + dy;
            if (x < 1 || y < 1 || x >= map.Width - 1 || y >= map.Height - 1) continue;
            if (!d.HasDeposit(x, y) || !resource(world.Defs.Resources[d.ResourceAt(x, y)].Id)) continue;
            if (buildableOnly) // the terrain error would win over the deposit one, so need buildable ground around
            {
                var ok = true;
                for (var j = -2; j <= 2 && ok; j++)
                for (var i = -2; i <= 2 && ok; i++)
                    ok = map.InBounds(x + i, y + j) && world.Defs.Terrain(map.TerrainAt(x + i, y + j)).Buildable;
                if (!ok) continue;
            }
            return map.CellCenter(x, y);
        }
        return null;
    }

    /// <summary>Buildable woodcutter spot closest to the start with forest deposits well within its radius.</summary>
    private static Vec2? FindWoodcutterSpot(GameWorld world)
    {
        var map = world.Map;
        var def = world.Defs.Building("woodcutter");
        var wood = FindDepositSpot(world, r => r == "wood", 150, buildableOnly: false);
        if (wood is not { } forest) return null;
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        for (var y = -30.0; y <= 30; y += 2)
        for (var x = -30.0; x <= 30; x += 2)
        {
            var p = new Vec2(forest.X + x, forest.Y + y);
            if (p.DistanceTo(forest) > def.Harvest!.Radius * 0.6) continue;
            if (world.CheckBuildingPlacement("woodcutter", p, 0) != PlacementError.None) continue;
            if (world.Nav.RegionOf(p + new Vec2(0, def.Depth)) != world.Nav.RegionOf(map.StartPosition + new Vec2(0, 6))) continue;
            var dist = p.DistanceTo(map.StartPosition);
            if (dist < bestDistance) { bestDistance = dist; best = p; }
        }
        return best;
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

    private async Task Shot(string name, bool look = true)
    {
        await Frames(2);
        if (look) CheckPanelRoom(name);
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

    /// <summary>Holds a key for real time, so camera panning does not depend on the frame rate.</summary>
    private async Task HoldKeyFor(Key key, double seconds)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(2);
    }

    private async Task TapKey(Key key) => await HoldKey(key, 1);

    private async Task TapKey(Key key, bool ctrl = false, bool shift = false)
    {
        foreach (var pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, CtrlPressed = ctrl, ShiftPressed = shift, Pressed = pressed });
            await Frames(2);
        }
    }

    /// <summary>Esc to drop the current tool or selection. With nothing to cancel Esc opens the game menu, so it is not pressed then.</summary>
    private async Task CancelTool()
    {
        var t = _main.Tools;
        if (t.Mode == ToolMode.Select && t.Selected is null && t.SelectedSettler is null && t.SelectedEnemy is null && t.SelectedParty is null) return;
        await TapKey(Key.Escape);
    }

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

    /// <summary>The wounded in the panel; a body lies until it is carried to the cemetery (realism stage С2). The test itself hurts and kills.</summary>
    private async Task CheckTheDead(GameWorld world)
    {
        var (view, hud, cam) = (_main.WorldView, _main.Hud, _main.Camera);
        await CancelTool();
        if (hud.CreativePanel.Visible) await ClickButton("creative");
        await StepUntil(() => world.EnemyCount == 0, 6000);
        var people = world.Settlers.Where(s => !s.IsSoldier && s.Embassy is null && !s.Hiding).OrderBy(s => s.Id.Value).ToList();
        if (people.Count < 3) { Fail("the dead: people", $"{people.Count}"); return; }

        // The wounded.
        var hurt = people[1];
        hurt.Wound = new Wound { DaysLeft = 5, Worst = 0.3, Cause = "wolf" };
        hurt.Health = 0.5;
        await Step(3);
        await Frames(15);
        Check("the top bar counts the wounded", hud.AlertLabel.Text.Contains("Поранених: 1"), hud.AlertLabel.Text);
        Check("the wounded are marked", view.GetSettlerView(hurt.Id)!.Sick);
        Check("the panel tells of the wound", Settlement.Presentation.Interface.WoundText.Of(world, hurt).Contains("Поранення"));

        // A body lies where it fell.
        var dead = people[0];
        dead.Health = 0;
        await Step(30); // the needs system finds out, then the body falls
        await Frames(15);
        var body = world.GetBody(dead.Id);
        Check("the dead lie where they fell", body is not null && view.Bodies.TryGetValue(dead.Id, out var lies) && lies.Pose.Angle > 80
            && lies.Position.DistanceTo(Units.ToScreen(body.Position)) < 40, $"{body?.Position}");
        Check("the top bar tells of the dead", hud.AlertLabel.Text.Contains("Не поховано: 1 (потрібен цвинтар)"), hud.AlertLabel.Text);
        if (body is null) return;
        cam.CenterOn(Units.ToScreen(body.Position));
        await Shot("33e_body");

        // The cemetery, built by the button (creative: at once).
        if (FindFreeSpot(world, "cemetery", body.Position) is not { } at) { Fail("cemetery spot", "no free ground"); return; }
        cam.CenterOn(Units.ToScreen(at));
        await Frames(3);
        await ClickButton("build:cemetery");
        await ClickWorld(at);
        await Step();
        await CancelTool();
        var yard = world.Buildings.FirstOrDefault(b => b.DefId == "cemetery");
        Check("a cemetery is laid out", yard is not null);
        if (yard is null) return;
        var props = view.DecorUpdates;
        var carried = await StepTill(() => body.Carried, 9000);
        await Step(10);
        await Frames(3);
        Check("somebody carries the body", carried && view.Bodies.TryGetValue(dead.Id, out var arms) && arms.Carried, $"{body.Bearer}");
        cam.CenterOn(view.Bodies.TryGetValue(dead.Id, out var where) ? where.Position : Units.ToScreen(at));
        await Shot("33f_carried");
        var buried = await StepUntil(() => world.GetState(yard.Id)!.Graves.Count == 1, 9000);
        await Frames(15);
        Check("the dead one is buried", buried && !view.Bodies.ContainsKey(dead.Id) && view.DecorUpdates > props, $"{world.BodyCount} bodies");
        cam.CenterOn(Units.ToScreen(yard.Position));
        await Frames(3);
        await ClickWorld(yard.Position + new Vec2(0, 3));
        await Frames(15);
        CheckMemorialText(world, yard);
        Check("the cemetery names who lies there", hud.InfoText.Contains("Могил: 1") && hud.InfoText.Contains($"{dead.Name}, {AgeWords.Years(world.GetState(yard.Id)!.Graves[0].Age ?? -1)}") && hud.InfoText.Contains("виснаження"), hud.InfoText);
        await Shot("33g_cemetery");
        await CancelTool();
    }

    /// <summary>The panel of one who was at the graves on the day of memory says so.</summary>
    private void CheckMemorialText(GameWorld world, Settlement.Simulation.Buildings.Building yard)
    {
        var s = world.Settlers.First();
        var before = s.MemorialDay;
        s.MemorialDay = world.Day;
        Check("the panel tells of the day of memory", Settlement.Presentation.Interface.WoundText.Of(world, s).Contains("день пам'яті")
            && MemorialRules.Graveyards(world).Contains(yard));
        s.MemorialDay = before;
    }

    /// <summary>Only the dead, the bell and the sound, in a new creative game (--bell).</summary>
    private async Task BellAlone()
    {
        await Frames(5);
        await ClickButton("menu:creative");
        await Frames(5);
        _main.Sim.Clock.Pause();
        await CheckTheDead(_main.Sim.World);
        // Stores filled to the brim, as in the long game.
        foreach (var (_, storage) in _main.Sim.World.Storages()) storage.Add("wood", storage.FreeSpace);
        await CheckTheBell(_main.Sim.World);
        // Homes for everybody.
        var world = _main.Sim.World;
        for (var i = 0; i < 3; i++)
        {
            if (FindFreeSpot(world, "house", world.Map.StartPosition) is not { } at) break;
            _main.Camera.CenterOn(Units.ToScreen(at));
            await Frames(3);
            await ClickButton("build:house");
            await ClickWorld(at);
            await Step();
            await CancelTool();
        }
        await CheckFamilies(world);
    }

    /// <summary>A wedding, a birth and a small child in the picture and the panel (realism stage С3). The test itself promises the couple and sets the hour of birth.</summary>
    private async Task CheckFamilies(GameWorld world)
    {
        var (view, hud, cam) = (_main.WorldView, _main.Hud, _main.Camera);
        await CancelTool();
        await StepUntil(() => world.EnemyCount == 0, 6000);
        bool Fit(Settler s) => !s.IsSoldier && s.Embassy is null && s.Wound is null && s.Disease is null && FamilyRules.MayMarry(world, s);
        var bride = world.Settlers.LastOrDefault(s => s.Sex == Sex.Female && Fit(s));
        var groom = world.Settlers.LastOrDefault(s => s.Sex == Sex.Male && Fit(s) && (bride is null || !FamilyRules.AreKin(s, bride)));
        if (bride is null || groom is null) { Fail("families: a couple", $"{world.SettlerCount} people"); return; }
        (bride.Betrothed, groom.Betrothed, bride.Grief, groom.Grief) = (groom.Id.Value, bride.Id.Value, 0, 0);
        bride.WeddingDay = groom.WeddingDay = world.Day + 1;
        Check("the panel tells of the promise", FamilyText.Lines(world, bride).Contains($"Заручини: {groom.Name}, весілля завтра"), FamilyText.Lines(world, bride));
        var ticksPerDay = (int)(world.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond);
        var wed = await StepUntil(() => bride.Spouse == groom.Id.Value, ticksPerDay * 3);
        Check("the promised marry", wed && groom.Spouse == bride.Id.Value, $"day {world.Day}, enemies {world.EnemyCount}");
        var danced = await StepTill(() => bride.Activity == SettlerActivity.Celebrating && bride.CurrentStep?.Kind == StepKind.Celebrate, ticksPerDay);
        await Step(20); // she has come to a stop
        var zoomBefore = cam.Zoom;
        cam.Zoom = new Vector2(3.5f, 3.5f);
        cam.CenterOn(Units.ToScreen(bride.Position));
        await Frames(15);
        Check("the bride dances at her wedding", danced && PeopleSprites.Look.AnimationNames[view.GetSettlerView(bride.Id)!.Action.Anim] == "dance", $"{bride.Activity}");
        var decor = view.Wedding.Select(v => v.Piece).ToList();
        Check("an arch and a table stand at the wedding", world.Wedding is { } day && decor.Contains(WeddingPiece.Arch) && decor.Contains(WeddingPiece.Table)
            && decor.Contains(WeddingPiece.Bonfire) == day.Feast && view.Wedding.All(v => v.Ground.DistanceTo(day.Place) < 6.5), string.Join(", ", decor));
        await Shot("33h_wedding");
        cam.CenterOn(Units.ToScreen(world.Wedding!.Place));
        await Frames(10);
        await Shot("33h_wedding_place");
        cam.Zoom = zoomBefore;

        // The hour of birth has come.
        (bride.DueAt, bride.ExpectsFrom) = (0, groom.Id.Value);
        Settler? child = null;
        for (var i = 0; i < 5 && child is null; i++)
        {
            await StepUntil(() => bride.DueAt is null, 400);
            child = world.Settlers.LastOrDefault(s => s.Mother == bride.Id.Value);
            if (child is null && world.GetSettler(bride.Id) is not null) bride.DueAt = 0; // a hard birth; once more
        }
        await Frames(15);
        if (child is null) { Fail("a child is born", "none"); return; }
        Check("a child is born to them", child.Father == groom.Id.Value && child.Nursed && world.AgeOf(child) == 0);
        Check("a baby in arms is not drawn", view.GetSettlerView(child.Id) is not { Visible: true });
        Check("the panel names the child", FamilyText.Lines(world, groom).Contains($"Діти: {child.Name} (0)"), FamilyText.Lines(world, groom));

        // A cradle stands in the opened house while the baby is small.
        await StepUntil(() => child.Home is not null, ticksPerDay);
        if (child.Home is null && bride.Home is { } full)
        {
            // The long game's village has no bed left; this birth was the test's own doing, so the test makes room as well.
            child.Home = full;
            world.GetState(full)!.Residents.Add(child.Id);
        }
        if (child.Home is { } home && view.GetBuildingView(home) is { } house && house.CanOpen)
        {
            view.OpenEverything = true;
            var there = await WaitFor(() => house.Open >= 1 && house.Furniture.Any(f => f.Item.Id == "cradle"), 5);
            Check("a cradle stands in the baby's home", there && house.Furniture.Count(f => f.Item.Id == "bed") == world.GetState(home)!.Residents.Count(id => world.GetSettler(id) is { Nursed: false }),
                string.Join(", ", house.Furniture.Select(f => f.Item.Id)));
            cam.CenterOn(Units.ToScreen(world.GetBuilding(home)!.Position));
            cam.Zoom = new Vector2(3.5f, 3.5f);
            await Frames(15);
            await Shot("33h_cradle");
            cam.Zoom = zoomBefore;
            view.OpenEverything = false;
        }
        else Fail("a cradle stands in the baby's home", $"home {child.Home}");

        // Six years later, for this child alone.
        child.Born -= 6 * world.Defs.Population.Life.DaysPerYear;
        child.Nursed = false;
        await Step(10);
        await Frames(15);
        var small = view.GetSettlerView(child.Id)!;
        var grown = view.GetSettlerView(groom.Id)!;
        Check("a child is drawn smaller", small.Size is > 0.5 and < 0.75 && small.Person.HeightScale < grown.Person.HeightScale * 0.85, $"{small.Size}, {small.Person.HeightScale} / {grown.Person.HeightScale}");
        // A click among people picks the one nearest to it, so nobody may stand close by.
        bool Alone(Settler s) => world.Settlers.All(o => o.Id == s.Id || o.Position.DistanceTo(s.Position) > 2);
        var outside = await StepUntil(() => small.Visible && small.Presence > 0.99 && !child.Sheltered && child.Activity != SettlerActivity.Resting && Alone(child), ticksPerDay * 3, 5);
        cam.CenterOn(Units.ToScreen(child.Position));
        await Frames(5);
        cam.Zoom = new Vector2(3.5f, 3.5f);
        await Frames(3);
        if (outside) await ClickScreen(small.GetGlobalTransformWithCanvas().Origin);
        await WaitFor(() => hud.InfoText.Contains(FamilyText.Who(world, child)), 3);
        Check("a click on the child tells who it is", hud.InfoText.Contains(FamilyText.Who(world, child)) && world.AgeOf(child) is (5 or 6) && hud.InfoText.Contains("Батьки: "), hud.InfoText);
        await Shot("33i_child");
        // Play is for fair days in health and peace; the sky is not in the test's hands, so it waits long enough.
        (child.Grief, child.Disease) = (0, null);
        var played = await StepUntil(() => child.CurrentStep?.Kind == StepKind.Play && child.StepStarted && small.Presence > 0.99, ticksPerDay * 6, 5);
        await Step(2); // the tick in which it comes and begins still counts as walking
        cam.CenterOn(Units.ToScreen(child.Position));
        await Frames(15);
        Check("the child plays about the house", played && PeopleSprites.Look.AnimationNames[small.Action.Anim] == "play" && _main.Tools.InsideOf(child.Id) is null, $"{child.Activity} {played} {PeopleSprites.Look.AnimationNames[small.Action.Anim]} {_main.Tools.InsideOf(child.Id)} {child.CurrentStep?.Kind} {child.StepStarted}, {world.Weather.Id}, enemies {world.EnemyCount}");
        await Shot("33j_play");
        await CheckTrades(world, groom, child);
        await CheckOldAge(world, groom, child);
        cam.Zoom = zoomBefore;
        await CancelTool();
    }

    /// <summary>The top bar tells that the woodcutters' forest is gone. The trees are hidden from the reckoning for a moment while the game stands still, then put back.</summary>
    private async Task CheckForestWarning(GameWorld world)
    {
        var deposits = world.Map.Deposits;
        if (ForestRules.Of(world) is null) { Fail("the top bar warns of the forest running out", "no woodcutter"); return; }
        const string words = "Ліс закінчується";
        Check("no word of the forest while it lasts", _main.Hud.AlertLabel.Text.Contains(words) == (ForestRules.RunsOutIn(world) is not null), _main.Hud.AlertLabel.Text);
        var was = new List<(int X, int Y, int Resource, int Amount)>();
        for (var y = 0; y < deposits.Height; y++)
            for (var x = 0; x < deposits.Width; x++)
                if (deposits.HasDeposit(x, y)) was.Add((x, y, deposits.ResourceAt(x, y), deposits.AmountAt(x, y)));
        foreach (var d in was) deposits.Clear(d.X, d.Y);
        await Frames(40);
        Check("the top bar warns of the forest running out", world.Creative.Enabled || _main.Hud.AlertLabel.Text.Contains(words), _main.Hud.AlertLabel.Text);
        foreach (var d in was) deposits.Set(d.X, d.Y, d.Resource, d.Amount);
        await Frames(40);
    }

    /// <summary>A master, its family's name and a pupil at a lesson (realism stage С3). The skill and the child's years are given by the test, the rest the game does.</summary>
    private async Task CheckTrades(GameWorld world, Settler father, Settler child)
    {
        var (view, hud, cam) = (_main.WorldView, _main.Hud, _main.Camera);
        var ticksPerDay = (int)(world.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond);
        // The builders' trade is taught at home, so no workplace is needed.
        var skill = world.Defs.ConstructionSkill!;
        father.Skills.Clear();
        father.Skills[skill.Id] = world.Defs.Skills.MasterDays;
        if (father.Workplace is { } work)
        {
            world.GetState(work)!.Workers.Remove(father.Id);
            father.Workplace = null;
        }
        child.Born = world.Day - 11 * world.Defs.Population.Life.DaysPerYear;
        child.Teacher = father.Id.Value;
        await StepUntil(() => ClanRules.Of(world, child) is not null && ClanRules.Of(world, father) is not null, ticksPerDay * 2);
        Check("a master's family has a name", ClanRules.Of(world, father) is { } clan && ClanRules.Of(world, child) == clan && world.EventLog.Any(e => e.EventId == "clan" && e.Text.Contains(ClanRules.Family(world, clan))), SkillText.Lines(world, father));
        // The day's hiring may have given the father a place in another trade; the lessons are the same.
        (child.NextLessonAt, child.Grief, child.Disease) = (0, 0, null);
        var small = view.GetSettlerView(child.Id)!;
        var learns = await StepUntil(() =>
        {
            // A village with no firewood in winter falls ill, and the sick neither teach nor learn: not what is tested.
            (child.Grief, child.Disease, father.Disease, father.Wound) = (0, null, null, null);
            return child.CurrentStep?.Kind == StepKind.Learn && child.StepStarted;
        }, ticksPerDay * 6, 5);
        var place = child.CurrentStep?.Building;
        cam.CenterOn(Units.ToScreen(child.Position));
        await Frames(15);
        Check("a pupil has its lesson indoors, at the master's", learns && place is { } at && _main.Tools.InsideOf(child.Id) == at, $"{child.Activity} {place}, day {world.Day}, next lesson {child.NextLessonAt:0.00}, father {father.Activity} {father.Workplace} {father.Home}, {world.Weather.Id}, enemies {world.EnemyCount}, {SkillText.Lines(world, child)}");
        await Shot("33k_lesson");
        await StepUntil(() => small.Visible && _main.Tools.InsideOf(child.Id) is null && !child.Sheltered
            && world.Settlers.All(o => o.Id == child.Id || o.Position.DistanceTo(child.Position) > 2), ticksPerDay * 3, 5);
        cam.CenterOn(Units.ToScreen(child.Position));
        await Frames(5);
        await ClickScreen(small.GetGlobalTransformWithCanvas().Origin);
        await WaitFor(() => hud.InfoTitle.Text.Contains(child.Name) && hud.InfoText.Contains("Рід: "), 3);
        Check("the panel tells the trade, the teacher and the family", hud.InfoTitle.Text.Contains(ClanRules.FullName(world, child)) && hud.InfoText.Contains("Ремесло: ") && hud.InfoText.Contains($"Вчиться ремесла: {father.Name}") && hud.InfoText.Contains("Рід: "),
            $"{hud.InfoTitle.Text} | {hud.InfoText}");
        await Shot("33l_pupil");

        // A great deed gives the whole family another name.
        var before = ClanRules.Family(world, ClanRules.Of(world, father)!);
        father.Deeds["peace"] = 1;
        await StepUntil(() => ClanRules.Of(world, father)?.Deed == "peace", ticksPerDay * 2);
        await WaitFor(() => hud.InfoText.Contains("Прізвище за укладений мир"), 3); // the panel follows a fifth of a second behind
        var after = ClanRules.Family(world, ClanRules.Of(world, father)!);
        Check("a great deed renames the family", after != before && hud.InfoTitle.Text.Contains(ClanRules.FullName(world, child)) && small.PersonName == ClanRules.FullName(world, child) && hud.InfoText.Contains("Прізвище за укладений мир")
            && world.EventLog.Any(e => e.EventId == "clan" && e.Text.Contains($"Рід {before} тепер звуть {after}")), $"{before} {after} | {hud.InfoTitle.Text} | {hud.InfoText}");
        await Shot("33m_deed");
    }

    /// <summary>A grandfather's last days in bed and his place in the family tree, a nickname (realism stage С3). The test gives him the years and the grandchild, the game does the rest.</summary>
    private async Task CheckOldAge(GameWorld world, Settler father, Settler child)
    {
        var (view, hud, cam) = (_main.WorldView, _main.Hud, _main.Camera);
        var ticksPerDay = (int)(world.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond);
        // Anybody grown up will do: the test heals it and finds it a bed; an old soldier is retired by the game itself.
        Settler? Somebody() => world.Settlers.Where(s => s is { Embassy: null, Carrier: null } && s.Id != father.Id && s.Id != child.Id && s.Id.Value != father.Spouse && !FamilyRules.IsChild(world, s))
            .OrderBy(s => s.IsSoldier).ThenBy(s => s.Home is null).ThenBy(s => s.Sex).ThenBy(s => s.Id.Value).FirstOrDefault();
        await StepUntil(() => Somebody() is not null, ticksPerDay);
        if (Somebody() is not { } old) { Fail("old age: somebody grown up", $"{world.SettlerCount} people"); return; }
        (old.Wound, old.Disease, old.Health) = (null, null, 1);
        if (old.Home is null && father.Home is { } roof)
        {
            old.Home = roof;
            world.GetState(roof)!.Residents.Add(old.Id);
        }
        if (old.Sex == Sex.Male) father.Father = old.Id.Value; else father.Mother = old.Id.Value;
        old.Lame = true;
        old.Nickname = new Nickname("lame", 0);
        old.Born = world.Day - (world.Defs.Population.OldAge.Lifespan[0] - 1) * world.Defs.Population.Life.DaysPerYear;
        _main.Tools.SelectSettler(old.Id);
        await Step(20);
        await WaitFor(() => hud.InfoText.Contains("Старість:"), 3);
        Check("the panel tells what old age does and the nickname", hud.InfoText.Contains("Старість: хода повільніша") && hud.InfoText.Contains($"Прізвисько: {NicknameRules.Text(world, old)}, бо кульгає") && hud.InfoText.Contains("Родовід"), hud.InfoText);
        await Shot("33n_old");
        old.Born = world.Day - (world.Defs.Population.OldAge.Lifespan[1] + 1) * world.Defs.Population.Life.DaysPerYear;
        await StepUntil(() => old.FadesUntil is not null, 200);
        Check("the last days are told beforehand", old.FadesUntil is not null && world.EventLog.Any(e => e.EventId == "fading" && e.Text.Contains(old.Name)), $"{old.Born} {world.Day}");
        var lies = await StepUntil(() => old.Activity == SettlerActivity.Fading && _main.Tools.InsideOf(old.Id) == old.Home, ticksPerDay * 2, 10);
        if (old.Home is not { } bed) { Fail("the old one lies in bed at home", "no home"); return; }
        cam.CenterOn(Units.ToScreen(world.GetBuilding(bed)!.Position));
        view.OpenEverything = true;
        await WaitFor(() => view.GetBuildingView(bed) is { Open: >= 1 }, 5);
        await WaitFor(() => hud.InfoText.Contains("Доживає останні дні"), 3);
        await Frames(15);
        Check("the old one lies in bed at home", lies && hud.InfoText.Contains("Доживає останні дні"), $"{old.Activity} {old.Health} | {hud.InfoText}");
        await Shot("33o_fading");
        // Its grown child comes to the bed; what is in the way of that in this village (illness, raiders) is not what is tested.
        var parted = await StepUntil(() =>
        {
            father.Disease = null;
            return old.Farewells.Contains(father.Id.Value);
        }, ticksPerDay * (int)world.Defs.Population.OldAge.FadingDays, 10);
        await WaitFor(() => hud.InfoText.Contains("Приходили попрощатися"), 3);
        Check("the family comes to say goodbye", parted && hud.InfoText.Contains("Приходили попрощатися") && hud.InfoText.Contains(father.Name), $"{father.Activity}, enemies {world.EnemyCount} | {hud.InfoText}");
        await Shot("33q_farewell");
        view.OpenEverything = false;
        var gone = await StepUntil(() =>
        {
            if (world.GetSettler(old.Id) is null) return true;
            (old.ToolLife, father.ToolLife) = (world.Defs.Population.ToolLifetime / 2, 0); // something to leave, and somebody in want of it
            return false;
        }, ticksPerDay * (int)(world.Defs.Population.OldAge.FadingDays + 2), 10);
        Check("old age takes the old one", gone && world.Ancestors.GetValueOrDefault(old.Id.Value)?.Cause == AgeRules.Cause && world.EventLog.Any(e => e.EventId == "died" && e.Text.Contains("старість")), $"{gone}");
        _main.Tools.SelectSettler(father.Id);
        await WaitFor(() => hud.InfoText.Contains("Спадок від"), 3);
        Check("the tools of the dead go to the child", father.HasTools && hud.InfoText.Contains($"Спадок від {old.Name}: інструменти") && world.EventLog.Any(e => e.EventId == "heirloom" && e.Text.Contains(father.Name)), hud.InfoText);
        _main.Tools.SelectSettler(child.Id);
        await WaitFor(() => hud.InfoText.Contains("†"), 3);
        Check("the grandchild's family tree remembers", hud.InfoText.Contains($"Діди й баби: †{old.Name}") && hud.InfoText.Contains("Як рід дістав прізвище:"), hud.InfoText);
        foreach (var scroll in _main.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>().Where(x => x.IsVisibleInTree())) scroll.ScrollVertical = 100000;
        await Frames(5);
        await Shot("33p_tree");
        await CheckCouncil(world);
    }

    /// <summary>Three respected old people sit in council and the settlement is told that it ages (С3). Their years are given and taken back by the test.</summary>
    private async Task CheckCouncil(GameWorld world)
    {
        var hud = _main.Hud;
        var ticksPerDay = (int)(world.Defs.Calendar.SecondsPerDay * _main.Sim.Clock.TicksPerSecond);
        var rules = world.Defs.Population.OldAge;
        var chosen = world.Settlers.Where(s => s is { IsSoldier: false, Embassy: null } && !FamilyRules.IsChild(world, s)).OrderBy(s => s.Id.Value).Take(rules.CouncilSize).Select(s => (Who: s, s.Born)).ToList();
        foreach (var (s, _) in chosen)
        {
            s.Born = world.Day - (rules.From + 1) * world.Defs.Population.Life.DaysPerYear;
            s.Deeds.TryAdd("orphan", 1);
        }
        var sits = await StepUntil(() => world.HasCouncil, ticksPerDay * 2);
        await ClickButton("stats");
        await WaitFor(() => hud.StatsBody.Text.Contains("Рада старійшин"), 3);
        Check("the respected old sit in council", sits && hud.StatsBody.Text.Contains("Рада старійшин") && world.EventLog.Any(e => e.EventId == "council" && e.Text.Contains("дослухається")), $"{chosen.Count} {sits} | {hud.StatsBody.Text}");
        await Shot("33r_council");
        await ClickButton("stats");
        foreach (var (s, born) in chosen)
        {
            s.Born = born;
            s.Deeds.Remove("orphan");
        }
    }

    /// <summary>A belfry built by its button tolls at a wolf pack, everybody in hearing hides; a neighbour carries the badly wounded (ideas after С2).</summary>
    private async Task CheckTheBell(GameWorld world)
    {
        var view = _main.WorldView;
        var hud = _main.Hud;
        var cam = _main.Camera;
        await CancelTool();
        if (hud.CreativePanel.Visible) await ClickButton("creative");
        await StepUntil(() => world.EnemyCount == 0, 6000);
        // Two who have claimed nothing, so their plans may be replaced.
        List<Settler> Free() => world.Settlers.Where(s => s is { IsSoldier: false, Embassy: null, Hiding: false, Disease: null, Wound: null, HasCargo: false, Reservations.Count: 0 }).OrderBy(s => s.Id.Value).ToList();
        await StepUntil(() => Free() is { Count: > 1 } two && two[0].Position.DistanceTo(two[1].Position) is > 3 and < 60, 6000);
        var people = Free();
        if (people.Count < 2) { Fail("the bell: people", $"{people.Count}"); return; }

        // The badly wounded: lying, then in a neighbour's arms (carried by hand here: the way to a healer is for the unit tests).
        var (bearer, hurt) = (people[0], people[1]);
        // Open ground some way off, where one can walk.
        if (FindFreeSpot(world, "house", hurt.Position + new Vec2(25, 0)) is not { } to) { Fail("the bell: where to carry", "no free ground"); return; }
        foreach (var s in new[] { bearer, hurt })
        {
            s.Plan.Clear();
            (s.StepIndex, s.Path, s.StepStarted, s.Timer) = (0, null, false, 0);
        }
        hurt.Wound = new Wound { DaysLeft = 5, Worst = 0.3, Cause = "wolf" };
        hurt.Health = 0.4;
        bearer.Reservations.Add(new Reservation(ReservationKind.Rescue) { Amount = hurt.Id.Value });
        bearer.Plan.Add(new TaskStep(StepKind.MoveTo) { Point = hurt.Position, Activity = SettlerActivity.FetchingWounded });
        bearer.Plan.Add(new TaskStep(StepKind.LiftWounded) { Amount = hurt.Id.Value, Activity = SettlerActivity.FetchingWounded });
        bearer.Plan.Add(new TaskStep(StepKind.MoveTo) { Point = to, Activity = SettlerActivity.CarryingWounded });
        bearer.Plan.Add(new TaskStep(StepKind.LayWounded) { Amount = hurt.Id.Value, Activity = SettlerActivity.CarryingWounded });
        await Step(2);
        await Frames(3);
        var lies = view.GetSettlerView(hurt.Id)!;
        Check("the badly wounded lie and wait", hurt.Carrier is not null || lies is { Lying: true, InArms: false }, $"{hurt.Activity} {lies.Lying}");
        var carried = await StepTill(() => hurt.Carrier == bearer.Id, 3000);
        await Step(3);
        await Frames(3);
        Check("a neighbour carries the wounded", carried && lies is { Lying: true, InArms: true, Visible: true }
            && lies.Position.DistanceTo(view.GetSettlerView(bearer.Id)!.Position) < 2, $"{carried} {bearer.Activity} {hurt.Activity}");
        cam.CenterOn(lies.Position);
        await Shot("33h_wounded_carried");
        await StepUntil(() => hurt.Carrier is null, 3000);
        await Step(3);
        await Frames(3);
        Check("set down, the wounded one is on its feet again", !lies.InArms);
        (hurt.Wound, hurt.Health) = (null, 1);

        // The bell.
        if (FindFreeSpot(world, "belfry", world.Map.StartPosition) is not { } at) { Fail("belfry spot", "no free ground"); return; }
        cam.CenterOn(Units.ToScreen(at));
        await Frames(3);
        await ClickButton("build:belfry");
        await ClickWorld(at);
        await Step();
        await CancelTool();
        var belfry = world.Buildings.FirstOrDefault(b => b.DefId == "belfry");
        Check("a belfry is built", belfry is not null);
        if (belfry is null) return;
        await Frames(3);
        var bell = view.GetBuildingView(belfry.Id)!.Bell;
        Check("its bell hangs still", bell is { Tolling: false, Angle: 0, Visible: true });
        await ClickButton("creative");
        await TapKey(Key.F9);
        await ClickButton("event:wolves");
        await TapKey(Key.F9);
        await ClickButton("creative");
        var tolls = await StepUntil(() => AlarmRules.Tolls(world, belfry.Id), 3000);
        await Step(4);
        await Frames(15);
        Check("the bell tolls and swings", tolls && bell is { Tolling: true }, $"enemies at {string.Join(", ", world.Enemies.Select(e => $"{e.Position.DistanceTo(belfry.Position):0} m"))}");
        Check("the top bar tells of the bell", hud.AlertLabel.Text.Contains("Дзвін б'є на сполох"), hud.AlertLabel.Text);
        var hear = world.Settlers.Where(s => !s.IsSoldier && s.Embassy is null && s.Carrier is null && AlarmRules.Hears(world, [belfry], s.Position)).ToList();
        Check("everybody who hears it runs home", hear.Count > 0 && hear.All(s => s.Activity == SettlerActivity.Hiding || s.Hiding), $"{hear.Count(s => s.Activity != SettlerActivity.Hiding)} of {hear.Count} do not");
        // A faction's party walking past takes the click, so it is let by first.
        await StepUntil(() => world.Diplomacy.Parties.All(p => p.Position.DistanceTo(at) > 8), 6000, 20);
        cam.CenterOn(Units.ToScreen(at));
        await Frames(3);
        await ClickWorld(at);
        await Frames(15);
        Check("the panel of the belfry says how far it is heard", hud.InfoText.Contains("чути на") && hud.InfoText.Contains("Б'є на сполох"), hud.InfoText);
        await Shot("33i_bell");
        await CancelTool();
        var tolled = _main.Sound.Started.GetValueOrDefault("bell");
        Check("while the game is paused the bell is not heard", tolled == 0, $"{tolled}");
        _main.Sim.Clock.Resume();
        var most = 0f;
        var rang = await RealTime(() =>
        {
            most = Math.Max(most, Math.Abs(bell?.Angle ?? 0));
            return _main.Sound.Started.GetValueOrDefault("bell") >= tolled + 2;
        }, 12);
        Check("and it swings", most > 0.2f, $"{most:0.00}");
        _main.Sim.Clock.Pause();
        Check("the bell is heard", rang, $"{_main.Sound.Started.GetValueOrDefault("bell") - tolled} strokes");
        foreach (var e in world.Enemies.ToList()) e.Leaving = true;
        await StepUntil(() => world.EnemyCount == 0, 6000);
        await CheckSound(world);
    }

    /// <summary>Stages Z1..Z4: work is heard with the tool, and only while somebody works; a pause silences the settlement. Whether it is pleasant, no test can tell.</summary>
    private async Task CheckSound(GameWorld world)
    {
        var sound = _main.Sound;
        var view = _main.WorldView;
        var clock = _main.Sim.Clock;
        Check("every sound is there", sound.Loaded && sound.Missing.Count == 0, string.Join(", ", sound.Missing));
        (BlowRule Blow, SettlerView View)? Worker()
        {
            foreach (var s in world.Settlers)
                if (view.GetSettlerView(s.Id) is { } v && s.Position.DistanceTo(s.PreviousPosition) < 1e-6
                    && sound.Look.Blow(PeopleSprites.Look.AnimationNames[v.Action.Anim], s.CurrentStep?.Building is { } b ? world.GetBuilding(b)?.DefId : null) is { } blow)
                    return (blow, v);
            return null;
        }
        // A woodcutter with trees at hand, no limit and room in the stores: somebody surely works.
        foreach (var (_, storage) in world.Storages())
            foreach (var r in world.Defs.Resources)
                if (storage.Available(r.Id) / 2 is > 0 and var half) storage.TakeUnreserved(r.Id, half);
        if (FindWoodcutterSpot(world) is { } lodge)
        {
            _main.Sim.Enqueue(new PlaceBuildingCommand("woodcutter", lodge, 0));
            await Step(2);
            foreach (var b in world.Buildings.Where(b => b.DefId == "woodcutter").ToList()) _main.Sim.Enqueue(new SetStockLimitCommand(b.Id, null));
        }
        if (!await StepUntil(() => Worker() is not null, 9000, every: 20) || Worker() is not { } found)
        {
            Fail("the sound of work", "nobody strikes a blow: " + string.Join(", ", world.Settlers.Select(s => $"{s.Activity} {s.CurrentStep?.Kind}"))
                + "; " + string.Join(", ", world.Buildings.Where(b => b.DefId == "woodcutter").Select(b => $"woodcutter {world.GetState(b.Id)!.Status} {world.GetState(b.Id)!.Workers.Count}")));
            return;
        }
        _main.Camera.Zoom = Vector2.One;
        _main.Camera.CenterOn(found.View.Position);
        await Frames(3);
        int Blows() => sound.Look.Blows.Select(b => b.Sound).Distinct().Sum(b => sound.Started.GetValueOrDefault(b));
        var before = Blows();
        clock.Resume();
        var heard = await RealTime(() => Blows() > before && sound.LoopPlays("wind") && sound.LoopPlays("crowd"), 15);
        Check("work, wind and the hum of people are heard", heard, $"{found.Blow.Sound}: {Blows() - before} blows, wind {sound.LoopPlays("wind")}, crowd {sound.LoopPlays("crowd")}");
        _main.Menus.Show(GameMenus.Screen.Game);
        Check("an open menu silences the settlement too", await RealTime(() => !sound.LoopPlays("crowd"), 8) && sound.LoopPlays("wind"));
        _main.Menus.Show(GameMenus.Screen.None);
        await RealTime(() => sound.LoopPlays("crowd"), 8);
        clock.Pause();
        await RealTime(() => !sound.LoopPlays("crowd"), 8);
        before = Blows();
        await RealTime(() => false, 1.5);
        Check("a pause silences the settlement, not the wind", Blows() == before && !sound.LoopPlays("crowd") && sound.LoopPlays("wind"),
            $"{Blows() - before} blows, crowd {sound.LoopPlays("crowd")}, wind {sound.LoopPlays("wind")}");
        Check("sound takes little of a frame", sound.LastMs < 3, $"{sound.LastMs:0.00} ms");
    }

    /// <summary>Lets real time pass until something holds, so many seconds at most.</summary>
    private async Task<bool> RealTime(Func<bool> condition, double seconds)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds > seconds) return false;
            await Frames(1);
        }
        return true;
    }

    /// <summary>By night: a pack whose eyes shine, and a troll with a tree or a rock (stages В2, В3). The last thing in this game: they stay in it.</summary>
    private async Task CheckNightThreats(GameWorld world)
    {
        var view = _main.WorldView;
        var hud = _main.Hud;
        await CancelTool();
        if (!hud.CreativePanel.Visible) await ClickButton("creative");
        for (var i = 0; i < 6 && world.Creative.TimeOfDay != Settlement.Core.Defs.DayPhase.Night; i++)
        {
            await ClickButton("cr:time");
            await Step();
        }
        await TapKey(Key.F9);
        await ClickButton("event:wolves");
        await ClickButton("event:troll");
        await TapKey(Key.F9);
        await Step(12);
        await ClickButton("creative");
        await Frames(3);
        var wolves = world.Enemies.Where(e => e.DefId == "wolf").Select(e => view.GetEnemyView(e.Id)).ToList();
        Check("wolves' eyes shine by night", wolves.Count > 0 && wolves.All(v => v is { EyeGlow: > 0.8f }), string.Join(", ", wolves.Select(v => v?.EyeGlow)));
        var troll = world.Enemies.FirstOrDefault(e => e.DefId == "troll");
        var drawn = troll is null ? null : view.GetEnemyView(troll.Id);
        Check("the troll is drawn as a giant with a weapon", drawn is { Beast.Look: { Shape: Settlement.Presentation.Beasts.BeastShape.Giant, Weapons.Count: > 1 }, BeastAction: "walk", EyeGlow: 0 }
            && wolves.All(v => drawn.FigureHeight > v!.FigureHeight * 2), $"{drawn?.BeastAction} {drawn?.FigureHeight}");
        if (troll is null || drawn is null) return;
        _main.Camera.CenterOn(drawn.Position);
        await Frames(3);
        await ClickWorld(Units.ToWorld(drawn.Position - new Vector2(0, drawn.FigureHeight * 0.6f)));
        await Frames(15);
        Check("a click on the troll's chest selects it", _main.Tools.SelectedEnemy == troll.Id && hud.InfoTitle.Text == "Троль", $"{_main.Tools.SelectedEnemy} {hud.InfoTitle.Text}");
        await Shot("33a_night_troll");
        await CancelTool();
        if (world.Enemies.FirstOrDefault(e => e.DefId == "wolf") is { } wolf) _main.Camera.CenterOn(Units.ToScreen(wolf.Position));
        await Shot("33b_night_wolves");

        // From afar: who they are and how many of each.
        var cam = _main.Camera;
        var zoom = cam.Zoom;
        cam.Zoom = new Vector2(cam.MinZoom, cam.MinZoom);
        await Frames(4);
        var marks = view.FarMarks.Enemies;
        Check("from afar the marks tell the kinds of enemies", marks.Sum(m => m.Count) == world.EnemyCount
            && marks.SelectMany(m => m.Kinds).Where(k => k.Kind == "wolf").Sum(k => k.Count) == wolves.Count && marks.Any(m => m.Kinds.Any(k => k.Kind == "troll")),
            string.Join("; ", marks.Select(m => string.Join(", ", m.Kinds))));
        await Shot("33c_far_enemies");
        cam.Zoom = zoom;
        // An enemy behind a house shows as a reddish shape over it (the test puts a wolf there).
        var hidden = false;
        if (world.Enemies.FirstOrDefault(e => e.DefId == "wolf") is { } lurker)
            foreach (var b in world.Buildings.Where(b => world.GetState(b.Id)?.Site is null).Take(12).ToList())
            {
                for (var d = 1.5; d < 5 && !hidden; d += 0.5)
                {
                    lurker.Position = lurker.PreviousPosition = b.Position - new Vec2(d, d);
                    await Step();
                    hidden = view.GetEnemyView(lurker.Id) is { } lv && view.XRay.Foes.Contains(lv);
                }
                if (hidden) break;
            }
        Check("an enemy behind a building shows as a silhouette", hidden);
        cam.CenterOn(Units.ToScreen(world.GetEnemy(world.Enemies.First(e => e.DefId == "wolf").Id)!.Position));
        await Shot("33d_enemy_silhouette");
    }

    /// <summary>Bandits are drawn as people: weapons, facing, pose and a click on the figure (stage В1).</summary>
    private async Task CheckBandits(GameWorld world)
    {
        var view = _main.WorldView;
        var bandits = world.Enemies.Where(e => e.DefId == "bandit").ToList();
        var drawn = bandits.Select(e => view.GetEnemyView(e.Id)?.Person?.Weapon?.Id).ToList();
        Check("bandits are drawn as armed people", bandits.Count > 1 && drawn.All(x => x is not null) && drawn.Distinct().Count() > 1, string.Join(", ", drawn));
        if (bandits.Count == 0) return;
        await Frames(2);
        var walking = bandits.Where(Settlement.Presentation.People.EnemyLooks.IsMoving).ToList();
        var anims = Settlement.Game.View.PeopleSprites.Look.AnimationNames;
        Check("walking bandits face the way they go", walking.Count > 0 && walking.All(e => view.GetEnemyView(e.Id) is { } v
            && v.Facing == Settlement.Presentation.People.PersonAnimator.FacingOf(e.Position - e.PreviousPosition, v.Facing) && anims[v.Action.Anim] == "walk"),
            string.Join(", ", bandits.Select(e => $"{e.Id} {view.GetEnemyView(e.Id)?.Facing} {e.Position - e.PreviousPosition}")));
        // The one nearest the viewer: nobody of the band stands before it.
        var one = bandits.OrderByDescending(e => Units.ToScreen(e.Position).Y).First();
        _main.Camera.CenterOn(Units.ToScreen(one.Position));
        await Frames(3);
        var figure = view.GetEnemyView(one.Id)!;
        var chest = figure.Position - new Vector2(0, figure.FigureHeight * 0.6f);
        await ClickWorld(Units.ToWorld(chest));
        await Frames(5);
        Check("a click on a bandit's figure selects it", _main.Tools.SelectedEnemy == one.Id, $"{_main.Tools.SelectedEnemy}, wanted {one.Id}");
        await Shot("40_bandits");
        // The first of the band is its chief.
        var chief = bandits.FirstOrDefault(e => Settlement.Presentation.People.EnemyLooks.IsChief(world, e));
        if (chief is not null)
        {
            _main.Camera.CenterOn(Units.ToScreen(chief.Position));
            _main.Tools.SelectEnemy(chief.Id);
            await Frames(15);
        }
        Check("the band has a chief with his own name", chief is not null && _main.Hud.InfoTitle.Text == "Отаман"
            && view.GetEnemyView(chief.Id)!.FigureHeight >= bandits.Max(e => view.GetEnemyView(e.Id)!.FigureHeight) - 0.01f, _main.Hud.InfoTitle.Text);
        await CancelTool();
    }

    private async Task ClickWorld(Vec2 world, MouseButton button = MouseButton.Left) =>
        await ClickScreen(_main.Tools.WorldToScreen(world), button);

    private async Task ClickButton(string key)
    {
        // Building buttons live in category tabs: open the right tab first, as a player would.
        if (key.StartsWith("build:") && (!_main.Hud.Buttons.TryGetValue(key, out var shown) || !shown.IsVisibleInTree()))
        {
            var category = _main.Sim.World.Defs.Building(key["build:".Length..]).Category;
            await ClickButton("cat:" + category);
        }
        // Settings live in tabs too.
        if (_main.Menus.Settings.IsVisibleInTree() && _main.Menus.Settings.PageOf(key) is { } page && page != _main.Menus.Settings.Page) await ClickButton("tab:" + page);
        if ((!_main.Hud.Buttons.TryGetValue(key, out var button) && !_main.Menus.Buttons.TryGetValue(key, out button)) || !button.IsVisibleInTree())
        {
            Fail($"button '{key}'", "not found or hidden");
            return;
        }
        // A slow frame can re-lay the panel out between press and release, and a button only fires
        // when released over itself: click again (still with real input events) if it did not fire.
        // A disabled button never fires, so the retries are bounded.
        for (var parent = button.GetParent(); parent is not null; parent = parent.GetParent())
            if (parent is FitScroll scroll) { scroll.EnsureControlVisible(button); await Frames(1); } // a player would scroll to it
        var fired = false;
        void OnPressed() => fired = true;
        button.Pressed += OnPressed;
        for (var attempt = 0; attempt < 3 && !fired && IsInstanceValid(button) && button.IsVisibleInTree() && !button.Disabled; attempt++)
        {
            // Window coordinates: the interface scale setting stretches the canvas.
            await ClickScreen(GetViewport().GetFinalTransform() * button.GetGlobalRect().GetCenter());
            if (!fired) await Frames(2);
        }
        if (IsInstanceValid(button)) button.Pressed -= OnPressed;
        if (!fired && IsInstanceValid(button) && !button.Disabled)
            GD.Print($"  note: button '{key}' did not fire (at {button.GetGlobalRect()}, under the mouse: {GetViewport().GuiGetHoveredControl()?.GetPath()})");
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
