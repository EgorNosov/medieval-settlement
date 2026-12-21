using Godot;
using Settlement.Presentation.Light;

namespace Settlement.Game.View;

/// <summary>
/// The light over the whole world: the one place that applies <see cref="LightState"/> (stage R8;
/// Settlement.Presentation.Light.SceneLight computes it from the time of day, the season's grade
/// and, from stage R10, the weather). One CanvasModulate multiplies the world's canvas by the
/// ambient (the HUD is on its own layer; marks are unshaded, <see cref="Marks"/>), and the same
/// state goes to the shaders as global uniforms (shadows, wall contrast, glow of lights, moon) and
/// to the colour around the diorama (the sky). There is no other light in the game.
/// </summary>
public partial class Atmosphere : CanvasModulate
{
    private LightState _light = LightState.Noon;
    private Color _background = new(0.12f, 0.12f, 0.14f);
    private bool _set;
    private StarsView? _stars;

    public override void _Ready()
    {
        // Stars: a layer behind the world (not dimmed by this modulate), seen only in the empty sky.
        var layer = new CanvasLayer { Name = "Sky", Layer = -1 };
        _stars = new StarsView { Name = "Stars", Visible = false };
        layer.AddChild(_stars);
        AddChild(layer);
        if (_set) _stars.Visible = StarsEnabled && _light.Stars > 0.01;
    }

    /// <summary>Stars may be drawn (the bench switches them off to measure their cost).</summary>
    public bool StarsEnabled { get; set; } = true;

    /// <summary>Whether the stars are out now (for the automated test).</summary>
    public bool StarsVisible => _stars?.Visible ?? false;

    /// <summary>The light applied now.</summary>
    public LightState Light => _light;

    /// <summary>The colour around the diorama by full day (DioramaEdgeView); the sky multiplies it.</summary>
    public void SetBackground(Color background)
    {
        _background = background;
        ApplySky();
    }

    /// <summary>The look of the light sources (light.json), for the shaders that draw them.</summary>
    public static void SetSources(SceneLight scene)
    {
        var w = scene.Source(LightKind.Window);
        // The glass shows the light's colour itself; the strength is for its pool on the ground.
        var c = w.Colour;
        RenderingServer.GlobalShaderParameterSet("light_window", new Vector4((float)c.R, (float)c.G, (float)c.B, (float)w.Flicker));
    }

    public void SetLight(LightState light)
    {
        if (_set && Same(light, _light) && _stars?.Visible == (StarsEnabled && light.Stars > 0.01)) return;
        _set = true;
        _light = light;
        var a = light.Ambient;
        Color = new Color((float)a.R, (float)a.G, (float)a.B);
        RenderingServer.GlobalShaderParameterSet("scene_ambient", new Vector4((float)a.R, (float)a.G, (float)a.B, 1));
        RenderingServer.GlobalShaderParameterSet("light_shadow", (float)light.Shadow);
        RenderingServer.GlobalShaderParameterSet("light_contrast", (float)light.Contrast);
        RenderingServer.GlobalShaderParameterSet("light_glow", (float)light.Glow);
        RenderingServer.GlobalShaderParameterSet("light_moon", (float)light.Moon);
        RenderingServer.GlobalShaderParameterSet("light_stars", (float)light.Stars);
        if (_stars is not null) _stars.Visible = StarsEnabled && light.Stars > 0.01;
        ApplySky();
    }

    private void ApplySky()
    {
        var s = _light.Sky;
        RenderingServer.SetDefaultClearColor(new Color(_background.R * (float)s.R, _background.G * (float)s.G, _background.B * (float)s.B));
    }

    /// <summary>Changes below what the eye (and 8-bit colour) can see are skipped.</summary>
    private static bool Same(LightState a, LightState b) =>
        Mathf.Abs((float)(a.Ambient.R - b.Ambient.R)) < 0.002f && Mathf.Abs((float)(a.Ambient.G - b.Ambient.G)) < 0.002f
        && Mathf.Abs((float)(a.Ambient.B - b.Ambient.B)) < 0.002f && Mathf.Abs((float)(a.Shadow - b.Shadow)) < 0.005f
        && Mathf.Abs((float)(a.Contrast - b.Contrast)) < 0.005f && Mathf.Abs((float)(a.Glow - b.Glow)) < 0.005f
        && Mathf.Abs((float)(a.Moon - b.Moon)) < 0.005f && Mathf.Abs((float)(a.Stars - b.Stars)) < 0.005f
        && Mathf.Abs((float)(a.Sky.R - b.Sky.R)) < 0.003f && Mathf.Abs((float)(a.Sky.B - b.Sky.B)) < 0.003f;
}
