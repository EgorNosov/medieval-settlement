using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Terrain;

/// <summary>Still water by size, or a river.</summary>
public enum WaterKind { Pond, Lake, River }

public sealed record WaterBody(int Id, WaterKind Kind, int Cells);

/// <summary>
/// The water of the map as bodies the eye tells apart: ponds, lakes and rivers (connected water
/// cells of one kind), with the direction rivers flow. Rivers run from their source to an
/// outlet — other water or the map edge — so the flow at a river cell points along the shortest
/// way to the nearest outlet, smoothed so bends turn gradually. Only the look uses this.
/// </summary>
public sealed class WaterBodies
{
    /// <summary>Still water with fewer cells than this is a pond.</summary>
    public const int PondCells = 80;

    private readonly int _width;
    private readonly int _height;
    private readonly int[] _body;
    private readonly float[] _flowX;
    private readonly float[] _flowY;
    private readonly List<WaterBody> _bodies = [];

    public WaterBodies(TerrainMap map, DefDatabase defs, int riverTerrain)
    {
        _width = map.Width;
        _height = map.Height;
        var n = _width * _height;
        _body = new int[n];
        _flowX = new float[n];
        _flowY = new float[n];
        var water = defs.Terrains.Select(t => t.Water).ToArray();
        var kind = new sbyte[n]; // 0 land, 1 still water, 2 river
        for (var y = 0; y < _height; y++)
        for (var x = 0; x < _width; x++)
        {
            var t = map.TerrainAt(x, y);
            kind[y * _width + x] = (sbyte)(!water[t] ? 0 : t == riverTerrain ? 2 : 1);
        }

        // Connected bodies of one kind (4-neighbour flood fill, scanned in row order: deterministic ids).
        Array.Fill(_body, -1);
        var queue = new Queue<int>();
        for (var start = 0; start < n; start++)
        {
            if (kind[start] == 0 || _body[start] >= 0) continue;
            var id = _bodies.Count;
            var cells = 0;
            _body[start] = id;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                cells++;
                var x = i % _width;
                var y = i / _width;
                foreach (var j in Neighbours4(x, y))
                {
                    if (kind[j] != kind[start] || _body[j] >= 0) continue;
                    _body[j] = id;
                    queue.Enqueue(j);
                }
            }
            var k = kind[start] == 2 ? WaterKind.River : cells < PondCells ? WaterKind.Pond : WaterKind.Lake;
            _bodies.Add(new WaterBody(id, k, cells));
        }

        ComputeFlow(kind);
    }

    public IReadOnlyList<WaterBody> Bodies => _bodies;

    /// <summary>Water body at a cell, or null on land.</summary>
    public WaterBody? BodyAt(int x, int y)
    {
        var id = _body[Math.Clamp(y, 0, _height - 1) * _width + Math.Clamp(x, 0, _width - 1)];
        return id < 0 ? null : _bodies[id];
    }

    /// <summary>Unit flow direction at a river cell (world axes); zero on still water and land.</summary>
    public Vec2 FlowAt(int x, int y)
    {
        var i = Math.Clamp(y, 0, _height - 1) * _width + Math.Clamp(x, 0, _width - 1);
        return new Vec2(_flowX[i], _flowY[i]);
    }

    /// <summary>Flow at a world point, interpolated between cell centres.</summary>
    public Vec2 Flow(Vec2 p, double cellSize)
    {
        var u = p.X / cellSize - 0.5;
        var v = p.Y / cellSize - 0.5;
        var x = (int)Math.Floor(u);
        var y = (int)Math.Floor(v);
        var fx = u - x;
        var fy = v - y;
        var a = FlowAt(x, y) * ((1 - fx) * (1 - fy)) + FlowAt(x + 1, y) * (fx * (1 - fy))
              + FlowAt(x, y + 1) * ((1 - fx) * fy) + FlowAt(x + 1, y + 1) * (fx * fy);
        var len = a.Length;
        return len > 1 ? a / len : a;
    }

    private void ComputeFlow(sbyte[] kind)
    {
        var n = _width * _height;
        // Distance (steps) from each river cell to its outlet: river cells touching still water or the edge.
        var distance = new int[n];
        Array.Fill(distance, int.MaxValue);
        var queue = new Queue<int>();
        for (var i = 0; i < n; i++)
        {
            if (kind[i] != 2) continue;
            var x = i % _width;
            var y = i / _width;
            var outlet = x == 0 || y == 0 || x == _width - 1 || y == _height - 1;
            foreach (var j in Neighbours4(x, y)) outlet |= kind[j] == 1;
            if (!outlet) continue;
            distance[i] = 0;
            queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            var x = i % _width;
            var y = i / _width;
            foreach (var j in Neighbours4(x, y))
            {
                if (kind[j] != 2 || distance[j] != int.MaxValue) continue;
                distance[j] = distance[i] + 1;
                queue.Enqueue(j);
            }
        }

        // Downhill in distance; outlet cells flow out towards the still water or the edge.
        var fx = new float[n];
        var fy = new float[n];
        for (var i = 0; i < n; i++)
        {
            if (kind[i] != 2 || distance[i] == int.MaxValue) continue;
            var x = i % _width;
            var y = i / _width;
            double sx = 0, sy = 0;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var nx = x + dx;
                var ny = y + dy;
                double drop;
                if (nx < 0 || ny < 0 || nx >= _width || ny >= _height) drop = distance[i] == 0 ? 1 : 0;
                else
                {
                    var j = ny * _width + nx;
                    if (kind[j] == 1) drop = distance[i] == 0 ? 1 : 0;
                    else if (kind[j] == 2 && distance[j] != int.MaxValue) drop = distance[i] - distance[j];
                    else continue;
                }
                if (drop <= 0) continue;
                var len = Math.Sqrt(dx * dx + dy * dy);
                sx += dx / len * drop;
                sy += dy / len * drop;
            }
            fx[i] = (float)sx;
            fy[i] = (float)sy;
        }

        // Smooth along the river only, then normalise.
        for (var pass = 0; pass < 3; pass++)
        {
            var gx = new float[n];
            var gy = new float[n];
            for (var i = 0; i < n; i++)
            {
                if (kind[i] != 2) continue;
                var x = i % _width;
                var y = i / _width;
                float ax = fx[i] * 2, ay = fy[i] * 2;
                foreach (var j in Neighbours4(x, y))
                {
                    if (kind[j] != 2) continue;
                    ax += fx[j];
                    ay += fy[j];
                }
                gx[i] = ax;
                gy[i] = ay;
            }
            fx = gx;
            fy = gy;
        }
        for (var i = 0; i < n; i++)
        {
            var len = MathF.Sqrt(fx[i] * fx[i] + fy[i] * fy[i]);
            if (len < 1e-6f) continue;
            _flowX[i] = fx[i] / len;
            _flowY[i] = fy[i] / len;
        }
    }

    private IEnumerable<int> Neighbours4(int x, int y)
    {
        if (x > 0) yield return y * _width + x - 1;
        if (x < _width - 1) yield return y * _width + x + 1;
        if (y > 0) yield return (y - 1) * _width + x;
        if (y < _height - 1) yield return (y + 1) * _width + x;
    }
}
