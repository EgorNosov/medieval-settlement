using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>
/// The map of the wider world drawn in ink (factions stage Ф2): country, roads, towns, the player's
/// settlement and the people on the roads. A click on a town chooses its faction; hints tell the rest.
/// </summary>
public sealed partial class WorldMapView : Control
{
    private const float TownReach = 13, TravellerReach = 11;

    private readonly HudShell _shell;
    private readonly Travellers _travellers;
    private WorldMapSketch? _sketch;
    private string? _chosen;
    private bool _namesFit = true;

    public WorldMapView() : this(null!) { }

    public WorldMapView(HudShell shell)
    {
        _shell = shell;
        ClipContents = true;
        CustomMinimumSize = new Vector2(400, 200);
        MouseFilter = MouseFilterEnum.Stop;
        _travellers = new Travellers(this) { MouseFilter = MouseFilterEnum.Ignore };
        _travellers.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_travellers);
        Resized += QueueRedraw;
    }

    /// <summary>The player clicked a town of this faction.</summary>
    public event Action<string>? FactionClicked;

    /// <summary>All names found room when last drawn (for the automated test).</summary>
    public bool NamesFit => _namesFit;
    public WorldMapSketch? Sketch => _sketch;

    private GameWorld World => _shell.Sim.World;
    private double Days => _shell.Sim.GameSeconds / World.Defs.Calendar.SecondsPerDay;
    private float Zoom => _sketch is null ? 1 : (float)Math.Min(Size.X / _sketch.Width, Size.Y / _sketch.Height);

    /// <summary>Leagues to pixels of this control; the map stands in the middle.</summary>
    public Vector2 At(Vec2 p) => new Vector2((float)(p.X - _sketch!.Width / 2), (float)(p.Y - _sketch.Height / 2)) * Zoom + Size / 2;

    public void Bind()
    {
        _sketch = new WorldMapSketch(World, _shell.Art.Look.Lands);
        _chosen = null;
        QueueRedraw();
    }

    public void Choose(string? faction)
    {
        if (_chosen == faction) return;
        _chosen = faction;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_sketch is not null && IsVisibleInTree()) _travellers.QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (_sketch is null) return;
        if (@event is InputEventMouseMotion move) MouseDefaultCursorShape = TownAt(move.Position) is null ? CursorShape.Arrow : CursorShape.PointingHand;
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click || TownAt(click.Position) is not { } hit) return;
        FactionClicked?.Invoke(hit.Faction.Id);
        AcceptEvent();
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        if (_sketch is null) return "";
        foreach (var j in World.Diplomacy.Journeys)
            if (At(WorldMapSketch.Place(j, Days)).DistanceTo(atPosition) <= TravellerReach) return FactionWords.March(World, j, Days);
        foreach (var e in World.Diplomacy.Embassies)
            if (At(WorldMapSketch.Place(World, e, Days)).DistanceTo(atPosition) <= TravellerReach)
                return FactionWords.Embassy(World, e, Days) + "\n" + string.Join(", ", EmbassyRules.People(World, e).Select(s => s.Name));
        foreach (var x in World.Diplomacy.Fallen)
            foreach (var t in x.Towns)
                if (At(t.Position).DistanceTo(atPosition) <= TownReach) return $"{t.Name} · руїни · {DiplomacyRules.Name(World, x.Id)} (упала в день {x.FallenDay + 1})";
        if (TownAt(atPosition) is not { } hit) return At(WorldMapRules.PlayerPlace(World.Defs)).DistanceTo(atPosition) <= TownReach ? "Ваше поселення" + (FameRules.Nickname(World) is { } nick ? $" («{nick}»)" : "") : "";
        var (f, i) = hit;
        return $"{f.Towns[i].Name}{(f.Towns[i].Capital ? " (столиця)" : "")} · {DiplomacyRules.Name(World, f.Id)}\n" +
               $"Людей: {FactionWords.Number(FactionLore.Report(World, f).Towns[i])} · днів дороги: {WorldMapRules.DaysToPlayer(World, f.Towns[i])}"
               + (f.Towns[i].TributeUntil >= 0 ? $"\nПлатить вам данину до дня {f.Towns[i].TributeUntil + 1}" : "")
               + (CampaignRules.KeepsWatch(World, f.Towns[i]) ? $"\nНасторожі після грабунку до дня {f.Towns[i].WatchUntil + 1}" : "");
    }

    private (Faction Faction, int Town)? TownAt(Vector2 p)
    {
        (Faction, int)? best = null;
        var reach = TownReach;
        foreach (var f in World.Diplomacy.Factions)
            for (var i = 0; i < f.Towns.Count; i++)
                if (At(f.Towns[i].Position).DistanceTo(p) is var d && d < reach) (best, reach) = ((f, i), d);
        return best;
    }

    public override void _Draw()
    {
        if (_sketch is null) return;
        var c = _shell.Art.Look.Colours;
        var (ink, faint) = (UiArt.ToColor(c.Ink), UiArt.ToColor(c.Faint));
        var paper = UiArt.ToColor(c.Paper).Lightened(0.25f);
        var k = Mathf.Clamp(Zoom / 6.5f, 0.75f, 1.5f); // signs grow with the map, but not as much
        DrawRect(new Rect2(Vector2.Zero, Size), paper);

        var river = _sketch.River.Select(At).ToArray();
        DrawPolyline(river, new Color(0.38f, 0.52f, 0.58f, 0.8f), 5 * k, antialiased: true);
        DrawPolyline(river, new Color(0.62f, 0.76f, 0.8f), 3 * k, antialiased: true);
        foreach (var road in _sketch.Roads)
            for (var i = 0; i + 1 < road.Count; i++)
            {
                var (a, b) = (At(road[i]), At(road[i + 1]));
                DrawLine(a, a.Lerp(b, 0.6f), new Color(faint, 0.75f), 1.6f * k, antialiased: true);
            }
        foreach (var m in _sketch.Signs) Sign(m, k * (float)m.Size, new Color(ink, 0.55f), paper);

        // Towns: first all of them, then the names between.
        var w = World;
        var me = WorldMapRules.PlayerPlace(w.Defs);
        foreach (var f in w.Diplomacy.Factions)
            foreach (var t in f.Towns) Town(At(t.Position), t.Capital, FactionColour(f.Id), f.Id == _chosen, k, ink, paper);
        foreach (var f in w.Diplomacy.Fallen)
            foreach (var t in f.Towns) Ruin(At(t.Position), t.Capital ? k * 1.4f : k, new Color(ink, 0.7f));
        Home(At(me), k, ink);

        var font = GetThemeDefaultFont();
        var names = new List<(string Text, int Size, Vec2 At, float Gap, bool Chosen)> { ("Ваше поселення", 14, me, 13 * k, false) };
        foreach (var f in w.Diplomacy.Factions.OrderByDescending(f => f.Id == _chosen)) names.Add((f.Capital.Name, 14, f.Capital.Position, 13 * k, f.Id == _chosen));
        foreach (var f in w.Diplomacy.Factions.OrderByDescending(f => f.Id == _chosen))
            names.AddRange(f.Towns.Where(t => !t.Capital).Select(t => (t.Name, 12, t.Position, 8 * k, f.Id == _chosen)));
        names.AddRange(w.Diplomacy.Fallen.Select(f => (f.Capital.Name, 12, f.Capital.Position, 11 * k, false)));
        var sizes = names.Select(n => font.GetStringSize(n.Text, fontSize: n.Size)).ToList();
        var places = NamePlacer.Place(names.Select((n, i) => new MapName(new Vec2(At(n.At).X, At(n.At).Y), sizes[i].X, sizes[i].Y, n.Gap)).ToList(), Size.X, Size.Y);
        _namesFit = places.All(p => p is not null);
        for (var i = 0; i < names.Count; i++)
        {
            if (places[i] is not { } at) continue;
            var foot = new Vector2((float)at.X, (float)at.Y + font.GetAscent(names[i].Size));
            DrawStringOutline(font, foot, names[i].Text, fontSize: names[i].Size, size: 5, modulate: paper);
            DrawString(font, foot, names[i].Text, fontSize: names[i].Size, modulate: names[i].Chosen ? UiArt.ToColor(c.Bad) : ink);
        }
        DrawRect(new Rect2(Vector2.Zero, Size), UiArt.ToColor(c.Wood), filled: false, width: 3);
    }

    private void Sign(MapSign m, float k, Color ink, Color paper)
    {
        var p = At(m.At);
        Vector2 V(float x, float y) => p + new Vector2(x, y) * k;
        void Shape(Color fill, params Vector2[] points)
        {
            DrawColoredPolygon(points, fill);
            DrawPolyline(points, ink, 1.1f, antialiased: true);
        }
        switch (m.Kind)
        {
            case Landmark.Tree:
                DrawLine(V(0, 5), V(0, 1), ink, 1.4f);
                Shape(new Color(0.56f, 0.62f, 0.4f), V(-4.5f, 2), V(0, -9), V(4.5f, 2), V(-4.5f, 2));
                break;
            case Landmark.Hill:
                Shape(paper.Darkened(0.08f), V(-9, 4), V(-5.5f, -1), V(-1, -3), V(4, -1.5f), V(9, 4));
                break;
            case Landmark.Mountain:
                Shape(paper.Darkened(0.2f), V(-10, 6), V(-1, -11), V(10, 6));
                Shape(paper, V(-4.2f, -5), V(-1, -11), V(3, -5), V(0.5f, -6.5f), V(-1.5f, -4), V(-4.2f, -5));
                break;
            default:
                foreach (var x in new[] { -5f, 0f, 5f })
                {
                    DrawLine(V(x, 4), V(x, -3), new Color(0.62f, 0.48f, 0.2f), 1.2f, antialiased: true);
                    DrawLine(V(x, 0), V(x - 2, -3), new Color(0.62f, 0.48f, 0.2f), 1.1f, antialiased: true);
                    DrawLine(V(x, 0), V(x + 2, -3), new Color(0.62f, 0.48f, 0.2f), 1.1f, antialiased: true);
                }
                break;
        }
    }

    private void Town(Vector2 p, bool capital, Color colour, bool chosen, float k, Color ink, Color paper)
    {
        Vector2 V(float x, float y) => p + new Vector2(x, y) * k;
        if (chosen) DrawArc(p, (capital ? 13 : 10) * k, 0, Mathf.Tau, 32, UiArt.ToColor(_shell.Art.Look.Colours.Bad), 2, antialiased: true);
        if (!capital)
        {
            House(V(0, 0), 6 * k, colour, ink);
            return;
        }
        // A capital: walls with two towers and a banner.
        foreach (var box in new[] { new Rect2(V(-8, -1), new Vector2(16, 7) * k), new Rect2(V(-9.5f, -5), new Vector2(4.5f, 11) * k), new Rect2(V(5, -5), new Vector2(4.5f, 11) * k) })
        {
            DrawRect(box, colour);
            DrawRect(box, ink, filled: false, width: 1.3f);
        }
        DrawRect(new Rect2(V(-1.7f, 1.5f), new Vector2(3.4f, 4.5f) * k), ink);
        DrawLine(V(0, -1), V(0, -12), ink, 1.4f);
        var flag = new[] { V(0, -12), V(7, -9.5f), V(0, -7) };
        DrawColoredPolygon(flag, colour);
        DrawPolyline(flag, ink, 1);
    }

    /// <summary>Broken walls where a fallen faction's town stood.</summary>
    private void Ruin(Vector2 p, float k, Color ink)
    {
        Vector2 V(float x, float y) => p + new Vector2(x, y) * k;
        DrawPolyline([V(-7, 4), V(-7, -4), V(-5, -2), V(-3.5f, -5), V(-3.5f, 0), V(-1, 1), V(-1, 4)], ink, 1.3f, antialiased: true);
        DrawPolyline([V(2, 4), V(2, 0), V(4, -3), V(4.5f, -1), V(7, -2), V(7, 4)], ink, 1.3f, antialiased: true);
        DrawLine(V(-9, 4), V(9, 4), ink, 1.3f, antialiased: true);
    }

    private void House(Vector2 p, float r, Color colour, Color ink)
    {
        var walls = new Rect2(p + new Vector2(-r * 0.75f, -r * 0.1f), new Vector2(r * 1.5f, r * 0.9f));
        DrawRect(walls, colour.Lightened(0.45f));
        DrawRect(walls, ink, filled: false, width: 1.1f);
        var roof = new[] { p + new Vector2(-r, 0), p + new Vector2(0, -r), p + new Vector2(r, 0), p + new Vector2(-r, 0) };
        DrawColoredPolygon(roof, colour);
        DrawPolyline(roof, ink, 1.2f, antialiased: true);
    }

    private void Home(Vector2 p, float k, Color ink)
    {
        var accent = _shell.Art.Accent;
        DrawCircle(p, 12 * k, new Color(accent, 0.35f));
        foreach (var at in new[] { new Vector2(-5, 1), new Vector2(5, 2), new Vector2(0, -3) }) House(p + at * k, 5 * k, accent, ink);
    }

    private Color FactionColour(string id) => Units.ParseColour(World.Defs.Factions.First(x => x.Id == id).Color);

    /// <summary>The people on the roads, over the map: they move all the time, the map does not.</summary>
    private sealed partial class Travellers : Control
    {
        private readonly WorldMapView _map;

        public Travellers() : this(null!) { }
        public Travellers(WorldMapView map) => _map = map;

        public override void _Draw()
        {
            if (_map?._sketch is null) return;
            var (w, days, art) = (_map.World, _map.Days, _map._shell.Art);
            var font = GetThemeDefaultFont();
            foreach (var j in w.Diplomacy.Journeys)
            {
                var colour = _map.FactionColour(j.Faction);
                var army = j.Kind is PartyKind.Army or PartyKind.Band;
                // The rest of the way as dots, red when it leads to the player in war.
                var trace = j.AgainstPlayer ? art.Bad : art.Ink;
                var gone = WorldMapSketch.Progress(j, days);
                for (var i = 1; i <= 24; i++)
                    if (i / 24.0 > gone) DrawCircle(_map.At(WorldMapSketch.Along(j.From, j.To, i / 24.0)), 1.7f, new Color(trace, 0.8f));
                var p = _map.At(WorldMapSketch.Place(j, days));
                if (army)
                {
                    // A shield.
                    var shield = new[] { new Vector2(-6, -7), new Vector2(6, -7), new Vector2(6, 1), new Vector2(0, 8), new Vector2(-6, 1), new Vector2(-6, -7) }.Select(v => p + v).ToArray();
                    DrawColoredPolygon(shield, colour);
                    DrawPolyline(shield, trace, 2, antialiased: true);
                }
                else if (j.Kind == PartyKind.Guest)
                {
                    // A walker with a staff.
                    DrawLine(p + new Vector2(6, -8), p + new Vector2(6, 8), art.Ink, 1.6f);
                    var cloak = new[] { new Vector2(0, -4), new Vector2(5, 8), new Vector2(-5, 8), new Vector2(0, -4) }.Select(v => p + v).ToArray();
                    DrawColoredPolygon(cloak[..3], colour);
                    DrawPolyline(cloak, art.Ink, 1.2f, antialiased: true);
                    DrawCircle(p + new Vector2(0, -6), 3.2f, art.Ink);
                }
                else if (j.Kind == PartyKind.Caravan)
                {
                    // A covered wagon.
                    DrawRect(new Rect2(p - new Vector2(8, 1), new Vector2(16, 4)), colour);
                    DrawColoredPolygon([p + new Vector2(-7, -1), p + new Vector2(-6, -7), p + new Vector2(0, -9), p + new Vector2(6, -7), p + new Vector2(7, -1)], art.Theme.GetColor("font_color", "Button"));
                    DrawPolyline([p + new Vector2(-7, -1), p + new Vector2(-6, -7), p + new Vector2(0, -9), p + new Vector2(6, -7), p + new Vector2(7, -1)], art.Ink, 1.2f);
                    foreach (var x in new[] { -5f, 5f }) DrawCircle(p + new Vector2(x, 5), 3, art.Ink);
                }
                else
                {
                    // A sealed letter.
                    var letter = new Rect2(p - new Vector2(7, 5), new Vector2(14, 10));
                    DrawRect(letter, art.Theme.GetColor("font_color", "Button"));
                    DrawRect(letter, colour.Darkened(0.2f), filled: false, width: 2);
                    DrawPolyline([p + new Vector2(-7, -5), p + new Vector2(0, 1), p + new Vector2(7, -5)], art.Ink, 1.2f);
                }
                Caption(p, $"{WorldMapSketch.DaysLeft(j, days)} дн.", trace);
            }
            foreach (var e in w.Diplomacy.Embassies.Where(e => e.Phase is EmbassyPhase.Going or EmbassyPhase.Returning))
                foreach (var a in e.Allies)
                {
                    // An ally's warriors go by their own road.
                    if (WorldMapSketch.Place(w, e, a, days) is not { } at || a.Men <= a.Lost) continue;
                    var p = _map.At(at);
                    var shield = new[] { new Vector2(-6, -7), new Vector2(6, -7), new Vector2(6, 1), new Vector2(0, 8), new Vector2(-6, 1), new Vector2(-6, -7) }.Select(v => p + v).ToArray();
                    DrawColoredPolygon(shield, _map.FactionColour(a.Faction));
                    DrawPolyline(shield, art.Good, 2, antialiased: true);
                }
            foreach (var e in w.Diplomacy.Embassies)
            {
                // The settlement's own people: a pennant.
                var p = _map.At(WorldMapSketch.Place(w, e, days));
                var held = e.Phase == EmbassyPhase.Held;
                if (held) p += new Vector2(12, -8); // beside the town that holds them
                DrawLine(p + new Vector2(0, 8), p + new Vector2(0, -12), art.Ink, 2);
                DrawColoredPolygon([p + new Vector2(0, -12), p + new Vector2(14, -8), p + new Vector2(0, -3)], held ? art.Bad : art.Good);
                DrawPolyline([p + new Vector2(0, -12), p + new Vector2(14, -8), p + new Vector2(0, -3)], art.Ink, 1.2f);
                if (e.Campaign)
                {
                    // Soldiers: crossed swords beside the pennant.
                    DrawLine(p + new Vector2(-14, 9), p + new Vector2(-2, -1), art.Bad, 2, antialiased: true);
                    DrawLine(p + new Vector2(-2, 9), p + new Vector2(-14, -1), art.Bad, 2, antialiased: true);
                }
                if (e.Phase is EmbassyPhase.Going or EmbassyPhase.Returning || e is { Campaign: true, Phase: EmbassyPhase.Staying }) Caption(p, $"{Math.Max(1, (int)Math.Ceiling(e.End - days - 1e-9))} дн.", art.Ink);
            }

            void Caption(Vector2 p, string text, Color ink)
            {
                var foot = p + new Vector2(10, 4);
                if (foot.X + 34 > Size.X) foot.X = p.X - 44;
                var size = font.GetStringSize(text, fontSize: 12);
                DrawRect(new Rect2(foot - new Vector2(2, font.GetAscent(12)), size + new Vector2(4, 0)), new Color(UiArt.ToColor(art.Look.Colours.Paper).Lightened(0.25f), 0.9f));
                DrawString(font, foot, text, fontSize: 12, modulate: ink);
            }
        }
    }
}
