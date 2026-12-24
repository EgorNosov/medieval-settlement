using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>
/// Red arrows at the edge of the screen to the bands of enemies out of sight (<see cref="ThreatPointers"/>),
/// with the number of enemies; a click turns the camera there.
/// </summary>
public partial class ThreatArrows : Control
{
    private const float HalfSize = 17;
    private readonly List<Arrow> _arrows = [];

    /// <summary>The player clicked an arrow: where its enemy is.</summary>
    public event Action<Vec2>? Clicked;

    /// <summary>Arrows shown now (for the automated test).</summary>
    public IReadOnlyList<ThreatPointer> Shown { get; private set; } = [];

    public ThreatArrows()
    {
        Name = "ThreatArrows";
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void Refresh(GameWorld w, IEnumerable<Control> panels)
    {
        Shown = [];
        if (w.EnemyCount > 0)
        {
            var screen = GetViewport().GetVisibleRect();
            var camera = GetViewport().GetCanvasTransform();
            var spots = w.Enemies.Select(e =>
            {
                var at = camera * Units.ToScreen(e.Position);
                return new ThreatSpot(e.Raid, e.Id, new Vec2(at.X, at.Y));
            }).ToList();
            Shown = ThreatPointers.Place(Area(screen), [.. panels.Select(p => Area(p.GetGlobalRect()))], spots, HalfSize);
        }
        while (_arrows.Count < Shown.Count)
        {
            var arrow = new Arrow();
            arrow.Pressed += () => { if (arrow.Target is { } at) Clicked?.Invoke(at); };
            _arrows.Add(arrow);
            AddChild(arrow);
        }
        for (var i = 0; i < _arrows.Count; i++)
        {
            _arrows[i].Visible = i < Shown.Count;
            if (i >= Shown.Count || w.GetEnemy(Shown[i].Enemy) is not { } enemy) continue;
            _arrows[i].Show(Shown[i], enemy.Position, $"{w.Defs.Enemy(enemy.DefId).Name} ×{Shown[i].Count}: показати");
        }
    }

    private static ScreenArea Area(Rect2 r) => new(r.Position.X, r.Position.Y, r.End.X, r.End.Y);

    private partial class Arrow : BaseButton
    {
        private static readonly Color Fill = new(0.8f, 0.14f, 0.1f);
        private Vector2 _way;
        private int _count;

        public Vec2? Target { get; private set; }

        public Arrow()
        {
            Size = new Vector2(HalfSize * 2, HalfSize * 2);
            FocusMode = FocusModeEnum.None;
            MouseDefaultCursorShape = CursorShape.PointingHand;
        }

        public void Show(ThreatPointer p, Vec2 target, string hint)
        {
            Target = target;
            Position = new Vector2((float)p.At.X - HalfSize, (float)p.At.Y - HalfSize);
            TooltipText = hint;
            var way = new Vector2((float)p.Direction.X, (float)p.Direction.Y);
            if (_count == p.Count && _way.IsEqualApprox(way)) return;
            _way = way;
            _count = p.Count;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var c = Size / 2;
            var side = new Vector2(-_way.Y, _way.X);
            var hub = c - _way * 6;
            var tip = c + _way * HalfSize;
            DrawColoredPolygon([tip, hub + side * 12, hub - side * 12], Colors.Black);
            DrawCircle(hub, 12, Colors.Black, true, -1, true);
            DrawColoredPolygon([tip - _way * 4, hub + side * 9.5f, hub - side * 9.5f], Fill);
            DrawCircle(hub, 10, Fill, true, -1, true);
            var font = GetThemeFont("font", "Label");
            var text = _count.ToString();
            var w = font.GetStringSize(text, HorizontalAlignment.Left, -1, 14).X;
            DrawString(font, hub + new Vector2(-w / 2, 5), text, HorizontalAlignment.Left, -1, 14, Colors.White);
        }
    }
}
