using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Presentation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// Screenshot tour for visual reviews: the whole map, each biome, transitions between biomes,
/// roads and the diorama edge. Started with: godot --path game -- --showcase --seed=N --shots=DIR.
/// Saves PNGs, prints "SHOWCASE ..." lines and quits. Not part of the automated test: it checks
/// nothing, it only shows.
/// </summary>
public partial class Showcase : Node
{
    private Main _main = null!;
    private string _dir = "";

    public override void _Ready()
    {
        _main = GetParent<Main>();
        var args = OS.GetCmdlineUserArgs();
        _dir = args.FirstOrDefault(a => a.StartsWith("--shots="))?["--shots=".Length..] ?? "showcase";
        _ = RunSafely(args);
    }

    /// <summary>A failure stops the showcase with a message instead of hanging until the timeout.</summary>
    private async Task RunSafely(string[] args)
    {
        try { await Run(args); }
        catch (Exception ex)
        {
            GD.PrintErr("SHOWCASE failed: " + ex);
            GetTree().Quit(1);
        }
    }

    private async Task Run(string[] args)
    {
        await Frames(5);
        var only = args.FirstOrDefault(a => a.StartsWith("--only="))?["--only=".Length..];
        var seedArg = args.FirstOrDefault(a => a.StartsWith("--seed="));
        var seed = seedArg is null ? 777UL : ulong.Parse(seedArg["--seed=".Length..]);
        _main.StartNewGame(seed, creative: true);
        var world = _main.Sim.World;
        var map = world.Map;
        _main.Sim.Clock.Pause();
        _main.Hud.Visible = false;
        GD.Print($"SHOWCASE terrain bake {_main.WorldView.Terrain.BakeMilliseconds:0} ms, texture {_main.WorldView.Terrain.TextureSize}");

        if (only == "buildings")
        {
            await Buildings(world);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        await Shot("map_whole", new Vec2(map.WorldWidth / 2, map.WorldHeight / 2), _main.Camera.MinZoom);
        await Shot("map_start", map.StartPosition, 0.6f);

        foreach (var (id, index) in world.Defs.Terrains.Select((t, i) => (t.Id, i)))
            if (Spot(map, c => c == index ? 1 : 0) is { } p) await Shot("biome_" + id, p, 1.2f);

        await Transition("transition_shore", map, world, "sand", "shallow_water");
        await Transition("transition_deep_water", map, world, "shallow_water", "deep_water");
        await Transition("transition_forest_edge", map, world, "grass", "forest");
        await Transition("transition_hills", map, world, "grass", "rock");
        await Transition("transition_mountain_foot", map, world, "rock", "mountain");

        await Nature(world, map);

        await Roads(world);

        await Buildings(world);

        // The near corner of the map shows the diorama edge.
        await Shot("diorama_corner", new Vec2(map.WorldWidth - 40, map.WorldHeight - 40), 1f);
        await Shot("diorama_edge", new Vec2(map.WorldWidth - 30, map.WorldHeight / 2), 0.8f);

        GD.Print("SHOWCASE done");
        GetTree().Quit(0);
    }

    /// <summary>Stage R3: close-ups of every biome's plants, the forest, a meadow, still and running water and the marsh.</summary>
    private async Task Nature(GameWorld world, TerrainMap map)
    {
        var flora = _main.WorldView.Flora;
        var water = _main.WorldView.Water;
        GD.Print($"SHOWCASE flora {flora.InstanceCount} plants ({flora.StandingCount} standing, {flora.GroundCount} ground), " +
                 $"atlas {flora.Atlas.Width}x{flora.Atlas.Height} in {flora.AtlasMilliseconds:0} ms, scatter {flora.ScatterMilliseconds:0} ms, " +
                 $"water {water.Bodies.Bodies.Count} bodies in {water.BakeMilliseconds:0} ms");
        foreach (var id in new[] { "forest", "grass", "sand", "rock", "mountain", "marsh" })
        {
            var index = world.Defs.TerrainIndexOf(id);
            if (Spot(map, c => c == index ? 1 : 0) is { } p) await Shot("close_" + id, p, 2.6f);
        }
        var forest = world.Defs.TerrainIndexOf("forest");
        if (Spot(map, c => c == forest ? 1 : 0) is { } deep) await Shot("forest_inside", deep, 3.6f);
        await Transition("forest_edge_close", map, world, "grass", "forest", 3.2f);
        var grass = world.Defs.TerrainIndexOf("grass");
        if (Spot(map, c => c == grass ? 1 : 0) is { } meadow) await Shot("meadow_close", meadow, 4f);

        // Water: a lake shore, the deep middle, a pond, a river and where it enters a lake.
        await Transition("water_lake_shore", map, world, "sand", "shallow_water", 2.4f);
        await Transition("water_shallows_deep", map, world, "shallow_water", "deep_water", 2f);
        if (water.Bodies.Bodies.Where(b => b.Kind == Settlement.Presentation.Terrain.WaterKind.Pond).OrderByDescending(b => b.Cells).FirstOrDefault() is { } pond)
            await Shot("water_pond", Centre(map, water, pond.Id), 3f);
        await Transition("water_river", map, world, "river", "grass", 2.6f);
        await Transition("water_river_mouth", map, world, "river", "shallow_water", 2.6f);
        await Transition("marsh_edge", map, world, "marsh", "grass", 2.6f);
    }

    private static Vec2 Centre(TerrainMap map, WaterView water, int body)
    {
        double sx = 0, sy = 0;
        var n = 0;
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            if (water.Bodies.BodyAt(x, y)?.Id != body) continue;
            sx += x;
            sy += y;
            n++;
        }
        return map.CellCenter((int)(sx / n), (int)(sy / n));
    }

    /// <summary>A small village with a crossing, a T-junction, bends and a country road leaving it.</summary>
    private async Task Roads(GameWorld world)
    {
        var sim = _main.Sim;
        (string Def, double X, double Y)[] buildings =
        [
            ("house", -13, -9), ("house", 13, -9), ("house", -13, 9), ("house", 13, 9),
            ("storehouse", -24, -10), ("well", 6, -6), ("house", 34, -10), ("bakery", 34, 10),
        ];
        (double X0, double Y0, double X1, double Y1)[] roads =
        [
            (-36, 0, 0, 0), (0, 0, 24, 0), (24, 0, 48, 2),        // main street
            (0, -30, 0, 0), (0, 0, 0, 32),                        // crossing street
            (24, 0, 24, -26), (-21, 0, -21, 24),                  // T-junctions
            (48, 2, 62, 12), (62, 12, 70, 26), (70, 26, 72, 44),  // country road with bends
            (-36, 0, -48, 10), (-48, 10, -52, 28),
        ];
        var road = world.Defs.Roads[0].Id;
        // The origin and orientation (mirrors, swapped axes) where most of the layout fits; checks only read the world.
        var s = world.Map.StartPosition;
        var bestFit = -1;
        var bestVariant = 0;
        Vec2 Turn(int variant, double x, double y)
        {
            if ((variant & 1) != 0) x = -x;
            if ((variant & 2) != 0) y = -y;
            return (variant & 4) != 0 ? new Vec2(y, x) : new Vec2(x, y);
        }
        for (var variant = 0; variant < 8; variant++)
        for (var y = 90.0; y < world.Map.WorldHeight - 90; y += 4)
        for (var x = 90.0; x < world.Map.WorldWidth - 90; x += 4)
        {
            var o = new Vec2(x, y);
            var fit = 0;
            foreach (var r in roads)
                if (world.CheckRoadPlacement(road, o + Turn(variant, r.X0, r.Y0), o + Turn(variant, r.X1, r.Y1)) == PlacementError.None) fit += 5;
            if (fit + buildings.Length <= bestFit) continue;
            foreach (var b in buildings)
                if (world.CheckBuildingPlacement(b.Def, o + Turn(variant, b.X, b.Y), (variant & 4) != 0 ? Math.PI / 2 : 0) == PlacementError.None) fit++;
            if (fit > bestFit) { bestFit = fit; s = o; bestVariant = variant; }
        }
        GD.Print($"SHOWCASE village at {s}, variant {bestVariant}, fit {bestFit}/{roads.Length * 5 + buildings.Length}");
        var rotation = (bestVariant & 4) != 0 ? Math.PI / 2 : 0;
        foreach (var (def, x, y) in buildings)
        {
            var p = s + Turn(bestVariant, x, y);
            var error = world.CheckBuildingPlacement(def, p, rotation);
            if (error == PlacementError.None) sim.Enqueue(new PlaceBuildingCommand(def, p, rotation));
            else GD.Print($"SHOWCASE skip {def} at ({x},{y}): {error}");
            sim.StepOnce();
        }
        foreach (var (x0, y0, x1, y1) in roads)
        {
            var a = s + Turn(bestVariant, x0, y0);
            var b = s + Turn(bestVariant, x1, y1);
            var error = world.CheckRoadPlacement(road, a, b);
            if (error == PlacementError.None) sim.Enqueue(new PlaceRoadCommand(road, a, b));
            else GD.Print($"SHOWCASE skip road ({x0},{y0})-({x1},{y1}): {error}");
            sim.StepOnce();
        }
        sim.Enqueue(new FinishAllConstructionCommand());
        sim.StepOnce();
        await Frames(2);
        var shape = _main.WorldView.Roads.Shape!;
        GD.Print($"SHOWCASE roads: {world.RoadCount} segments, {shape.Paths.Count} paths, {shape.Junctions.Count} junctions");

        await Shot("roads_overview", s + Turn(bestVariant, 18, 10), 0.9f);
        await Shot("roads_village", s + Turn(bestVariant, 8, 0), 1.8f);
        await Shot("roads_junction_close", s + Turn(bestVariant, 12, 0), 3.5f);
        await Shot("roads_paving_transition", s + Turn(bestVariant, 50, 6), 2.2f);
        await Shot("roads_country", s + Turn(bestVariant, 60, 22), 1.8f);
    }

    /// <summary>
    /// Stage R4: close-ups of every building type in all its variants and levels, the four
    /// conditions, turned buildings, and every building combination (stage R5) with its link and
    /// shared yard object, plus the partner demolished, rebuilt far away and back again.
    /// </summary>
    private async Task Buildings(GameWorld world)
    {
        var sim = _main.Sim;
        sim.Enqueue(new ResearchAllCommand());
        sim.StepOnce();
        var visuals = _main.WorldView.Visuals;
        // Rows run across the screen (world direction (1, −1)), so a whole row fits a close shot.
        var along = new Vec2(1, -1) * (1 / Math.Sqrt(2));
        var forest = world.Defs.Terrains.Select((t, i) => (t.Id, i)).First(t => t.Id == "forest").i;
        _main.WorldView.ShowWarnings = false;
        var rows = new List<(string Name, List<(string Def, ArchitectureVariant? Variant, BuildingCondition? Condition, double Rotation)> Items, double Gap)>();
        foreach (var def in world.Defs.Buildings.Where(d => !d.Wall && !d.Gate))
        {
            var look = visuals.Building(def.Id);
            var items = look.Variants.Select(v => (def.Id, (ArchitectureVariant?)v, (BuildingCondition?)null, 0.0)).ToList();
            foreach (var (_, list) in look.Levels.OrderBy(l => l.Key))
                items.AddRange(list.Select(v => (def.Id, (ArchitectureVariant?)v, (BuildingCondition?)null, 0.0)));
            rows.Add(("building_" + def.Id, items, 7));
        }
        var house = visuals.Building("house").Variants[0];
        rows.Add(("conditions_house", Enum.GetValues<BuildingCondition>().Select(c => ("house", (ArchitectureVariant?)house, (BuildingCondition?)c, 0.0)).ToList(), 5));
        var tavern = visuals.Building("tavern").Variants[0];
        rows.Add(("conditions_tavern", Enum.GetValues<BuildingCondition>().Select(c => ("tavern", (ArchitectureVariant?)tavern, (BuildingCondition?)c, 0.0)).ToList(), 5));
        rows.Add(("rotations_house", new[] { 0.0, 15, 30, 45, 60 }.Select(a => ("house", (ArchitectureVariant?)null, (BuildingCondition?)null, a * Math.PI / 180)).ToList(), 6));
        // Stage R5: every building combination, its pair standing close (the gap between the rows'
        // boxes is under every rule's reach).
        foreach (var rule in world.Defs.Combos)
            rows.Add(($"combo_{rule.Id}", [(rule.A, null, null, 0), (rule.B, null, null, 0)], 2.0));

        foreach (var (name, items, gap) in rows)
        {
            var defs = items.Select(i => world.Defs.Building(i.Def)).ToList();
            static double Size(Settlement.Core.Defs.BuildingDef d) => Math.Max(d.Width, d.Depth) * 1.1;
            var length = defs.Sum(Size) + gap * (defs.Count - 1);
            // Centres along the row. In a combination row the second building stands exactly `gap`
            // metres from the first one's walls (along the screen diagonal, boxes of big buildings
            // would overlap or stand too far apart otherwise).
            List<Vec2> Positions(Vec2 o)
            {
                var list = new List<Vec2>();
                var x = -length / 2;
                for (var i = 0; i < defs.Count; i++)
                {
                    var c = o + along * (x + Size(defs[i]) / 2);
                    if (name.StartsWith("combo_") && i > 0)
                    {
                        var prev = world.BuildingFootprint(defs[i - 1], list[i - 1], items[i - 1].Rotation);
                        c = list[i - 1];
                        while (prev.GapTo(world.BuildingFootprint(defs[i], c, items[i].Rotation)) < gap) c += along * 0.25;
                    }
                    list.Add(c);
                    x += Size(defs[i]) + gap;
                }
                return list;
            }
            // Nearest free spot from the start where the whole row fits.
            Vec2? origin = null;
            // Away from the forest if possible; else anywhere free.
            for (var pass = 0; pass < 2 && origin is null; pass++)
            for (var r = 0; r < 60 && origin is null; r++)
            for (var k = 0; k < Math.Max(1, r * 6) && origin is null; k++)
            {
                var angle = k * Math.Tau / Math.Max(1, r * 6);
                var o = world.Map.StartPosition + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (r * 7.0);
                var row = Positions(o);
                var ok = true;
                for (var i = 0; i < defs.Count && ok; i++)
                    ok = world.CheckBuildingPlacement(defs[i].Id, row[i], items[i].Rotation) == PlacementError.None
                         && Clear(world, row[i], Size(defs[i]) + 14, pass == 0 ? forest : -1);
                if (ok) origin = o;
            }
            if (origin is not { } at) { GD.Print($"SHOWCASE skip {name}: no room"); continue; }
            var placed = new List<(int Index, Vec2 Position)>();
            var positions = Positions(at);
            for (var i = 0; i < defs.Count; i++)
            {
                sim.Enqueue(new PlaceBuildingCommand(defs[i].Id, positions[i], items[i].Rotation));
                sim.StepOnce();
                placed.Add((i, positions[i]));
            }
            sim.Enqueue(new FinishAllConstructionCommand());
            sim.StepOnce();
            await Frames(2);
            foreach (var (i, p) in placed)
            {
                var b = world.Buildings.FirstOrDefault(x => x.Position.DistanceTo(p) < 0.01);
                if (b is null || _main.WorldView.GetBuildingView(b.Id) is not { } view) continue;
                if (items[i].Variant is { } v) view.VariantOverride = v;
                if (items[i].Condition is { } c) _main.WorldView.SetConditionOverride(b.Id, c);
            }
            await Frames(2);
            var depth = defs.Max(d => d.Depth);
            // Screen width of the row: |along| projects to about √2·PixelsPerMetre per metre.
            var zoom = (float)Math.Clamp(1450 / ((length + 8) * Units.PixelsPerMetre * 1.42), 1.6, 6);
            var focus = at - new Vec2(depth * 0.35, depth * 0.35);
            if (!name.StartsWith("combo_")) { await Shot(name, focus, zoom); continue; }

            // Combinations: the pair selected, so its link shows; for the timber yard also what
            // demolishing and moving do.
            var pair = placed.Select(x => world.Buildings.Where(b => b.DefId == defs[x.Index].Id)
                .OrderBy(b => b.Position.DistanceTo(x.Position)).FirstOrDefault(b => b.Position.DistanceTo(x.Position) < 1)).ToList();
            if (pair.Any(b => b is null)) { GD.Print($"SHOWCASE skip {name}: placement rejected"); continue; }
            sim.StepOnce();
            _main.WorldView.SetSelected(pair[0]!.Id);
            await Frames(3);
            GD.Print($"SHOWCASE {name}: active {world.Combos.Of(pair[0]!.Id).Count()}, bonus A {world.Combos.BonusOf(pair[0]!.Id)}, B {world.Combos.BonusOf(pair[1]!.Id)}");
            await Shot(name, focus, zoom);
            if (name == "combo_timber_yard")
            {
                sim.Enqueue(new DemolishBuildingCommand(pair[1]!.Id));
                sim.StepOnce();
                sim.StepOnce();
                await Frames(3);
                GD.Print($"SHOWCASE {name}_demolished: active {world.Combos.Of(pair[0]!.Id).Count()}, bonus A {world.Combos.BonusOf(pair[0]!.Id)}");
                await Shot(name + "_demolished", focus, zoom);
                // The creative game builds at once and only sites can be moved, so "moving" here is
                // rebuilding: the shed far away (no combination), then back next to the woodcutter.
                // Moving a real site is covered by the automated test.
                Vec2? awaySpot = null;
                for (var d = 12.0; d <= 30 && awaySpot is null; d += 2)
                foreach (var dir in new[] { along, -along })
                {
                    var p = placed[1].Position + dir * d;
                    if (world.CheckBuildingPlacement(pair[1]!.DefId, p, 0) == PlacementError.None) { awaySpot = p; break; }
                }
                if (awaySpot is { } away)
                {
                    sim.Enqueue(new PlaceBuildingCommand(pair[1]!.DefId, away, 0));
                    sim.StepOnce();
                    sim.StepOnce();
                    await Frames(3);
                    GD.Print($"SHOWCASE {name}_far: active {world.Combos.Of(pair[0]!.Id).Count()}, bonus A {world.Combos.BonusOf(pair[0]!.Id)}");
                    await Shot(name + "_far", focus + (away - placed[1].Position) * 0.5, zoom * 0.7f);
                    var far = world.Buildings.Last(b => b.DefId == pair[1]!.DefId);
                    sim.Enqueue(new DemolishBuildingCommand(far.Id));
                    sim.StepOnce();
                }
                sim.Enqueue(new PlaceBuildingCommand(pair[1]!.DefId, placed[1].Position, 0));
                sim.StepOnce();
                sim.StepOnce();
                await Frames(3);
                var back = world.Buildings.Last(b => b.DefId == pair[1]!.DefId);
                GD.Print($"SHOWCASE {name}_back: active {world.Combos.Of(pair[0]!.Id).Count()}, bonus A {world.Combos.BonusOf(pair[0]!.Id)}, B {world.Combos.BonusOf(back.Id)}");
                await Shot(name + "_back", focus, zoom);
            }
            _main.WorldView.SetSelected(null);
        }
        await Shot("buildings_overview", world.Map.StartPosition, 1.2f);
    }

    /// <summary>No building and no forest in a square around a point (gallery rows keep their yards and their view).</summary>
    private static bool Clear(GameWorld world, Vec2 c, double size, int forest)
    {
        var box = new OrientedRect(c, size, size, 0).Bounds();
        if (box.MinX < 40 || box.MinY < 40 || box.MaxX > world.Map.WorldWidth - 60 || box.MaxY > world.Map.WorldHeight - 60) return false;
        foreach (var b in world.Buildings)
        {
            var f = b.Footprint.Bounds();
            if (f.MaxX > box.MinX && f.MinX < box.MaxX && f.MaxY > box.MinY && f.MinY < box.MaxY) return false;
        }
        // Trees in front (towards the viewer, +X +Y) would hide the row.
        for (var y = box.MinY; y <= box.MaxY + size; y += 3)
        for (var x = box.MinX; x <= box.MaxX + size; x += 3)
        {
            var p = new Vec2(x, y);
            if (!world.Map.InWorldBounds(p) || world.Map.TerrainAtWorld(p) == forest) return false;
        }
        return true;
    }

    private async Task Transition(string name, TerrainMap map, GameWorld world, string a, string b, float zoom = 1.6f)
    {
        var ia = world.Defs.TerrainIndexOf(a);
        var ib = world.Defs.TerrainIndexOf(b);
        // Best spot: both terrains around, each near half.
        var p = Spot(map, c => c == ia ? 1 : c == ib ? -1 : -3, balanced: true);
        if (p is { } at) await Shot(name, at, zoom);
    }

    /// <summary>Centre of the 15×15-cell window that best matches the score (most of one terrain, or a balanced mix).</summary>
    private static Vec2? Spot(TerrainMap map, Func<int, int> score, bool balanced = false)
    {
        const int r = 7;
        double best = double.MinValue;
        Vec2? at = null;
        for (var y = 24; y < map.Height - 24; y += 3)
        for (var x = 24; x < map.Width - 24; x += 3)
        {
            int sum = 0, pos = 0, neg = 0, other = 0;
            for (var dy = -r; dy <= r; dy++)
            for (var dx = -r; dx <= r; dx++)
            {
                var s = score(map.TerrainAt(x + dx, y + dy));
                sum += s;
                if (s == 1) pos++;
                else if (s == -1) neg++;
                else if (s < -1) other++;
            }
            var value = balanced ? Math.Min(pos, neg) * 2 - other * 3 : sum;
            if (value > best)
            {
                best = value;
                at = map.CellCenter(x, y);
            }
        }
        return best > 0 ? at : null;
    }

    private async Task Shot(string name, Vec2 world, float zoom)
    {
        _main.Camera.Zoom = new Vector2(zoom, zoom);
        _main.Camera.CenterOn(Units.ToScreen(world));
        await Frames(4);
        _main.WorldView.Flora.Flush();
        await Frames(2);
        System.IO.Directory.CreateDirectory(_dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_dir, name + ".png"));
        GD.Print($"SHOWCASE {name} at {world} zoom {zoom}");
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
