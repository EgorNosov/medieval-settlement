using Settlement.Core.Geometry;

namespace Settlement.Simulation.Navigation;

/// <summary>
/// Walking cost per internal map cell. Cost 1 = plain ground; higher is slower;
/// <see cref="Blocked"/> cannot be entered. Kept in sync with terrain, buildings and roads by the world.
/// </summary>
public sealed class NavGrid
{
    public const float Blocked = float.PositiveInfinity;

    private readonly float[] _cost;

    public NavGrid(int width, int height, double cellSize)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        _cost = new float[width * height];
        Array.Fill(_cost, 1f);
    }

    public int Width { get; }
    public int Height { get; }
    public double CellSize { get; }

    /// <summary>
    /// Lowest cost any cell can have (roads make cells cheaper than 1).
    /// A* scales its heuristic by it to stay admissible, so paths remain optimal.
    /// </summary>
    public float MinCost { get; set; } = 1f;

    /// <summary>Incremented on every change, so cached paths can be invalidated.</summary>
    public int Version { get; private set; }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public float Cost(int x, int y) => _cost[y * Width + x];
    public bool IsWalkable(int x, int y) => InBounds(x, y) && !float.IsInfinity(_cost[y * Width + x]);

    public void SetCost(int x, int y, float cost)
    {
        ref var c = ref _cost[y * Width + x];
        if (c.Equals(cost)) return;
        if (float.IsInfinity(c) != float.IsInfinity(cost)) _regionsValid = false;
        c = cost;
        Version++;
    }

    // ---------- Connectivity ----------

    private int[]? _regions;
    private bool _regionsValid;

    /// <summary>
    /// Id of the connected walkable area containing the cell (8-neighbour, same corner rule as A*),
    /// or -1 for a blocked cell. Two points are mutually reachable exactly when their regions match,
    /// so jobs in unreachable places can be skipped without running A*.
    /// Recomputed lazily only when walkability (not mere cost) changed.
    /// </summary>
    public int RegionOf(int x, int y)
    {
        if (!InBounds(x, y)) return -1;
        if (!_regionsValid || _regions is null) BuildRegions();
        return _regions![y * Width + x];
    }

    public int RegionOf(Vec2 p)
    {
        var (x, y) = CellOf(p);
        var region = RegionOf(x, y);
        if (region >= 0) return region;
        // Standing on a blocked cell (e.g. a building placed on top): use a walkable neighbour.
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            var r = RegionOf(x + dx, y + dy);
            if (r >= 0) return r;
        }
        return -1;
    }

    private void BuildRegions()
    {
        _regions ??= new int[Width * Height];
        Array.Fill(_regions, -1);
        var next = 0;
        var stack = new Stack<int>();
        for (var start = 0; start < _regions.Length; start++)
        {
            if (_regions[start] >= 0 || float.IsInfinity(_cost[start])) continue;
            _regions[start] = next;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                int cx = i % Width, cy = i / Width;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (!IsWalkable(nx, ny)) continue;
                    if (dx != 0 && dy != 0 && (!IsWalkable(cx + dx, cy) || !IsWalkable(cx, cy + dy))) continue;
                    var n = ny * Width + nx;
                    if (_regions[n] >= 0) continue;
                    _regions[n] = next;
                    stack.Push(n);
                }
            }
            next++;
        }
        _regionsValid = true;
    }

    public (int X, int Y) CellOf(Vec2 p) =>
        (Math.Clamp((int)Math.Floor(p.X / CellSize), 0, Width - 1),
         Math.Clamp((int)Math.Floor(p.Y / CellSize), 0, Height - 1));

    public Vec2 CellCenter(int x, int y) => new((x + 0.5) * CellSize, (y + 0.5) * CellSize);

    public bool IsWalkable(Vec2 p)
    {
        var (x, y) = CellOf(p);
        return IsWalkable(x, y);
    }
}
