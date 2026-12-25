using Settlement.Simulation.Buildings;
using ConditionStages = Settlement.Simulation.World.ConditionStages;
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Iso;

namespace Settlement.Game.View;

public enum GhostState { None, Valid, Invalid }

/// <summary>
/// A building in the isometric world: its architecture (graphics redesign, stage R4) — parts with
/// walls, roofs, chimneys, doors, windows and sails from <see cref="BuildingAssembly"/>, painted by
/// game/shaders/building.gdshader with the materials of data/visuals/buildings.json — stands in
/// the y-sorted object layer; what lies on the ground (footprint, field, construction site,
/// entrance) is a <see cref="BuildingGroundView"/> in the ground layer. Also used as the
/// placement ghost.
/// </summary>
public partial class BuildingView : Node2D
{
    private static readonly Color ValidTint = new(0.35f, 0.9f, 0.35f);
    private static readonly Color InvalidTint = new(0.95f, 0.25f, 0.2f);
    internal static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);
    /// <summary>Light is packed in UV.y in steps of 1/LightSteps (see building.gdshader).</summary>
    private const float LightSteps = 50f;
    private const float PatternStride = 1000f;
    /// <summary>Added to the pattern of roof faces (snow settles on them; see building.gdshader).</summary>
    private const float RoofCode = 20f;
    /// <summary>Added for surfaces inside an opened building (their own light, no weather).</summary>
    private const float IndoorCode = 40f;
    /// <summary>Added for the roof being taken off: translucent, but lit like the world (unlike the ghost).</summary>
    private const float FadingCode = 80f;
    /// <summary>Added to the pattern of embers while their fire burns.</summary>
    private const float BurningCode = 2f;

    private static float _snow;
    private static Color _snowColour = new(0.93f, 0.95f, 0.98f), _snowShade = new(0.72f, 0.78f, 0.86f);

    /// <summary>Snow on the roofs (stage R7), shared by every building material; set only on a change.</summary>
    public static void SetSnow(double cover, Color colour, Color shade)
    {
        var s = (float)Math.Round(cover, 3);
        if (s == _snow && colour == _snowColour && shade == _snowShade) return;
        _snow = s;
        _snowColour = colour;
        _snowShade = shade;
        foreach (var m in Materials.Values) ApplySnow(m);
    }

    public static double Snow => _snow;

    private static void ApplySnow(ShaderMaterial m)
    {
        m.SetShaderParameter("snow", _snow);
        m.SetShaderParameter("snow_colour", _snowColour);
        m.SetShaderParameter("snow_shade", _snowShade);
    }

    // One material per condition and wear and soot stage (plus burning), shared by all buildings:
    // the stages are few (stage R9e), so the materials stay few.
    private static readonly Dictionary<(ConditionStages, bool), ShaderMaterial> Materials = new();
    private static Shader? _shader;

    private BuildingDef _def = null!;
    private BuildingLook _look = null!;
    private VisualCatalog _visuals = null!;
    private BuildingGroundView _ground = null!;
    private OrientedRect _footprint;
    private List<DrawFace> _faces = [];
    private Vector2[][] _points = [];
    private Color[][] _colours = [];
    private Vector2[][] _uvs = [];
    // An opened building (stage R11b): what is drawn after the room's contents, in a child of its own.
    private List<DrawFace> _front = [];
    private (Vector2[][] Points, Color[][] Colours, Vector2[][] Uvs) _frontDrawn = ([], [], []);
    private FrontLayer _frontLayer = null!;
    // The room's contents are drawn in runs of faces with the people between them (stage R11d): the
    // first run by this node, the others by layers of their own, each after the person before it.
    private Node2D _room = null!;
    private int _firstRun;
    private readonly List<RoomLayer> _layers = [];
    private readonly Dictionary<long, RoomPersonView> _people = [];
    private List<(int From, int To, long? Person)> _runs = [];
    private RoomTraffic? _traffic;
    private bool _settled;
    private IReadOnlyList<RoomGuest> _guests = [];
    private RoomStocks _stocks = RoomStocks.Empty;
    private bool _burning;
    private float _open;
    private int _residents, _workers;
    private (OrientedRect, ArchitectureVariant, RoomUse, ulong)? _furnishedFor;
    private Vec2[] _hull = [];
    private ulong _pick;
    private ulong _id;
    private double _sailAngle;
    private bool _selected;
    private GhostState _ghost;
    private float? _siteProgress;
    private string _warning = "";
    private Marks? _marks;
    private Marks? _flames;
    private bool _lit;
    private int _level = 1;
    private float? _upgradeProgress;
    private float? _repairProgress;
    private bool _scaffold;
    private ScaffoldView? _scaffoldView;
    private string _note = "";
    private float _fire;
    private float _hp = 1f;
    private string _badge = "";
    private bool _dimmed;
    private ConditionStages _stages;
    private ConditionStages? _stagesOverride;
    private ArchitectureVariant? _variantOverride;

    /// <param name="groundLayer">Ground layer node (with the isometric transform) that gets the footprint drawing.</param>
    public static BuildingView Create(BuildingDef def, VisualCatalog visuals, Node2D groundLayer)
    {
        var view = new BuildingView { _visuals = visuals };
        view._room = new Node2D { Name = "Room", UseParentMaterial = true };
        view.AddChild(view._room);
        view._frontLayer = new FrontLayer(view);
        view.AddChild(view._frontLayer);
        view._scaffoldView = new ScaffoldView { Visible = false };
        view.AddChild(view._scaffoldView);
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

    /// <summary>Surfaces of the body currently drawn (walls, posts, gables, roofs; not doors, windows or sails).</summary>
    public int VisibleFaceCount => _faces.Count(f => f.Kind is FaceKind.Wall or FaceKind.Post or FaceKind.Gable or FaceKind.Roof);

    /// <summary>Faces of one kind currently drawn (doors, windows, sails…).</summary>
    public int FaceCount(FaceKind kind) => _faces.Count(f => f.Kind == kind) + _front.Count(f => f.Kind == kind);

    /// <summary>Whether this building can be opened to show its room now (finished, standing, with a room in interiors.json).</summary>
    public bool CanOpen => _ghost == GhostState.None && _siteProgress is null && !_dimmed && Condition != BuildingCondition.Ruin
        && _visuals.Interiors.Room(_def.Id) is not null && BuildingCutaway.MainBody(Variant) is not null;

    /// <summary>How far the building is opened, 0..1 (stage R11b; looks only, driven by the world view).</summary>
    public float Open
    {
        get => _open;
        set
        {
            if (!CanOpen) value = 0;
            if (_open == value) return;
            _open = value;
            if (value <= 0) _settled = false;
            Rebuild();
        }
    }

    /// <summary>Canvas rectangle of what is seen of the opened room (floor and far walls).</summary>
    public Rect2 RoomRect { get; private set; }

    /// <summary>Architecture shown (picked from the look by the building's id and level, unless overridden).</summary>
    public ArchitectureVariant Variant => _variantOverride ?? _look.VariantFor(_level, _pick);

    /// <summary>Forces an architecture (showcase); null = picked by id and level.</summary>
    public ArchitectureVariant? VariantOverride
    {
        get => _variantOverride;
        set { _variantOverride = value; Rebuild(); }
    }

    /// <summary>Condition drawn: the simulation's (stage R9), unless overridden (showcase only).</summary>
    public BuildingCondition Condition => Stages.Condition;

    /// <summary>Condition with its wear and soot stages drawn (stage R9e).</summary>
    public ConditionStages Stages => _stagesOverride ?? _stages;

    /// <summary>The building's condition and stages as the simulation decides them (set every frame by the world view).</summary>
    public ConditionStages SimStages
    {
        get => _stages;
        set
        {
            if (_stages == value) return;
            var reshape = _stages.Condition != value.Condition;
            _stages = value;
            if (_stagesOverride is not null) return;
            if (reshape) Rebuild();
            else Material = MaterialFor(value, _ghost == GhostState.None && _fire > 0, _visuals.Interiors.Cutaway.Night);
        }
    }

    /// <summary>Forces a condition: only the showcase and the bench do (the automated test checks that the game never does).</summary>
    public BuildingCondition? ConditionOverride
    {
        get => _stagesOverride?.Condition;
        set => StagesOverride = value is { } c ? ConditionLook.Typical(c) : null;
    }

    /// <summary>Forces a condition with its stages (showcase and bench only).</summary>
    public ConditionStages? StagesOverride
    {
        get => _stagesOverride;
        set { if (_stagesOverride == value) return; _stagesOverride = value; Rebuild(); }
    }

    /// <summary>Drawing-order key: larger is nearer the viewer.</summary>
    public double Depth => IsoProjection.Depth(_footprint.Center);

    /// <summary>Whether the architecture has windmill sails (they turn with <see cref="SailAngle"/>).</summary>
    public bool HasSails => Variant.Parts.Any(p => p.Kind == PartKind.Sails);

    public bool Selected
    {
        get => _selected;
        set { _selected = value; _ground.Selected = value; QueueRedraw(); }
    }

    public GhostState Ghost
    {
        get => _ghost;
        set { if (_ghost == value) return; _ghost = value; _ground.Ghost = value; Rebuild(); }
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

    /// <summary>The season on a field (stage R7): snow cover and how far the year has dried an empty field to stubble.</summary>
    public void SetFieldSeason(float snow, float stubble, Color snowColour, Color stubbleColour) =>
        _ground.SetSeason(snow, stubble, snowColour, stubbleColour);

    public float FieldSnow => _ground.Snow;

    /// <summary>The building's id and the map seed: they pick its architectural variant.</summary>
    public void SetIdentity(ulong id, ulong seed)
    {
        _id = id;
        _pick = DecorPlanner.VariantPick(id, seed);
        Rebuild();
    }

    public int Level
    {
        get => _level;
        set { if (_level == value) return; _level = value; Rebuild(); }
    }

    /// <summary>Windmill sails rotation, radians (driven by game time: still on pause).</summary>
    public double SailAngle
    {
        get => _sailAngle;
        set
        {
            if (Math.Abs(_sailAngle - value) < 0.01) return;
            _sailAngle = value;
            if (HasSails && _siteProgress is null) Rebuild();
        }
    }

    /// <summary>Upgrade construction progress 0..1, null when no upgrade is being built.</summary>
    public float? UpgradeProgress
    {
        get => _upgradeProgress;
        set { if (_upgradeProgress == value) return; _upgradeProgress = value; QueueRedraw(); }
    }

    /// <summary>Repair progress 0..1 (stage R9e), null when no repair is open; a bar is drawn while builders work.</summary>
    public float? RepairProgress
    {
        get => _repairProgress;
        set { if (_repairProgress == value) return; _repairProgress = value; QueueRedraw(); }
    }

    /// <summary>Scaffolding up (stage R9e): builders have started a repair or an upgrade.</summary>
    public bool Scaffold
    {
        get => _scaffold;
        set { if (_scaffold == value) return; _scaffold = value; UpdateScaffold(); }
    }

    /// <summary>Scaffolding pieces drawn (0 when none is up).</summary>
    public int ScaffoldPieces => _scaffoldView is { Visible: true } s ? s.PieceCount : 0;

    private void UpdateScaffold()
    {
        if (_scaffoldView is null) return;
        var up = _scaffold && _ghost == GhostState.None && _siteProgress is null && Condition != BuildingCondition.Ruin;
        _scaffoldView.Modulate = new Color(1, 1, 1, 1 - 0.8f * _open);
        _scaffoldView.Set(up ? Scaffolding.Build(_footprint, Variant, Units.Iso) : [], Position);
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
        set
        {
            if (Mathf.IsEqualApprox(_fire, value, 0.01f)) return;
            var flip = _fire > 0 != value > 0;
            _fire = value;
            if (flip) Material = MaterialFor(_ghost == GhostState.None ? Stages : default, _ghost == GhostState.None && value > 0, _visuals.Interiors.Cutaway.Night);
            QueueRedraw();
        }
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
        _ground.SetDef(def);
        Rebuild();
    }

    public void Place(Vec2 position, double rotation)
    {
        _footprint = new OrientedRect(position, _def.Width, _def.Depth, rotation);
        Position = Units.ToScreen(position);
        _ground.Position = Units.ToFlat(position);
        _ground.Rotation = (float)rotation;
        if (_def.Alarm is not null && _bell is null && Variant.Parts.FirstOrDefault(p => p.Kind == PartKind.Canopy) is { } roof)
        {
            // Just under the open roof.
            _bell = new BellView { Name = "Bell", Position = Units.ScreenOffset(default, roof.Base + roof.WallHeight * 0.62) };
            AddChild(_bell);
        }
        Rebuild();
    }

    private BellView? _bell;
    /// <summary>The bell of a finished belfry, null for other buildings.</summary>
    public BellView? Bell
    {
        get
        {
            if (_bell is not null) _bell.Visible = _siteProgress is null;
            return _siteProgress is null ? _bell : null;
        }
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_ground)) _ground.QueueFree();
    }

    /// <summary>Shader materials made so far (one per condition, stage pair and burning).</summary>
    public static int MaterialCount => Materials.Count;

    private static ShaderMaterial MaterialFor(ConditionStages stages, bool burning, double night)
    {
        if (Materials.TryGetValue((stages, burning), out var m)) return m;
        _shader ??= GD.Load<Shader>("res://shaders/building.gdshader");
        var look = ConditionLook.Of(stages, burning);
        m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("wear", (float)look.Wear);
        m.SetShaderParameter("damage", (float)look.Damage);
        m.SetShaderParameter("soot", (float)look.Soot);
        m.SetShaderParameter("room_night", (float)night);
        ApplySnow(m);
        Materials[(stages, burning)] = m;
        return m;
    }

    /// <summary>Light index added to the windows of a lit building (building.gdshader decodes it).</summary>
    private const float LitWindow = 100;
    /// <summary>The same for the inside of an opened room nobody lit.</summary>
    private const float DimRoom = 200;

    /// <summary>
    /// Windows lit (stage R8): someone is inside or the hearth burns, from the simulation. Only the
    /// windows' coordinates change; the building is not rebuilt.
    /// </summary>
    public bool Lit
    {
        get => _lit;
        set
        {
            if (_lit == value) return;
            _lit = value;
            if (_open > 0) { Rebuild(); return; }
            for (var i = 0; i < _faces.Count && i < _uvs.Length; i++)
            {
                if (_faces[i].Kind != FaceKind.Window) continue;
                var shift = (value ? LitWindow : -LitWindow) * PatternStride;
                for (var k = 0; k < _uvs[i].Length; k++) _uvs[i][k].Y += shift;
            }
            QueueRedraw();
        }
    }

    /// <summary>Ground point in front of the door (or the front of the building), where its light falls.</summary>
    public Vec2 Doorstep
    {
        get
        {
            var door = _faces?.FirstOrDefault(f => f.Kind == FaceKind.Door);
            if (door is not null)
            {
                var c = new Vec2(door.Points.Average(p => p.X), door.Points.Average(p => p.Y));
                return c + new Vec2(door.Normal.X, door.Normal.Y).Normalized() * 1.2;
            }
            return _footprint.ToWorld(new Vec2(0, _footprint.Depth / 2 + 1));
        }
    }

    /// <summary>Tops of the chimneys (world space; none for a ruin), where the hearth's smoke rises.</summary>
    public IReadOnlyList<Settlement.Presentation.Iso.Vec3> ChimneyTops =>
        _look is null || _open > 0.5f ? [] : BuildingAssembly.ChimneyTops(_footprint, Variant, Condition);

    /// <summary>The building's footprint (world space).</summary>
    public OrientedRect Footprint => _footprint;

    /// <summary>How often this building was built anew (for the bench).</summary>
    public int Rebuilds { get; private set; }

    private void Rebuild()
    {
        if (_look is null) return;
        Rebuilds++;
        var ghost = _ghost != GhostState.None;
        var built = !ghost && _siteProgress is { } p ? p : 1.0;
        var stages = ghost ? default : Stages;
        if (_open > 0 && !CanOpen) _open = 0;
        if (_open > 0)
        {
            // Eased at both ends.
            var cut = BuildingCutaway.Build(_footprint, Variant, _visuals.Style, Units.Iso, _visuals.Interiors, _visuals.Interiors.Room(_def.Id)!,
                Mathf.SmoothStep(0f, 1f, _open), _sailAngle, Furnish(), new RoomLife(_traffic!.Goods(), [.. Actors().Select(a => a.Figure)], _burning));
            _walkers = [.. Actors().Where(a => a.Walking)];
            _pieces = [.. cut.Room.Where(p => p.Person is null || _walkers.All(w => w.Figure.Guest.Id != p.Person))];
            _orderKey = OrderKey();
            _faces = cut.Back;
            _front = cut.Front;
            var runs = new List<(int From, int To, long? Person)> { (0, 0, null) };
            foreach (var piece in cut.Room)
            {
                if (piece.Person is { } person) runs.Add((_faces.Count, _faces.Count, person));
                _faces.AddRange(piece.Faces);
                runs[^1] = runs[^1] with { To = _faces.Count };
            }
            runs[0] = runs[0] with { To = runs.Count > 1 ? runs[1].From : _faces.Count };
            SetRuns(runs);
        }
        else
        {
            _faces = BuildingAssembly.Build(_footprint, Variant, _visuals.Style, Units.Iso, built, stages.Condition, _sailAngle, _id);
            _front = [];
            SetRuns([(0, _faces.Count, null)]);
        }
        Material = MaterialFor(stages, !ghost && _fire > 0, _visuals.Interiors.Cutaway.Night);

        (_points, _colours, _uvs) = Pack(_faces);
        _frontDrawn = Pack(_front);
        _frontLayer.QueueRedraw();
        foreach (var l in _layers) l.QueueRedraw();
        UpdateScaffold();
        var solid = _faces.Concat(_front.Where(f => !f.Fading)).SelectMany(f => f.Points).Select(Units.Iso.Project).ToList();
        _hull = solid.Count > 0 ? ScreenGeometry.ConvexHull(solid) : _footprint.Corners().Select(c => Units.Iso.Project(c)).ToArray();
        if (_open > 0)
        {
            var room = _faces.Where(f => f.Indoors).SelectMany(f => f.Points).Select(p => Units.ToScreen(p.Ground, p.Z)).ToList();
            var min = new Vector2(room.Min(p => p.X), room.Min(p => p.Y));
            RoomRect = new Rect2(min, new Vector2(room.Max(p => p.X), room.Max(p => p.Y)) - min);
        }
        QueueRedraw();
    }

    /// <summary>Furniture of the room, planned again only when something it depends on has changed.</summary>
    private IReadOnlyList<PlacedFurniture> Furnish()
    {
        var key = (_footprint, Variant, UseOverride ?? new RoomUse(_level, _residents, _workers), _pick);
        if (_furnishedFor == key) return Furniture;
        _furnishedFor = key;
        Furniture = RoomPlanner.Plan(_footprint, Variant, _visuals.Interiors.Room(_def.Id)!, _visuals.Interiors.Cutaway, Units.Iso, key.Item3, _pick);
        var room = Inside;
        // Everyone is at their place in the room furnished anew.
        _traffic = new RoomTraffic(room, Furniture, RoomPlanner.Stacks(_footprint, Variant, room), _visuals.Interiors.Cutaway.Walk, _id, r => _visuals.Interiors.Goods(r) is not null);
        _traffic.SetGuests(_guests, walk: false);
        _traffic.SetGoods(RoomStock.Fill(Furniture, _stocks, _visuals.Interiors));
        return Furniture;
    }

    private OrientedRect Inside => BuildingCutaway.RoomOf(_footprint, BuildingCutaway.MainBody(Variant)!, _visuals.Interiors.Cutaway);

    /// <summary>Goods shown on the shelves of the opened room (stage R11d).</summary>
    public IReadOnlyList<StoredGoods> Goods => _traffic?.Goods() ?? [];
    /// <summary>People in the opened room with their places.</summary>
    public IReadOnlyList<RoomFigure> Figures => _traffic?.Figures ?? [];
    /// <summary>Figures of the people on their feet or seated, and the sleepers, by settler id.</summary>
    public IReadOnlyDictionary<long, RoomPersonView> People => _people;
    /// <summary>The fire burns in the opened room.</summary>
    public bool Burning => _burning;
    /// <summary>Canvas point of the first fire of the room, null when none burns.</summary>
    public Vector2? FirePoint { get; private set; }

    /// <summary>
    /// What is in the opened room now, from the simulation (stage R11d): who is in, the stocks and
    /// the fire. Rebuilt only when what is shown changes.
    /// </summary>
    /// <param name="cold">It is winter outside: newcomers go to the fire first, if one burns.</param>
    /// <param name="alive">Whether somebody no longer in is still about, so walks out by the door.</param>
    public void SetRoom(IReadOnlyList<RoomGuest> guests, RoomStocks stocks, bool burning, bool cold, Func<long, bool> alive)
    {
        if (_open <= 0) return;
        Furnish();
        var change = burning != _burning;
        _burning = burning;
        if (!guests.SequenceEqual(_guests) || !_settled)
        {
            _guests = guests;
            // Whoever was in before the room was opened is at their place; those who come later walk in.
            change |= _traffic!.SetGuests(guests, walk: _settled && _open >= 1, cold && burning, alive);
            _settled = true;
        }
        if (!ReferenceEquals(stocks, _stocks))
        {
            _stocks = stocks;
            change |= _traffic!.SetGoods(RoomStock.Fill(Furniture, stocks, _visuals.Interiors));
        }
        if (change) Rebuild();
    }

    /// <summary>Somebody on a stroll to a shelf or a tool and back (stage R11e), null when nobody is.</summary>
    public RoomWalk? Walk => _traffic?.Walks.FirstOrDefault(w => !w.OneWay);
    /// <summary>People walking to their places from the door or from where they were (stage R12f).</summary>
    public IEnumerable<RoomWalk> Arrivals => _traffic?.Walks.Where(w => w.OneWay) ?? [];
    /// <summary>People walking out by the door; outdoors they are seen when they are through it.</summary>
    public IReadOnlyCollection<long> Leaving => _open >= 1 && _traffic is not null ? _traffic.Leaving : [];
    private ulong _orderKey;
    private List<RoomPiece> _pieces = [];
    private List<RoomActor> _walkers = [];

    /// <summary>The people as they are now: some are on their way.</summary>
    private IReadOnlyList<RoomActor> Actors() => _traffic?.Actors() ?? [];

    private ulong OrderKey() => RoomContents.OrderKey(Inside, _pieces, [.. _walkers.Select(w => w.Figure.Place.Block)]);

    /// <summary>
    /// Lets the people in the opened room walk about (stages R11e, R12f). The room is put in drawing
    /// order again only when a walker passes something.
    /// </summary>
    /// <param name="time">Game seconds: nobody moves on pause.</param>
    public void MoveAbout(double time)
    {
        if (_open < 1 || _traffic is null) return;
        if (_traffic.Advance(time)) Rebuild();
        if (!_traffic.Walks.Any() && _traffic.Leaving.Count == 0) return;
        _walkers = [.. Actors().Where(a => a.Walking)];
        if (OrderKey() != _orderKey) Rebuild();
        var room = Inside;
        foreach (var w in _walkers)
        {
            if (!_people.TryGetValue(w.Figure.Guest.Id, out var person)) continue;
            var place = w.Figure.Place;
            person.Position = Units.ToScreen(room.ToWorld(new Vec2(place.X, place.Y)), BuildingCutaway.MainBody(Variant)!.Base) - Position;
            person.Place = place;
            person.Facing = room.ToWorld(place.Facing) - room.Center;
            (person.Walked, person.Load) = (w.Walked, w.Load);
        }
    }

    /// <summary>Lays out the layers and the people between them; nodes are moved only when the order has changed.</summary>
    private void SetRuns(List<(int From, int To, long? Person)> runs)
    {
        _firstRun = runs[0].To;
        IReadOnlyList<RoomFigure> figures = _open > 0 ? [.. Actors().Select(a => a.Figure)] : [];
        FirePoint = null;
        if (_open > 0)
        {
            var room = Inside;
            var floor = BuildingCutaway.MainBody(Variant)!.Base;
            foreach (var f in figures)
            {
                if (!_people.TryGetValue(f.Guest.Id, out var p)) _people[f.Guest.Id] = p = new RoomPersonView();
                var place = f.Place;
                p.Position = Units.ToScreen(room.ToWorld(new Vec2(place.X, place.Y)), floor) - Position;
                p.Place = place;
                p.Facing = room.ToWorld(place.Facing) - room.Center;
                (p.Walked, p.Load) = (null, null);
                p.Size = _visuals.Interiors.Cutaway.People;
                if (place.Use == RoomUseKind.Sleep)
                {
                    var foot = room.ToWorld(new Vec2(place.X, place.Y) + place.Facing * (1.4 * f.Guest.Height / 1.74));
                    p.Lying = (Units.ToScreen(room.ToWorld(new Vec2(place.X, place.Y)), floor + place.Z + 0.1) - Position - p.Position,
                        Units.ToScreen(foot, floor + place.Z + 0.1) - Position - p.Position);
                }
                else p.Lying = null;
            }
            if (_burning && Furniture.FirstOrDefault(p => p.Item.Flame is not null) is { Item.Flame: { } flame } hearth)
                FirePoint = Units.ToScreen(room.ToWorld(hearth.ToRoom(flame.X, flame.Y)), floor + flame.Z + flame.Height / 2);
        }
        foreach (var gone in _people.Keys.Where(id => figures.All(f => f.Guest.Id != id)).ToList())
        {
            _people[gone].QueueFree();
            _people.Remove(gone);
        }
        var same = runs.Count == _runs.Count && _runs.Select(r => r.Person).SequenceEqual(runs.Select(r => r.Person))
            && _people.Values.All(p => p.GetParent() == _room);
        _runs = runs;
        while (_layers.Count > runs.Count - 1)
        {
            _layers[^1].QueueFree();
            _room.RemoveChild(_layers[^1]);
            _layers.RemoveAt(_layers.Count - 1);
        }
        while (_layers.Count < runs.Count - 1) _layers.Add(new RoomLayer(this));
        for (var i = 1; i < runs.Count; i++) (_layers[i - 1].From, _layers[i - 1].To) = (runs[i].From, runs[i].To);
        if (same) return;
        foreach (var child in _room.GetChildren()) _room.RemoveChild(child);
        for (var i = 1; i < runs.Count; i++)
        {
            _room.AddChild(_people[runs[i].Person!.Value]);
            _room.AddChild(_layers[i - 1]);
        }
        // Sleepers are part of the beds' faces; their nodes only mark them and take clicks.
        foreach (var p in _people.Values.Where(p => p.GetParent() is null)) _room.AddChild(p);
    }

    /// <summary>A run of the room's faces between two people.</summary>
    private partial class RoomLayer : Node2D
    {
        private readonly BuildingView? _owner;
        public int From, To;
        public RoomLayer() { }
        public RoomLayer(BuildingView owner)
        {
            _owner = owner;
            UseParentMaterial = true;
        }
        public override void _Draw() => _owner?.DrawFaces(this, _owner._faces, (_owner._points, _owner._colours, _owner._uvs), From, To);
    }

    /// <summary>Forces whom the room is furnished for (showcase only).</summary>
    public RoomUse? UseOverride { get; set; }

    /// <summary>What stands in the room (as of the last time the building was open).</summary>
    public IReadOnlyList<PlacedFurniture> Furniture { get; private set; } = [];

    /// <summary>Who the room is for: people living here and places to work (stage R11c; from the simulation).</summary>
    public void SetPeople(int residents, int workers)
    {
        if (_residents == residents && _workers == workers) return;
        (_residents, _workers) = (residents, workers);
        if (_open > 0) Rebuild();
    }

    /// <summary>Polygons in this node's space; materials packed for the shader (pattern in U, light in V).</summary>
    private (Vector2[][], Color[][], Vector2[][]) Pack(List<DrawFace> faces)
    {
        var ghost = _ghost != GhostState.None;
        var shift = (float)(_id % 97) * 0.37f; // each building starts its patterns elsewhere
        var tint = _ghost == GhostState.Valid ? ValidTint : InvalidTint;
        var points = new Vector2[faces.Count][];
        var colours = new Color[faces.Count][];
        var uvs = new Vector2[faces.Count][];
        for (var i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            var mat = _visuals.Style.Material(f.Material);
            var colour = Units.ToColor(f.Tint ?? mat.Color);
            var pattern = f.Tint is null ? mat.Pattern : MaterialPattern.Plain;
            if (ghost) colour = colour.Lerp(tint, 0.5f) with { A = 0.6f };
            if (f.Fading) colour.A = RoofAlpha;
            var light = Mathf.Round((float)f.Light * LightSteps) + (_lit && (f.Kind == FaceKind.Window || f.Indoors) ? LitWindow : f.Indoors ? DimRoom : 0);
            points[i] = f.Points.Select(Local).ToArray();
            colours[i] = Enumerable.Repeat(colour, f.Points.Length).ToArray();
            var code = (float)pattern + (pattern == MaterialPattern.Embers && _burning ? BurningCode : 0) + (f.Kind == FaceKind.Roof ? RoofCode : 0) + (f.Indoors ? IndoorCode : 0) + (f.Fading ? FadingCode : 0);
            var u0 = code * PatternStride + (f.Kind is FaceKind.Door or FaceKind.Window || pattern == MaterialPattern.Flame ? 0 : shift);
            uvs[i] = f.Uv.Select(uv => new Vector2(u0 + (float)uv.X, light * PatternStride + (float)uv.Y)).ToArray();
        }
        return (points, colours, uvs);
    }

    /// <summary>The roof is gone a little before the walls are down.</summary>
    private float RoofAlpha => Mathf.Clamp(1 - _open / 0.75f, 0, 1);

    /// <summary>Canvas position of a world point relative to this node.</summary>
    private Vector2 Local(Vec3 p) => Units.ToScreen(p.Ground, p.Z) - Position;

    private float HalfWidth => (float)(_hull.Length > 0 ? _hull.Max(v => v.X) - _hull.Min(v => v.X) : 0) / 2;
    private float TopY => _hull.Length > 0 ? (float)_hull.Min(v => v.Y) - Position.Y : 0;

    public override void _Draw()
    {
        DrawFaces(this, _faces, (_points, _colours, _uvs), 0, Math.Min(_firstRun, _faces.Count));
        if (_flames is null && _fire > 0)
        {
            _flames = new Marks(DrawFire) { Name = "Flames", VisibilityLayer = 1 };
            AddChild(_flames);
        }
        _flames?.QueueRedraw();
        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    private void DrawFaces(CanvasItem on, List<DrawFace> faces, (Vector2[][] Points, Color[][] Colours, Vector2[][] Uvs) drawn, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            var points = drawn.Points[i];
            on.DrawPolygon(points, drawn.Colours[i], drawn.Uvs[i]);
            if (faces[i].Kind == FaceKind.Furniture && faces[i].Material != _visuals.Interiors.Cutaway.FlameMaterial)
                on.DrawPolyline([.. points, points[0]], new Color(0.12f, 0.08f, 0.05f, 0.3f), 0.35f);
            // A faint dark edge keeps the shapes readable from afar.
            if (faces[i].Kind is FaceKind.Wall or FaceKind.Gable or FaceKind.Roof)
                on.DrawPolyline([.. points, points[0]],
                    new Color(0.12f, 0.08f, 0.05f, (_ghost == GhostState.None ? 0.28f : 0.18f) * (faces[i].Fading ? RoofAlpha : 1)), 1f);
        }
    }

    /// <summary>
    /// The near side of an opened building (sills, the roof while it fades), over what stands in
    /// the room. Shares the building's material.
    /// </summary>
    private partial class FrontLayer : Node2D
    {
        private readonly BuildingView? _owner;
        public FrontLayer() { }
        public FrontLayer(BuildingView owner)
        {
            _owner = owner;
            Name = "Front";
            UseParentMaterial = true;
        }
        public override void _Draw() => _owner?.DrawFaces(this, _owner._front, _owner._frontDrawn, 0, _owner._front.Count);
    }

    /// <summary>
    /// Selection, bars, hints, flames and warnings over the building: not darkened by the scene
    /// light (the flames give light of their own).
    /// </summary>
    private Color? _filterColour;
    private string _filterText = "";
    private bool _far;

    /// <summary>Colour and number of the map filter over the building; null = none (stage R12d).</summary>
    public void SetFilter(Color? colour, string text)
    {
        if (colour == _filterColour && text == _filterText) return;
        (_filterColour, _filterText) = (colour, text);
        _marks?.QueueRedraw();
    }
    public Color? FilterColour => _filterColour;

    /// <summary>Seen from afar: bars, numbers and the small captions go.</summary>
    public bool Far
    {
        get => _far;
        set { if (_far == value) return; _far = value; _marks?.QueueRedraw(); }
    }

    private void DrawMarks(Marks m)
    {
        if (_filterColour is { } tint && _hull.Length > 2)
            m.DrawColoredPolygon([.. _hull.Select(v => Units.ToGodot(v) - Position)], tint with { A = 0.6f });

        // An opened building needs no outline of its body: the room itself shows which one it is,
        // and its ground outline stays.
        if (_selected && _open <= 0 && _hull.Length > 2)
        {
            var outline = _hull.Select(v => Units.ToGodot(v) - Position).ToArray();
            m.DrawPolyline([.. outline, outline[0]], SelectionColour, 2.5f, true);
        }

        var font = ThemeDB.FallbackFont;
        var top = TopY;
        var halfWidth = HalfWidth;

        var barWidth = Mathf.Max(halfWidth * 1.2f, 16);
        var barY = top - 8;
        if (_far) return;
        if (_siteProgress is { } progress && _ghost == GhostState.None)
        {
            DrawBar(m, barY, barWidth, progress, new Color(0.95f, 0.8f, 0.3f));
            barY -= 6;
        }
        if (_upgradeProgress is { } up && _ghost == GhostState.None)
        {
            DrawBar(m, barY, barWidth, up, new Color(0.5f, 0.8f, 1f));
            barY -= 6;
        }
        if (_repairProgress is { } repair && _ghost == GhostState.None && (_scaffold || repair > 0))
        {
            DrawBar(m, barY, barWidth, repair, RepairColour);
            barY -= 6;
        }
        if (_ghost == GhostState.None && _hp < 0.999f && _siteProgress is null)
        {
            DrawBar(m, barY, barWidth, _hp, new Color(0.9f, 0.3f, 0.2f));
            barY -= 6;
        }

        if (_note.Length > 0)
        {
            // One line per hint, the last one just above the bars; combination names in green.
            var lines = _note.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var ns = font.GetStringSize(line, HorizontalAlignment.Left, -1, 14).X;
                var at = new Vector2(-ns / 2, barY - 4 - (lines.Length - 1 - i) * 16);
                var colour = line.StartsWith("+ ") ? new Color(0.55f, 1f, 0.55f) : Colors.White;
                m.DrawString(font, at + new Vector2(1, 1), line, HorizontalAlignment.Left, -1, 14, Colors.Black with { A = 0.7f });
                m.DrawString(font, at, line, HorizontalAlignment.Left, -1, 14, colour);
            }
        }

        if (_filterText.Length > 0)
        {
            var fw = font.GetStringSize(_filterText, HorizontalAlignment.Left, -1, 13).X;
            var at = new Vector2(-fw / 2, top / 2 + 5);
            m.DrawStringOutline(font, at, _filterText, HorizontalAlignment.Left, -1, 13, 4, Colors.Black);
            m.DrawString(font, at, _filterText, HorizontalAlignment.Left, -1, 13, Colors.White);
        }

        if (_badge.Length > 0 && _ghost == GhostState.None)
            m.DrawString(font, new Vector2(halfWidth + 2, top + 10), _badge, HorizontalAlignment.Left, -1, 11, new Color(0.8f, 0.9f, 1f));

        if (_warning.Length > 0 && _ghost == GhostState.None)
        {
            var ws = font.GetStringSize(_warning, HorizontalAlignment.Left, -1, 16).X;
            var pos = new Vector2(-ws / 2, barY - 6);
            m.DrawCircle(pos + new Vector2(ws / 2, -5), 10, new Color(0.15f, 0.05f, 0.0f, 0.8f));
            m.DrawString(font, pos, _warning, HorizontalAlignment.Left, -1, 16, new Color(1f, 0.45f, 0.2f));
        }
    }

    /// <summary>The flames give light themselves, but they are no mark: they burn with the interface hidden too.</summary>
    private void DrawFire(Marks m)
    {
        var top = TopY;
        var halfWidth = HalfWidth;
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
                m.DrawColoredPolygon([new Vector2(x - 5, baseY), new Vector2(x + 5, baseY), new Vector2(x, baseY - h)], new Color(0.95f, 0.45f, 0.1f, 0.9f));
                m.DrawColoredPolygon([new Vector2(x - 2, baseY), new Vector2(x + 2, baseY), new Vector2(x, baseY - h * 0.6f)], new Color(1f, 0.85f, 0.3f, 0.95f));
            }
        }
    }

    /// <summary>Colour of the repair bar (and of a ruin's clearing).</summary>
    public static readonly Color RepairColour = new(0.55f, 0.9f, 0.45f);

    private static void DrawBar(Marks m, float y, float width, float share, Color colour)
    {
        var bar = new Rect2(-width / 2, y, width, 4);
        m.DrawRect(bar, new Color(0, 0, 0, 0.6f));
        m.DrawRect(bar with { Size = new Vector2(width * Mathf.Clamp(share, 0, 1), 4) }, colour);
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
    private float _snow, _stubble;
    private Color _snowColour, _stubbleColour;
    private Marks? _marks;

    public float Snow => _snow;

    public void SetSeason(float snow, float stubble, Color snowColour, Color stubbleColour)
    {
        snow = Mathf.Snapped(snow, 0.02f);
        stubble = Mathf.Snapped(stubble, 0.05f);
        if (snow == _snow && stubble == _stubble) return;
        _snow = snow;
        _stubble = stubble;
        _snowColour = snowColour;
        _stubbleColour = stubbleColour;
        QueueRedraw();
    }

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
        // A placement ghost is a mark, not part of the world: the night does not darken it.
        set { _ghost = value; Material = value == GhostState.None ? null : Marks.Unlit; QueueRedraw(); }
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
            // Snow fills the furrows first; the ridges (and anything growing) show through until it is deep.
            var cover = Mathf.SmoothStep(0.05f, 0.6f, _snow);
            if (cover > 0) DrawRect(rect, _snowColour with { A = cover * 0.9f });
            var row = 0;
            for (var y = -d / 2 + 3; y < d / 2; y += 6f, row++)
            {
                DrawLine(new Vector2(-w / 2 + 1, y), new Vector2(w / 2 - 1, y), soil.Darkened(0.25f) with { A = 1 - cover * 0.75f }, 1f);
                if (_crop is { } crop)
                    DrawLine(new Vector2(-w / 2 + 2, y + 2), new Vector2(w / 2 - 2, y + 2), crop.Lerp(_snowColour, cover * 0.6f), 1f + 3f * _cropGrowth);
                else if (_stubble > 0)
                {
                    // Stubble after the harvest: short straw ticks along the rows (fixed pattern per row).
                    var straw = _stubbleColour with { A = _stubble * (1 - cover * 0.8f) };
                    for (var x = -w / 2 + 2 + (row * 7 % 5); x < w / 2 - 2; x += 4f)
                        DrawLine(new Vector2(x, y + 2), new Vector2(x + 0.6f, y + 0.4f), straw, 1f);
                }
            }
            DrawRect(rect, soil.Darkened(0.4f), filled: false, width: 1f);
        }
        else if (_def.Graves > 0 && _siteProgress is null)
        {
            // A cemetery: trodden grass with a path from the entrance; the graves are props.
            DrawRect(rect.Grow(2f), new Color(0.33f, 0.38f, 0.22f, 0.55f).Lerp(_snowColour, Mathf.SmoothStep(0.05f, 0.6f, _snow) * 0.8f));
            DrawRect(rect.Grow(2f), new Color(0.3f, 0.24f, 0.16f, 0.6f), filled: false, width: 1.5f);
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

        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>Entrance mark and selection outline: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        var w = Units.ToPixels(_def.Width);
        var d = Units.ToPixels(_def.Depth);
        var rect = new Rect2(-w / 2, -d / 2, w, d);
        // Entrance mark on the +Y side (matches the simulation's access point).
        if (_ghost != GhostState.None || _selected)
            m.DrawRect(new Rect2(-4, d / 2, 8, 5), new Color(0.2f, 0.12f, 0.05f));

        if (_selected) m.DrawRect(rect.Grow(3f), BuildingView.SelectionColour, filled: false, width: 2f);
    }
}
