using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>
/// A complete working village on a 160 × 160 m flat world, for long-run economy tests:
/// a forest with wood on the east side, two storehouses in the middle and every building the
/// stage 4 economy needs (farms with crop fields), all finished. Nothing is placed by the player afterwards.
/// </summary>
internal sealed class SettlementFixture
{
    public GameSimulation Sim { get; }
    public GameWorld World => Sim.World;
    public List<BuildingId> Farms { get; } = [];
    public List<BuildingId> Fields { get; } = [];

    private readonly List<Vec2> _slots = [];
    private readonly HashSet<int> _used = [];

    public SettlementFixture(int settlers, int houses, Dictionary<string, int> stock, Action<SettlementFixture>? extra = null,
        Settlement.Core.Defs.DefDatabase? defs = null, ulong seed = 1)
    {
        var world = TestData.FlatWorld(defs ?? TestData.Defs, 80, seed);
        TestData.Paint(world, "forest", 62, 0, 79, 79);
        var wood = world.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "wood").i;
        for (var y = 0; y < 80; y++)
        for (var x = 62; x < 80; x++)
            world.Map.Deposits.Set(x, y, wood, 20);
        // Iron ore hills along the south edge (x = 20…60 m, y = 148…160 m).
        TestData.Paint(world, "rock", 10, 74, 29, 79);
        var ore = world.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "iron_ore").i;
        for (var y = 74; y < 80; y++)
        for (var x = 10; x < 30; x++)
            world.Map.Deposits.Set(x, y, ore, 40);
        world.RefreshNavigation();
        Sim = new GameSimulation(world);

        // A grid of 14 m plots between x = 14…98 and y = 14…140, filled row by row.
        // A few plots stay free in the middle of each side: the year tests are balanced on this very layout.
        var (mw, mh) = (world.Map.WorldWidth, world.Map.WorldHeight);
        Vec2[] free = [new(mw / 2, 12), new(mw / 2, mh - 12), new(12, mh / 2), new(mw - 12, mh / 2)];
        for (var y = 14.0; y <= 140; y += 14)
        for (var x = 14.0; x <= 98; x += 14)
            if (!free.Any(c => new OrientedRect(c, 14, 14, 0).Intersects(new OrientedRect(new Vec2(x, y), 14, 14, 0))))
                _slots.Add(new Vec2(x, y));

        var store = Place("storehouse");
        Place("storehouse");
        Place("storehouse");
        Place("storehouse");
        Place("well");
        Place("well");
        Place("tavern");
        // Food workshops next to the storehouses: hauling distance decides their output.
        Place("mill");
        Place("mill");
        Place("bakery");
        Place("bakery");
        Place("bakery");
        // Two farms, each with its fields around it: grain on most, flax on the rest.
        for (var i = 0; i < 2; i++)
        {
            var farm = Place("farm");
            Farms.Add(farm);
            var centre = World.GetBuilding(farm)!.Position;
            for (var k = 0; k < GrainFieldsPerFarm + FlaxFieldsPerFarm; k++)
            {
                var field = PlaceNear("field", centre, World.Defs.Building("farm").Farming!.Radius);
                if (k >= GrainFieldsPerFarm) World.GetState(field)!.Field!.Crop = "flax";
                Fields.Add(field);
            }
        }
        PlaceAt("woodcutter", new Vec2(114, 42)); // at the forest edge (x = 124 m)
        Place("woodshed");
        Place("woodshed");
        Place("woodshed"); // winter burns twice the firewood
        PlaceAt("mine", new Vec2(70, 153));
        Place("smelter");
        Place("smithy");
        Place("tailor");
        Place("tailor");
        for (var i = 0; i < houses - houses / 2; i++) Place("house");
        // Watchtowers among the homes, so every house feels safe.
        Place("watchtower");
        for (var i = 0; i < houses / 2; i++) Place("house");
        Place("watchtower");
        extra?.Invoke(this);

        foreach (var (res, n) in stock) World.AddToStorages(res, n, World.GetBuilding(store)!.Position);
        var anchor = World.AccessPoint(store)!.Value;
        for (var i = 0; i < settlers; i++) World.AddSettler("human", anchor + new Vec2(i % 6 * 0.8, i / 6 * 0.8));
    }

    public const int GrainFieldsPerFarm = 4;
    public const int FlaxFieldsPerFarm = 2;

    /// <summary>Next free plot in row order.</summary>
    public BuildingId Place(string defId)
    {
        var i = Enumerable.Range(0, _slots.Count).First(i => !_used.Contains(i));
        _used.Add(i);
        return PlaceAt(defId, _slots[i]);
    }

    /// <summary>Free plot nearest to a point, within a radius.</summary>
    public BuildingId PlaceNear(string defId, Vec2 centre, double radius)
    {
        var i = Enumerable.Range(0, _slots.Count)
            .Where(i => !_used.Contains(i) && _slots[i].DistanceTo(centre) <= radius)
            .OrderBy(i => _slots[i].DistanceTo(centre)).ThenBy(i => i)
            .First();
        _used.Add(i);
        return PlaceAt(defId, _slots[i]);
    }

    public BuildingId PlaceAt(string defId, Vec2 p)
    {
        var error = World.CheckBuildingPlacement(defId, p, 0);
        if (error != PlacementError.None) throw new InvalidOperationException($"{defId} at {p}: {error}");
        return World.AddBuilding(defId, p, 0, complete: true).Id;
    }

    public double Days => Sim.GameSeconds / World.Defs.Calendar.SecondsPerDay;

    public void RunDays(double days, Action? everyDay = null)
    {
        var ticksPerDay = (int)Math.Round(World.Defs.Calendar.SecondsPerDay * Sim.Clock.TicksPerSecond);
        var total = (int)Math.Round(days * ticksPerDay);
        for (var i = 1; i <= total; i++)
        {
            Sim.StepOnce();
            if (i % ticksPerDay == 0) everyDay?.Invoke();
        }
    }
}
