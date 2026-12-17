using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>
/// A complete working village on a 160 × 160 m flat world, for long-run economy tests:
/// a forest with wood on the east side, two storehouses in the middle and every building the
/// stage 3 economy needs, all finished. Nothing is placed by the player afterwards.
/// </summary>
internal sealed class SettlementFixture
{
    public GameSimulation Sim { get; }
    public GameWorld World => Sim.World;
    public List<BuildingId> Farms { get; } = [];

    private readonly List<Vec2> _slots = [];
    private int _nextSlot;

    public SettlementFixture(int settlers, int houses, Dictionary<string, int> stock, Action<SettlementFixture>? extra = null)
    {
        var world = TestData.FlatWorld(80);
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
        for (var y = 14.0; y <= 140; y += 14)
        for (var x = 14.0; x <= 98; x += 14)
            _slots.Add(new Vec2(x, y));

        var store = Place("storehouse");
        Place("storehouse");
        Place("storehouse");
        Place("storehouse");
        Place("well");
        Place("well");
        Place("watchtower");
        Place("watchtower");
        Place("tavern");
        Farms.Add(Place("farm"));
        Farms.Add(Place("farm"));
        Place("mill");
        Place("bakery");
        Place("bakery");
        PlaceAt("woodcutter", new Vec2(114, 42)); // at the forest edge (x = 124 m)
        Place("woodshed");
        Place("woodshed");
        PlaceAt("mine", new Vec2(70, 153));
        Place("smelter");
        Place("smithy");
        Place("flax_farm");
        Place("tailor");
        Place("tailor");
        for (var i = 0; i < houses; i++) Place("house");
        extra?.Invoke(this);

        foreach (var (res, n) in stock) World.AddToStorages(res, n, World.GetBuilding(store)!.Position);
        var anchor = World.AccessPoint(store)!.Value;
        for (var i = 0; i < settlers; i++) World.AddSettler("human", anchor + new Vec2(i % 6 * 0.8, i / 6 * 0.8));
    }

    public BuildingId Place(string defId) => PlaceAt(defId, _slots[_nextSlot++]);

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
