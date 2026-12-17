using Settlement.Core.Geometry;

namespace Settlement.Simulation.Navigation;

/// <summary>
/// A* over the nav grid, 8 directions, no corner cutting past blocked cells.
/// Deterministic: ties are broken by insertion order.
/// </summary>
public static class Pathfinder
{
    private static readonly (int Dx, int Dy, float Len)[] Directions =
    [
        (1, 0, 1f), (-1, 0, 1f), (0, 1, 1f), (0, -1, 1f),
        (1, 1, MathF.Sqrt(2)), (1, -1, MathF.Sqrt(2)), (-1, 1, MathF.Sqrt(2)), (-1, -1, MathF.Sqrt(2)),
    ];

    /// <summary>
    /// Path from <paramref name="from"/> to <paramref name="to"/> as world waypoints (cell centres,
    /// ending exactly at <paramref name="to"/>). The start cell may be blocked (e.g. a building was
    /// placed on top of a settler). Returns null when the goal cannot be reached.
    /// </summary>
    public static List<Vec2>? FindPath(NavGrid grid, Vec2 from, Vec2 to, int maxExpanded = 200_000)
    {
        var (sx, sy) = grid.CellOf(from);
        var (gx, gy) = grid.CellOf(to);
        if (!grid.IsWalkable(gx, gy)) return null;
        if (sx == gx && sy == gy) return [to];

        var w = grid.Width;
        var start = sy * w + sx;
        var goal = gy * w + gx;

        var gScore = new Dictionary<int, float> { [start] = 0 };
        var cameFrom = new Dictionary<int, int>();
        var closed = new HashSet<int>();
        var open = new PriorityQueue<int, (float F, long Order)>();
        long order = 0;
        open.Enqueue(start, (Heuristic(sx, sy, gx, gy), order++));

        var expanded = 0;
        while (open.TryDequeue(out var current, out _))
        {
            if (current == goal) return Build(grid, cameFrom, current, to);
            if (!closed.Add(current)) continue;
            if (++expanded > maxExpanded) return null;

            var cx = current % w;
            var cy = current / w;
            var g = gScore[current];

            foreach (var (dx, dy, len) in Directions)
            {
                var nx = cx + dx;
                var ny = cy + dy;
                if (!grid.IsWalkable(nx, ny)) continue;
                // No squeezing diagonally between two blocked cells or around a blocked corner.
                if (dx != 0 && dy != 0 && (!grid.IsWalkable(cx + dx, cy) || !grid.IsWalkable(cx, cy + dy))) continue;

                var next = ny * w + nx;
                if (closed.Contains(next)) continue;
                // Average of both cells' cost for the step.
                var fromCost = grid.IsWalkable(cx, cy) ? grid.Cost(cx, cy) : grid.Cost(nx, ny);
                var tentative = g + len * 0.5f * (fromCost + grid.Cost(nx, ny));
                if (gScore.TryGetValue(next, out var old) && tentative >= old) continue;

                gScore[next] = tentative;
                cameFrom[next] = current;
                open.Enqueue(next, (tentative + Heuristic(nx, ny, gx, gy) * grid.MinCost, order++));
            }
        }
        return null;
    }

    private static float Heuristic(int x, int y, int gx, int gy)
    {
        var dx = Math.Abs(x - gx);
        var dy = Math.Abs(y - gy);
        return Math.Max(dx, dy) + (MathF.Sqrt(2) - 1) * Math.Min(dx, dy);
    }

    private static List<Vec2> Build(NavGrid grid, Dictionary<int, int> cameFrom, int current, Vec2 to)
    {
        var cells = new List<int> { current };
        while (cameFrom.TryGetValue(current, out var prev))
        {
            current = prev;
            cells.Add(current);
        }
        cells.Reverse();

        var path = new List<Vec2>(cells.Count);
        // Skip the start cell: the settler is already in it.
        for (var i = 1; i < cells.Count - 1; i++)
            path.Add(grid.CellCenter(cells[i] % grid.Width, cells[i] / grid.Width));
        path.Add(to);
        return path;
    }
}
