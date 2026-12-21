using System.Collections.Generic;
using Godot;

namespace Settlement.Game.View;

/// <summary>
/// Many quads drawn as one triangle array (stage R8): the compatibility renderer issues a draw
/// call per DrawPolygon, so hundreds of stars or pools as polygons cost milliseconds on the CPU.
/// Collect the quads, then <see cref="Draw"/> them in the owner's _Draw.
/// </summary>
public sealed class QuadBatch
{
    private readonly List<Vector2> _points = [];
    private readonly List<Color> _colours = [];
    private readonly List<Vector2> _uvs = [];
    private readonly List<int> _indices = [];

    public void Clear()
    {
        _points.Clear();
        _colours.Clear();
        _uvs.Clear();
        _indices.Clear();
    }

    /// <summary>A quad a-b-c-d (clockwise) with one colour and the given corner UVs.</summary>
    public void Add(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colour, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
    {
        var i = _points.Count;
        _points.Add(a); _points.Add(b); _points.Add(c); _points.Add(d);
        _uvs.Add(uvA); _uvs.Add(uvB); _uvs.Add(uvC); _uvs.Add(uvD);
        for (var k = 0; k < 4; k++) _colours.Add(colour);
        _indices.Add(i); _indices.Add(i + 1); _indices.Add(i + 2);
        _indices.Add(i); _indices.Add(i + 2); _indices.Add(i + 3);
    }

    /// <summary>Draws every quad with one command on the item's canvas item (call from its _Draw).</summary>
    public void Draw(CanvasItem item)
    {
        if (_indices.Count == 0) return;
        RenderingServer.CanvasItemAddTriangleArray(item.GetCanvasItem(), _indices.ToArray(), _points.ToArray(),
            _colours.ToArray(), _uvs.ToArray());
    }
}
