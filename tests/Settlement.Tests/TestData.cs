using Settlement.Core.Defs;
using Settlement.Simulation.World;

namespace Settlement.Tests;

internal static class TestData
{
    private static readonly Lazy<DefDatabase> RealDefs = new(() => DefDatabase.LoadFromDirectory(DefsDirectory));

    public static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MedievalSettlement.sln")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    public static string DefsDirectory => Path.Combine(RepoRoot, "data", "defs");

    /// <summary>The real shipped definitions from data/defs.</summary>
    public static DefDatabase Defs => RealDefs.Value;

    /// <summary>A flat map of plain grass (100 x 100 m with default 2 m cells), for predictable placement tests.</summary>
    public static GameWorld FlatWorld(int cells = 50) => FlatWorld(Defs, cells);

    /// <summary>The same flat map with other definitions (see <see cref="With"/>).</summary>
    public static GameWorld FlatWorld(DefDatabase defs, int cells = 50, ulong seed = 1)
    {
        var map = new TerrainMap(cells, cells, defs.WorldGen.CellSize);
        var grass = defs.TerrainIndexOf("grass");
        for (var y = 0; y < cells; y++)
        for (var x = 0; x < cells; x++)
            map.SetTerrain(x, y, grass);
        // Random events off: tests that need threats trigger them explicitly.
        return new GameWorld(defs, map, seed) { ThreatsEnabled = false };
    }

    /// <summary>The shipped definitions with a change (e.g. a deterministic spread chance).</summary>
    /// <summary>The game's data with weather that harms no buildings: for tests of wear, decay and repair alone.</summary>
    public static DefDatabase NoStorms { get; } =
        With(s => s with { Climate = s.Climate with { Weather = [.. s.Climate.Weather.Select(w => w with { BuildingDamage = 0 })] } });

    /// <summary>The game's data as before stage С1: nothing goes bad, needs seed or wears out the soil.</summary>
    public static DefDatabase Lossless { get; } = With(s => s with
    {
        Resources = [.. s.Resources.Select(r => r with { SpoilPerDay = 0 })],
        Crops = [.. s.Crops.Select(c => c with { SeedPer100M2 = 0, Exhausts = 0 })],
    });

    public static DefDatabase With(Func<DefSet, DefSet> change) => new(change(Defs.Set));

    public static void Paint(GameWorld world, string terrainId, int x0, int y0, int x1, int y1)
    {
        var t = world.Defs.TerrainIndexOf(terrainId);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
            world.Map.SetTerrain(x, y, t);
        world.RefreshNavigation();
    }
}
