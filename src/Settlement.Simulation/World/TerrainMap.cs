using Settlement.Core.Geometry;

namespace Settlement.Simulation.World;

/// <summary>
/// Internal terrain grid. The player never sees this grid; it exists for terrain
/// queries, placement checks and (from stage 2) navigation.
/// </summary>
public sealed class TerrainMap
{
    private readonly byte[] _terrain;
    private readonly float[] _elevation;
    private readonly float[] _soil;

    public TerrainMap(int width, int height, double cellSize)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (cellSize <= 0) throw new ArgumentOutOfRangeException(nameof(cellSize));
        Width = width;
        Height = height;
        CellSize = cellSize;
        _terrain = new byte[width * height];
        _elevation = new float[width * height];
        _soil = new float[width * height];
        Array.Fill(_soil, 1f); // full quality unless the generator says otherwise
        Deposits = new DepositLayer(width, height);
    }

    /// <summary>Natural resources lying on the cells.</summary>
    public DepositLayer Deposits { get; }

    public int Width { get; }
    public int Height { get; }
    public double CellSize { get; }

    public double WorldWidth => Width * CellSize;
    public double WorldHeight => Height * CellSize;

    /// <summary>Suggested centre of the first settlement (fully buildable area).</summary>
    public Vec2 StartPosition { get; internal set; }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public bool InWorldBounds(Vec2 p) => p.X >= 0 && p.Y >= 0 && p.X <= WorldWidth && p.Y <= WorldHeight;

    public int TerrainAt(int x, int y) => _terrain[Index(x, y)];
    public void SetTerrain(int x, int y, int terrainIndex) => _terrain[Index(x, y)] = checked((byte)terrainIndex);

    public float ElevationAt(int x, int y) => _elevation[Index(x, y)];
    public void SetElevation(int x, int y, float value) => _elevation[Index(x, y)] = value;

    /// <summary>Local soil quality 0..1; crop fertility = terrain fertility × soil.</summary>
    public float SoilAt(int x, int y) => _soil[Index(x, y)];
    public void SetSoil(int x, int y, float value) => _soil[Index(x, y)] = value;

    /// <summary>Cell containing a world point; points on the far edge map to the last cell.</summary>
    public (int X, int Y) CellOf(Vec2 p)
    {
        var x = Math.Clamp((int)Math.Floor(p.X / CellSize), 0, Width - 1);
        var y = Math.Clamp((int)Math.Floor(p.Y / CellSize), 0, Height - 1);
        return (x, y);
    }

    public Vec2 CellCenter(int x, int y) => new((x + 0.5) * CellSize, (y + 0.5) * CellSize);

    /// <summary>Terrain index at a world point, or -1 outside the map.</summary>
    public int TerrainAtWorld(Vec2 p)
    {
        if (!InWorldBounds(p)) return -1;
        var (x, y) = CellOf(p);
        return TerrainAt(x, y);
    }

    /// <summary>Terrain bytes in row order (saves: terrain changes when deposits run out).</summary>
    internal byte[] TerrainCells => _terrain;

    private int Index(int x, int y)
    {
        if (!InBounds(x, y)) throw new ArgumentOutOfRangeException($"Cell ({x},{y}) is outside {Width}x{Height} map.");
        return y * Width + x;
    }
}
