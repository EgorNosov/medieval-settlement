using Settlement.Simulation.World;

namespace Settlement.Presentation.Terrain;

/// <summary>
/// Signed distance to the water line per cell, in metres: positive on land, negative in water,
/// zero on the border between a land and a water cell. Interpolated, it draws smooth coasts,
/// a wet band on the beach and foam along the water's edge.
/// </summary>
public sealed class ShoreField
{
    private const float Far = 1e6f;
    private readonly float[] _distance;
    private readonly int _width;
    private readonly int _height;

    public ShoreField(int width, int height, double cellSize, Func<int, int, bool> isWater)
    {
        _width = width;
        _height = height;
        var water = new bool[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            water[y * width + x] = isWater(x, y);

        // Distance from every cell centre to the nearest cell of the other kind (8-neighbour chamfer).
        var toWater = Chamfer(water, wantWater: true, cellSize);
        var toLand = Chamfer(water, wantWater: false, cellSize);
        _distance = new float[width * height];
        var half = (float)(cellSize / 2);
        for (var i = 0; i < _distance.Length; i++)
            _distance[i] = water[i] ? -(Math.Min(toLand[i], Far) - half) : Math.Min(toWater[i], Far) - half;
    }

    public static ShoreField For(TerrainMap map, Func<int, bool> terrainIsWater) =>
        new(map.Width, map.Height, map.CellSize, (x, y) => terrainIsWater(map.TerrainAt(x, y)));

    public float At(int x, int y) =>
        _distance[Math.Clamp(y, 0, _height - 1) * _width + Math.Clamp(x, 0, _width - 1)];

    private float[] Chamfer(bool[] water, bool wantWater, double cellSize)
    {
        var d = new float[water.Length];
        for (var i = 0; i < d.Length; i++) d[i] = water[i] == wantWater ? 0 : float.PositiveInfinity;
        var straight = (float)cellSize;
        var diagonal = (float)(cellSize * Math.Sqrt(2));

        for (var y = 0; y < _height; y++)
        for (var x = 0; x < _width; x++)
        {
            var i = y * _width + x;
            var v = d[i];
            if (x > 0) v = Math.Min(v, d[i - 1] + straight);
            if (y > 0)
            {
                v = Math.Min(v, d[i - _width] + straight);
                if (x > 0) v = Math.Min(v, d[i - _width - 1] + diagonal);
                if (x < _width - 1) v = Math.Min(v, d[i - _width + 1] + diagonal);
            }
            d[i] = v;
        }
        for (var y = _height - 1; y >= 0; y--)
        for (var x = _width - 1; x >= 0; x--)
        {
            var i = y * _width + x;
            var v = d[i];
            if (x < _width - 1) v = Math.Min(v, d[i + 1] + straight);
            if (y < _height - 1)
            {
                v = Math.Min(v, d[i + _width] + straight);
                if (x < _width - 1) v = Math.Min(v, d[i + _width + 1] + diagonal);
                if (x > 0) v = Math.Min(v, d[i + _width - 1] + diagonal);
            }
            d[i] = v;
        }
        return d;
    }
}
