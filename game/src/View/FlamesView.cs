using System;
using Godot;

namespace Settlement.Game.View;

/// <summary>
/// The fire of one burning building: smoke, swaying tongues along the edge of the roof and sparks. A
/// bigger fire has more and taller tongues. It gives light itself, so the scene light does not darken
/// it; it is no mark and burns with the interface hidden too. Exists only while its building burns.
/// </summary>
public partial class FlamesView : Node2D
{
    private const int Steps = 5;

    private static readonly (float Size, Color Colour)[] Layers =
    [
        (1f, new Color(0.85f, 0.25f, 0.06f, 0.75f)), (0.74f, new Color(0.98f, 0.52f, 0.1f, 0.85f)), (0.42f, new Color(1f, 0.88f, 0.42f, 0.95f)),
    ];

    private readonly Vector2[] _tongue = new Vector2[Steps * 2 + 2];
    private Vector2[] _outline = [];
    private float _strength;
    private double _time;

    public FlamesView()
    {
        Name = "Flames";
        Material = Marks.Unlit;
    }

    /// <summary>Outline: the building's hull relative to it, in any order.</summary>
    public void Set(Vector2[] outline, float strength) => (_outline, _strength, Visible) = (outline, strength, strength > 0);

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _time += delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_strength <= 0 || _outline.Length < 3) return;
        var (left, right) = (float.MaxValue, float.MinValue);
        foreach (var p in _outline) (left, right) = (Mathf.Min(left, p.X), Mathf.Max(right, p.X));
        var (middle, span) = ((left + right) / 2, (right - left) / 2 * 0.86f);
        var time = (float)_time;

        // Dark smoke behind the flames.
        var puffs = 5 + (int)(_strength * 6);
        for (var i = 0; i < puffs; i++)
        {
            var age = Mathf.PosMod(time * 0.28f + Seed(i, 1), 1);
            var x = middle + (Seed(i, 2) - 0.5f) * span + age * age * 16 + Mathf.Sin(time + i) * 2;
            DrawCircle(new Vector2(x, Edge(middle) - 6 - age * (34 + 30 * _strength)), 4 + age * 10, new Color(0.13f, 0.11f, 0.1f, 0.34f * Mathf.Sin(age * Mathf.Pi)));
        }

        var count = 5 + (int)(_strength * 7);
        foreach (var (size, colour) in Layers)
            for (var i = 0; i < count; i++)
            {
                var x = middle + span * (2 * (i + 0.5f) / count - 1) + (Seed(i, 3) - 0.5f) * 3;
                var lick = 0.75f + 0.25f * Mathf.Sin(time * (5 + 4 * Seed(i, 4)) + i * 2.3f);
                var height = (11 + 17 * _strength) * (0.55f + 0.6f * Seed(i, 5)) * lick * size;
                // Some stand on the edge of the roof, some lower on it.
                Tongue(new Vector2(x, Edge(x) + 5 + i % 3 * 3.5f), 4.6f * size, height, time * (4 + 2 * Seed(i, 6)) + i, colour);
            }

        for (var i = 0; i < 4 + (int)(_strength * 8); i++)
        {
            var age = Mathf.PosMod(time * (0.5f + 0.4f * Seed(i, 7)) + Seed(i, 8), 1);
            var x = middle + (Seed(i, 9) - 0.5f) * 2 * span + Mathf.Sin(time * 3 + i) * 3 + age * 7;
            DrawRect(new Rect2(x, Edge(middle) - age * 46, 0.9f, 0.9f), new Color(1f, 0.72f, 0.25f, 1 - age));
        }
    }

    /// <summary>One tongue: broad below, its point leans to and fro.</summary>
    private void Tongue(Vector2 foot, float width, float height, float phase, Color colour)
    {
        for (var i = 0; i < Steps; i++)
        {
            var t = i / (float)Steps;
            var half = width * (1 - t) * (0.6f + 1.5f * t);
            var at = foot + new Vector2(Sway(t), -height * t);
            _tongue[i] = at - new Vector2(half, 0);
            _tongue[^(i + 2)] = at + new Vector2(half, 0);
        }
        _tongue[Steps] = foot + new Vector2(Sway(1), -height);
        _tongue[^1] = foot + new Vector2(0, width * 0.45f); // round below
        DrawColoredPolygon(_tongue, colour);

        float Sway(float t) => (Mathf.Sin(phase - t * 2.4f) * 2.6f + 1.2f) * t * t * height / 20;
    }

    /// <summary>The upper edge of the outline at some x.</summary>
    private float Edge(float x)
    {
        var top = float.MaxValue;
        for (var i = 0; i < _outline.Length; i++)
        {
            var (a, b) = (_outline[i], _outline[(i + 1) % _outline.Length]);
            if (a.X > b.X) (a, b) = (b, a);
            if (x < a.X || x > b.X || b.X - a.X < 0.01f) continue;
            top = Mathf.Min(top, Mathf.Lerp(a.Y, b.Y, (x - a.X) / (b.X - a.X)));
        }
        return top == float.MaxValue ? _outline[0].Y : top;
    }

    /// <summary>A number from 0 to 1 that is always the same for one tongue: only the picture needs it.</summary>
    private static float Seed(int i, int what) => Mathf.PosMod(Mathf.Sin(i * 12.99f + what * 78.23f) * 437.58f, 1);
}
