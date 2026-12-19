using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Game.View;

public enum GhostState { None, Valid, Invalid }

/// <summary>
/// A building in the isometric world (graphics redesign, stage R1): the body — walls rising from the
/// exact footprint and a roof, shaded by the sun — stands in the y-sorted object layer; what lies on
/// the ground (footprint, field, construction site, entrance) is a <see cref="BuildingGroundView"/>
/// in the ground layer. Also used as the placement ghost.
/// </summary>
// TEMP: plain shaded faces and a letter; the stylised procedural look comes in stage R4 (docs/STATUS.md).
public partial class BuildingView : Node2D
{
    private static readonly Color ValidTint = new(0.35f, 0.9f, 0.35f);
    private static readonly Color InvalidTint = new(0.95f, 0.25f, 0.2f);
    internal static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private BuildingDef _def = null!;
    private BuildingLook _look = null!;
    private VisualCatalog _visuals = null!;
    private Color _colour;
    private Color _wallColour;
    private Color _roofColour;
    private BuildingGroundView _ground = null!;
    private OrientedRect _footprint;
    private IReadOnlyList<Face> _faces = [];
    private Vec2[] _hull = [];
    private bool _selected;
    private GhostState _ghost;
    private float? _siteProgress;
    private string _warning = "";
    private int _level = 1;
    private float? _upgradeProgress;
    private string _note = "";
    private float _fire;
    private float _hp = 1f;
    private string _badge = "";
    private bool _dimmed;

    /// <param name="groundLayer">Ground layer node (with the isometric transform) that gets the footprint drawing.</param>
    public static BuildingView Create(BuildingDef def, VisualCatalog visuals, Node2D groundLayer)
    {
        var view = new BuildingView { _visuals = visuals };
        view._ground = new BuildingGroundView();
        groundLayer.AddChild(view._ground);
        view.SetDef(def);
        return view;
    }

    public BuildingDef Def => _def;

    /// <summary>The drawing on the ground (footprint, field, site).</summary>
    public BuildingGroundView Ground => _ground;

    /// <summary>Screen silhouette of the body in canvas coordinates (for picking).</summary>
    public IReadOnlyList<Vec2> Silhouette => _hull;

    /// <summary>Faces of the body currently drawn (turned to the viewer).</summary>
    public int VisibleFaceCount => _faces.Count(f => Units.Iso.FacesViewer(f.Normal));

    /// <summary>Drawing-order key: larger is nearer the viewer.</summary>
    public double Depth => IsoProjection.Depth(_footprint.Center);

    public bool Selected
    {
        get => _selected;
        set { _selected = value; _ground.Selected = value; QueueRedraw(); }
    }

    public GhostState Ghost
    {
        get => _ghost;
        set { if (_ghost == value) return; _ghost = value; _ground.Ghost = value; UpdateColours(); QueueRedraw(); }
    }

    /// <summary>Construction progress 0..1 while the building is a site; null when finished.</summary>
    public float? SiteProgress
    {
        get => _siteProgress;
        set
        {
            if (_siteProgress == value) return;
            var reshape = _siteProgress is null != value is null || value is { } v && _siteProgress is { } old && Mathf.Abs(v - old) > 0.02f;
            _siteProgress = value;
            _ground.SiteProgress = value;
            if (reshape || value is null) Rebuild();
            QueueRedraw();
        }
    }

    /// <summary>Short warning drawn above the building ("!" marks), empty for none.</summary>
    public string Warning
    {
        get => _warning;
        set { if (_warning == value) return; _warning = value; QueueRedraw(); }
    }

    /// <summary>Field look: crop colour (null = bare ploughed soil) and how grown it is (0..1).</summary>
    public void SetCrop(Color? crop, float growth) => _ground.SetCrop(crop, growth);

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

    /// <summary>Half-transparent while the building is being moved.</summary>
    public bool Dimmed
    {
        get => _dimmed;
        set
        {
            _dimmed = value;
            var m = value ? new Color(1, 1, 1, 0.35f) : Colors.White;
            Modulate = m;
            _ground.Modulate = m;
        }
    }

    public void SetDef(BuildingDef def)
    {
        _def = def;
        _look = _visuals.Building(def.Id);
        _colour = Units.ParseColour(def.Color);
        _ground.SetDef(def);
        UpdateColours();
        Rebuild();
    }

    public void Place(Vec2 position, double rotation)
    {
        _footprint = new OrientedRect(position, _def.Width, _def.Depth, rotation);
        Position = Units.ToScreen(position);
        _ground.Position = Units.ToFlat(position);
        _ground.Rotation = (float)rotation;
        Rebuild();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_ground)) _ground.QueueFree();
    }

    private void UpdateColours()
    {
        _wallColour = Units.ParseColour(_look.WallColor);
        _roofColour = _look.RoofColor is { } roof ? Units.ParseColour(roof) : _colour;
        if (_ghost != GhostState.None)
        {
            var tint = _ghost == GhostState.Valid ? ValidTint : InvalidTint;
            _wallColour = _wallColour.Lerp(tint, 0.55f) with { A = 0.6f };
            _roofColour = _roofColour.Lerp(tint, 0.55f) with { A = 0.6f };
        }
    }

    private void Rebuild()
    {
        var built = _ghost == GhostState.None && _siteProgress is { } p ? p : 1.0;
        _faces = BuildingMassing.Build(_footprint, _look, built);
        _hull = BuildingMassing.Silhouette(_footprint, _faces, Units.Iso);
        QueueRedraw();
    }

    /// <summary>Canvas position of a world point relative to this node.</summary>
    private Vector2 Local(Vec3 p) => Units.ToScreen(p.Ground, p.Z) - Position;

    private float TopY => Local(new Vec3(_footprint.Center, _look.TotalHeight * (_siteProgress is { } s && _ghost == GhostState.None ? s : 1))).Y;

    public override void _Draw()
    {
        var sun = SunLight.Default;
        foreach (var face in _faces)
        {
            if (!Units.Iso.FacesViewer(face.Normal)) continue;
            var points = face.Points.Select(Local).ToArray();
            var baseColour = face.Kind == FaceKind.Roof ? _roofColour : _wallColour;
            var light = (float)sun.Brightness(face.Normal);
            var fill = new Color(baseColour.R * light, baseColour.G * light, baseColour.B * light, baseColour.A);
            DrawColoredPolygon(points, fill);
            DrawPolyline([.. points, points[0]], baseColour.Darkened(0.55f) with { A = baseColour.A * 0.8f }, 1f);
        }

        if (_selected && _hull.Length > 2)
        {
            var outline = _hull.Select(v => Units.ToGodot(v) - Position).ToArray();
            DrawPolyline([.. outline, outline[0]], SelectionColour, 2.5f, true);
        }

        var font = ThemeDB.FallbackFont;
        var top = TopY;
        var halfWidth = (float)(_hull.Length > 0 ? _hull.Max(v => v.X) - _hull.Min(v => v.X) : 0) / 2;

        // Label on the roof (on the ground for fields).
        var size = (int)Mathf.Clamp(Mathf.Min(Units.ToPixels(_def.Width), Units.ToPixels(_def.Depth)) * 0.45f, 6, 26);
        var text = _level > 1 ? $"{_def.Label}{new string('+', _level - 1)}" : _def.Label;
        var textWidth = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        var labelY = _look.HasMass ? top + size * 0.9f : size * 0.35f;
        DrawString(font, new Vector2(-textWidth / 2, labelY), text, HorizontalAlignment.Left, -1, size,
            new Color(1, 1, 1, _ghost == GhostState.None ? 0.9f : 0.7f));

        var barWidth = Mathf.Max(halfWidth * 1.2f, 16);
        var barY = top - 8;
        if (_siteProgress is { } progress && _ghost == GhostState.None)
        {
            DrawBar(barY, barWidth, progress, new Color(0.95f, 0.8f, 0.3f));
            barY -= 6;
        }
        if (_upgradeProgress is { } up && _ghost == GhostState.None)
        {
            DrawBar(barY, barWidth, up, new Color(0.5f, 0.8f, 1f));
            barY -= 6;
        }
        if (_ghost == GhostState.None && _hp < 0.999f && _siteProgress is null)
        {
            DrawBar(barY, barWidth, _hp, new Color(0.9f, 0.3f, 0.2f));
            barY -= 6;
        }

        if (_note.Length > 0)
        {
            var ns = font.GetStringSize(_note, HorizontalAlignment.Left, -1, 14).X;
            DrawString(font, new Vector2(-ns / 2, barY - 4), _note, HorizontalAlignment.Left, -1, 14, Colors.White);
        }

        if (_ghost == GhostState.None && _fire > 0)
        {
            // Orange-yellow tongues over the roof, more and taller as the fire grows.
            var count = 3 + (int)(_fire * 5);
            var span = Mathf.Max(halfWidth, 8);
            var baseY = top + 6;
            for (var i = 0; i < count; i++)
            {
                var x = -span + 2 * span * (i + 0.5f) / count;
                var h = (10 + 18 * _fire) * (0.7f + 0.3f * ((i * 7) % 3) / 2f);
                DrawColoredPolygon([new Vector2(x - 5, baseY), new Vector2(x + 5, baseY), new Vector2(x, baseY - h)], new Color(0.95f, 0.45f, 0.1f, 0.9f));
                DrawColoredPolygon([new Vector2(x - 2, baseY), new Vector2(x + 2, baseY), new Vector2(x, baseY - h * 0.6f)], new Color(1f, 0.85f, 0.3f, 0.95f));
            }
        }

        if (_badge.Length > 0 && _ghost == GhostState.None)
            DrawString(font, new Vector2(halfWidth + 2, top + 10), _badge, HorizontalAlignment.Left, -1, 11, new Color(0.8f, 0.9f, 1f));

        if (_warning.Length > 0 && _ghost == GhostState.None)
        {
            var ws = font.GetStringSize(_warning, HorizontalAlignment.Left, -1, 16).X;
            var pos = new Vector2(-ws / 2, barY - 6);
            DrawCircle(pos + new Vector2(ws / 2, -5), 10, new Color(0.15f, 0.05f, 0.0f, 0.8f));
            DrawString(font, pos, _warning, HorizontalAlignment.Left, -1, 16, new Color(1f, 0.45f, 0.2f));
        }
    }

    private void DrawBar(float y, float width, float share, Color colour)
    {
        var bar = new Rect2(-width / 2, y, width, 4);
        DrawRect(bar, new Color(0, 0, 0, 0.6f));
        DrawRect(bar with { Size = new Vector2(width * Mathf.Clamp(share, 0, 1), 4) }, colour);
    }
}

/// <summary>
/// What a building puts on the ground, drawn in flat pixels inside the ground layer (the layer's
/// isometric transform projects it): foundation, field furrows and crops, construction scaffolding,
/// placement tint, entrance and selection outline.
/// </summary>
public partial class BuildingGroundView : Node2D
{
    private BuildingDef _def = null!;
    private Color _colour;
    private bool _selected;
    private GhostState _ghost;
    private float? _siteProgress;
    private Color? _crop;
    private float _cropGrowth;

    public void SetDef(BuildingDef def)
    {
        _def = def;
        _colour = Units.ParseColour(def.Color);
        QueueRedraw();
    }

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

    public float? SiteProgress
    {
        get => _siteProgress;
        set { if (_siteProgress == value) return; _siteProgress = value; QueueRedraw(); }
    }

    public void SetCrop(Color? crop, float growth)
    {
        if (_crop == crop && Mathf.IsEqualApprox(_cropGrowth, growth, 0.02f)) return;
        _crop = crop;
        _cropGrowth = growth;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var w = Units.ToPixels(_def.Width);
        var d = Units.ToPixels(_def.Depth);
        var rect = new Rect2(-w / 2, -d / 2, w, d);

        if (_ghost != GhostState.None)
        {
            var tint = _ghost == GhostState.Valid ? new Color(0.35f, 0.9f, 0.35f) : new Color(0.95f, 0.25f, 0.2f);
            DrawRect(rect, tint with { A = 0.35f });
            DrawRect(rect, tint, filled: false, width: 1.5f);
        }
        else if (_def.Field)
        {
            // Field: ploughed soil with furrows; the crop grows from thin to full rows.
            var soil = new Color(0.45f, 0.33f, 0.2f);
            DrawRect(rect, soil);
            for (var y = -d / 2 + 3; y < d / 2; y += 6f)
            {
                DrawLine(new Vector2(-w / 2 + 1, y), new Vector2(w / 2 - 1, y), soil.Darkened(0.25f), 1f);
                if (_crop is { } crop)
                    DrawLine(new Vector2(-w / 2 + 2, y + 2), new Vector2(w / 2 - 2, y + 2), crop, 1f + 3f * _cropGrowth);
            }
            DrawRect(rect, soil.Darkened(0.4f), filled: false, width: 1f);
        }
        else if (_siteProgress is not null)
        {
            // Construction site: trodden ground with scaffolding lines.
            DrawRect(rect, new Color(0.55f, 0.45f, 0.3f, 0.6f));
            var lines = _colour.Darkened(0.35f) with { A = 0.8f };
            for (var o = -d; o < w; o += 8f)
            {
                var a = new Vector2(-w / 2 + Mathf.Max(o, 0), -d / 2 + Mathf.Max(-o, 0));
                var len = Mathf.Min(w - Mathf.Max(o, 0), d - Mathf.Max(-o, 0));
                DrawLine(a, a + new Vector2(len, len), lines, 1f);
            }
            DrawRect(rect, _colour.Darkened(0.5f), filled: false, width: 1.5f);
        }
        else
        {
            // Trodden foundation a little wider than the walls.
            DrawRect(rect.Grow(2f), new Color(0.35f, 0.3f, 0.22f, 0.45f));
        }

        // Entrance mark on the +Y side (matches the simulation's access point).
        if (_ghost != GhostState.None || _selected)
            DrawRect(new Rect2(-4, d / 2, 8, 5), new Color(0.2f, 0.12f, 0.05f));

        if (_selected) DrawRect(rect.Grow(3f), BuildingView.SelectionColour, filled: false, width: 2f);
    }
}
