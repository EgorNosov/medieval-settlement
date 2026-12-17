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
        DrawRect(rect, fill);

        // Roof ridge along the longer side.
        var ridge = fill.Darkened(0.25f);
        if (w >= d) DrawLine(new Vector2(-w / 2 + d / 2, 0), new Vector2(w / 2 - d / 2, 0), ridge, 2f);
        else DrawLine(new Vector2(0, -d / 2 + w / 2), new Vector2(0, d / 2 - w / 2), ridge, 2f);

        DrawRect(rect, fill.Darkened(0.5f), filled: false, width: 1.5f);
        if (_selected) DrawRect(rect.Grow(2f), SelectionColour, filled: false, width: 2.5f);

        var font = ThemeDB.FallbackFont;
        var size = (int)Mathf.Clamp(Mathf.Min(w, d) * 0.55f, 6, 32);
        var text = _def.Label;
        var textWidth = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        DrawString(font, new Vector2(-textWidth / 2, size * 0.35f), text, HorizontalAlignment.Left, -1, size,
            new Color(1, 1, 1, _ghost == GhostState.None ? 0.9f : 0.7f));
    }
}
