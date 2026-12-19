using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Preview of a wall line in the ground layer: one square per segment, green where it can stand, red where not.</summary>
public partial class WallGhostView : Node2D
{
    private static readonly Color Valid = new(0.35f, 0.9f, 0.35f, 0.6f);
    private static readonly Color Invalid = new(0.95f, 0.25f, 0.2f, 0.6f);

    private readonly List<(Vec2 Position, bool Ok)> _cells = [];
    private float _size;

    public static WallGhostView Create(double cellSize) => new() { _size = Units.ToPixels(cellSize) };

    public void SetCells(IEnumerable<(Vec2 Position, bool Ok)> cells)
    {
        _cells.Clear();
        _cells.AddRange(cells);
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var (p, ok) in _cells)
        {
            var c = Units.ToFlat(p);
            var rect = new Rect2(c.X - _size / 2, c.Y - _size / 2, _size, _size);
            DrawRect(rect, ok ? Valid : Invalid);
            DrawRect(rect, Colors.Black with { A = 0.5f }, filled: false, width: 1f);
        }
    }
}
