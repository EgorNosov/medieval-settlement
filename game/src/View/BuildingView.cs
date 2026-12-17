using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

public enum GhostState { None, Valid, Invalid }

/// <summary>
/// Placeholder building: coloured footprint, outline, roof ridge and a letter.
/// Also used as the placement ghost.
/// </summary>
public partial class BuildingView : Node2D
{
    private static readonly Color ValidTint = new(0.35f, 0.9f, 0.35f);
    private static readonly Color InvalidTint = new(0.95f, 0.25f, 0.2f);
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private BuildingDef _def = null!;
    private Color _colour;
    private bool _selected;
    private GhostState _ghost;
    private float? _siteProgress;
    private string _warning = "";
    private Color? _crop;
    private float _cropGrowth;
    private int _level = 1;
    private float? _upgradeProgress;
    private string _note = "";
    private float _fire;
    private float _hp = 1f;
    private string _badge = "";

    public static BuildingView Create(BuildingDef def)
    {
        var view = new BuildingView { _def = def, _colour = Units.ParseColour(def.Color) };
        return view;
    }

    public BuildingDef Def => _def;

    public bool Selected
    {
        get => _selected;
        set { _selected = value; QueueRedraw(); }
    }

    public GhostState Ghost
    {
        get => _ghost;
        set { _ghost = value; QueueRedraw(); }
    }

    /// <summary>Construction progress 0..1 while the building is a site; null when finished.</summary>
    public float? SiteProgress
    {
        get => _siteProgress;
        set { if (_siteProgress == value) return; _siteProgress = value; QueueRedraw(); }
    }

    /// <summary>Short warning drawn above the building ("!" marks), empty for none.</summary>
    public string Warning
    {
        get => _warning;
        set { if (_warning == value) return; _warning = value; QueueRedraw(); }
    }

    /// <summary>Field look: crop colour (null = bare ploughed soil) and how grown it is (0..1).</summary>
    public void SetCrop(Color? crop, float growth)
    {
        if (_crop == crop && Mathf.IsEqualApprox(_cropGrowth, growth, 0.02f)) return;
        _crop = crop;
        _cropGrowth = growth;
        QueueRedraw();
    }

    public int Level
    {
        get => _level;
        set { if (_level == value) return; _level = value; QueueRedraw(); }
    }

    /// <summary>Upgrade construction progress 0..1, null when no upgrade is being built.</summary>
    public float? UpgradeProgress
    {
        get => _upgradeProgress;
        set { if (_upgradeProgress == value) return; _upgradeProgress = value; QueueRedraw(); }
    }

    /// <summary>Text drawn above the building (placement hints such as soil fertility).</summary>
    public string Note
    {
        get => _note;
        set { if (_note == value) return; _note = value; QueueRedraw(); }
    }

    /// <summary>Fire intensity 0..1 (0 = not burning).</summary>
    public float Fire
    {
        get => _fire;
        set { if (Mathf.IsEqualApprox(_fire, value, 0.01f)) return; _fire = value; QueueRedraw(); }
    }

    /// <summary>Share of hit points left; a bar is drawn while damaged.</summary>
    public float HpShare
    {
        get => _hp;
        set { if (Mathf.IsEqualApprox(_hp, value, 0.005f)) return; _hp = value; QueueRedraw(); }
    }

    /// <summary>Small text at the corner (soldiers in a tower: "2/3").</summary>
    public string Badge
    {
        get => _badge;
        set { if (_badge == value) return; _badge = value; QueueRedraw(); }
    }

    public void SetDef(BuildingDef def)
    {
        _def = def;
        _colour = Units.ParseColour(def.Color);
        QueueRedraw();
    }

    public void Place(Vec2 position, double rotation)
    {
        Position = Units.ToPixels(position);
        Rotation = (float)rotation;
    }

    public override void _Draw()
    {
        var w = Units.ToPixels(_def.Width);
        var d = Units.ToPixels(_def.Depth);
        var rect = new Rect2(-w / 2, -d / 2, w, d);

        var fill = _ghost switch
        {
            GhostState.Valid => _colour.Lerp(ValidTint, 0.55f) with { A = 0.7f },
            GhostState.Invalid => _colour.Lerp(InvalidTint, 0.7f) with { A = 0.7f },
            _ => _colour,
        };
        if (_siteProgress is { } progress && _ghost == GhostState.None)
        {
            // Construction site: pale footprint with diagonal scaffolding lines and a progress bar.
            DrawRect(rect, fill with { A = 0.35f });
            var lines = fill.Darkened(0.35f) with { A = 0.8f };
            for (var o = -d; o < w; o += 8f)
            {
                var a = new Vector2(-w / 2 + Mathf.Max(o, 0), -d / 2 + Mathf.Max(-o, 0));
                var len = Mathf.Min(w - Mathf.Max(o, 0), d - Mathf.Max(-o, 0));
                DrawLine(a, a + new Vector2(len, len), lines, 1f);
            }
            DrawRect(rect, fill.Darkened(0.5f), filled: false, width: 1.5f);
            var bar = new Rect2(-w / 2, -d / 2 - 7, w, 4);
            DrawRect(bar, new Color(0, 0, 0, 0.6f));
            DrawRect(bar with { Size = new Vector2(w * Mathf.Clamp(progress, 0, 1), 4) }, new Color(0.95f, 0.8f, 0.3f));
        }
        else if (_def.Field)
        {
            // Field: ploughed soil with furrows; the crop grows from thin to full rows.
            var soil = _ghost == GhostState.None ? new Color(0.45f, 0.33f, 0.2f) : fill;
            DrawRect(rect, soil);
            for (var y = -d / 2 + 3; y < d / 2; y += 6f)
            {
                DrawLine(new Vector2(-w / 2 + 1, y), new Vector2(w / 2 - 1, y), soil.Darkened(0.25f), 1f);
                if (_crop is { } crop && _ghost == GhostState.None)
                    DrawLine(new Vector2(-w / 2 + 2, y + 2), new Vector2(w / 2 - 2, y + 2), crop, 1f + 3f * _cropGrowth);
            }
            DrawRect(rect, soil.Darkened(0.4f), filled: false, width: 1f);
        }
        else
        {
            DrawRect(rect, fill);
            // Roof ridge along the longer side.
            var ridge = fill.Darkened(0.25f);
            if (w >= d) DrawLine(new Vector2(-w / 2 + d / 2, 0), new Vector2(w / 2 - d / 2, 0), ridge, 2f);
            else DrawLine(new Vector2(0, -d / 2 + w / 2), new Vector2(0, d / 2 - w / 2), ridge, 2f);
            DrawRect(rect, fill.Darkened(0.5f), filled: false, width: 1.5f);
        }

        // Entrance mark on the +Y side (matches the simulation's access point).
        if (_ghost != GhostState.None || _selected)
            DrawRect(new Rect2(-3, d / 2 - 1, 6, 3), new Color(0.2f, 0.12f, 0.05f));

        if (_selected) DrawRect(rect.Grow(2f), SelectionColour, filled: false, width: 2.5f);

        if (_upgradeProgress is { } up && _ghost == GhostState.None)
        {
            var bar = new Rect2(-w / 2, d / 2 + 3, w, 4);
            DrawRect(bar, new Color(0, 0, 0, 0.6f));
            DrawRect(bar with { Size = new Vector2(w * Mathf.Clamp(up, 0, 1), 4) }, new Color(0.5f, 0.8f, 1f));
        }

        var font = ThemeDB.FallbackFont;
        var size = (int)Mathf.Clamp(Mathf.Min(w, d) * 0.55f, 6, 32);
        var text = _level > 1 ? $"{_def.Label}{new string('+', _level - 1)}" : _def.Label;
        var textWidth = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        DrawString(font, new Vector2(-textWidth / 2, size * 0.35f), text, HorizontalAlignment.Left, -1, size,
            new Color(1, 1, 1, _ghost == GhostState.None ? 0.9f : 0.7f));

        if (_note.Length > 0)
        {
            var ns = font.GetStringSize(_note, HorizontalAlignment.Left, -1, 14).X;
            DrawString(font, new Vector2(-ns / 2, -d / 2 - 8), _note, HorizontalAlignment.Left, -1, 14, Colors.White);
        }

        if (_ghost == GhostState.None && _fire > 0)
        {
            // Glow over the roof and orange-yellow tongues, more and taller as the fire grows.
            DrawRect(rect, new Color(1f, 0.35f, 0.05f, 0.25f + 0.35f * _fire));
            var count = 3 + (int)(_fire * 5);
            for (var i = 0; i < count; i++)
            {
                var x = -w / 2 + w * (i + 0.5f) / count;
                var h = (10 + 18 * _fire) * (0.7f + 0.3f * ((i * 7) % 3) / 2f);
                var baseY = d / 4;
                DrawColoredPolygon([new Vector2(x - 5, baseY), new Vector2(x + 5, baseY), new Vector2(x, baseY - h)], new Color(0.95f, 0.45f, 0.1f, 0.9f));
                DrawColoredPolygon([new Vector2(x - 2, baseY), new Vector2(x + 2, baseY), new Vector2(x, baseY - h * 0.6f)], new Color(1f, 0.85f, 0.3f, 0.95f));
            }
        }

        if (_ghost == GhostState.None && _hp < 0.999f && _siteProgress is null)
        {
            var bar = new Rect2(-w / 2, d / 2 + 9, w, 3);
            DrawRect(bar, new Color(0, 0, 0, 0.6f));
            DrawRect(bar with { Size = new Vector2(w * Mathf.Clamp(_hp, 0, 1), 3) }, new Color(0.9f, 0.3f, 0.2f));
        }

        if (_badge.Length > 0 && _ghost == GhostState.None)
            DrawString(font, new Vector2(w / 2 + 2, -d / 2 + 10), _badge, HorizontalAlignment.Left, -1, 11, new Color(0.8f, 0.9f, 1f));

        if (_warning.Length > 0 && _ghost == GhostState.None)
        {
            var ws = font.GetStringSize(_warning, HorizontalAlignment.Left, -1, 16).X;
            var pos = new Vector2(-ws / 2, -d / 2 - 12);
            DrawCircle(pos + new Vector2(ws / 2, -5), 10, new Color(0.15f, 0.05f, 0.0f, 0.8f));
            DrawString(font, pos, _warning, HorizontalAlignment.Left, -1, 16, new Color(1f, 0.45f, 0.2f));
        }
    }
}
