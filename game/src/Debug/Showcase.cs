using Settlement.Simulation.Buildings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.People;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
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

        if (only == "people")
        {
            await People(world);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "daynight")
        {
            await DayAndNight(world, map);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "weather")
        {
            await Weather(world, map);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "seasons")
        {
            await Seasons(world, map);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "nature")
        {
            await Nature(world, map);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "interiors")
        {
            // Every building that opens, opened (stage R11), then one by the weather, by night and behind a tree.
            // (--rows=house,farm: only the rows whose name has one of these.)
            _main.WorldView.OpenEverything = true;
            _main.Sim.Enqueue(new SetWeatherCommand(world.Defs.Weather.ToList().FindIndex(w => w.Id == "clear")));
            await Buildings(world, args.FirstOrDefault(a => a.StartsWith("--rows="))?["--rows=".Length..].Split(',') ?? [""]);
            _main.WorldView.OpenEverything = false;
            await OpenedHouse(world);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

        if (only == "cemetery")
        {
            await Cemetery(world);
            GD.Print("SHOWCASE done");
            GetTree().Quit(0);
            return;
        }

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

        await People(world);

        await Cemetery(world);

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
    /// <summary>One opened house (stage R11b): closed, half open, open, in the rain, by night, and with a wood in front.</summary>
    private async Task OpenedHouse(GameWorld world)
    {
        var sim = _main.Sim;
        var view = _main.WorldView;
        if (world.Buildings.FirstOrDefault(b => b.DefId == "house") is not { } house) return;
        var focus = house.Position - new Vec2(1.5, 1.5);
        await Shot("open_house_closed", focus, 4f);
        view.SetSelected(house.Id);
        for (var i = 0; i < 200 && view.GetBuildingView(house.Id)!.Open < 0.3f; i++) await Frames(1);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_dir, "open_house_half.png"));
        for (var i = 0; i < 200 && view.GetBuildingView(house.Id)!.Open < 1; i++) await Frames(1);
        await Shot("open_house", focus, 4f);
        var storm = world.Defs.Weather.ToList().FindIndex(w => w.Id == "rain");
        sim.Enqueue(new SetWeatherCommand(storm));
        sim.Clock.Resume();
        for (var i = 0; i < 400 && view.Weather.Rain.Amount < 0.4; i++) await Frames(1);
        await Shot("open_house_rain", focus, 4f);
        sim.Clock.Pause();
        sim.Enqueue(new SetWeatherCommand(world.Defs.Weather.ToList().FindIndex(w => w.Id == "clear")));
        sim.Enqueue(new SetTimeOfDayCommand(Settlement.Core.Defs.DayPhase.Night));
        sim.StepOnce();
        // Nobody in and no fire (stage R11e): a pale light shows what is inside; then lit.
        view.ForcedLit.Remove(house.Id);
        for (var i = 0; i < 60; i++) await Frames(1);
        await Shot("open_house_unlit", focus, 4f);
        view.ForcedLit.Add(house.Id);
        for (var i = 0; i < 60; i++) await Frames(1);
        await Shot("open_house_night", focus, 4f);
        sim.Enqueue(new SetTimeOfDayCommand(Settlement.Core.Defs.DayPhase.Day));
        sim.StepOnce();
        // A building with trees standing just in front of it.
        var map = world.Map;
        var forest = world.Defs.Terrains.Select((t, i) => (t.Id, i)).First(t => t.Id == "forest").i;
        Vec2? spot = null;
        for (var r = 0; r < 60 && spot is null; r++)
        for (var k = 0; k < Math.Max(1, r * 6) && spot is null; k++)
        {
            var a = k * Math.Tau / Math.Max(1, r * 6);
            var p = map.StartPosition + new Vec2(Math.Cos(a), Math.Sin(a)) * (r * 3.0);
            bool Wood(Vec2 q) => map.InBounds((int)(q.X / map.CellSize), (int)(q.Y / map.CellSize)) && map.TerrainAt((int)(q.X / map.CellSize), (int)(q.Y / map.CellSize)) == forest;
            if (world.CheckBuildingPlacement("house", p, 0) == PlacementError.None && Wood(p + new Vec2(5, 5)) && Wood(p + new Vec2(7, 4)) && Wood(p + new Vec2(4, 7))) spot = p;
        }
        if (spot is { } at)
        {
            sim.Enqueue(new PlaceBuildingCommand("house", at, 0));
            sim.StepOnce();
            sim.Enqueue(new FinishAllConstructionCommand());
            sim.StepOnce();
            view.SetSelected(null);
            for (var i = 0; i < 40; i++) await Frames(1);
            await Shot("open_wood_closed", at, 4f);
            view.SetSelected(world.Buildings.First(b => b.Position.DistanceTo(at) < 0.1).Id);
            for (var i = 0; i < 40; i++) await Frames(1);
            await Shot("open_wood", at, 4f);
        }
        else GD.Print("SHOWCASE skip open_wood: no spot");
    }

    /// <summary>Stage R11e: somebody on the way between two places in an opened room, a frame every game second.</summary>
    private async Task Walk(Vec2 at)
    {
        var view = _main.WorldView.GetBuildingView(_main.Sim.World.Buildings.First(b => b.Position.DistanceTo(at) < 0.01).Id)!;
        _main.Sim.Clock.Resume();
        for (var i = 0; i < 6000 && view.Walk?.Load is null; i++) await Frames(1);
        _main.Sim.Clock.Pause();
        if (view.Walk is not { } walk) { GD.Print($"SHOWCASE skip walk: nobody walks; {view.Figures.Count} people ({string.Join(", ", view.Figures.Select(f => $"{f.Guest.Task} {f.Guest.Asleep} {f.Place.Use}"))}), open {view.Open}, tick {_main.Sim.Clock.CurrentTick}"); return; }
        GD.Print($"SHOWCASE walk: {walk.From.Use} to {walk.To.Use}, {walk.Length:0.0} m, {walk.Seconds:0.0} s");
        for (var k = 0; k < Math.Min(8, walk.Seconds); k++)
        {
            await Shot($"walk_{k}", at - new Vec2(1, 1), 4f);
            for (var i = 0; i < _main.Sim.Clock.TicksPerSecond; i++) _main.Sim.StepOnce();
        }
        // Stage R12f: one goes out and comes in again by the door.
        var id = _main.Sim.World.Buildings.First(b => b.Position.DistanceTo(at) < 0.01).Id;
        var (guests, actions, stocks) = _inhabited[id];
        _inhabited[id] = ([.. guests.Skip(1)], actions, stocks);
        await Frames(3);
        _inhabited[id] = (guests, actions, stocks);
        await Frames(3);
        GD.Print($"SHOWCASE arrival: {string.Join(", ", view.Arrivals.Select(w => $"{w.Length:0.0} m to {w.To.Use}"))}");
        for (var k = 0; k < 4; k++)
        {
            await Shot($"arrival_{k}", at - new Vec2(1, 1), 4f);
            for (var i = 0; i < _main.Sim.Clock.TicksPerSecond; i++) _main.Sim.StepOnce();
        }
    }

    private async Task Buildings(GameWorld world, string[]? interiors = null)
    {
        var sim = _main.Sim;
        sim.Enqueue(new ResearchAllCommand());
        sim.StepOnce();
        var visuals = _main.WorldView.Visuals;
        // Rows run across the screen (world direction (1, −1)), so a whole row fits a close shot.
        var along = new Vec2(1, -1) * (1 / Math.Sqrt(2));
        var forest = world.Defs.Terrains.Select((t, i) => (t.Id, i)).First(t => t.Id == "forest").i;
        _main.WorldView.ShowWarnings = false;
        var rows = new List<(string Name, List<(string Def, ArchitectureVariant? Variant, ConditionStages? Condition, double Rotation)> Items, double Gap)>();
        foreach (var def in world.Defs.Buildings.Where(d => !d.Wall && !d.Gate))
        {
            var look = visuals.Building(def.Id);
            var items = look.Variants.Select(v => (def.Id, (ArchitectureVariant?)v, (ConditionStages?)null, 0.0)).ToList();
            foreach (var (_, list) in look.Levels.OrderBy(l => l.Key))
                items.AddRange(list.Select(v => (def.Id, (ArchitectureVariant?)v, (ConditionStages?)null, 0.0)));
            rows.Add(("building_" + def.Id, items, 7));
        }
        var house = visuals.Building("house").Variants[0];
        rows.Add(("conditions_house", Enum.GetValues<BuildingCondition>().Select(c => ("house", (ArchitectureVariant?)house, (ConditionStages?)ConditionLook.Typical(c), 0.0)).ToList(), 5));
        var tavern = visuals.Building("tavern").Variants[0];
        rows.Add(("conditions_tavern", Enum.GetValues<BuildingCondition>().Select(c => ("tavern", (ArchitectureVariant?)tavern, (ConditionStages?)ConditionLook.Typical(c), 0.0)).ToList(), 5));
        // Stage R9e: the wear stages and the soot stages the simulation decides (condition.json).
        var cs = world.Defs.Condition;
        ConditionStages Stage(int wear, int soot) => new(wear * 2 >= cs.WearStages.Count + 1 ? BuildingCondition.Worn : BuildingCondition.Intact,
            wear, soot, cs.WearStages.Count, cs.SootStages.Count);
        rows.Add(("wear_stages_house", Enumerable.Range(0, cs.WearStages.Count + 1).Select(k => ("house", (ArchitectureVariant?)house, (ConditionStages?)Stage(k, 0), 0.0)).ToList(), 5));
        rows.Add(("soot_stages_house", Enumerable.Range(0, cs.SootStages.Count + 1).Select(k => ("house", (ArchitectureVariant?)house, (ConditionStages?)Stage(0, k), 0.0)).ToList(), 5));
        // Stage R9f: repairs under way (scaffolding on damaged buildings) and real ruins left by
        // the creative damage tool, with their rubble, debris and weeds.
        var damaged = (ConditionStages?)ConditionLook.Typical(BuildingCondition.Damaged);
        rows.Add(("repair_scaffolding", new[] { "house", "tavern", "barn" }.Where(d => world.Defs.Buildings.Any(b => b.Id == d))
            .Select(d => (d, (ArchitectureVariant?)null, damaged, 0.0)).ToList(), 5));
        rows.Add(("ruins", new[] { "house", "tavern", "barn" }.Where(d => world.Defs.Buildings.Any(b => b.Id == d))
            .Select(d => (d, (ArchitectureVariant?)null, (ConditionStages?)null, 0.0)).ToList(), 5));
        rows.Add(("rotations_house", new[] { 0.0, 15, 30, 45, 60 }.Select(a => ("house", (ArchitectureVariant?)null, (ConditionStages?)null, a * Math.PI / 180)).ToList(), 6));
        // Stage R5: every building combination, its pair standing close (the gap between the rows'
        // boxes is under every rule's reach).
        foreach (var rule in world.Defs.Combos)
            rows.Add(($"combo_{rule.Id}", [(rule.A, null, null, 0), (rule.B, null, null, 0)], 2.0));

        if (interiors is not null)
        {
            rows.RemoveAll(r => !(r.Name.StartsWith("building_") && visuals.Interiors.Room(r.Name["building_".Length..]) is not null) && r.Name != "rotations_house");
            rows.Add(("rotations_farm", new[] { 0.0, 90, 180, 270 }.Select(a => ("farm", (ArchitectureVariant?)null, (ConditionStages?)null, a * Math.PI / 180)).ToList(), 6));
            rows.RemoveAll(r => !interiors.Any(r.Name.Contains));
        }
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
                if (interiors is not null)
                {
                    // A full house of the level its architecture belongs to.
                    var level = items[i].Variant is { } shown ? visuals.Building(defs[i].Id).Levels.Where(l => l.Value.Contains(shown)).Select(l => l.Key).DefaultIfEmpty(1).First() : 1;
                    view.UseOverride = new RoomUse(level, level > 1 ? defs[i].Levels[level - 2].Beds ?? defs[i].Beds : defs[i].Beds, GameWorld.WorkersOf(defs[i], level));
                }
                if (interiors is not null) Inhabit(world, b.Id, view, i);
                if (items[i].Variant is { } v) view.VariantOverride = v;
                if (items[i].Condition is { } c) _main.WorldView.SetStagesOverride(b.Id, c);
                if (name == "repair_scaffolding") _main.WorldView.ForcedScaffold.Add(b.Id);
                if (name == "ruins")
                    for (var hit = 0; hit < 20 && world.Buildings.Any(x => x.Id == b.Id); hit++)
                    {
                        sim.Enqueue(new ChangeConditionCommand(b.Id, ConditionTool.Damage));
                        sim.StepOnce();
                    }
            }
            if (name == "ruins") GD.Print($"SHOWCASE ruins: {world.Ruins.Count()} ruins");
            await Frames(2);
            var depth = defs.Max(d => d.Depth);
            // Screen width of the row: |along| projects to about √2·PixelsPerMetre per metre.
            var zoom = (float)Math.Clamp(1450 / ((length + 8) * Units.PixelsPerMetre * 1.42), 1.6, 6);
            var focus = at - new Vec2(depth * 0.35, depth * 0.35);
            if (interiors is not null)
            {
                // Rooms close up, as near as the player can come.
                foreach (var (i, p) in placed) await Shot($"{name}_{i + 1}", p - new Vec2(1, 1), 4f);
                if (name == "building_smithy") await Walk(placed[0].Position);
                continue;
            }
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

    private readonly Dictionary<BuildingId, (IReadOnlyList<RoomGuest>, IReadOnlyDictionary<long, PersonAction>, RoomStocks)> _inhabited = [];

    /// <summary>
    /// People and goods in a room of the gallery (stage R11d): borrowed settlers at work, at rest
    /// (asleep in every other house) or as guests, half-full stocks.
    /// </summary>
    private void Inhabit(GameWorld world, BuildingId id, BuildingView view, int number)
    {
        var look = PeopleSprites.Look;
        var def = view.Def;
        var use = view.UseOverride ?? new RoomUse(1, def.Beds, GameWorld.WorkersOf(def, 1));
        var actions = new Dictionary<long, PersonAction>();
        var guests = new List<RoomGuest>();
        var people = world.Settlers.ToList();
        void Add(int count, RoomTask task, StepKind? step, SettlerActivity activity)
        {
            for (var k = 0; k < count && guests.Count < people.Count; k++)
            {
                var s = people[(guests.Count + number * 3) % people.Count];
                if (_main.WorldView.GetSettlerView(s.Id)?.Person is not { } p || !actions.TryAdd(s.Id.Value, PersonAnimator.Choose(look, new PersonState(step, activity, false, def.Id, def.Category, null, null)))) continue;
                guests.Add(new RoomGuest(s.Id.Value, task, k, number % 2 == 0, look.HeightOf(p) / look.FigureScale, p.Tint(TintKey.Skin), p.Tint(TintKey.Hair)));
            }
        }
        Add(use.Workers, RoomTask.Work, def.Research is not null ? StepKind.Research : def.Healing is not null ? StepKind.Tend : StepKind.Produce, SettlerActivity.Producing);
        Add(use.Residents, RoomTask.Rest, StepKind.Wait, SettlerActivity.Resting);
        if (def.Healing is not null) Add(1, RoomTask.Lie, StepKind.Treat, SettlerActivity.BeingTreated);
        if (def.Services.Count > 0) Add(6, RoomTask.Sit, StepKind.Visit, SettlerActivity.Visiting);
        var recipe = world.Defs.RecipeFor(def.Id);
        StockLook Half(IEnumerable<string>? goods) => new([.. (goods ?? []).Select(g => (g, 5))], 10 * Math.Max(1, goods?.Count() ?? 0));
        var village = new StockLook([.. world.Defs.Resources.Select((r, k) => (r.Id, 2 + k * 5 % 23))], 300);
        _inhabited[id] = (guests, actions, new RoomStocks(village, Half(recipe?.Inputs.Keys), Half(recipe?.Outputs.Keys), village, 0));
        _main.WorldView.RoomOverride = b => _inhabited.TryGetValue(b, out var x) ? x : null;
        _main.WorldView.ForcedLit.Add(id);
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

    /// <summary>
    /// Stage R7: the same places in each season (fixed in creative mode, which shows the middle of
    /// the season; winter with a snow cover), then a walk through one year day by day with the
    /// climate's own snow and ice, every few days a frame of the forest edge and the village.
    /// </summary>
    /// <summary>
    /// Stage R8: the village (the seasons' one) at dawn, day, dusk and night in each season, then
    /// a day hour by hour in summer and in winter.
    /// </summary>
    private async Task DayAndNight(GameWorld world, TerrainMap map)
    {
        var sim = _main.Sim;
        var scenes = await Village(world, map);
        var perDay = (long)(world.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        foreach (var season in new[] { "spring", "summer", "autumn", "winter" })
        {
            var s = world.Defs.Seasons.Select((x, i) => (x, i)).First(x => x.x.Id == season).i;
            sim.Enqueue(new SetSeasonCommand(s));
            sim.Enqueue(new SetSnowCommand(season == "winter" ? 0.75 : null));
            // The village lives a day in this season first: who is at home, whose hearth burns
            // (firewood burnt for warmth) and so which windows are lit is the simulation's own.
            for (var i = 0; i < perDay; i++) sim.StepOnce();
            GD.Print($"SHOWCASE {season}: hearths {world.Buildings.Count(b => world.HearthBurns(b.Id, sim.Clock.CurrentTick))}");
            foreach (var phase in Enum.GetValues<DayPhase>())
            {
                sim.Enqueue(new SetTimeOfDayCommand(phase));
                sim.StepOnce();
                var wv = _main.WorldView;
                foreach (var (name, at, zoom) in scenes.Where(x => x.Name is "village" or "people" or "lake"))
                {
                    await Shot($"daynight_{s}_{season}_{(int)phase}{phase.ToString().ToLowerInvariant()}_{name}", at, zoom);
                    GD.Print($"SHOWCASE {season} {phase}: day {wv.DayPosition:0.000}, sun {wv.SunHeight:0.00}, ambient {wv.Atmosphere.Light.Ambient.ToHex()}, glow {wv.Atmosphere.Light.Glow:0.00}, pools {wv.LightPools.Count}, smoke {wv.Smoke.Count}");
                }
            }
        }
        // A day hour by hour: the clock runs (the creative time follows it again).
        sim.Enqueue(new SetTimeOfDayCommand(null));
        sim.StepOnce();
        foreach (var season in new[] { "summer", "winter" })
        {
            var s = world.Defs.Seasons.Select((x, i) => (x, i)).First(x => x.x.Id == season).i;
            sim.Enqueue(new SetSeasonCommand(s));
            sim.StepOnce();
            var day = world.Day + 1;
            for (var h = 0; h < 24; h += 2)
            {
                // The clock's day starts at calendar.dayStart; pick the tick that shows hour h.
                var fraction = ((h / 24.0 - world.Defs.Calendar.DayStart) % 1 + 1) % 1;
                sim.Clock.RestoreTick(day * perDay + (long)(fraction * perDay));
                sim.StepOnce();
                await Shot($"hours_{season}_{h:00}", world.Map.StartPosition, 1.7f);
            }
        }
    }

    /// <summary>Stage R10d: every weather at full strength over the village, by day and some by night, with their winds.</summary>
    private async Task Weather(GameWorld world, TerrainMap map)
    {
        var sim = _main.Sim;
        var scenes = await Village(world, map);
        var settle = (int)(world.Defs.Climate.Fronts.CreativeTransitionSeconds * sim.Clock.TicksPerSecond) + 2;
        var wv = _main.WorldView;
        foreach (var (id, season, phase) in new[]
                 {
                     ("clear", "summer", DayPhase.Day), ("heat", "summer", DayPhase.Day), ("rain", "spring", DayPhase.Day), ("clear", "spring", DayPhase.Day), ("storm", "autumn", DayPhase.Day),
                     ("thunder", "summer", DayPhase.Day), ("thunder", "summer", DayPhase.Night), ("rain", "autumn", DayPhase.Night),
                     ("fog", "autumn", DayPhase.Day), ("fog", "autumn", DayPhase.Night), ("snow", "winter", DayPhase.Day), ("blizzard", "winter", DayPhase.Day),
                     ("blizzard", "winter", DayPhase.Night), ("frost", "winter", DayPhase.Day),
                 })
        {
            sim.Enqueue(new SetSeasonCommand(world.Defs.Seasons.Select((x, i) => (x, i)).First(x => x.x.Id == season).i));
            sim.Enqueue(new SetSnowCommand(season == "winter" ? 0.75 : null));
            sim.Enqueue(new SetTimeOfDayCommand(phase));
            var index = world.Defs.Weather.Select((x, i) => (x, i)).First(x => x.x.Id == id).i;
            sim.Enqueue(new SetWeatherCommand(index));
            sim.Enqueue(new SetWeatherStrengthCommand(1));
            sim.Enqueue(new SetWindCommand(-0.4, world.Defs.Weather[index].Wind[1]));
            for (var i = 0; i < settle; i++) sim.StepOnce();
            // Rain long enough to soak the ground (stage R10e); the clear spring day comes right after it.
            if (world.WetChangePerDay > 1)
                for (var i = 0; i < 3000 && world.Climate.Wet < 1; i++) sim.StepOnce();
            var overview = ("map", new Vec2(map.WorldWidth / 2, map.WorldHeight / 2), _main.Camera.MinZoom);
            foreach (var (name, at, zoom) in scenes.Where(x => x.Name is "village" or "people" || x.Name == "river").Append(overview))
            {
                wv.Weather.Held = id == "thunder";
                if (wv.Weather.Held) wv.Weather.Strike(at + new Vec2(-14, -6));
                await Shot($"weather_{id}_{season}_{phase.ToString().ToLowerInvariant()}_{name}", at, zoom);
            }
            GD.Print($"SHOWCASE {id}: ambient {wv.Atmosphere.Light.Ambient.ToHex()}, rain {wv.Weather.Rain.Amount:0.00}, snow {wv.Weather.Snow.Amount:0.00}, wet {world.Climate.Wet:0.00}, fog {wv.Weather.Scene.Fog:0.00}, wind {world.Climate.Wind:0.00}, lean {wv.Weather.Lean:0.00}, smoke {wv.Smoke.Count}");
        }
    }

    private async Task Seasons(GameWorld world, TerrainMap map)
    {
        var sim = _main.Sim;
        // The seasons are compared by day (stage R8 adds the night: see DayAndNight).
        sim.Enqueue(new SetTimeOfDayCommand(DayPhase.Day));
        var scenes = await Village(world, map);
        var start = map.StartPosition;
        await SeasonShots(world, scenes, start);
    }

    /// <summary>The seasons' village by the start (roads, houses, a farm) and the scenes around it.</summary>
    private async Task<List<(string Name, Vec2 At, float Zoom)>> Village(GameWorld world, TerrainMap map)
    {
        var sim = _main.Sim;
        // A small village by the start: houses, a well, a farm with its field, a woodcutter.
        var start = map.StartPosition;
        // Roads through the village (snow on them, the wet thaw): laid first, the houses then keep off them.
        var roadDef = world.Defs.Roads[0].Id;
        var spokes = new List<double>();
        var lastError = PlacementError.None;
        // The hub: the free spot nearest the start.
        var hub = start;
        for (var r = 0.0; r < 30 && world.CheckRoadPlacement(roadDef, hub, hub + new Vec2(2, 0)) != PlacementError.None; r += 1.5)
        for (var k = 0; k < 12; k++)
        {
            var p = start + new Vec2(Math.Cos(k * Math.Tau / 12), Math.Sin(k * Math.Tau / 12)) * r;
            if (world.CheckRoadPlacement(roadDef, p, p + new Vec2(2, 0)) == PlacementError.None) { hub = p; break; }
        }
        for (var a = 0.0; a < Math.Tau && spokes.Count < 4; a += 0.2)
        {
            if (spokes.Any(x => Math.Abs(Math.IEEERemainder(x - a, Math.Tau)) < 1.1)) continue;
            var dir = new Vec2(Math.Cos(a), Math.Sin(a));
            for (var len = 44.0; len >= 14; len -= 3)
            {
                var err = world.CheckRoadPlacement(roadDef, hub, hub + dir * len);
                if (err != PlacementError.None) { lastError = err; continue; }
                sim.Enqueue(new PlaceRoadCommand(roadDef, hub, hub + dir * len));
                sim.StepOnce();
                spokes.Add(a);
                break;
            }
        }
        if (spokes.Count == 0) GD.Print($"SHOWCASE season roads skipped: {lastError}");
        var placed = 0;
        foreach (var def in new[] { "house", "house", "house", "well", "farm", "field", "woodcutter", "house", "storehouse", "house" })
        {
            for (var r = 10.0; r < 60; r += 3)
            {
                var done = false;
                for (var a = 0.0; a < Math.Tau && !done; a += 0.5)
                {
                    var p = start + new Vec2(Math.Cos(a + placed), Math.Sin(a + placed)) * r;
                    if (world.CheckBuildingPlacement(def, p, 0.3) != PlacementError.None) continue;
                    sim.Enqueue(new PlaceBuildingCommand(def, p, 0.3));
                    sim.StepOnce();
                    done = true;
                }
                if (done) break;
            }
            placed++;
        }
        sim.Enqueue(new FinishAllConstructionCommand());
        sim.StepOnce();
        Vec2? Mix(string a, string b)
        {
            var ia = world.Defs.TerrainIndexOf(a);
            var ib = world.Defs.TerrainIndexOf(b);
            return Spot(map, c => c == ia ? 1 : c == ib ? -1 : -3, balanced: true);
        }
        Vec2? Only(string a)
        {
            var ia = world.Defs.TerrainIndexOf(a);
            return Spot(map, c => c == ia ? 1 : 0);
        }
        var scenes = new List<(string Name, Vec2 At, float Zoom)> { ("village", start, 1.7f) };
        void Add(string name, Vec2? at, float zoom) { if (at is { } p) scenes.Add((name, p, zoom)); }
        Add("people", start, 4.0f);
        Add("forest", Only("forest"), 2.4f);
        Add("forest_edge", Mix("grass", "forest"), 2.0f);
        Add("meadow", Only("grass"), 3.2f);
        Add("lake", Mix("sand", "shallow_water"), 1.8f);
        Add("river", Mix("river", "grass"), 2.2f);
        Add("marsh", Mix("marsh", "grass"), 2.2f);
        Add("hills", Mix("grass", "rock"), 1.8f);
        await Frames(1);
        return scenes;
    }

    private async Task SeasonShots(GameWorld world, List<(string Name, Vec2 At, float Zoom)> scenes, Vec2 start)
    {
        var sim = _main.Sim;
        for (var s = 0; s < world.Defs.Seasons.Count; s++)
        {
            var id = world.Defs.Seasons[s].Id;
            sim.Enqueue(new SetSeasonCommand(s));
            sim.Enqueue(new SetSnowCommand(id == "winter" ? 0.75 : null));
            sim.StepOnce();
            if (id == "winter")
            {
                // A fixed winter settles over days: let the ice build as it would.
                var perDay = (long)(world.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
                for (var d = 1; d <= 8; d++)
                {
                    sim.Clock.RestoreTick((world.Day + 1) * perDay + perDay / 2);
                    sim.StepOnce();
                }
            }
            GD.Print($"SHOWCASE season {id}: snow {world.Climate.Snow:0.00}, ice {world.Climate.Ice:0.00}, roads {world.RoadCount}");
            foreach (var (name, at, zoom) in scenes) await Shot($"season_{s}_{id}_{name}", at, zoom);
        }

        // One year day by day, from the first day of spring, with the climate's own snow.
        sim.Enqueue(new SetSeasonCommand(null));
        sim.Enqueue(new SetSnowCommand(null));
        sim.Enqueue(new SetWeatherCommand(null));
        sim.StepOnce();
        var ticksPerDay = (long)(world.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        var year = world.Defs.Calendar.DaysPerYear;
        var first = (world.Day / year + 1) * year;
        for (var d = 0; d < year; d++)
        {
            // Each day's climate applied once; the frame shows noon.
            sim.Clock.RestoreTick((first + d) * ticksPerDay + ticksPerDay / 2);
            sim.StepOnce();
            if (d % 4 != 0) continue;
            var c = world.Climate;
            GD.Print($"SHOWCASE year day {d}: {world.Season.Id}, {world.Weather.Id}, snow {c.Snow:0.00}, ice {c.Ice:0.00}");
            if (scenes.FirstOrDefault(x => x.Name == "forest_edge") is { Name: not null } edge) await Shot($"year_{d:00}_forest_edge", edge.At, edge.Zoom);
            await Shot($"year_{d:00}_village", start, 1.7f);
        }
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

    /// <summary>
    /// Stage R6: close-ups of every race (each appearance type, several people, four facings),
    /// their work poses, soldiers and envoys in a faction's colours, then the settlement with
    /// people of all races at work.
    /// </summary>
    /// <summary>The dead (realism stage С2): lying, carried, and a cemetery that fills up.</summary>
    private async Task Cemetery(GameWorld world)
    {
        var sim = _main.Sim;
        var store = world.Buildings.First().Position;
        Vec2? free = null;
        for (var ring = 14; ring < 80 && free is null; ring += 3)
            for (var k = 0; k < 24 && free is null; k++)
            {
                var p = store + new Vec2(Math.Cos(k * Math.PI / 12), Math.Sin(k * Math.PI / 12)) * ring;
                if (world.CheckBuildingPlacement("cemetery", p, 0) == PlacementError.None) free = p;
            }
        if (free is not { } at) { GD.PrintErr("SHOWCASE cemetery: no free ground"); return; }
        sim.Enqueue(new ChangePopulationCommand(15));
        for (var i = 0; i < 100; i++) sim.StepOnce();
        foreach (var s in world.Settlers.OrderBy(s => s.Id.Value).Take(9).ToList()) s.Health = 0;
        for (var i = 0; i < 20; i++) sim.StepOnce();
        await Frames(5);
        await Shot("dead_lying", world.Bodies.First().Position, 4f, magnify: 2);
        sim.Enqueue(new PlaceBuildingCommand("cemetery", at, 0));
        for (var i = 0; i < 6000 && !world.Bodies.Any(b => b.Carried && world.GetSettler(b.Bearer!.Value)!.Position.DistanceTo(b.Position) > 4); i++) sim.StepOnce();
        await Frames(5);
        if (world.Bodies.FirstOrDefault(b => b.Carried) is { Bearer: { } bearer }) await Shot("dead_carried", world.GetSettler(bearer)!.Position, 4f, magnify: 2);
        for (var i = 0; i < 9000 && world.BodyCount > 0; i++) sim.StepOnce();
        await Frames(10);
        await Shot("cemetery", at, 3f, magnify: 2);
        // The day of memory, a neighbour with the wounded, the bell.
        var yard = world.Buildings.First(b => b.DefId == "cemetery");
        void Start(Settler s, params TaskStep[] plan)
        {
            s.Plan.Clear();
            s.Plan.AddRange(plan);
            (s.StepIndex, s.Path, s.StepStarted, s.Timer) = (0, null, false, 0);
        }
        TaskStep Walk(Vec2 to, SettlerActivity activity) => new(StepKind.MoveTo) { Point = to, Activity = activity };
        foreach (var s in world.Settlers.Where(s => s.Reservations.Count == 0))
            Start(s, Walk(BurialRules.GraveSpot(world.Defs.Building("cemetery"), yard.Footprint, s.Id.Value * 7 % 20), SettlerActivity.Remembering),
                new TaskStep(StepKind.Remember) { Building = yard.Id, Duration = 300, Activity = SettlerActivity.Remembering });
        for (var i = 0; i < 600; i++) sim.StepOnce();
        await Frames(10);
        await Shot("memorial", at, 3f, magnify: 2);
        var two = world.Settlers.Where(s => s.Activity == SettlerActivity.Remembering).Take(2).ToList();
        if (two.Count == 2)
        {
            two[1].Wound = new Wound { DaysLeft = 5, Worst = 0.3, Cause = "wolf" };
            two[1].Health = 0.4;
            two[0].Reservations.Add(new Reservation(ReservationKind.Rescue) { Amount = two[1].Id.Value });
            Start(two[1]);
            Start(two[0], Walk(at + new Vec2(14, 14), SettlerActivity.FetchingWounded), Walk(two[1].Position, SettlerActivity.FetchingWounded),
                new TaskStep(StepKind.LiftWounded) { Amount = two[1].Id.Value, Activity = SettlerActivity.FetchingWounded }, Walk(at + new Vec2(18, 0), SettlerActivity.CarryingWounded));
            for (var i = 0; i < 20; i++) sim.StepOnce();
            await Frames(5);
            await Shot("wounded_waits", two[1].Position, 4f, magnify: 2);
            for (var i = 0; i < 1500 && two[1].Carrier is null; i++) sim.StepOnce();
            for (var i = 0; i < 12; i++) sim.StepOnce();
            await Frames(5);
            await Shot("wounded_carried", two[0].Position, 4f, magnify: 2);
        }
        Vec2? place = null;
        for (var k = 0; k < 24 * 8 && place is null; k++)
        {
            var p = store + new Vec2(Math.Cos(k * Math.PI / 12), Math.Sin(k * Math.PI / 12)) * (12 + k / 24 * 4);
            if (world.CheckBuildingPlacement("belfry", p, 0) == PlacementError.None) place = p;
        }
        if (place is { } spot)
        {
            sim.Enqueue(new PlaceBuildingCommand("belfry", spot, 0));
            for (var i = 0; i < 5; i++) sim.StepOnce();
            await Frames(5);
            await Shot("belfry", spot, 5f, magnify: 2);
        }
        GD.Print($"SHOWCASE cemetery: {world.Buildings.Where(b => b.DefId == "cemetery").Sum(b => world.GetState(b.Id)!.Graves.Count)} graves, {world.BodyCount} bodies left");
    }

    private async Task People(GameWorld world)
    {
        var look = PeopleSprites.Look;
        var map = world.Map;
        var grass = world.Defs.Terrains.Select((t, i) => (t.Id, i)).First(t => t.Id == "grass").i;
        var open = Spot(map, c => c == grass ? 1 : 0) ?? map.StartPosition;
        var gallery = new PeopleGallery { Name = "PeopleGallery" };
        _main.WorldView.AddChild(gallery);
        _main.WorldView.Flora.SetLayersVisible(false, true, false);
        // Rows run across the screen, columns down it.
        var across = new Vec2(1, -1) * (1 / Math.Sqrt(2));
        var down = new Vec2(1, 1) * (1 / Math.Sqrt(2));
        Vec2 At(int col, int row, double gap = 1.4, double rowGap = 4.2) => open + across * ((col - 4) * gap) + down * ((row - 1) * rowGap);
        var seed = world.Seed;
        var appearances = Enum.GetValues<Settlement.Core.Defs.Appearance>();

        foreach (var race in look.Races)
        {
            // Each appearance type: four people facing the camera-left way, then one person turning.
            gallery.Clear();
            foreach (var a in appearances)
            {
                var row = (int)a;
                for (var i = 0; i < 5; i++)
                    gallery.Add(new(PeopleSprites.Person(race.Id, a, seed, 1000 + i * 7 + row * 101), "idle", 0, Facing.SouthEast, At(i, row)));
                var turning = PeopleSprites.Person(race.Id, a, seed, 5000 + row);
                for (var f = 0; f < 4; f++) gallery.Add(new(turning, "idle", 0, (Facing)f, At(5 + f, row)));
            }
            await Shot("people_" + race.Id, At(4, 1), 4f, magnify: 2);
            await Shot("people_" + race.Id + "_wide", At(4, 1), 2.2f);

            // Walking (frames along the cycle) and carrying.
            gallery.Clear();
            var walker = PeopleSprites.Person(race.Id, appearances[0], seed, 42);
            var walkFrames = look.Animation(race, "walk").FrameCount;
            for (var fr = 0; fr < walkFrames; fr++) gallery.Add(new(walker, "walk", fr, Facing.SouthWest, At(fr, 0)));
            var porter = PeopleSprites.Person(race.Id, appearances[1], seed, 43);
            for (var fr = 0; fr < walkFrames; fr++)
                gallery.Add(new(porter, "carry", fr, Facing.SouthEast, At(fr, 1), Cargo: look.Prop(look.CargoProp(new[] { "wood", "stone", "food", "planks", "iron_ore", "bread" }[fr % 6]))));
            for (var f = 0; f < 4; f++) gallery.Add(new(walker, "walk", f, (Facing)f, At(f * 2, 2)));
            await Shot("people_" + race.Id + "_walk", At(3, 1), 4f, magnify: 2);

            // Work poses with the tool each task shows (one rule per animation), two frames each.
            gallery.Clear();
            var poses = look.Work.Where(w => w.Anim is not ("walk" or "idle")).GroupBy(w => w.Anim).Select(g => g.First()).ToList();
            for (var i = 0; i < poses.Count; i++)
            {
                var rule = poses[i];
                var worker = PeopleSprites.Person(race.Id, appearances[i % 2], seed, 200 + i);
                var frames = look.Animation(race, rule.Anim).FrameCount;
                var cargo = rule.Cargo is null ? null : look.Prop(rule.Cargo);
                gallery.Add(new(worker, rule.Anim, 0, Facing.SouthEast, At(i % 7 * 2 - 2, i / 7, 0.85), look.Prop(rule.Tool), cargo));
                gallery.Add(new(worker, rule.Anim, frames / 2, Facing.SouthEast, At(i % 7 * 2 - 1, i / 7, 0.85), look.Prop(rule.Tool), cargo));
            }
            await Shot("people_" + race.Id + "_work", At(6, 1), 4f, magnify: 2);

            // Sowing close up: every frame of the cycle, from the two sides the camera sees.
            gallery.Clear();
            var sowRule = look.Work.First(w => w.Anim == "sow");
            var sowFrames = look.Animation(race, "sow").FrameCount;
            for (var t = 0; t < 2; t++)
            {
                var sower = PeopleSprites.Person(race.Id, appearances[t], seed, 300 + t);
                for (var fr = 0; fr < sowFrames; fr++)
                {
                    gallery.Add(new(sower, "sow", fr, Facing.SouthEast, At(fr, t * 2, 2.6, 3.4), look.Prop(sowRule.Tool)));
                    gallery.Add(new(sower, "sow", fr, Facing.SouthWest, At(fr, t * 2 + 1, 2.6, 3.4), look.Prop(sowRule.Tool)));
                }
            }
            await Shot("people_" + race.Id + "_sow", At(2, 2, 2.6, 3.4), 4f, magnify: 2);
        }

        // Soldiers and envoys: the race is the base, the faction gives the colours.
        gallery.Clear();
        var factionColours = new[] { new Color(0.62f, 0.16f, 0.14f), new Color(0.2f, 0.42f, 0.2f), new Color(0.75f, 0.62f, 0.2f) };
        for (var r = 0; r < look.Races.Count; r++)
        {
            var race = look.Races[r];
            var units = look.SoldierUnits.ToList();
            for (var u = 0; u < units.Count; u++)
                gallery.Add(new(PeopleSprites.Person(race.Id, appearances[u % 2], seed, 3000 + u + r * 50, look.Soldier(units[u]), factionColours[r]),
                    "idle", 0, Facing.SouthEast, At(u, r)));
            var gear = look.Soldier("default");
            gallery.Add(new(PeopleSprites.Person(race.Id, appearances[0], seed, 3100 + r, gear, factionColours[r]), "fight", 1, Facing.SouthWest, At(units.Count, r)));
            gallery.Add(new(PeopleSprites.Person(race.Id, appearances[0], seed, 3200 + r, gear with { Shield = null }, factionColours[r]),
                "walk", 1, Facing.SouthEast, At(units.Count + 1, r), look.Prop(look.BannerProp)));
            var envoy = new Settlement.Presentation.People.SoldierGear(null, "envoy_cloak", null, null);
            gallery.Add(new(PeopleSprites.Person(race.Id, appearances[1], seed, 3300 + r, envoy, factionColours[r]),
                "idle", 0, Facing.SouthEast, At(units.Count + 2, r), look.Prop(look.EnvoyProp)));
        }
        await Shot("people_factions", At(4, 1), 4f, magnify: 2);

        // Enemies that are people (stage В1): every set of gear standing, walking and striking.
        gallery.Clear();
        var bandits = look.Enemy("bandit")!;
        for (var g = 0; g < bandits.Gear.Count; g++)
        {
            var who = PeopleSprites.Person("human", bandits.Appearances[g % bandits.Appearances.Count], seed, 4000 + g, bandits.Gear[g], PeopleSprites.ToColor(bandits.Colours[g]));
            gallery.Add(new(who, "idle", 0, Facing.SouthEast, At(g * 2, 0)));
            gallery.Add(new(who, "walk", 1, Facing.SouthWest, At(g * 2 + 1, 0)));
            for (var fr = 0; fr < 2; fr++) gallery.Add(new(who, "fight", fr, Facing.SouthEast, At(g * 2 + fr, 1)));
        }
        var warriors = look.Enemy("warrior")!;
        for (var i = 0; i < 9; i++)
            gallery.Add(new(PeopleSprites.Person(look.Races[i / 3].Id, appearances[i % 3], seed, 4100 + i, warriors.Gear[i % 2], factionColours[i / 3]), i % 3 == 2 ? "fight" : "idle", 1,
                Facing.SouthEast, At(i, 2)));
        var chief = bandits.Chief!;
        gallery.Add(new(PeopleSprites.Person("human", bandits.Appearances[0], seed, 4050, chief.Gear, PeopleSprites.ToColor(chief.Colour)) with { HeightScale = chief.Size, WidthScale = chief.Size },
            "idle", 0, Facing.SouthEast, At(8, 0)));
        await Shot("people_enemies", At(4, 1), 4f, magnify: 2);

        // Wolves (stage В2): eight ways standing, then a run and a bite frame by frame, each in another coat.
        gallery.Clear();
        var wolf = BeastSprites.Looks.Beast("wolf")!;
        var pack = new System.Collections.Generic.List<EnemyView>();
        void Wolf(string anim, int frame, int facing, int col, int row)
        {
            var one = EnemyView.Create(Settlement.Presentation.Beasts.BeastLooks.Figure(wolf, seed, pack.Count) with { Coat = wolf.Coats[pack.Count % wolf.Coats.Count] }, "");
            one.Position = Units.ToScreen(At(col, row, 2.2, 3.4));
            one.SetBeastPose(wolf.AnimationIndex(anim), frame, facing);
            pack.Add(one);
            gallery.AddChild(one);
        }
        for (var f = 0; f < 8; f++) Wolf("idle", f == 0 ? 3 : 0, f, f, 0);
        for (var f = 0; f < 6; f++) Wolf("run", f, 7, f, 1);
        for (var f = 0; f < 3; f++) Wolf("strike", f, 0, f, 2);
        for (var f = 0; f < 4; f++) Wolf("walk", f, 3, f + 4, 2);
        await Shot("people_wolves", At(4, 1, 2.2, 3.4), 4f, magnify: 2);
        foreach (var one in pack) one.QueueFree();
        pack.Clear();

        // The troll (stage В3) with either weapon, and a person beside him for size.
        var troll = BeastSprites.Looks.Beast("troll")!;
        void Troll(string anim, int frame, int facing, int variant, int col, int row)
        {
            var one = EnemyView.Create(Settlement.Presentation.Beasts.BeastLooks.Figure(troll, seed, pack.Count) with { Variant = variant }, "");
            one.Position = Units.ToScreen(At(col, row, 4.2, 6.5));
            one.SetBeastPose(troll.AnimationIndex(anim), frame, facing);
            pack.Add(one);
            gallery.AddChild(one);
        }
        for (var f = 0; f < 5; f++) Troll("idle", 0, f, f % 2, f + 2, 0);
        for (var f = 0; f < 6; f += 2) Troll("walk", f, 7, 0, 2 + f / 2, 1);
        for (var f = 0; f < 3; f++) Troll("strike", f, 0, 0, 2 + f, 2);
        for (var f = 0; f < 2; f++) Troll("strike", f, 2, 1, 5 + f, 2);
        gallery.Add(new(PeopleSprites.Person("human", appearances[0], seed, 42), "idle", 0, Facing.SouthEast, At(5, 1, 4.2, 6.5)));
        await Shot("people_troll", At(4, 1, 4.2, 6.5), 4f, magnify: 2);
        // The fallen at four moments (stage В4): a wolf of the pack, the troll, a bandit.
        foreach (var one in pack) one.Visible = false;
        gallery.Clear();
        var bodies = new List<FallenView>();
        void Body(EnemyView one, int col, int row)
        {
            one.Position = Units.ToScreen(At(col, row, 3, 4.5));
            var body = one.Fallen(-(col * 0.25))!;
            gallery.AddChild(body);
            body.Advance(0);
            bodies.Add(body);
            one.QueueFree();
        }
        for (var i = 0; i < 4; i++)
        {
            var dying = EnemyView.Create(Settlement.Presentation.Beasts.BeastLooks.Figure(wolf, seed, i), "");
            dying.SetBeastPose(wolf.AnimationIndex("strike"), 0, 0);
            Body(dying, i, 0);
            var giant = EnemyView.Create(Settlement.Presentation.Beasts.BeastLooks.Figure(troll, seed, 0), "");
            giant.SetBeastPose(troll.AnimationIndex("idle"), 0, 1);
            Body(giant, i, 2);
            var man = EnemyView.Create(PeopleSprites.Person("human", bandits.Appearances[0], seed, 4000, bandits.Gear[0], PeopleSprites.ToColor(bandits.Colours[0])), "");
            man.SetPose(new PersonAction(look.AnimationIndex("fight"), null, null, false), 0, Facing.SouthEast, false);
            Body(man, i, 1);
        }
        await Shot("people_fallen", At(2, 1, 3, 4.5), 4f, magnify: 2);
        foreach (var body in bodies) body.QueueFree();
        foreach (var one in pack) one.QueueFree();
        gallery.QueueFree();
        _main.WorldView.Flora.SetLayersVisible(true, true, true);

        // The settlement with people of every race at work.
        var sim = _main.Sim;
        _main.WorldView.ShowWarnings = false;
        sim.Enqueue(new ResearchAllCommand());
        sim.StepOnce();
        // Work for everyone: buildings of most trades round the camp (creative: built at once).
        var store = world.Buildings.First().Position;
        foreach (var def in new[] { "woodcutter", "quarry", "gatherer", "farm", "field", "smithy", "bakery", "mill", "school",
                     "well", "tavern", "house", "house", "house", "house", "house", "house" })
        {
            Vec2? found = null;
            for (var ring = 12; ring < 80 && found is null; ring += 4)
                for (var k = 0; k < 24 && found is null; k++)
                {
                    var a = k * Math.PI / 12 + ring;
                    var p = store + new Vec2(Math.Cos(a), Math.Sin(a)) * ring;
                    // Room between buildings, so people at work are not hidden behind roofs.
                    if (world.CheckBuildingPlacement(def, p, 0) == PlacementError.None
                        && world.Buildings.All(b => b.Position.DistanceTo(p) > 11)) found = p;
                }
            if (found is { } at)
            {
                sim.Enqueue(new PlaceBuildingCommand(def, at, 0));
                sim.StepOnce();
            }
        }
        sim.Enqueue(new FinishAllConstructionCommand());
        foreach (var race in look.Races)
            sim.Enqueue(new ChangePopulationCommand(6, race.Id));
        // Infinite resources fill every stock to its limit and workshops then stand idle: back to
        // ordinary stocks, a little of everything left, so there is work to show.
        sim.Enqueue(new SetInfiniteResourcesCommand(false));
        sim.StepOnce();
        foreach (var r in world.Defs.Resources.Where(r => r.Needs.Count == 0))
            for (var guard = 0; guard < 50 && world.StockTotal(r.Id) > 15; guard++)
            {
                sim.Enqueue(new AddResourceCommand(r.Id, -(int)Math.Min(world.Defs.Creative.MaxResourcePerCommand, world.StockTotal(r.Id) - 15)));
                sim.StepOnce();
            }
        // Step until most people are busy (the first night everyone with a house is inside).
        bool Busy(Settler s) => s.Activity is not (SettlerActivity.Idle or SettlerActivity.Resting or SettlerActivity.Waiting or SettlerActivity.Visiting or SettlerActivity.Eating or SettlerActivity.GoingHome or SettlerActivity.GettingSupplies);
        for (var t = 0; t < 12000; t++)
        {
            sim.StepOnce();
            if (t > 1500 && world.Settlers.Count(Busy) * 3 >= world.Settlers.Count()) break;
        }
        sim.Clock.SetSpeed(1);
        sim.Clock.Resume();
        await Frames(30);
        sim.Clock.Pause();
        var crowd = world.Settlers.Select(s => s.Position).ToList();
        var middle = crowd.Count == 0 ? map.StartPosition : new Vec2(crowd.Average(p => p.X), crowd.Average(p => p.Y));
        await Shot("people_settlement_close", middle, 3.2f);
        await Shot("people_settlement", middle, 1.6f);
        await Shot("people_settlement_far", middle, 0.45f);
        await Shot("people_settlement_max", middle, 4f);
        // Silhouettes: someone behind a building, someone among trees.
        var xray = _main.WorldView.XRay;
        var byBuilding = Enumerable.Range(0, xray.Count).FirstOrDefault(i => !xray.CoveredByPlants(i), -1);
        var byPlants = Enumerable.Range(0, xray.Count).FirstOrDefault(xray.CoveredByPlants, -1);
        if (byBuilding >= 0 && xray.People[byBuilding].LastGround is { } hb) await Shot("people_silhouette_building", hb, 4f, magnify: 2);
        if (byPlants >= 0 && xray.People[byPlants].LastGround is { } hp) await Shot("people_silhouette_trees", hp, 4f, magnify: 2);
        GD.Print($"SHOWCASE silhouettes {xray.Count}, by plants {xray.ByPlants}");
        // Close-ups of people at work (different tasks, different races where there are).
        var shown = new HashSet<SettlerActivity>();
        // A building just in front of a spot (nearer the camera, overlapping on screen) hides it.
        bool Hidden(Vec2 p) => world.Buildings.Any(b =>
        {
            var d = b.Position - p;
            return d.X + d.Y is > 0 and < 16 && Math.Abs(d.X - d.Y) < 9;
        });
        // Work out of doors first (it is seldom hidden behind a building).
        var outdoors = new[] { SettlerActivity.Harvesting, SettlerActivity.Building, SettlerActivity.Sowing, SettlerActivity.Reaping, SettlerActivity.CarryingToStorage };
        foreach (var s in world.Settlers.OrderBy(s => Array.IndexOf(outdoors, s.Activity) is var k && k < 0 ? 99 : k).ThenBy(s => s.Id.Value))
        {
            if (!Busy(s) || Hidden(s.Position) || !shown.Add(s.Activity)) continue;
            await Shot($"people_at_{s.Activity.ToString().ToLowerInvariant()}_{s.RaceId}", s.Position, 4f, magnify: 2);
            if (shown.Count >= 6) break;
        }
        GD.Print($"SHOWCASE people settlers {crowd.Count}: " + string.Join(", ", world.Settlers.GroupBy(s => s.Activity).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
    }

    private async Task Shot(string name, Vec2 world, float zoom, int magnify = 1)
    {
        _main.Camera.Zoom = new Vector2(zoom, zoom);
        _main.Camera.CenterOn(Units.ToScreen(world));
        await Frames(4);
        _main.WorldView.Flora.Flush();
        await Frames(2);
        System.IO.Directory.CreateDirectory(_dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_dir, name + ".png"));
        if (magnify > 1)
        {
            // The middle of the frame, enlarged (nearest) for reviewing small figures.
            var image = GetViewport().GetTexture().GetImage();
            var w = image.GetWidth() / magnify;
            var h = image.GetHeight() / magnify;
            var crop = image.GetRegion(new Rect2I((image.GetWidth() - w) / 2, (image.GetHeight() - h) / 2, w, h));
            crop.Resize(w * magnify, h * magnify, Image.Interpolation.Nearest);
            crop.SavePng(System.IO.Path.Combine(_dir, name + "_x" + magnify + ".png"));
        }
        GD.Print($"SHOWCASE {name} at {world} zoom {zoom}");
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
