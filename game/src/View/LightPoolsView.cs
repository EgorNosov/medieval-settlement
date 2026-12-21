using System.Collections.Generic;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Light;

namespace Settlement.Game.View;

/// <summary>
/// Pools of light on the ground (stage R8), one draw for all of them: in front of lit buildings,
/// around fires and under torches. A child of the ground layer, so it draws in flat ground pixels
/// under everything standing on the ground. A pool adds the ground's own colour × its light
/// (light_pool.gdshader reads the baked ground texture under it): only its own pixels cost anything,
/// with no copy of the screen and no extra work for the rest of the ground (both measured above the
/// 5 % allowed for the night on the software renderer). The pools come from <see cref="SceneLight.Pool"/>.
/// </summary>
public partial class LightPoolsView : Node2D
{
    private readonly List<LightPool> _pools = [];
    private readonly List<LightPool> _next = [];
    private readonly ShaderMaterial _material;
    private float _snow = -1;
    private Color _snowColour;

    public LightPoolsView()
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/light_pool.gdshader") };
        _material.SetShaderParameter("px_per_metre", Units.PixelsPerMetre);
        Material = _material;
        Visible = false;
    }

    /// <summary>The baked ground under the pools and the size of the world it covers (metres).</summary>
    public void SetGround(Texture2D ground, double worldWidth, double worldHeight)
    {
        _material.SetShaderParameter("ground", ground);
        _material.SetShaderParameter("world_size", new Vector2((float)worldWidth, (float)worldHeight));
        _pools.Clear();
        Visible = false;
        QueueRedraw();
    }

    /// <summary>Snow on the land now (the pools light snow, not the grass under it).</summary>
    public void SetSnow(double snow, Color colour)
    {
        if (Mathf.Abs((float)snow - _snow) < 0.002f && colour == _snowColour) return;
        _snow = (float)snow;
        _snowColour = colour;
        _material.SetShaderParameter("snow", (float)snow);
        _material.SetShaderParameter("snow_colour", colour);
    }

    /// <summary>Pools drawn now (for the automated test and the bench).</summary>
    public int Count => _pools.Count;

    /// <summary>Whether the ground is lit by pools now.</summary>
    public bool Active => Visible;

    /// <summary>Starts collecting this frame's pools.</summary>
    public void Begin() => _next.Clear();

    public void Add(LightPool pool) => _next.Add(pool);

    /// <summary>Redraws only when the pools changed; hidden while there are none.</summary>
    public void End()
    {
        Visible = _next.Count > 0;
        if (Same()) return;
        _pools.Clear();
        _pools.AddRange(_next);
        QueueRedraw();
    }

    private bool Same()
    {
        if (_next.Count != _pools.Count) return false;
        for (var i = 0; i < _next.Count; i++)
            if (_next[i] != _pools[i]) return false;
        return true;
    }

    private readonly QuadBatch _batch = new();

    public override void _Draw()
    {
        _batch.Clear();
        foreach (var p in _pools)
        {
            var c = Units.ToFlat(p.At);
            var r = Units.ToPixels(p.Radius);
            var colour = new Color((float)p.Light.R / 2, (float)p.Light.G / 2, (float)p.Light.B / 2,
                // Flicker in sixteenths and the phase within one (light_pool.gdshader decodes both).
                (Mathf.Round((float)p.Flicker * 15) + (float)p.Phase * 0.9f) / 16f);
            _batch.Add(c + new Vector2(-r, -r), c + new Vector2(r, -r), c + new Vector2(r, r), c + new Vector2(-r, r),
                colour, new(-1, -1), new(1, -1), new(1, 1), new(-1, 1));
        }
        _batch.Draw(this);
    }
}
