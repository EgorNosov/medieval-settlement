using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using System.Diagnostics;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Stage 6 balance: can a player grow the real starting camp (8 settlers, a storehouse, a well and
/// a few days of food) on a generated map into a living village? A simple scripted player places the
/// usual buildings in the usual order when the stock allows — the way the in-game hints suggest.
/// </summary>
public class StartingCampTests(ITestOutputHelper output)
{
    private sealed class Player(GameSimulation sim)
    {
        private readonly GameWorld _w = sim.World;
        private readonly Vec2 _start = sim.World.Map.StartPosition;
        public List<string> Log { get; } = [];

        private int Count(string def) => _w.Buildings.Count(b => b.DefId == def);
        private int Stock(string r) => _w.StockTotal(r);

        private bool Affordable(string def, int reserveWood = 0)
        {
            foreach (var (res, amount) in _w.Defs.Building(def).Cost)
            {
                var pending = _w.ConstructionSites().Sum(x => x.Site.Required.GetValueOrDefault(res) - x.Site.DeliveredAmount(res));
                if (Stock(res) - pending < amount + (res == "wood" ? reserveWood : 0)) return false;
            }
            return true;
        }

        /// <summary>Free, reachable spot for a building as close as possible to a point.</summary>
        private Vec2? Spot(string def, Vec2 near, double minDistance = 0, double maxDistance = 90)
        {
            var d = _w.Defs.Building(def);
            var region = _w.Nav.RegionOf(_start + new Vec2(0, 6));
            for (var r = minDistance; r < maxDistance; r += 2)
            for (var a = 0; a < 24; a++)
            {
                var p = near + new Vec2(Math.Cos(a * Math.PI / 12), Math.Sin(a * Math.PI / 12)) * r;
                if (_w.CheckBuildingPlacement(def, p, 0) != PlacementError.None) continue;
                if (!d.Field && _w.Nav.RegionOf(p + new Vec2(0, d.Depth / 2.0 + 1.5)) != region) continue;
                return p;
            }
            return null;
        }

        /// <summary>Nearest cell with a deposit of the resource (what a woodcutter, quarry or gatherer needs).</summary>
        private Vec2? NearestDeposit(string resource)
        {
            var index = _w.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == resource).i;
            var map = _w.Map;
            Vec2? best = null;
            var bestD = double.MaxValue;
            for (var y = 0; y < map.Height; y++)
            for (var x = 0; x < map.Width; x++)
            {
                if (map.Deposits.ResourceAt(x, y) != index || map.Deposits.AmountAt(x, y) <= 0) continue;
                var c = map.CellCenter(x, y);
                var dist = c.DistanceTo(_start);
                if (dist < bestD) (best, bestD) = (c, dist);
            }
            return best;
        }

        private bool Place(string def, Vec2 near, double minDistance = 0)
        {
            if (!Affordable(def) || Spot(def, near, minDistance) is not { } p) return false;
            sim.Enqueue(new PlaceBuildingCommand(def, p, 0));
            Log.Add($"day {_w.Day}: {def}");
            return true;
        }

        /// <summary>A field inside the working radius of some farm (the radius the game draws); else one more farm.</summary>
        private bool PlaceField()
        {
            if (!Affordable("field")) return false;
            var field = _w.Defs.Building("field");
            foreach (var farm in _w.Buildings.Where(b => b.DefId == "farm"))
            {
                var radius = _w.Defs.Building("farm").Farming!.Radius - field.Width / 2.0;
                if (Spot("field", farm.Position, 12, radius) is not { } p) continue;
                sim.Enqueue(new PlaceBuildingCommand("field", p, 0));
                Log.Add($"day {_w.Day}: field");
                return true;
            }
            return Count("farm") < 4 && Place("farm", _w.Buildings.Last(b => b.DefId == "farm").Position, 40);
        }

        private Vec2 Towards(Vec2 target, double share) => _start + (target - _start) * share;

        /// <summary>Called at the start of every game day.</summary>
        public void Plan()
        {
            var day = _w.Day;
            var beds = _w.Buildings.Sum(b => _w.BedsOf(b.Id));
            var farm = _w.Buildings.FirstOrDefault(b => b.DefId == "farm");
            // Watching the food line in the top bar: under two days of food, no new homes (no newcomers)
            // and more land under the plough.
            var food = _w.StockValueFor(_w.Defs.NeedSettings.FoodNeed);
            var foodDays = food / Math.Max(1, _w.SettlerCount * _w.Defs.Needs[_w.Defs.NeedIndex(_w.Defs.NeedSettings.FoodNeed)].DecayPerDay);
            var hungry = day >= 10 && foodDays < 3;
            if (hungry && farm is not null && Count("field") < 20)
                PlaceField();
            if (hungry && Count("gatherer") < 2 && NearestDeposit("berries") is { } bush) Place("gatherer", Towards(bush, 0.9));

            if (Count("gatherer") == 0 && NearestDeposit("berries") is { } berries) Place("gatherer", Towards(berries, 0.8));
            if (Count("woodcutter") == 0 && NearestDeposit("wood") is { } forest) Place("woodcutter", Towards(forest, 0.85));
            if (Count("farm") == 0) Place("farm", _start + new Vec2(0, 22), 8);
            if (farm is not null && Count("field") < (day < 6 ? 2 : day < 14 ? 4 : 6))
                PlaceField();
            if (Count("house") < 2) Place("house", _start + new Vec2(-14, 12));
            if (Count("storehouse") < 2 && day >= 1) Place("storehouse", _start + new Vec2(0, -14), 4);
            if (Count("woodshed") == 0 && day >= 1) Place("woodshed", _start + new Vec2(14, 12));
            if (Count("quarry") == 0 && day >= 1 && NearestDeposit("stone") is { } rock) Place("quarry", Towards(rock, 0.85));
            if (Count("mill") == 0 && day >= 2) Place("mill", _start + new Vec2(16, -10));
            if (Count("bakery") == 0 && day >= 2) Place("bakery", _start + new Vec2(-16, -12));
            // Homes ahead of the population, so newcomers come.
            if (day >= 2 && !hungry && beds - _w.SettlerCount < 3 && Count("house") < 8) Place("house", _start + new Vec2(-14, 20), 4);
            if (day >= 8 && Count("tailor") == 0) Place("tailor", _start + new Vec2(20, 4));
            if (farm is not null && day >= 8 && _w.Buildings.Count(b => _w.GetState(b.Id)?.Field?.Crop == "flax") == 0
                && _w.Buildings.LastOrDefault(b => b.DefId == "field") is { } f && _w.GetState(f.Id)?.Field?.Stage == Settlement.Simulation.Farming.FieldStage.Fallow)
                sim.Enqueue(new SetFieldCropCommand(f.Id, "flax"));
            if (day >= 10 && Count("tavern") == 0) Place("tavern", _start + new Vec2(0, -20));
            if (day >= 12 && _w.SettlerCount >= 14 && Count("woodcutter") < 2 && NearestDeposit("wood") is { } forest2)
                Place("woodcutter", Towards(forest2, 0.9));
            if (day >= 14 && _w.SettlerCount >= 16 && Count("bakery") < 2) Place("bakery", _start + new Vec2(-22, -4));
            if (day >= 16 && _w.SettlerCount >= 16 && Count("farm") < 2) Place("farm", _start + new Vec2(28, 26), 8);
            if (Count("farm") >= 2 && Count("field") < 10)
                PlaceField();
            if (day >= 18 && Count("well") < 2) Place("well", _start + new Vec2(10, 18));
            // Before winter: more firewood in stock, a second woodshed and a third storehouse for the harvest.
            if (day >= 22)
                foreach (var b in _w.Buildings.Where(b => b.DefId == "woodshed" && _w.GetState(b.Id)!.StockLimit < 150).ToList())
                    sim.Enqueue(new SetStockLimitCommand(b.Id, 150));
            if (day >= 22 && Count("woodshed") < 2) Place("woodshed", _start + new Vec2(20, 16));
            if (day >= 22 && Count("storehouse") < 3) Place("storehouse", _start + new Vec2(-24, 8), 4);
        }
    }

    [Theory]
    [InlineData(777UL, false)]
    [InlineData(2024UL, false)]
    [InlineData(777UL, true)]
    public void StartingCampGrowsIntoAVillageInAYear(ulong seed, bool threats)
    {
        var sim = new GameSimulation(TestData.Defs, seed);
        var w = sim.World;
        w.ThreatsEnabled = threats;
        var player = new Player(sim);
        var deaths = new List<string>();
        sim.Events.Subscribe<SettlerDied>(e => deaths.Add($"day {w.Day}: {e.Cause}"));
        var famineDays = 0;

        var clock = Stopwatch.StartNew();
        var ticksPerDay = (int)(w.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        for (var day = 0; day < w.Defs.Calendar.DaysPerYear; day++)
        {
            player.Plan();
            for (var t = 0; t < ticksPerDay; t++) sim.StepOnce();
            var food = w.StockValueFor(w.Defs.NeedSettings.FoodNeed);
            if (w.Famine) famineDays++;
            output.WriteLine($"day {w.Day,2} {w.Season.Name,-6} pop {w.SettlerCount,2} food {food,6:0} wood {w.StockTotal("wood"),4} " +
                             $"stone {w.StockTotal("stone"),3} grain {w.StockTotal("grain"),4} bread {w.StockTotal("bread"),4} firewood {w.StockTotal("firewood"),4} " +
                             $"mood {(w.SettlerCount > 0 ? w.Settlers.Average(s => s.Mood) : 0):0.00} famine {w.Famine}");
        }
        // Profiling figures for docs/STATUS.md (printed, not asserted: they depend on the machine).
        var yearMs = clock.ElapsedMilliseconds;
        clock.Restart();
        var save = SaveFile.Write(sim);
        var writeMs = clock.ElapsedMilliseconds;
        clock.Restart();
        SaveFile.Load(TestData.Defs, save);
        output.WriteLine($"year: {yearMs} ms ({yearMs * 1000.0 / (ticksPerDay * w.Defs.Calendar.DaysPerYear):0.0} us/tick); " +
                         $"save {save.Length / 1024.0:0.0} KB, write {writeMs} ms, load {clock.ElapsedMilliseconds} ms");
        output.WriteLine(string.Join("\n", player.Log));
        output.WriteLine(string.Join("\n", deaths));
        foreach (var e in w.EventLog) output.WriteLine($"day {e.Day}: {e.Text}");
        Assert.True(w.SettlerCount >= 20, $"population {w.SettlerCount}");
        Assert.True(deaths.Count <= (threats ? 8 : 1), string.Join(", ", deaths));
        Assert.True(famineDays == 0, $"{famineDays} famine days");
        Assert.True(w.StockValueFor(w.Defs.NeedSettings.FoodNeed) > 0, "food ran out at the end of winter");
    }
}
