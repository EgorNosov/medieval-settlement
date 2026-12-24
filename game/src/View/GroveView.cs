using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Cells the player marked to be forest (factions stage Ф5), in the ground layer; shown while the grove tool is on.</summary>
public partial class GroveView : Node2D
{
    private static readonly Color Fill = new(0.25f, 0.6f, 0.25f, 0.32f);
    private static readonly Color Edge = new(0.8f, 1f, 0.7f, 0.75f);

    private readonly List<Vec2> _cells = [];
    private float _size;

    public int Cells => _cells.Count;

    public static GroveView Create(double cellSize) => new() { _size = Units.ToPixels(cellSize) };

    public void SetCells(IEnumerable<Vec2> centres)
    {
        _cells.Clear();
        _cells.AddRange(centres);
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var p in _cells)
        {
            var c = Units.ToFlat(p);
            DrawRect(new Rect2(c.X - _size / 2, c.Y - _size / 2, _size, _size), Fill);
            DrawRect(new Rect2(c.X - _size * 0.4f, c.Y - _size * 0.4f, _size * 0.8f, _size * 0.8f), Edge, filled: false, width: 1.5f);
        }
    }
}
