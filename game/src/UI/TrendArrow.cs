using Godot;

namespace Settlement.Game.UI;

/// <summary>A small arrow at a stock that has been growing (up) or shrinking (down) for days (stage R12c).</summary>
public sealed partial class TrendArrow : Control
{
    private readonly UiArt _art;

    public TrendArrow() : this(null!) { }

    public TrendArrow(UiArt art)
    {
        _art = art;
        CustomMinimumSize = new Vector2(9, 9);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public int Trend { get; private set; }

    public void Show(int trend)
    {
        if (trend == Trend) return;
        Trend = trend;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Trend == 0) return;
        var (w, h) = (Size.X, Size.Y);
        if (Trend > 0) DrawColoredPolygon([new(0, h), new(w, h), new(w / 2, 0)], _art.Good);
        else DrawColoredPolygon([new(0, 0), new(w, 0), new(w / 2, h)], _art.Bad);
    }
}
