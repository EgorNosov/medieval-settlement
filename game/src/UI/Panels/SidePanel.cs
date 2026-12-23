using Godot;

namespace Settlement.Game.UI.Panels;

/// <summary>A panel on the left with a title; the HUD keeps one of them open at a time.</summary>
public abstract partial class SidePanel : HudPanel
{
    protected abstract string Title { get; }
    protected virtual float Width => 460;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        OffsetTop = 145;
        OffsetLeft = 10;
        OffsetRight = 10 + Width;
        var column = new VBoxContainer();
        AddChild(column);
        AddLabel(column, Title).AddThemeFontSizeOverride("font_size", 18);
        Fill(column);
    }

    protected abstract void Fill(VBoxContainer column);
}
