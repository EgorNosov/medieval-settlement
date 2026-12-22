using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;
using Settlement.Simulation.Threats;
using Trade = Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>What the weather does in the game (redesign R10c): storms, wind and fire, snow and ice underfoot, fog.</summary>
public class WeatherMechanicsTests
{
    private static DefDatabase D => TestData.Defs;
    private static GroundCoverSettings G => D.Climate.Ground;
    private static int Weather(string id) => D.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i;
    private static long TicksPerDay => ClimateSystem.TicksPerDay(D, 0.1);

    private static void Cover(GameSimulation sim, double snow, double ice)
    {
        var c = sim.World.Climate;
        c.SnowBefore = c.Snow = snow;
        c.IceBefore = c.Ice = ice;
        for (var i = 0; i < 10; i++) sim.StepOnce();
    }

    private static GameSimulation Still(GameWorld w)
    {
        var sim = new GameSimulation(w);
        sim.StepOnce();
        ClimateTests.SetClimate(w, "winter");
        return sim;
    }

    // ----- Storms -----

    private static double LostInAStorm(double wear, string weather = "storm", string def = "house", double strength = 1)
    {
        // The luck of the day evened out over many buildings.
        var w = TestData.FlatWorld(TestData.With(s => s with { Condition = s.Condition with { RepairBelowHp = 0.01, RepairAtWear = 1 } }), 100);
        var ids = new List<BuildingId>();
        for (var i = 0; i < 40; i++)
        {
            var b = w.AddBuilding(def, new Vec2(12 + i % 8 * 20, 12 + i / 8 * 20), 0, complete: true);
            w.GetState(b.Id)!.Wear = wear;
            ids.Add(b.Id);
        }
        ClimateTests.SetClimate(w, "autumn");
        w.Climate.Hold(new WeatherSpell(Weather(weather), strength, 0, 0.9));
        var system = new ConditionSystem();
        var hp = w.Defs.Building(def).Hp;
        for (long t = 0; t < TicksPerDay; t += system.Interval) system.Tick(new SimContext(w, new(), t, 0.1));
        return ids.Average(id => 1 - (w.GetState(id)?.Hp ?? 0) / hp);
    }

    [Fact]
    public void StormsHarmBuildingsWornOnesMoreAndByTheirStrength()
    {
        var full = D.Weather[Weather("storm")].BuildingDamage;
        var fresh = LostInAStorm(0);
        Assert.InRange(fresh, full * 0.75, full * 1.25);
        Assert.InRange(LostInAStorm(0, strength: 0.5) / fresh, 0.45, 0.55);
        Assert.InRange(LostInAStorm(0.5) / fresh, 2.3, 2.8); // 1 + 3 × 0.5
        Assert.InRange(LostInAStorm(0, "blizzard"), 0.01, fresh);
        Assert.Equal(0, LostInAStorm(0, "rain"));
        Assert.Equal(0, LostInAStorm(0, def: "well"));
        Assert.True(LostInAStorm(0, def: "stone_wall") < fresh * 0.2);
    }

    [Fact]
    public void NoStormFellsAnySoundBuildingInADay()
    {
        var c = D.Condition;
        var worst = D.Weather.Max(w => w.BuildingDamage) * D.Buildings.Max(b => b.StormFactor) * (1 + c.StormSpread);
        Assert.True(worst * (1 + c.StormWearFactor * c.WornAt) < 1 - c.DamagedBelow + 1e-9, "a building just worn is not even damaged by one storm day");
    }

    [Fact]
    public void AStormFinishesOffAWreckAndLeavesARuinOfTheStorm()
    {
        var w = TestData.FlatWorld(50);
        var sim = Still(w);
        var house = w.AddBuilding("house", new Vec2(50, 50), 0, complete: true);
        var state = w.GetState(house.Id)!;
        state.RepairPriority = RepairPriority.Off;
        state.Hp = 0.05;
        var destroyed = new List<BuildingDestroyed>();
        sim.Events.Subscribe<BuildingDestroyed>(destroyed.Add);
        w.Climate.Hold(new WeatherSpell(Weather("storm"), 1, 0, 1));
        for (var i = 0; i < 100; i++) sim.StepOnce();
        Assert.Equal(BuildingDestroyed.Storm, Assert.Single(destroyed).Cause);
        Assert.Equal(BuildingDestroyed.Storm, w.GetRuin(house.Id)!.Cause);
        var loaded = w.StagesOf(house.Id);
        Assert.Equal(0, loaded.Soot);
    }

    // ----- Wind and fire -----

    private static (int Down, int Up, int Both) Jumps(double wind)
    {
        int down = 0, up = 0;
        for (var n = 0; n < 60; n++)
        {
            var map = TestData.FlatWorld(60).Map;
            var w = new GameWorld(D, map, (ulong)n + 1) { ThreatsEnabled = false };
            // Same distance on both sides, wind blowing towards +X.
            var fire = w.AddBuilding("house", new Vec2(60, 60), 0, complete: true);
            var side = w.Defs.Building("house").Width + 6;
            var east = w.AddBuilding("house", new Vec2(60 + side, 60), 0, complete: true);
            var west = w.AddBuilding("house", new Vec2(60 - side, 60), 0, complete: true);
            ClimateTests.SetClimate(w, "summer");
            w.Climate.Hold(new WeatherSpell(Weather("clear"), 1, 0, wind));
            var system = new FireSystem();
            for (long t = 0; t < 1000; t += system.Interval)
            {
                w.GetState(fire.Id)!.Fire = 1;
                w.GetState(fire.Id)!.Hp = 1000;
                system.Tick(new SimContext(w, new(), t, 0.1));
                if (w.GetState(east.Id)!.Burning) { down++; break; }
                if (w.GetState(west.Id)!.Burning) { up++; break; }
            }
        }
        return (down, up, down + up);
    }

    [Fact]
    public void WindCarriesFireDownwind()
    {
        var calm = Jumps(0);
        var windy = Jumps(1);
        Assert.True(calm.Up > 5 && calm.Down > 5, $"calm: {calm}");
        Assert.True(windy.Both > calm.Both, $"calm {calm}, windy {windy}");
        Assert.True(windy.Down > 5 * Math.Max(1, windy.Up), $"windy: {windy}");
    }

    [Fact]
    public void AStrongWindCarriesFireFurtherThanACalmDay()
    {
        var w = TestData.FlatWorld(60);
        var a = w.AddBuilding("house", new Vec2(40, 60), 0, complete: true);
        var b = w.AddBuilding("house", new Vec2(60, 60), 0, complete: true);
        Assert.Equal(0.7, FireSystem.Downwind(a, b, new Vec2(0.7, 0.2)), 9);
        Assert.Equal(-0.7, FireSystem.Downwind(b, a, new Vec2(0.7, 0.2)), 9);
        Assert.Equal(0, FireSystem.Downwind(a, b, Vec2.Zero), 9);
    }

    // ----- Snow and ice underfoot -----

    [Fact]
    public void DeepSnowSlowsWalkingOffTheRoadsOnly()
    {
        var w = TestData.FlatWorld(50);
        var sim = Still(w);
        w.AddRoad("dirt_road", new Vec2(10, 51), new Vec2(90, 51));
        var road = w.Nav.CellOf(new Vec2(50, 51));
        var open = w.Nav.CellOf(new Vec2(50, 71));
        var roadCost = w.Nav.Cost(road.X, road.Y);
        Cover(sim, 0.1, 0);
        Assert.Equal(1f, w.Nav.Cost(open.X, open.Y));
        for (var stage = 1; stage <= G.SnowStages.Count; stage++)
        {
            Cover(sim, G.SnowStages[stage - 1] + 0.01, 0);
            Assert.Equal(stage, w.Climate.SnowStage);
            Assert.Equal(G.SnowMoveCost[stage - 1], w.Nav.Cost(open.X, open.Y), 5);
            Assert.Equal(G.SnowMoveCost[stage - 1], w.EnemyNav.Cost(open.X, open.Y), 5);
            Assert.Equal(roadCost, w.Nav.Cost(road.X, road.Y));
        }
        // Something built in the snow, and the snow gone: the ground is as before.
        var house = w.AddBuilding("house", new Vec2(50, 80), 0, complete: true);
        w.RemoveBuilding(house.Id);
        var (hx, hy) = w.Nav.CellOf(house.Position);
        Assert.Equal(G.SnowMoveCost[^1], w.Nav.Cost(hx, hy), 5);
        Cover(sim, 0, 0);
        Assert.Equal(1f, w.Nav.Cost(open.X, open.Y));
        Assert.Equal(1f, w.Nav.Cost(hx, hy));
    }

    /// <summary>Land west and east of a lake (deep water, cells x 20..29) that reaches from edge to edge, or leaves a way round in the south.</summary>
    private static GameWorld Lake(bool wayRound, string water = "deep_water")
    {
        var w = TestData.FlatWorld(60);
        TestData.Paint(w, water, 20, 0, 29, wayRound ? 49 : 59);
        w.RefreshNavigation();
        return w;
    }

    [Fact]
    public void ThickIceIsAShortcutAcrossALakeAndThinIceIsAvoided()
    {
        var w = Lake(wayRound: true);
        var sim = Still(w);
        Vec2 west = new(30, 20), east = new(70, 20), middle = new(50, 20);
        bool Crosses() => Pathfinder.FindPath(w.Nav, west, east)!.Any(p => p.X is > 41 and < 59 && p.Y < 98);

        Cover(sim, 0, G.IceHolds - 0.02);
        Assert.Equal(IceState.None, w.Climate.IceState); // never held yet
        Assert.False(w.Nav.IsWalkable(middle));
        Assert.False(Crosses());

        Cover(sim, 0, G.IceHolds + 0.01);
        Assert.Equal(IceState.Firm, w.Climate.IceState);
        Assert.True(w.Nav.IsWalkable(middle));
        Assert.False(w.Nav.IsGround(middle));
        Assert.True(Crosses());
        // Nobody may be ordered to stand on it, and someone on it still belongs to the land.
        Assert.Equal(w.Nav.RegionOf(west), w.Nav.RegionOf(middle));

        Cover(sim, 0, (G.IceHolds + G.IceBreaks) / 2);
        Assert.Equal(IceState.Thin, w.Climate.IceState);
        Assert.Equal((float)G.ThinIceMoveCost, w.Nav.Cost(25, 10));

        Cover(sim, 0, G.IceBreaks - 0.01);
        Assert.Equal(IceState.None, w.Climate.IceState);
        Assert.False(w.Nav.IsWalkable(middle));
        Assert.False(Crosses());
    }

    [Fact]
    public void IceConnectsNoAreasSoTheThawCutsNobodyOff()
    {
        var w = Lake(wayRound: false);
        var sim = Still(w);
        Cover(sim, 0, 1);
        Vec2 west = new(20, 60), east = new(90, 60), middle = new(50, 60);
        Assert.NotEqual(w.Nav.RegionOf(west), w.Nav.RegionOf(east));
        // The larger shore (30 columns against 20) is where someone on the ice belongs.
        Assert.Equal(w.Nav.RegionOf(east), w.Nav.RegionOf(middle));
        Assert.Equal(-1, w.Nav.RegionOf(25, 30));
    }

    [Fact]
    public void RiversDoNotFreezeUnderfootAndShallowsGetEasier()
    {
        var river = Lake(true, "river");
        Cover(Still(river), 0, 1);
        Assert.Equal((float)D.Terrains.First(t => t.Id == "river").MoveCost, river.Nav.Cost(25, 10));
        var shallow = Lake(true, "shallow_water");
        Cover(Still(shallow), 0, 1);
        Assert.Equal((float)G.IceMoveCost, shallow.Nav.Cost(25, 10));
        Assert.True(shallow.Nav.IsGround(25, 10));
    }

    [Fact]
    public void WhoeverIsOnTheIceWhenItBreaksGetsAshore()
    {
        var w = Lake(wayRound: true);
        var sim = Still(w);
        Cover(sim, 0, 1);
        Vec2 middle = new(50, 20);
        var settler = w.AddSettler("human", middle);
        var raid = w.StartRaid("wolves", "wolf", middle, 1, 0);
        var wolf = w.GetEnemy(raid.Members[0])!;
        // A caravan on its way over the ice further south, and one that has yet to reach it.
        var post = w.AddBuilding("trading_post", new Vec2(90, 60), 0, complete: true);
        var access = w.AccessPoint(post.Id)!.Value;
        Trade.Caravan Coming(Vec2 at) => new(w.NextCaravanId++, at, new Vec2(1, at.Y), post.Id) { Path = Pathfinder.FindPath(w.Nav, at, access) };
        Trade.Caravan onIce = Coming(new Vec2(50, 60)), before = Coming(new Vec2(30, 60));
        w.Caravans.AddRange([onIce, before]);
        var c = w.Climate;
        c.SnowBefore = c.Snow = c.IceBefore = c.Ice = 0;
        new GroundCoverSystem().Tick(new SimContext(w, new(), 10, 0.1));
        Assert.All([wolf.Position, onIce.Position, before.Position], p => Assert.True(w.Nav.IsWalkable(p)));
        Assert.All([onIce, before], v => Assert.All(v.Path!, p => Assert.True(w.Nav.IsWalkable(p))));
        w.RemoveEnemy(wolf.Id);
        for (var i = 0; i < 400 && !w.Nav.IsWalkable(settler.Position); i++) sim.StepOnce();
        Assert.True(w.Nav.IsWalkable(settler.Position));
    }

    [Fact]
    public void SnowAndIceUnderfootAreSavedMidThaw()
    {
        var sim = new GameSimulation(D, 777);
        sim.StepOnce();
        Cover(sim, 0.8, 1);
        Cover(sim, 0.8, (G.IceHolds + G.IceBreaks) / 2);
        Assert.Equal(IceState.Thin, sim.World.Climate.IceState);
        var loaded = SaveFile.Load(D, SaveFile.Write(sim));
        Assert.Equal(IceState.Thin, loaded.World.Climate.IceState);
        Assert.Equal(sim.World.Climate.SnowStage, loaded.World.Climate.SnowStage);
        for (var y = 0; y < sim.World.Map.Height; y++)
        for (var x = 0; x < sim.World.Map.Width; x++)
            if (sim.World.Nav.Cost(x, y) != loaded.World.Nav.Cost(x, y) || sim.World.Nav.RegionOf(x, y) != loaded.World.Nav.RegionOf(x, y))
                Assert.Fail($"cell {x},{y} differs");
        for (var i = 0; i < 1500; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
    }

    // ----- Wet ground (stage R10e) -----

    [Fact]
    public void RainSoaksTheGroundAndTheSunDriesIt()
    {
        var w = TestData.FlatWorld();
        var sim = new GameSimulation(w);
        sim.StepOnce();
        w.Climate.Next = null;
        double After(string weather, double strength, int ticks)
        {
            w.Climate.Hold(new WeatherSpell(Weather(weather), strength, 0, 0.3));
            for (var i = 0; i < ticks; i++) sim.StepOnce();
            return w.Climate.Wet;
        }
        w.Climate.Wet = 0;
        var perTick = D.Weather[Weather("rain")].Wet / TicksPerDay;
        Assert.Equal(100 * perTick, After("rain", 1, 100), 9);
        Assert.Equal(150 * perTick, After("rain", 0.5, 100), 9); // a drizzle soaks half as fast
        Assert.Equal(1, After("thunder", 1, 400), 9);
        Assert.True(After("clear", 1, 200) is > 0 and < 1);
        Assert.Equal(0, After("heat", 1, 400), 9);
    }

    [Fact]
    public void ChoosingTheWeatherThatIsAlreadyComingHurriesIt()
    {
        var w = TestData.FlatWorld();
        w.Creative.Enabled = true;
        var sim = new GameSimulation(w);
        sim.StepOnce();
        var c = w.Climate;
        var clear = new WeatherSpell(Weather("clear"), 1, 0, 0.1);
        c.Hold(new WeatherSpell(Weather("fog"), 1, 0, 0));
        c.ChangeTo(clear, 1, 300);
        for (var i = 0; i < 60; i++) sim.StepOnce();
        var before = c.Blend;
        Assert.InRange(before, 0.1, 0.3);
        sim.Enqueue(new SetWeatherCommand(clear.Weather));
        sim.StepOnce();
        Assert.InRange(c.Blend, before, before + 0.05); // no jump
        for (var i = 0; i < D.Climate.Fronts.CreativeTransitionSeconds * 10; i++) sim.StepOnce();
        Assert.Equal(1, c.Blend);
        Assert.Equal(clear.Weather, c.Weather);
    }

    [Fact]
    public void WetnessIsSavedAndRefusedOutOfRange()
    {
        var sim = new GameSimulation(D, 777);
        sim.StepOnce();
        sim.World.Climate.Wet = 0.4;
        Assert.Equal(0.4, SaveFile.Load(D, SaveFile.Write(sim)).World.Climate.Wet, 12);
        sim.World.Climate.Wet = 1.5;
        Assert.ThrowsAny<Exception>(() => SaveFile.Load(D, SaveFile.Write(sim)));
    }

    [Fact]
    public void WetSoilMakesCropsGrowFasterAsItDriesLess()
    {
        var w = TestData.FlatWorld();
        ClimateTests.SetClimate(w, "summer");
        w.Climate.Hold(new WeatherSpell(Weather("clear"), 1, 0, 0));
        Assert.True(D.Climate.Wet.CropGrowth > 1);
        w.Climate.Wet = 0;
        var dry = w.CropGrowthFactor;
        w.Climate.Wet = 1;
        Assert.Equal(dry * D.Climate.Wet.CropGrowth, w.CropGrowthFactor, 12);
        w.Climate.Wet = 0.5;
        Assert.Equal(dry * (1 + (D.Climate.Wet.CropGrowth - 1) / 2), w.CropGrowthFactor, 12);
    }

    [Fact]
    public void AFireOnWetGroundGrowsSlowerAndJumpsLess()
    {
        // A short fire after the rain and on a dry day: the sky is clear in both.
        double Fire(double wet)
        {
            var w = TestData.FlatWorld();
            var b = w.AddBuilding("house", new Vec2(30, 30), 0, complete: true);
            w.Climate.Hold(new WeatherSpell(Weather("clear"), 1, 0, 0));
            w.Climate.Wet = wet;
            w.Ignite(b.Id);
            var system = new FireSystem();
            for (long t = 0; t < 200; t += system.Interval) system.Tick(new SimContext(w, new(), t, 0.1));
            return w.GetState(b.Id)!.Fire;
        }
        var start = D.Threats.Fire.StartIntensity;
        Assert.True(D.Climate.Wet.FireDamp < D.Threats.Fire.GrowthPerSecond, "wet ground alone does not put a fire out");
        Assert.InRange(Fire(1), start + 1e-6, Fire(0) - 0.05);
        Assert.InRange(Fire(0.5), Fire(1) + 0.01, Fire(0) - 0.01);

        var world = TestData.FlatWorld();
        world.Climate.Hold(new WeatherSpell(Weather("clear"), 1, 0, 0));
        world.Climate.Wet = 0;
        Assert.Equal(1, world.FireSpreadFactor, 12);
        world.Climate.Wet = 1;
        Assert.Equal(D.Climate.Wet.FireSpread, world.FireSpreadFactor, 12);
    }

    [Fact]
    public void WetSoilKeepsTheYearsHarvestAboutAsItWas()
    {
        // The rain's own bonus to growth was lowered when wet soil got one (stage R10f): over many
        // growing seasons crops grow about as fast as they did with 1.3 and 1.2 in the rain.
        double Old(WeatherSpell s) => 1 + (D.Weather[s.Weather].Id switch { "rain" => 1.3, "thunder" => 1.2, _ => D.Weather[s.Weather].Growth } - 1) * s.Intensity;
        var w = TestData.FlatWorld(10);
        var system = new ClimateSystem();
        double now = 0, before = 0;
        var c = w.Climate;
        for (long t = 0; t < TicksPerDay * D.Calendar.DaysPerYear * 12; t++)
        {
            w.Day = t / TicksPerDay;
            system.Tick(new SimContext(w, new(), t, 0.1));
            if (t % 50 != 0) continue;
            now += w.CropGrowthFactor;
            before += w.Season.Growth * (Old(c.From) + (Old(c.To) - Old(c.From)) * c.Blend);
        }
        Assert.InRange(now / before, 0.97, 1.05);
    }

    // ----- Fog -----

    [Fact]
    public void FogShortensSightAndShotsButNotHandToHandReach()
    {
        var w = TestData.FlatWorld(60);
        ClimateTests.SetClimate(w, "autumn");
        Assert.Equal(30, w.InSight(30), 9);
        w.Climate.Hold(new WeatherSpell(Weather("fog"), 1, 0, 0));
        var v = D.Weather[Weather("fog")].Visibility;
        Assert.Equal(30 * v, w.InSight(30), 9);
        Assert.Equal(1.5, w.InSight(1.5), 9);
        Assert.Equal(D.Military.MeleeRange, w.InSight(D.Military.MeleeRange + 0.1), 9);
    }

    [Fact]
    public void ATowerDoesNotSeeEnemiesDeepInTheFog()
    {
        double HpLeft(string weather)
        {
            var w = TestData.FlatWorld(60);
            var tower = w.AddBuilding("watchtower", new Vec2(60, 60), 0, complete: true);
            var guard = w.AddSettler("human", new Vec2(60, 70));
            w.GetState(tower.Id)!.Garrison.Add(guard.Id);
            var range = D.Building("watchtower").Defense!.Range;
            var wolf = w.AddEnemy("wolf", w.StartRaid("wolves", "wolf", new Vec2(110, 110), 0, 0).Id, new Vec2(60 + range * 0.7, 60));
            ClimateTests.SetClimate(w, "autumn", weather);
            new MilitarySystem().Tick(new SimContext(w, new(), 1, 0.1));
            return wolf.Hp / D.Enemy("wolf").Hp;
        }
        Assert.True(HpLeft("clear") < 1);
        Assert.Equal(1, HpLeft("fog"));
    }

    [Fact]
    public void WeatherMechanicsDataIsValidated()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Climate = s.Climate with { Ground = new() { SnowStages = [0.7, 0.3], SnowMoveCost = [1.1, 0.5], IceHolds = 0.5, IceBreaks = 0.6, IceMoveCost = 0.5 } },
            Condition = s.Condition with { StormSpread = 2 },
            Threats = s.Threats with { Fire = s.Threats.Fire with { WindReach = 3 } },
        }));
        foreach (var part in new[] { "snowStages", "snowMoveCost", "iceBreaks", "iceMoveCost", "stormSpread", "windReach" })
            Assert.Contains(bad.Errors, e => e.Contains(part));
    }
}
