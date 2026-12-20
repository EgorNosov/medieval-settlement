using System.Collections.Generic;
using Godot;

namespace Settlement.Game.View;

/// <summary>
/// Silhouettes of people a building hides (one standing nearer the camera, drawn over them): a
/// pale shape over the roofs, so nobody gets lost behind a house and a hidden settler can still be
/// found and clicked. Drawn above every object; which people are hidden <see cref="WorldView"/>
/// works out once per tick.
/// </summary>
public partial class PeopleXRay : Node2D
{
    private const string ShaderCode = @"
shader_type canvas_item;
uniform vec4 silhouette : source_color = vec4(0.93, 0.95, 1.0, 0.4);
void fragment() {
    float a = texture(TEXTURE, UV).a;
    COLOR = vec4(silhouette.rgb, step(0.5, a) * silhouette.a * COLOR.a);
}";

    private readonly List<SettlerView> _hidden = new();

    /// <summary>How many silhouettes are drawn (the autotest checks it).</summary>
    public int Count => _hidden.Count;
    public IReadOnlyList<SettlerView> People => _hidden;

    public override void _Ready() =>
        Material = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };

    /// <summary>Replaces the hidden people (call <see cref="CanvasItem.QueueRedraw"/> each frame they move).</summary>
    public void Set(IReadOnlyCollection<SettlerView> hidden)
    {
        if (hidden.Count == 0 && _hidden.Count == 0) return;
        _hidden.Clear();
        _hidden.AddRange(hidden);
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var v in _hidden)
        {
            // A view may have been freed since the last tick (the settler died or a game was loaded).
            if (!IsInstanceValid(v) || !v.Visible || v.LayerCount == 0) continue;
            // The bare figure only (layer 0): clothes over it would add up to a patchy shape.
            PeopleSprites.Draw(this, v.Position, v.Person, v.Layers[..1], v.Alpha);
        }
    }
}
