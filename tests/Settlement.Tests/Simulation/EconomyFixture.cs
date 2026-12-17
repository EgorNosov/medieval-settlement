using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>
/// A small hand-made world for economy tests (120 x 120 m of grass):
/// a forest strip with wood deposits at x = 80..110 m, a finished storehouse at (40, 60)
/// holding the given goods, and some settlers next to it.
/// </summary>
internal sealed class EconomyFixture
{
    public static readonly Vec2 StorePos = new(40, 60);
    public static readonly Vec2 WoodcutterPos = new(70, 60);

    public GameSimulation Sim { get; }
    public GameWorld World => Sim.World;
    public BuildingId Store { get; }

    public EconomyFixture(int settlers = 3, int wood = 100, int stone = 50, bool forest = true, Settlement.Core.Defs.DefDatabase? defs = null)
    {
        var world = TestData.FlatWorld(defs ?? TestData.Defs, 60);
        if (forest)
        {
            TestData.Paint(world, "forest", 40, 5, 55, 55);
            var wood0 = world.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "wood").i;
            for (var y = 5; y <= 55; y++)
            for (var x = 40; x <= 55; x++)
                world.Map.Deposits.Set(x, y, wood0, 20);
            world.RefreshNavigation();
        }

        Sim = new GameSimulation(world);
        Store = World.AddBuilding("storehouse", StorePos, 0, complete: true).Id;
        if (wood > 0) World.AddToStorages("wood", wood, StorePos);
        if (stone > 0) World.AddToStorages("stone", stone, StorePos);
        for (var i = 0; i < settlers; i++) World.AddSettler("human", new Vec2(36 + i * 2, 68));
    }

    public void Run(double gameSeconds)
    {
        var ticks = (int)Math.Round(gameSeconds * Sim.Clock.TicksPerSecond);
        for (var i = 0; i < ticks; i++) Sim.StepOnce();
    }

    /// <summary>Runs until the condition holds; returns the game seconds it took, or fails (or stops, with <paramref name="fail"/> false).</summary>
    public double RunUntil(Func<bool> condition, double maxSeconds, bool fail = true)
    {
        var start = Sim.GameSeconds;
        while (!condition())
        {
            if (Sim.GameSeconds - start > maxSeconds && !fail) break;
            if (Sim.GameSeconds - start > maxSeconds)
                throw new Xunit.Sdk.XunitException($"Condition not reached within {maxSeconds} game seconds.");
            Sim.StepOnce();
        }
        return Sim.GameSeconds - start;
    }

    public int Stock(string resource) => World.StockTotal(resource);
}
