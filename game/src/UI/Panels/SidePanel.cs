using Godot;

namespace Settlement.Game.UI.Panels;

/// <summary>A panel on the left with a title; the HUD keeps one of them open at a time.</summary>
public abstract partial class SidePanel : HudPanel
{
    protected abstract string Title { get; }
    protected Label TitleLabel { get; private set; } = null!;
    /// <summary>Width of the panel; longer lines wrap.</summary>
    public virtual float Width => 460;

    /// <summary>A window of its own: it takes all the room under the top bar, the other panels hide meanwhile.</summary>
    public virtual bool Whole => false;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        OffsetLeft = 10;
        OffsetRight = 10 + Width;
        var column = new VBoxContainer();
        AddChild(column);
        TitleLabel = AddLabel(column, Title);
        TitleLabel.AddThemeFontSizeOverride("font_size", 18);
        var content = new VBoxContainer();
        Fill(content);
        Scroll = new FitScroll();
        column.AddChild(Scroll);
        Scroll.Hold(content);
    }

    protected abstract void Fill(VBoxContainer column);
}
