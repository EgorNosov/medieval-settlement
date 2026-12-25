using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Light;

namespace Settlement.Game.UI;

/// <summary>
/// The village behind the main menu: pictures of one place taken by the game itself from the
/// afternoon to the morning (Debug/FilmSite) at the present season, which turn slowly into one another, with smoke over
/// the chimneys. Pictures and not a running game, so the menu is there at once.
/// </summary>
public partial class MenuBackdrop : Control
{
    private readonly List<Texture2D> _pictures = [];
    private readonly List<float> _light = [];
    private MenuSmoke _smoke = null!;
    private Control _place = null!;
    private TextureRect _under = null!, _over = null!;
    private MenuLook _look = MenuLook.None;
    private double _time;

    /// <summary>The picture shown now, or the one being left (for the automated test).</summary>
    public int Current { get; private set; }
    public int Pictures => _pictures.Count;
    public int Month { get; private set; }
    /// <summary>How far the next picture has come through, 0..1.</summary>
    public float Turning => _over.Modulate.A;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_place = new Control { MouseFilter = MouseFilterEnum.Ignore });
        _place.AddChild(_under = Layer());
        _place.AddChild(_over = Layer());

        static TextureRect Layer()
        {
            var layer = new TextureRect { MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
            layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            return layer;
        }
    }

    public void SetLook(MenuLook look, SmokeLook smoke)
    {
        _look = look;
        _place.AddChild(_smoke = new MenuSmoke(look, smoke) { Name = "Smoke" });
    }

    /// <summary>The village as it is in a month of the year, 1..12; only its pictures are kept.</summary>
    public void ShowMonth(int month)
    {
        Month = month;
        _pictures.Clear();
        _light.Clear();
        foreach (var name in _look.PicturesOf(month))
            if (GD.Load<Texture2D>($"res://menu/{name}.webp") is { } picture)
            {
                _pictures.Add(picture);
                _light.Add(Lightness(picture));
            }
            else GD.PushWarning($"No picture {name} for the main menu");
        if (_pictures.Count == 0) return;
        Turn(0);
        ShowAt(0);
    }

    /// <summary>Goes on in the evening's course; stands still while hidden.</summary>
    public override void _Process(double delta)
    {
        if (_pictures.Count == 0 || !IsVisibleInTree()) return;
        // A long halt (the game loading) does not skip the evening.
        ShowAt(_time + Math.Min(delta, 0.1));
    }

    /// <summary>The view so many seconds after the menu opened; time goes on from there.</summary>
    public void ShowAt(double seconds)
    {
        _time = seconds;
        var (at, blend) = _look.At(_time, _pictures.Count);
        if (at != Current) Turn(at);
        _over.Modulate = new Color(1, 1, 1, (float)blend);
        // Smoke is as dark as the hour.
        var light = Mathf.Lerp(_light[at], _light[(at + 1) % _light.Count], (float)blend) / _light.Max();
        _smoke.Darken(light);
        // The picture covers the window whatever its shape, and sways a little nearer and back.
        var size = _under.Texture.GetSize();
        var scale = Mathf.Max(Size.X / size.X, Size.Y / size.Y) * (float)(1 + _look.Sway * (0.5 - 0.5 * Math.Cos(_time * Math.Tau / _look.SwaySeconds)));
        _place.Size = size * scale;
        _place.Position = (Size - _place.Size) * new Vector2((float)_look.FocusX, (float)_look.FocusY);
    }

    private static float Lightness(Texture2D picture)
    {
        var image = picture.GetImage();
        if (image.IsCompressed()) image.Decompress();
        image.Resize(1, 1, Image.Interpolation.Trilinear);
        return Mathf.Max(0.01f, image.GetPixel(0, 0).Luminance);
    }

    private void Turn(int at)
    {
        Current = at;
        _under.Texture = _pictures[at];
        _over.Texture = _pictures[(at + 1) % _pictures.Count];
        _over.Modulate = Colors.Transparent;
    }

    /// <summary>The smoke of the game over the chimneys of the picture.</summary>
    private partial class MenuSmoke : Control
    {
        private readonly View.QuadBatch _batch = new();
        private readonly MenuLook _look;
        private readonly ShaderMaterial _material;
        private readonly Color _colour;

        public MenuSmoke(MenuLook look, SmokeLook smoke)
        {
            _look = look;
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            Material = _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/smoke.gdshader") };
            _colour = Bridge.Units.ToColor(smoke.Colour);
            _material.SetShaderParameter("ember_colour", Bridge.Units.ToColor(smoke.Ember));
            Resized += QueueRedraw;
        }

        /// <summary>The shader takes its colour from here alone: a modulate would not reach it.</summary>
        public void Darken(float light) => _material.SetShaderParameter("smoke_colour", new Color(_colour.R * light, _colour.G * light, _colour.B * light));

        public override void _Draw()
        {
            _batch.Clear();
            var rise = (float)_look.SmokeHeight * Size.Y;
            _material.SetShaderParameter("rise", rise);
            var half = rise * 0.35f;
            for (var i = 0; i < _look.Smoke.Count; i++)
            {
                var foot = new Vector2((float)_look.Smoke[i].X, (float)_look.Smoke[i].Y) * Size;
                _batch.Add(foot + new Vector2(-half, 0), foot + new Vector2(half, 0), foot + new Vector2(half, -rise), foot + new Vector2(-half, -rise),
                    new Color(1, 1, 1, i * 0.618f % 1), new(-1, 0), new(1, 0), new(1, 1), new(-1, 1));
            }
            _batch.Draw(this);
        }
    }
}
