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
    private readonly bool[] _seasonal;

    public NavGrid(int width, int height, double cellSize)
    {
        Width = width;
        Height = height;
        CellSize = cellSize;
        _cost = new float[width * height];
        _seasonal = new bool[width * height];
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

    /// <summary>
    /// Walkable all year: not ice (stage R10c). Whoever stops, stands, builds or sets out needs
    /// such ground; ice is only crossed.
    /// </summary>
    public bool IsGround(int x, int y) => IsWalkable(x, y) && !_seasonal[y * Width + x];

    public bool IsGround(Vec2 p)
    {
        var (x, y) = CellOf(p);
        return IsGround(x, y);
    }

    /// <param name="seasonal">The cell can be crossed only while its ice holds: it joins no areas (<see cref="RegionOf(int, int)"/>).</param>
    public void SetCost(int x, int y, float cost, bool seasonal = false)
    {
        ref var c = ref _cost[y * Width + x];
        ref var ice = ref _seasonal[y * Width + x];
        if (ice != seasonal)
        {
            ice = seasonal;
            _regionsValid = false;
        }
        if (c.Equals(cost)) return;
        if (float.IsInfinity(c) != float.IsInfinity(cost)) _regionsValid = false;
        c = cost;
        Version++;
    }

    // ---------- Connectivity ----------

    private int[]? _regions;
    /// <summary>For ice cells: the largest area on the shores of their ice, or -1.</summary>
    private int[] _shore = [];
    private bool _regionsValid;

    /// <summary>
    /// Id of the connected walkable area containing the cell (8-neighbour, same corner rule as A*),
    /// or -1 for a blocked cell. Two points are mutually reachable exactly when their regions match,
    /// so jobs in unreachable places can be skipped without running A*.
    /// Recomputed lazily only when walkability (not mere cost) changed.
    /// Ice is a shortcut, not a bridge: it connects no areas (nobody is sent where only the ice
    /// leads and would be cut off by the thaw) and has no area itself (-1); someone crossing it
    /// belongs to the largest area on its shores (<see cref="RegionOf(Vec2)"/>).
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
        if (_seasonal[y * Width + x] && _shore[y * Width + x] is >= 0 and var shore) return shore;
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
        var sizes = new List<int>();
        var stack = new Stack<int>();
        for (var start = 0; start < _regions.Length; start++)
        {
            if (_regions[start] >= 0 || _seasonal[start] || float.IsInfinity(_cost[start])) continue;
            _regions[start] = next;
            sizes.Add(0);
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                sizes[next]++;
                int cx = i % Width, cy = i / Width;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (!IsGround(nx, ny)) continue;
                    if (dx != 0 && dy != 0 && (!IsGround(cx + dx, cy) || !IsGround(cx, cy + dy))) continue;
                    var n = ny * Width + nx;
                    if (_regions[n] >= 0) continue;
                    _regions[n] = next;
                    stack.Push(n);
                }
            }
            next++;
        }
        BuildShores(sizes);
        _regionsValid = true;
    }

    private void BuildShores(List<int> sizes)
    {
        _shore = new int[_seasonal.Length];
        Array.Fill(_shore, -1);
        var seen = new bool[_seasonal.Length];
        var stack = new Stack<int>();
        var lake = new List<int>();
        for (var start = 0; start < _seasonal.Length; start++)
        {
            if (!_seasonal[start] || seen[start]) continue;
            lake.Clear();
            var best = -1;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                lake.Add(i);
                int cx = i % Width, cy = i / Width;
                for (var d = 0; d < 4; d++)
                {
                    int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!InBounds(nx, ny)) continue;
                    var n = ny * Width + nx;
                    if (_seasonal[n])
                    {
                        if (seen[n]) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                    else if (_regions![n] is >= 0 and var r && (best < 0 || sizes[r] > sizes[best] || sizes[r] == sizes[best] && r < best)) best = r;
                }
            }
            foreach (var i in lake) _shore[i] = best;
        }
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
