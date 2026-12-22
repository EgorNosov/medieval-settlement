using System.Collections.Generic;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Light;

namespace Settlement.Game.View;

/// <summary>
/// Smoke over the chimneys of houses whose hearth burns (stage R8; the simulation knows when one
/// does: firewood burnt at home). One draw for all columns, over the buildings. By night the foot
/// of each column glows warm (smoke.gdshader).
/// </summary>
public partial class SmokeView : Node2D
{
    private readonly List<(Vec3 Top, float Phase)> _columns = [];
    private readonly List<(Vec3 Top, float Phase)> _next = [];
    private double _height = 5;

    /// <summary>Columns drawn now (for the automated test).</summary>
    public int Count => _columns.Count;

    public void SetLook(SmokeLook look)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/smoke.gdshader") };
        material.SetShaderParameter("smoke_colour", Units.ToColor(look.Colour));
        material.SetShaderParameter("ember_colour", Units.ToColor(look.Ember));
        material.SetShaderParameter("rise", Units.ToPixels(look.Height));
        Material = material;
        _height = look.Height;
        QueueRedraw();
    }

    public void Begin() => _next.Clear();

    public void Add(Vec3 top, ulong id) => _next.Add((top, (id * 0x9E3779B97F4A7C15UL >> 40) / (float)(1UL << 24)));

    public void End()
    {
        var same = _next.Count == _columns.Count;
        for (var i = 0; same && i < _next.Count; i++) same = _next[i] == _columns[i];
        if (same) return;
        _columns.Clear();
        _columns.AddRange(_next);
        QueueRedraw();
    }

    private readonly QuadBatch _batch = new();

    public override void _Draw()
    {
        _batch.Clear();
        var half = Units.ToPixels(_height * 0.35);
        var rise = Units.ToPixels(_height);
        foreach (var (top, phase) in _columns)
        {
            var foot = Units.ToScreen(top.Ground, top.Z);
            _batch.Add(foot + new Vector2(-half, 0), foot + new Vector2(half, 0), foot + new Vector2(half, -rise), foot + new Vector2(-half, -rise),
                new Color(1, 1, 1, phase), new(-1, 0), new(1, 0), new(1, 1), new(-1, 1));
        }
        _batch.Draw(this);
    }
}
