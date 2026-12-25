using Settlement.Core.Geometry;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Sound;

/// <summary>What lies around the listener, 0..1 each: running water, still water, woods.</summary>
public readonly record struct Surroundings(double River, double StillWater, double Woods)
{
    /// <summary>How far the ear looks round, metres.</summary>
    public const double Radius = 55;
    private const double Step = 5;
    /// <summary>This share of the ground under trees is a forest already.</summary>
    private const double Forest = 0.3;

    /// <summary>Looks round on a coarse grid: water by the nearest, woods by their share of the ground. Ice is silent.</summary>
    /// <param name="wood">Resource index of wood; below 0 = none.</param>
    public static Surroundings Of(TerrainMap map, WaterBodies water, int wood, Vec2 at, double ice)
    {
        double river = 0, still = 0, woods = 0, ground = 0;
        for (var dy = -Radius; dy <= Radius; dy += Step)
        for (var dx = -Radius; dx <= Radius; dx += Step)
        {
            var p = at + new Vec2(dx, dy);
            var near = 1 - Math.Sqrt(dx * dx + dy * dy) / Radius;
            if (near <= 0 || p.X < 0 || p.Y < 0 || p.X >= map.WorldWidth || p.Y >= map.WorldHeight) continue;
            var (x, y) = map.CellOf(p);
            ground += near;
            if (water.BodyAt(x, y) is { } body)
            {
                if (body.Kind == WaterKind.River) river = Math.Max(river, near * near);
                else still = Math.Max(still, near * near);
            }
            else if (wood >= 0 && map.Deposits.ResourceAt(x, y) == wood && map.Deposits.AmountAt(x, y) > 0) woods += near;
        }
        var open = 1 - Math.Clamp(ice, 0, 1);
        return new Surroundings(river * open, still * open, ground > 0 ? Math.Min(1, woods / ground / Forest) : 0);
    }
}
