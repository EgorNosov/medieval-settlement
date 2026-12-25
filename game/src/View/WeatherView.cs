using System;
using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Light;
using Settlement.Presentation.Weather;

namespace Settlement.Game.View;

/// <summary>
/// The weather on the screen (stage R10d), read from the simulation's climate through
/// <see cref="WeatherLook"/>: rain and snow on a layer over the world (under the HUD), lightning, the
/// wind that plants, smoke and drops share (the global uniform "wind"), and the weather's part of the
/// scene light, flashes included. Lightning here is only seen; when the simulation's lightning sets a
/// building on fire, <see cref="Strike"/> shows the bolt that did it. All of it stands still on
/// pause except the plants, which sway as ever.
/// </summary>
public partial class WeatherView : Node2D
{
    private readonly PrecipitationView _rain = new(false) { Name = "Rain" };
    private readonly PrecipitationView _snow = new(true) { Name = "Snow" };
    private WeatherLook? _look;
    private WeatherScene _scene;
    private ulong _seed;
    private double _gusts;
    private double _clock;
    private double _driftX, _driftY;
    /// <summary>The drift wraps where every scale of the clouds repeats (air.gdshader).</summary>
    private const double DriftWrap = 3520;
    private Vector2? _camera;
    private Vec2 _heading = new(1, 0);

    private int _strikes;
    private double _waited; // share of the wait for the next strike gone by
    private double _age = double.PositiveInfinity;
    private double _power;
    private bool _bolt;
    private readonly List<Vector2[]> _lines = [];

    public WeatherView() => Material = Marks.Unlit;

    public override void _Ready()
    {
        var layer = new CanvasLayer { Name = "Fall", Layer = 1 };
        AddChild(HighAir);
        HighAir.ShowBehindParent = true; // bolts shine over the fog
        layer.AddChild(_rain);
        layer.AddChild(_snow);
        AddChild(layer);
    }

    /// <summary>Fog on the ground, under what stands on it: the world view puts it between its layers.</summary>
    public AirView LowAir { get; } = new(true) { Name = "LowFog" };
    /// <summary>Fog and the shadows of clouds over everything.</summary>
    public AirView HighAir { get; } = new(false) { Name = "Air" };
    /// <summary>Whether clouds and fog are drawn at all (switched off by the bench only).</summary>
    public bool ShowAir { get; set; } = true;
    /// <summary>How damp surfaces look and how full the puddles are, 0..1.</summary>
    public (double Damp, double Puddles) Wetness { get; private set; }

    public PrecipitationView Rain => _rain;
    public PrecipitationView Snow => _snow;
    /// <summary>What the weather shows now.</summary>
    public WeatherScene Scene => _scene;
    /// <summary>The player's setting: strength of the flashes (1 as designed, 0 none; bolts are still seen).</summary>
    public float FlashStrength { get; set; } = 1f;
    /// <summary>Strikes of lightning seen so far.</summary>
    public int Strikes => _strikes;
    /// <summary>The last strike was a bolt in view, not light in the clouds.</summary>
    public bool LastBolt => _lastBolt;
    private bool _lastBolt;
    /// <summary>Brightness of the strike under way, 0..1.</summary>
    public double Flash => LightningShape.Flash(_age) * _power;
    /// <summary>Where the wind leans plants and smoke on the screen (right is positive).</summary>
    public float Lean { get; private set; }

    /// <summary>The weather's part of the scene light, with the flash of a strike under way.</summary>
    public WeatherLight Light => _look is null ? WeatherLight.Clear
        : _scene.Light with { Flash = Flash * _look.Lightning.Flash * FlashStrength };

    public void Bind(WeatherLook look, Settlement.Simulation.World.GameWorld world)
    {
        var seed = world.Seed;
        LowAir.Bind(world.Map, world.Defs, look.Air);
        HighAir.Bind(world.Map, world.Defs, look.Air);
        var p = look.Wet.Puddle;
        RenderingServer.GlobalShaderParameterSet("wet_look", new Vector4((float)p.R, (float)p.G, (float)p.B, (float)look.Wet.Darken));
        _look = look;
        _seed = seed;
        _rain.SetLook(look.Rain);
        _snow.SetLook(look.Snow);
        _age = double.PositiveInfinity;
        _waited = 0;
        _camera = null;
        QueueRedraw();
    }

    /// <param name="passed">Seconds of play gone by this frame (real time; 0 while the game stands still).</param>
    /// <param name="delta">Seconds since the last frame, also on pause.</param>
    /// <param name="wet">How wet the ground is (the simulation's).</param>
    /// <param name="shadows">Strength of the sun's shadows now.</param>
    public void Advance(WeatherScene scene, double wet, double shadows, double passed, double delta)
    {
        if (_look is null) return;
        _scene = scene;
        var strength = scene.Wind.Length;
        var wind = WeatherLook.OnScreen(scene.Wind);
        Lean = strength < 1e-6 ? 0 : (float)(_look.Lean.At(strength) * wind.X / strength);
        _gusts += delta * _look.Pace.At(strength);
        RenderingServer.GlobalShaderParameterSet("wind", new Vector4(Lean, (float)_look.Sway.At(strength), (float)(_gusts % 36000), 0));

        var camera = GetViewport().GetCamera2D();
        var zoom = camera?.Zoom.X ?? 1f;
        var at = camera?.Position ?? Vector2.Zero;
        var moved = (at - (_camera ?? at)) * zoom;
        _camera = at;
        var screen = GetViewportRect().Size;
        _rain.Advance(scene.Rain, wind, passed, moved, zoom, screen);
        _snow.Advance(scene.Snow, wind, passed, moved, zoom, screen);

        // The ground gets damp first and dries last; puddles fill once it is soaked through.
        Wetness = (Mathf.SmoothStep(0, 0.35, wet), Mathf.SmoothStep(0.4, 1, wet));
        // From afar a puddle is smaller than a pixel: not worked out at all.
        _clock = (_clock + passed) % 3600;
        RenderingServer.GlobalShaderParameterSet("weather", new Vector4((float)Wetness.Damp, (float)scene.Rain, (float)(Wetness.Puddles * Mathf.SmoothStep(0.3, 0.55, zoom)), (float)_clock));
        // Clouds drift on even in a calm, towards where the wind last blew.
        if (strength > 0.01) _heading = scene.Wind * (1 / strength);
        var drift = _heading * (_look.Air.Drift.At(strength) * passed);
        _driftX = (_driftX + drift.X + DriftWrap) % DriftWrap;
        _driftY = (_driftY + drift.Y + DriftWrap) % DriftWrap;
        RenderingServer.GlobalShaderParameterSet("clouds", new Vector4((float)_driftX, (float)_driftY, (float)scene.Patches, (float)scene.Fog));
        if (!ShowAir) scene = scene with { Patches = 0, Fog = 0 };
        LowAir.Show(scene, shadows, at, zoom, screen);
        HighAir.Show(scene, shadows, at, zoom, screen);
        AdvanceLightning(passed, at, zoom, screen);
    }

    private void AdvanceLightning(double passed, Vector2 camera, float zoom, Vector2 screen)
    {
        var look = _look!.Lightning;
        if (passed <= 0)
        {
            // Never a flash frozen on the screen of a paused game.
            if (_age < LightningShape.Duration && !Held) EndStrike();
            return;
        }
        if (_age < LightningShape.Duration)
        {
            _age += passed;
            if (_age >= LightningShape.Duration) EndStrike();
            else if (_bolt) QueueRedraw();
        }
        if (_scene.Lightning <= 0.2)
        {
            _waited = 0;
            return;
        }
        _waited += LightningShape.Share(_seed, _strikes, _scene.Lightning, look.MinGap, passed);
        if (_waited < 1) return;
        // Somewhere in view, on the lower two thirds of the screen (the bolt comes from above it).
        var n = _strikes;
        var offset = new Vector2((float)LightningShape.Hash(_seed, n, 2) - 0.5f, (float)LightningShape.Hash(_seed, n, 3) * 0.6f - 0.15f) * screen / zoom;
        Begin(camera + offset, LightningShape.Hash(_seed, n, 4) < look.BoltShare);
    }

    /// <summary>A bolt strikes this place now (the simulation's lightning, or the showcase).</summary>
    public void Strike(Vec2 at) => Begin(Units.ToScreen(at), true);

    /// <summary>Keeps the strike under way as it is on pause (showcase pictures).</summary>
    public bool Held { get; set; }

    private void Begin(Vector2 at, bool bolt)
    {
        // The simulation's strike can come while another still shines: its bolt takes the place of
        // that one, in the light already fading, without a new flash on top.
        var fading = _age < LightningShape.Duration;
        var n = _strikes++;
        _bolt = _lastBolt = bolt;
        _power = bolt ? 1 : 0.45;
        if (!fading) _age = 0.03;
        _waited = 0;
        _lines.Clear();
        if (bolt)
        {
            var camera = GetViewport().GetCamera2D();
            // From above the top of the screen, wherever it strikes.
            var top = (camera?.Position.Y ?? 0) - GetViewportRect().Size.Y / 2 / (camera?.Zoom.Y ?? 1f);
            var height = Math.Max(Units.ToPixels(45), (at.Y - top) * 1.1);
            foreach (var line in LightningShape.Bolt(_seed, n, height))
                _lines.Add([.. Array.ConvertAll(line, p => at + new Vector2((float)p.X, (float)p.Y))]);
        }
        QueueRedraw();
    }

    private void EndStrike()
    {
        _age = double.PositiveInfinity;
        _bolt = false;
        _lines.Clear();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_bolt || _look is null) return;
        var zoom = GetViewport().GetCamera2D()?.Zoom.X ?? 1f;
        var colour = Units.ToColor(_look.Lightning.Colour);
        var bright = (float)Math.Sqrt(Flash);
        for (var i = 0; i < _lines.Count; i++)
        {
            var width = (i == 0 ? 1f : 0.55f) / zoom;
            DrawPolyline(_lines[i], new Color(colour, 0.10f * bright), 22 * width);
            DrawPolyline(_lines[i], new Color(colour, 0.28f * bright), 9 * width);
            DrawPolyline(_lines[i], new Color(1, 1, 1, bright), 2.6f * width);
        }
    }
}
