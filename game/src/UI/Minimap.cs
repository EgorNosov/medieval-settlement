using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI;

/// <summary>
/// The whole map small (stage R12d): ground, roads, buildings, camps, the player's soldiers, parties
/// and enemies (the same ones the big map draws) and the frame of the camera. A click or a drag moves the camera.
/// </summary>
public sealed partial class Minimap : Control
{
    private readonly HudShell _shell;
    private MinimapProjection? _map;
    private readonly MinimapGround _ground = new();
    private (Vector2 At, float Zoom, Vector2 Screen) _camera;

    public Minimap() : this(null!) { }

    public Minimap(HudShell shell)
    {
        _shell = shell;
        var width = shell?.Art.Look.MinimapWidth ?? 0;
        CustomMinimumSize = new Vector2(width, width / 2f);
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        ClipContents = true;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        MouseDefaultCursorShape = CursorShape.Cross;
        AddChild(_ground);
    }

    public MinimapProjection Projection => _map!;
    public MinimapGround Ground => _ground;
    /// <summary>The player's remembered views of this map, by number.</summary>
    public Func<IReadOnlyDictionary<int, CameraBookmark>> Bookmarks { get; set; } = () => new Dictionary<int, CameraBookmark>();
    /// <summary>The camera's frame as last drawn, in pixels of the small map.</summary>
    public Rect2 Frame { get; private set; }

    public void Bind()
    {
        var ground = _shell.Sim.World.Map;
        _map = new MinimapProjection(ground.WorldWidth, ground.WorldHeight, _shell.Art.Look.MinimapWidth);
        _ground.Bind(_shell.Tools.WorldView, Lie, new Vector2((float)ground.WorldWidth, (float)ground.WorldHeight));
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_map is null || !IsVisibleInTree() || GetViewport().GetCamera2D() is not { } camera) return;
        _ground.ShowSeason(_shell.Tools.WorldView.Terrain);
        var now = (camera.GetScreenCenterPosition(), camera.Zoom.X, GetViewportRect().Size);
        if (now == _camera) return;
        _camera = now;
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        var at = @event switch
        {
            InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click => click.Position,
            InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Left) != 0 => motion.Position,
            _ => (Vector2?)null,
        };
        if (at is not { } p || _map is null) return;
        _shell.Tools.LookAt(_map.ToWorld(new Vec2(p.X, p.Y)));
        AcceptEvent();
    }

    /// <summary>Metres of the ground to pixels of the small map.</summary>
    private Transform2D Lie
    {
        get
        {
            var s = (float)_map!.Scale;
            return new Transform2D(new Vector2(s, s / 2), new Vector2(-s, s / 2), At(default));
        }
    }

    private Vector2 At(Vec2 world) => Units.ToGodot(_map!.ToMap(world));

    public override void _Draw()
    {
        if (_map is null) return;
        var w = _shell.Sim.World;
        var view = _shell.Tools.WorldView;
        var s = (float)_map.Scale;

        // Things lying on the ground are drawn in metres through the ground's own transform.
        DrawSetTransformMatrix(Lie);
        foreach (var road in w.Roads) DrawLine(Metres(road.Start), Metres(road.End), new Color(0.72f, 0.6f, 0.42f), 1.2f / s);
        foreach (var r in w.Ruins) Mark(r.Position, r.Footprint, new Color(0.2f, 0.18f, 0.16f));
        foreach (var b in w.Buildings)
        {
            var field = w.GetState(b.Id)?.Field is not null;
            Mark(b.Position, b.Footprint, view.FilterColour(b.Id) ?? (view.Filter != MapFilter.None ? new Color(0.5f, 0.5f, 0.5f) : field ? new Color(0.78f, 0.7f, 0.35f) : new Color(0.93f, 0.85f, 0.68f)));
        }
        DrawSetTransformMatrix(Transform2D.Identity);

        foreach (var f in w.Diplomacy.Factions)
            if (w.Outposts.TryGetValue(f.Id, out var camp)) Flag(At(camp.Center), FactionColour(f.Id));
        foreach (var p in w.Diplomacy.Parties) Dot(p.Position, FactionColour(p.Faction), 2.5f);
        foreach (var soldier in w.Settlers.Where(x => x.IsSoldier)) Dot(soldier.Position, new Color(0.45f, 0.75f, 1f), 1.8f);
        foreach (var e in w.Enemies) Dot(e.Position, new Color(1f, 0.2f, 0.12f), 2.4f);

        // Remembered views: their numbers.
        var font = ThemeDB.FallbackFont;
        foreach (var (number, mark) in Bookmarks())
        {
            var at = At(mark.At);
            DrawCircle(at, 6, new Color(0.15f, 0.1f, 0.06f, 0.8f));
            DrawString(font, at + new Vector2(-3, 4), number.ToString(), HorizontalAlignment.Left, -1, 11, Colors.White);
        }

        // What the camera sees: the small map is seen from the same side, so it is a plain rectangle.
        var (centre, zoom, screen) = _camera;
        if (zoom <= 0) return;
        var k = s / Units.PixelsPerMetre;
        var size = screen / zoom * k;
        Frame = new Rect2(centre * k + At(default) - size / 2, size);
        DrawRect(Frame, new Color(0, 0, 0, 0.5f), filled: false, width: 3);
        DrawRect(Frame, Colors.White, filled: false, width: 1);

        void Mark(Vec2 at, OrientedRect f, Color colour)
        {
            // Never smaller than two pixels and a half.
            var side = (float)Math.Max(Math.Sqrt(f.Width * f.Depth), 2.5 / s);
            DrawRect(new Rect2(Metres(at) - new Vector2(side, side) / 2, side, side), colour);
        }

        void Dot(Vec2 at, Color colour, float radius)
        {
            DrawCircle(At(at), radius + 1, new Color(0, 0, 0, 0.6f));
            DrawCircle(At(at), radius, colour);
        }

        void Flag(Vector2 at, Color colour)
        {
            var box = new Rect2(at - new Vector2(3.5f, 3.5f), 7, 7);
            DrawRect(box.Grow(1), Colors.Black);
            DrawRect(box, colour);
        }
    }

    private static Vector2 Metres(Vec2 p) => new((float)p.X, (float)p.Y);

    private Color FactionColour(string id) => Units.ParseColour(_shell.Sim.World.Defs.Factions.First(x => x.Id == id).Color);
}
