using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Light;
using Settlement.Presentation.Seasons;
using Settlement.Presentation.Sound;
using Settlement.Presentation.Flora;
using Settlement.Presentation.People;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Trade;
using Settlement.Simulation.Population;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Mirrors simulation state on screen. Reacts to simulation events and reads state each frame;
/// never changes state.
/// </summary>
public partial class WorldView : Node2D
{
    private readonly Dictionary<BuildingId, BuildingView> _buildings = new();
    private readonly SortedSet<int> _roadIds = new();
    private readonly Dictionary<SettlerId, SettlerView> _settlers = new();
    private readonly Dictionary<int, CaravanView> _caravans = new();
    private readonly Dictionary<int, EnemyView> _enemies = new();
    private readonly List<int> _gone = [];
    private readonly Dictionary<string, Color> _resourceColours = new();
    private readonly List<IDisposable> _subscriptions = [];
    private TerrainView _terrain = null!;
    private FloraView _flora = null!;
    private WaterView _water = null!;
    private DioramaEdgeView _edge = null!;
    private Node2D _ground = null!;
    private Node2D _footprintLayer = null!;
    private Node2D _groundOverlay = null!;
    private ComboLinkView _comboLinks = null!;
    private Node2D _objects = null!;
    private PeopleXRay _xray = null!;
    private readonly List<SettlerView> _hiddenPeople = new();
    private VisualCatalog _visuals = null!;
    private Node2D _roadLayer = null!;
    private RoadNetworkView _roadNetwork = null!;
    private bool _roadsDirty;
    private long _roadNetworkVersion;
    private long _decorSignature = -1;
    private Node2D _buildingLayer = null!;
    private Node2D _settlerLayer = null!;
    private Node2D _caravanLayer = null!;
    private Node2D _enemyLayer = null!;
    private Atmosphere _atmosphere = null!;
    private LightPoolsView _lightPools = null!;
    private SmokeView _smoke = null!;
    private WeatherView _weather = null!;
    private double _sailAngle;
    private double _sailTime = -1;
    /// <summary>Buildings with someone inside this frame (their windows are lit).</summary>
    private readonly HashSet<BuildingId> _occupied = [];
    /// <summary>Torches carried this frame (ground point, settler id), for their pools of light.</summary>
    private readonly List<(Settlement.Core.Geometry.Vec2 At, ulong Id)> _torches = [];
    /// <summary>How dark it must be for torches to be lit (share of the night's glow).</summary>
    private const double TorchGlow = 0.5;
    private GameSimulation _sim = null!;
    private BuildingId? _selected;
    private SettlerId? _selectedSettler;
    private int? _selectedEnemy;
    private readonly Dictionary<int, PartyView> _parties = new();
    private readonly List<int> _goneParties = [];
    private int? _selectedParty;

    public int BuildingViewCount => _buildings.Count;

    /// <summary>Whether "!" marks are drawn over buildings with problems (the showcase hides them).</summary>
    public bool ShowWarnings { get; set; } = true;

    private FarMarksView _farMarks = null!;
    private readonly List<Vec2> _warningsAt = [];
    /// <summary>Gathered marks of the map seen from afar (stage R12d).</summary>
    public FarMarksView FarMarks => _farMarks;
    /// <summary>The camera is so far that bars and captions are hidden and marks gather.</summary>
    public bool Far { get; private set; }

    private GraphicsLevel _quality = GraphicsLook.Default.Levels[0];
    /// <summary>How rich the picture is (a setting, stage R12e).</summary>
    public GraphicsLevel Quality
    {
        get => _quality;
        set
        {
            if (_quality == value) return;
            _quality = value;
            if (_sim is null) return;
            _flora.SetQuality(value);
            if (!value.Silhouettes) _xray.Clear();
        }
    }

    /// <summary>What the colour of the buildings tells now (stage R12d).</summary>
    public MapFilter Filter { get; set; }
    /// <summary>Colour of a building under the filter; null when it says nothing about it.</summary>
    public Color? FilterColour(BuildingId id) =>
        MapFilters.Of(_sim.World, id, Filter) is { } value ? FilterColour(value) : null;
    private Color FilterColour(FilterValue value)
    {
        var c = _visuals.Interface.Colours;
        var (bad, middling, good) = (Units.ToColor(c.Bad), Units.ToColor(c.Accent), Units.ToColor(c.Good).Lightened(0.15f));
        var share = (float)value.Good;
        return share < 0.5f ? bad.Lerp(middling, share * 2) : middling.Lerp(good, share * 2 - 1);
    }


    /// <summary>The whole ground small, for the map in the corner.</summary>
    public Texture2D Overview() => _terrain.Overview(_sim.World.Defs, new Color(0.16f, 0.36f, 0.55f));

    /// <summary>Windmill sails turn rate, radians per game second.</summary>
    private const double SailSpeed = 0.9;
    public int RoadViewCount => _roadIds.Count;
    /// <summary>All roads drawn as one network.</summary>
    public RoadNetworkView Roads => _roadNetwork;
    public int SettlerViewCount => _settlers.Count;
    public int CaravanViewCount => _caravans.Count;
    public int EnemyViewCount => _enemies.Count;
    /// <summary>Faction banners on the map edge (faction id → view).</summary>
    /// <summary>Settler discs currently drawn (hidden and garrisoned settlers are not).</summary>
    public int VisibleSettlerCount { get; private set; }
    public TerrainView Terrain => _terrain;
    /// <summary>Trees, bushes, grass, rocks and reeds.</summary>
    public FloraView Flora => _flora;
    /// <summary>Animated ripples and river currents over the ground.</summary>
    public WaterView Water => _water;
    /// <summary>Cut-away sides of the map.</summary>
    public DioramaEdgeView Edge => _edge;
    /// <summary>Ground layer: children draw in flat pixels and are projected by <see cref="Units.GroundTransform"/>.</summary>
    public Node2D Ground => _ground;
    /// <summary>Ground drawings above footprints (placement ghosts, the build grid).</summary>
    public Node2D GroundOverlay => _groundOverlay;
    /// <summary>Y-sorted layer of everything that stands on the ground.</summary>
    public Node2D Objects => _objects;
    public PeopleXRay XRay => _xray;
    public VisualCatalog Visuals => _visuals;

    /// <summary>Number of terrain cells redrawn after harvesting (for the automated test).</summary>
    public int CellUpdates { get; private set; }

    public BuildingView? GetBuildingView(BuildingId id) => _buildings.GetValueOrDefault(id);
    public SettlerView? GetSettlerView(SettlerId id) => _settlers.GetValueOrDefault(id);

    /// <summary>People drawn as being inside a building, its garrison included, by id (stage R11a).</summary>
    public List<SettlerId> PeopleInside(BuildingId building)
    {
        var garrison = _sim.World.GetState(building)?.Garrison;
        return [.. _settlers.Where(kv => kv.Value.Door.Building == building || garrison?.Contains(kv.Key) == true)
            .Select(kv => kv.Key).OrderBy(id => id.Value)];
    }
    public EnemyView? GetEnemyView(int id) => _enemies.GetValueOrDefault(id);
    public PartyView? GetPartyView(int id) => _parties.GetValueOrDefault(id);
    public int PartyViewCount => _parties.Count;

    public override void _Ready()
    {
        // Ground layer: one isometric transform projects terrain, roads, footprints and ghosts exactly.
        _edge = new DioramaEdgeView { Name = "DioramaEdge" };
        AddChild(_edge);
        _ground = new Node2D { Name = "Ground", Transform = Units.GroundTransform };
        _terrain = new TerrainView { Name = "Terrain" };
        _roadLayer = new Node2D { Name = "Roads" };
        _footprintLayer = new Node2D { Name = "Footprints" };
        _groundOverlay = new Node2D { Name = "Overlay" };
        _roadNetwork = new RoadNetworkView { Name = "Network" };
        _roadLayer.AddChild(_roadNetwork);
        _ground.AddChild(_terrain);
        _water = new WaterView { Name = "Water" };
        _ground.AddChild(_water);
        _ground.AddChild(_roadLayer);
        _ground.AddChild(_footprintLayer);
        _lightPools = new LightPoolsView { Name = "LightPools" };
        _ground.AddChild(_lightPools);
        _ground.AddChild(_groundOverlay);
        _comboLinks = Marks.Unshaded(new ComboLinkView { Name = "ComboLinks", VisibilityLayer = Marks.Layer });
        _ground.AddChild(_comboLinks);
        AddChild(_ground);

        // Object layer: everything standing on the ground, drawn back to front by the screen Y of its
        // ground point (nested y-sorted layers are sorted together).
        _objects = new Node2D { Name = "Objects", YSortEnabled = true };
        _buildingLayer = new Node2D { Name = "Buildings", YSortEnabled = true };
        _settlerLayer = new Node2D { Name = "Settlers", YSortEnabled = true };
        _caravanLayer = new Node2D { Name = "Caravans", YSortEnabled = true };
        _enemyLayer = new Node2D { Name = "Enemies", YSortEnabled = true };
        foreach (var layer in new[] { _buildingLayer, _settlerLayer, _caravanLayer, _enemyLayer }) _objects.AddChild(layer);
        AddChild(_objects);
        _smoke = new SmokeView { Name = "Smoke" };
        AddChild(_smoke);

        // Ground flora and shadows lie between the ground and the objects; trees stand among the objects.
        _flora = new FloraView { Name = "FloraView" };
        AddChild(_flora);
        var floraGround = new Node2D { Name = "FloraGroundLayer" };
        AddChild(floraGround);
        MoveChild(floraGround, _ground.GetIndex() + 1);
        _flora.Attach(floraGround, _objects);
        _xray = new PeopleXRay { Name = "PeopleXRay", TextureFilter = TextureFilterEnum.LinearWithMipmaps };
        AddChild(_xray);
        _xray.Bind(_flora);
        _weather = new WeatherView { Name = "Weather" };
        AddChild(_weather);
        // Fog on the ground lies over plants and shadows there, behind everything that stands.
        AddChild(_weather.LowAir);
        MoveChild(_weather.LowAir, floraGround.GetIndex() + 1);
        _atmosphere = new Atmosphere { Name = "Atmosphere" };
        AddChild(_atmosphere);
        _farMarks = Marks.Unshaded(new FarMarksView { Name = "FarMarks", ZIndex = 4, VisibilityLayer = Marks.Layer });
        AddChild(_farMarks);
        _farMarks.PictureOf = kind => _sim?.World.Enemies.FirstOrDefault(e => e.DefId == kind) is { } e ? _enemies.GetValueOrDefault(e.Id) : null;
        _flora.ShadowsToggled += () => _terrain.SetPlantShadows(_flora.ShadowTexture, _flora.ShadowsEnabled);
    }

    public void Bind(GameSimulation sim, VisualCatalog visuals)
    {
        _visuals = visuals;
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
        foreach (var v in _buildings.Values) v.QueueFree();
        foreach (var v in _settlers.Values) v.QueueFree();
        foreach (var v in _caravans.Values) v.QueueFree();
        _caravans.Clear();
        foreach (var v in _enemies.Values) v.QueueFree();
        _enemies.Clear();
        _killed.Clear();
        foreach (var v in _fallen) v.QueueFree();
        _fallen.Clear();
        foreach (var v in _bodies.Values) v.QueueFree();
        _bodies.Clear();
        _selectedEnemy = null;
        foreach (var v in _parties.Values) v.QueueFree();
        _parties.Clear();
        _selectedParty = null;
        _buildings.Clear();
        _roadIds.Clear();
        _settlers.Clear();
        _selected = null;
        ShownOpen = null;
        _selectedSettler = null;
        CellUpdates = 0;

        _sim = sim;
        PeopleSprites.Ensure();
        BeastSprites.Ensure();
        _settlerLayer.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _enemyLayer.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _lastGameTime = -1;
        _crowdTick = -1;
        _crowdLayout = new CrowdLayout();
        _hiddenPeople.Clear();
        _xray.Clear();
        _resourceColours.Clear();
        foreach (var r in sim.World.Defs.Resources) _resourceColours[r.Id] = Units.ParseColour(r.Color);
        _terrain.Build(sim.World.Map, sim.World.Defs, visuals.Terrain, sim.World.Seed);
        _edge.Build(sim.World.Map, sim.World.Defs, visuals.Terrain, _terrain.Painter, sim.World.Seed);
        _atmosphere.SetBackground(Units.ToColor(visuals.Terrain.Diorama.Background));
        Atmosphere.SetSources(visuals.Light);
        _smoke.SetLook(visuals.Light.Smoke);
        _weather.Bind(visuals.Weather, sim.World);
        _sailTime = -1;
        _sailAngle = 0;
        _lightPools.SetGround(_terrain.Texture, sim.World.Map.WorldWidth, sim.World.Map.WorldHeight);
        foreach (var b in sim.World.Buildings) AddBuilding(b);
        foreach (var r in sim.World.Ruins) AddRuin(r);
        foreach (var r in sim.World.Roads) _roadIds.Add(r.Id.Value);
        _roadNetwork.Rebuild(sim.World, visuals);
        _roadsDirty = false;
        _water.Build(sim.World.Map, sim.World.Defs, _terrain.Painter, visuals.Flora.RiverTerrain);
        _flora.Build(sim.World.Map, sim.World.Defs, visuals.Flora, visuals.FloraSeasons, _terrain.Painter, sim.World.Seed);
        _flora.SetQuality(_quality);
        _terrain.SetPlantShadows(_flora.ShadowTexture, _flora.ShadowsEnabled);
        _terrain.SetSeasonLook(visuals.Seasons, _flora.CanopyTexture);
        _terrain.SetWater(_water.Data, visuals.Seasons.Ice);
        UpdateFloraObstacles();
        foreach (var s in sim.World.Settlers) AddSettler(s);
        foreach (var c in sim.World.Caravans) AddCaravan(c);

        // Roads are cobbled near buildings: building changes re-pave them too.
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Threats.LightningStruck>(e =>
        {
            if (_sim!.World.GetBuilding(e.Id) is { } hit) _weather.Strike(hit.Position);
        }));
        _subscriptions.Add(sim.Events.Subscribe<ClanNamed>(_ => SetSelectedSettler(_selectedSettler)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingPlaced>(e => { AddBuilding(e.Building); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e => { _buildings[e.Building.Id].Place(e.Building.Position, e.Building.Rotation); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e => { RemoveBuilding(e.Id); _roadsDirty = true; }));
        // Ruins (stage R9d) are drawn by the same building views, keyed by the same id (a ruin and its
        // building never exist at once): the ruin look of the building, with rubble around it.
        _subscriptions.Add(sim.Events.Subscribe<RuinAppeared>(e => { if (_sim!.World.GetRuin(e.Id) is { } r) AddRuin(r); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<RuinRemoved>(e => { RemoveBuilding(e.Id); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<RoadPlaced>(e => { _roadIds.Add(e.Road.Id.Value); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<RoadRemoved>(e => { _roadIds.Remove(e.Id.Value); _roadsDirty = true; }));
        _subscriptions.Add(sim.Events.Subscribe<SettlerSpawned>(e => AddSettler(e.Settler)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerDied>(e =>
        {
            // They fall where they stood and lie there until they are buried (stage С2, SyncBodies).
            if (_settlers.TryGetValue(e.Id, out var v) && v.Visible && v.Presence > 0.5 && v.LayerCount > 0)
                AddBody(e.Id, FallenView.Create(v.Position, GameTime, v.Facing is Facing.SouthEast or Facing.NorthEast, v.Person, v.Layers), shrouded: IsChild(e.Age));
            RemoveSettler(e.Id);
        }));
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Military.EnemyKilled>(e => _killed.Add(e.Enemy)));
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Commands.SettlerRemoved>(e => RemoveSettler(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Diplomacy.SettlerDeparted>(e => RemoveSettler(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<CaravanSpawned>(e => AddCaravan(e.Caravan)));
        _subscriptions.Add(sim.Events.Subscribe<CaravanLeft>(e => { if (_caravans.Remove(e.Caravan, out var v)) v.QueueFree(); }));
        _subscriptions.Add(sim.Events.Subscribe<CellChanged>(e => { _terrain.UpdateCell(e.X, e.Y); _water.CellChanged(e.X, e.Y); _flora.CellChanged(e.X, e.Y); CellUpdates++; }));
    }

    /// <summary>Whether the selected building opens (a setting).</summary>
    public bool InteriorsEnabled { get; set; } = true;
    /// <summary>Every building that can opens at once (showcase only).</summary>
    public bool OpenEverything { get; set; }
    /// <summary>A building to open though nobody selected it (the show).</summary>
    public BuildingId? ShownOpen { get; set; }
    /// <summary>The building opened or opening now.</summary>
    public BuildingId? OpenBuilding { get; private set; }

    /// <summary>
    /// Opens the selected building, or the one the selected settler is inside of, and closes the
    /// others (stage R11b). By real time: it also works on pause and does not hurry with the game.
    /// </summary>
    private void UpdateCutaway(double delta)
    {
        OpenBuilding = !InteriorsEnabled ? null
            : ShownOpen ?? _selected ?? (_selectedSettler is { } sid && _settlers.TryGetValue(sid, out var sv) ? sv.Door.Building : null);
        var seconds = _visuals.Interiors.Cutaway.Seconds;
        var step = seconds <= 0 ? 1f : (float)(delta / seconds);
        BuildingView? widest = null;
        foreach (var (id, view) in _buildings)
        {
            var target = OpenEverything || OpenBuilding == id ? 1f : 0f;
            if (view.Open != target) view.Open = Mathf.MoveToward(view.Open, target, step);
            if (view.Open > 0 && (widest is null || view.Open > widest.Open || (view.Open == widest.Open && OpenBuilding == id))) widest = view;
        }
        if (OpenBuilding is { } now && !(_buildings.TryGetValue(now, out var opened) && opened.CanOpen)) OpenBuilding = null;
        var open = OpenEverything ? 0 : widest?.Open ?? 0;
        var room = widest?.RoomRect ?? default;
        var c = room.GetCenter();
        RenderingServer.GlobalShaderParameterSet("cutaway", new Vector4(c.X, c.Y, Math.Max(1, room.Size.X / 2), Math.Max(1, room.Size.Y / 2)));
        RenderingServer.GlobalShaderParameterSet("cutaway_state", new Vector4(open, widest?.Position.Y ?? 0, 0, 0));
        var fire = OpenEverything ? null : widest?.FirePoint;
        RenderingServer.GlobalShaderParameterSet("room_fire", fire is { } at ? new Vector4(at.X, at.Y, Units.ToPixels(5), open) : new Vector4(0, 0, 1, 0));
        var screen = GetViewport().GetCanvasTransform() * room;
        _weather.Rain.SetRoom(screen, open);
        _weather.Snow.SetRoom(screen, open);
    }

    public override void _Process(double delta)
    {
        if (_sim is null) return;
        var world = _sim.World;
        UpdateCutaway(delta);
        if (_roadsDirty)
        {
            _roadNetwork.Rebuild(world, _visuals);
            _roadsDirty = false;
            _roadNetworkVersion++;
            UpdateFloraObstacles();
        }

        var alpha = _sim.Clock.Alpha;
        SyncSettlers(world, alpha);

        SyncEnemies(world, alpha);
        SyncBodies(world);
        SyncWedding(world);
        SyncParties(world, alpha);
        for (var i = _fallen.Count - 1; i >= 0; i--)
        {
            if (_fallen[i].Advance((_sim.Clock.CurrentTick + alpha) * _sim.Clock.TickDuration)) continue;
            _fallen[i].QueueFree();
            _fallen.RemoveAt(i);
        }

        // Windmill sails turn with game time and the wind: still on pause, faster when the game runs faster.
        var gameTime = (_sim.Clock.CurrentTick + _sim.Clock.Alpha) * _sim.Clock.TickDuration;
        var gamePassed = _sailTime < 0 ? 0 : Math.Max(0, gameTime - _sailTime);
        _sailTime = gameTime;
        _sailAngle = (_sailAngle + gamePassed * SailSpeed * _visuals.Weather.Sails.At(world.Climate.Wind)) % Math.Tau;
        _weather.Advance(_visuals.Weather.At(world.Climate), world.Climate.Wet, _atmosphere.Light.Shadow, gamePassed > 0 ? delta : 0, delta);

        var tick = _sim.Clock.CurrentTick;
        var glow = _atmosphere.Light.Glow > 0.01 && LightPoolsEnabled;
        // Far away (simplified people) the small pools at doors and towers are a few pixels: not drawn.
        var small = glow && (GetViewport()?.GetCamera2D()?.Zoom.X ?? 1f) >= SimplifiedZoom;
        _lightPools.Begin();
        _smoke.Begin();
        var zoomNow = GetViewport()?.GetCamera2D()?.Zoom.X ?? 1f;
        Far = zoomNow < _visuals.Interface.FarZoom;
        if (glow)
            foreach (var fire in _wedding.Where(v => v.Piece == WeddingPiece.Bonfire)) _lightPools.Add(_visuals.Light.Pool(LightKind.Fire, fire.Ground, 0.5, 4242));
        _warningsAt.Clear();
        foreach (var b in world.Buildings)
        {
            if (!_buildings.TryGetValue(b.Id, out var view) || world.GetState(b.Id) is not { } state) continue;
            // Lights of the night (stage R8), all from the simulation: windows of buildings with
            // someone inside (or a garrison) or the hearth burning, smoke over a burning hearth,
            // pools of light in front of lit doors and around fires.
            var hearth = state.Site is null && world.HearthBurns(b.Id, tick);
            view.Lit = WindowsEnabled && state.Site is null && state.Fire <= 0 && (hearth || state.Garrison.Count > 0 || _occupied.Contains(b.Id) || ForcedLit.Contains(b.Id));
            if (SmokeEnabled && hearth && state.Fire <= 0)
                foreach (var top in view.ChimneyTops) _smoke.Add(top, (ulong)b.Id.Value);
            if (small && view.Lit) _lightPools.Add(_visuals.Light.Pool(LightKind.Window, view.Doorstep, 1, (ulong)b.Id.Value));
            // Towers with a garrison keep a torch burning at their foot.
            if (small && state.Garrison.Count > 0 && state.Fire <= 0 && _atmosphere.Light.Glow > TorchGlow)
                _lightPools.Add(_visuals.Light.Pool(LightKind.Torch, view.Doorstep, 1, (ulong)b.Id.Value + 7919));
            if (glow && state.Fire > 0) _lightPools.Add(_visuals.Light.Pool(LightKind.Fire, b.Position, state.Fire, (ulong)b.Id.Value));
            view.SiteProgress = state.Site is { } site ? (float)site.Progress : null;
            var warn = ShowWarnings && (state.Site is not null ? state.Unreachable : !Units.IsQuiet(state.Status));
            view.Warning = warn && !Far ? "!" : "";
            if (warn && Far) _warningsAt.Add(new Vec2(view.Position.X, view.Position.Y));
            view.Far = Far;
            if (MapFilters.Of(world, b.Id, Filter) is { } value) view.SetFilter(FilterColour(value), value.Text);
            else view.SetFilter(null, "");
            view.Level = state.Level;
            // A baby lies in its cradle and needs no bed.
            var babies = 0;
            foreach (var id in state.Residents)
                if (world.GetSettler(id) is { Nursed: true }) babies++;
            view.SetPeople(state.Residents.Count - babies, world.WorkersOf(b.Id), babies);
            if (view.Bell is { } bell)
            {
                var strokes = bell.Strokes;
                bell.Swing(AlarmRules.Tolls(world, b.Id, AlarmRules.AllClear), GameTime);
                if (bell.Tolling && bell.Strokes != strokes) Sounds?.Frame.Cues.Add(new SoundCue("bell", b.Position, b.Id.Value));
            }
            if (state.Fire > 0) Sounds?.Frame.Sources.Add(("fire", b.Position, 0.35 + 0.65 * state.Fire));
            if (Sounds is { } ears && ears.Look.Mills.Contains(b.DefId) && state.Workers.Any(id => world.GetSettler(id)?.CurrentStep is { Kind: StepKind.Produce }))
                ears.Frame.Sources.Add(("mill", b.Position, 0.6 + 0.4 * Math.Clamp(world.Climate.Wind, 0, 1)));
            if (view.HasSails) view.SailAngle = _sailAngle + b.Id.Value * 0.7;
            var def = world.Defs.Building(b.DefId);
            view.Fire = (float)state.Fire;
            view.SimStages = world.StagesOf(b.Id);
            view.HpShare = def.Hp > 0 ? (float)(state.Hp / def.Hp) : 1f;
            view.Badge = def.Defense is { } defense && state.Site is null ? $"{state.Garrison.Count}/{defense.Garrison}" : "";
            view.UpgradeProgress = state.Upgrade is { } up ? (float)up.Progress : null;
            // Repairs and upgrades (stage R9e): scaffolding goes up once builders have brought
            // something or begun the work, and a bar shows the repair's progress.
            view.RepairProgress = state.Repair is { } repair ? (float)repair.Progress : null;
            view.Scaffold = ForcedScaffold.Contains(b.Id) || state.Upgrade is { } u && Started(u) || state.Repair is { } r && Started(r);
            if (def.Graves > 0) view.SetFieldSeason((float)Season.Snow, 0, Units.ToColor(_visuals.Seasons.Snow), Colors.White);
            if (state.Field is { } field)
            {
                var crop = field.Growing is { } c ? _resourceColours.GetValueOrDefault(world.Defs.Crop(c).Resource, Colors.Green) : (Color?)null;
                // Young crops are green; they take the colour of the harvest as they ripen.
                if (crop is { } colour && field.Stage == FieldStage.Growing) crop = new Color(0.35f, 0.65f, 0.25f).Lerp(colour, (float)field.Growth);
                view.SetCrop(crop, field.Stage == FieldStage.Ripe ? 1f : (float)field.Growth);
                view.SetFieldSeason((float)Season.Snow, (float)_terrain.Ground.Turn / (float)Math.Max(_visuals.Seasons.Ground.TurnShare, 0.01),
                    Units.ToColor(_visuals.Seasons.Snow), Units.ToColor(_visuals.Seasons.Ground.TurnLight));
            }
        }

        _farMarks.Show(_warningsAt, Far ? [.. world.Enemies.Select(e => (Units.Iso.Project(e.Position), e.DefId))] : [], zoomNow, _visuals.Interface.ClusterPixels);
        foreach (var party in _parties.Values) party.Far = Far;
        foreach (var enemy in _enemies.Values) enemy.Far = Far;
        // From afar: which way each faction's road leads, at the map's edge, and how many days it takes.
        _farMarks.ShowNames(Far ? [.. world.Diplomacy.Factions.Select(f => (Units.Iso.Project(f.Home),
            $"{f.Capital.Name} · {WorldMapRules.DaysToPlayer(world, f.Capital)} дн.", Units.ParseColour(world.Defs.Factions.First(d => d.Id == f.Id).Color).Lightened(0.35f)))] : [], zoomNow);

        // A ruin being cleared shows how far the builders have got (stage R9e).
        foreach (var r in world.Ruins)
            if (_buildings.TryGetValue(r.Id, out var ruinView))
                ruinView.RepairProgress = r.Clearing is { } clearing ? (float)Math.Min(1, clearing.WorkDone / Math.Max(1e-9, clearing.WorkRequired)) : null;

        if (glow) foreach (var (at, id) in _torches) _lightPools.Add(_visuals.Light.Pool(LightKind.Torch, at, 1, id));
        _lightPools.End();
        _smoke.End();
        UpdateDecor();
        UpdateComboLinks(world);

        foreach (var c in world.Caravans)
        {
            if (!_caravans.TryGetValue(c.Id, out var view)) continue;
            view.Position = Units.ToScreen(c.PreviousPosition + (c.Position - c.PreviousPosition) * alpha);
        }

        UpdateSeason(world, alpha);
        Sounds?.Hear(world, this, Halted || _sim.Clock.IsPaused, delta);
    }

    /// <summary>What the land shows of the year now (stage R7): read from the simulation every frame, never written back.</summary>
    public SeasonView Season { get; private set; }

    public Atmosphere Atmosphere => _atmosphere;
    /// <summary>Pools of light, torches, lit windows and smoke may be switched off (the bench measures their cost).</summary>
    public bool LightPoolsEnabled { get; set; } = true;
    public bool TorchesEnabled { get; set; } = true;
    public bool WindowsEnabled { get; set; } = true;
    public bool SmokeEnabled { get; set; } = true;
    /// <summary>Pools of light on the ground at night.</summary>
    public LightPoolsView LightPools => _lightPools;
    /// <summary>Rain, snow, lightning and the wind on the screen.</summary>
    public WeatherView Weather => _weather;
    /// <summary>Smoke over burning hearths.</summary>
    public SmokeView Smoke => _smoke;

    /// <summary>
    /// The seasons on the land: the position in the year and the snow and ice, a share of the way
    /// through the current day (so they change smoothly, stop on pause and run faster with the
    /// game). Plants, ground, water and roofs read them; nothing here goes back to the simulation.
    /// </summary>
    private void UpdateSeason(GameWorld world, double alpha)
    {
        var seconds = (_sim!.Clock.CurrentTick + alpha) * _sim.Clock.TickDuration;
        var dayFraction = Math.Clamp(seconds / world.Defs.Calendar.SecondsPerDay - world.Day, 0, 1);
        var climate = world.Climate;
        var year = world.YearPosition(dayFraction);
        var snowNow = climate.SnowAt(dayFraction);
        Season = new SeasonView(year, snowNow, climate.IceAt(dayFraction), climate.Season,
            Math.Max(_visuals.Seasons.Cold.At(year), Math.Min(1, snowNow * 1.2)));
        _flora.SetSeason(Season.Year, Season.Snow);
        var ground = _visuals.Seasons.Ground.At(year);
        _terrain.SetSeason(ground, Season.Snow, Season.Ice, _visuals.Seasons.LeafyShadow(year));
        _water.SetSeason(Season.Ice, Season.Snow, _visuals.Seasons.Ice);
        _roadNetwork.SetSeason(Season.Snow, ground.Wet, _visuals.Seasons);
        BuildingView.SetSnow(Season.Snow, Units.ToColor(_visuals.Seasons.Snow), Units.ToColor(_visuals.Seasons.SnowShade));
        _lightPools.SetSnow(Season.Snow, Units.ToColor(_visuals.Seasons.Snow));
        // The scene light (stage R8): time of day and the season's sunrise and sunset give the sun's
        // height; the light model multiplies the season's grade into it. One light for everything.
        DayPosition = world.DayPosition(seconds);
        var (rise, set) = world.Defs.SunTimes(year);
        SunHeight = SceneLight.SunHeight(DayPosition, rise, set);
        var light = _visuals.Light.At(SunHeight, SeasonGrade.At(_visuals.Seasons, world.Defs, year), NightDarkness, _weather.Light);
        _atmosphere.SetLight(light);
        // People's soft shadows fade with the sun's (redrawn in a few steps, not every frame).
        var shadow = Mathf.Snapped((float)light.Shadow, 0.1f);
        var ambient = Units.ToColor(light.Ambient);
        ambient = new Color(Mathf.Snapped(ambient.R, 0.02f), Mathf.Snapped(ambient.G, 0.02f), Mathf.Snapped(ambient.B, 0.02f));
        if (ambient != PeopleSprites.Ambient)
        {
            // Torch flames are divided by the ambient: their bearers are redrawn when it moves a step.
            PeopleSprites.Ambient = ambient;
            foreach (var v in _settlers.Values)
                if (v.Torch) v.QueueRedraw();
        }
        if (shadow != PeopleSprites.ShadowStrength)
        {
            PeopleSprites.ShadowStrength = shadow;
            foreach (var v in _settlers.Values) v.QueueRedraw();
        }
    }

    /// <summary>Time of day now, 0..1 (0 = midnight); a creative phase stands still.</summary>
    public double DayPosition { get; private set; }
    /// <summary>Height of the sun now, −1 (middle of the night) .. 1 (noon).</summary>
    public double SunHeight { get; private set; }
    /// <summary>The player's night darkness setting (1 = as in light.json).</summary>
    public float NightDarkness { get; set; } = 1f;

    /// <summary>
    /// Plants keep clear of every building (fields too) with its yard, and of the drawn roads; the
    /// yard decorations are planned again.
    /// </summary>
    private void UpdateFloraObstacles()
    {
        var footprints = new List<Settlement.Core.Geometry.OrientedRect>();
        foreach (var b in _sim!.World.Buildings)
        {
            var yard = _visuals.Building(b.DefId).Yard;
            var f = b.Footprint;
            footprints.Add(f with { Width = f.Width + 2 * yard, Depth = f.Depth + 2 * yard });
        }
        foreach (var r in _sim.World.Ruins) footprints.Add(r.Footprint); // rubble, no yard
        _flora.SetObstacles(footprints, _roadNetwork.Shape);
        _decorSignature = -1;
    }

    /// <summary>
    /// Plans the yard decorations when what they depend on changed: buildings (where, what level,
    /// finished, condition), active combinations (their shared props) and roads. Deterministic for the map seed.
    /// </summary>
    private void UpdateDecor()
    {
        var world = _sim!.World;
        long signature = 17;
        var sites = new List<DecorSite>();
        foreach (var b in world.Buildings)
        {
            var state = world.GetState(b.Id);
            var finished = state is not null && state.Site is null;
            var level = state?.Level ?? 1;
            var condition = _buildings.TryGetValue(b.Id, out var view) ? view.Condition : BuildingCondition.Intact;
            var graves = state?.Graves.Count ?? 0;
            sites.Add(new DecorSite((ulong)b.Id.Value, b.DefId, b.Footprint, level, condition, finished)
            {
                Graves = graves == 0 ? [] : [.. Enumerable.Range(0, graves).Select(i => BurialRules.GraveSpot(world.Defs.Building(b.DefId), b.Footprint, i))],
            });
            signature = signature * 31 + graves;
            signature = signature * 31 + HashCode.Combine(b.Id.Value, b.DefId, b.Position.X, b.Position.Y, b.Rotation, level, finished, condition);
        }
        // Ruins (stage R9d): their rubble.
        foreach (var r in world.Ruins)
        {
            sites.Add(new DecorSite((ulong)r.Id.Value, r.DefId, r.Footprint, r.Level, BuildingCondition.Ruin, true));
            signature = signature * 31 + HashCode.Combine(r.Id.Value, r.DefId, r.Position.X, r.Position.Y, r.Rotation, r.Level, BuildingCondition.Ruin);
        }
        signature = signature * 31 + _roadNetworkVersion;
        var pairs = new List<DecorPair>();
        foreach (var c in world.Combos.Active)
        {
            pairs.Add(new DecorPair(c.Combo, (ulong)c.A.Value, (ulong)c.B.Value));
            signature = signature * 31 + HashCode.Combine(c.Combo, c.A.Value, c.B.Value);
        }
        if (signature == _decorSignature) return;
        _decorSignature = signature;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var map = world.Map;
        var defs = world.Defs;
        bool Ground(Settlement.Core.Geometry.Vec2 p)
        {
            if (!map.InWorldBounds(p)) return false;
            var t = defs.Terrains[map.TerrainAtWorld(p)];
            return t.Walkable && !t.Water && t.Buildable;
        }
        var obstacles = new Settlement.Presentation.Flora.FloraObstacles(world.Buildings.Select(b => b.Footprint).Concat(world.Ruins.Select(r => r.Footprint)), _roadNetwork.Shape);
        var decor = DecorPlanner.Plan(sites, _visuals, obstacles, Ground, world.Seed, pairs);
        _flora.SetDecor(decor);
        DecorUpdates++;
        DecorMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>
    /// Links of the combination preview while a building is being placed (set by the tool
    /// controller); null when not placing. They replace the links of the selected building.
    /// </summary>
    public List<ComboLink>? ComboPreview { get; set; }

    /// <summary>The combination links on the ground (for the automated test).</summary>
    public ComboLinkView ComboLinks => _comboLinks;

    /// <summary>Links of the selected building: its active combinations and the paused ones.</summary>
    private void UpdateComboLinks(GameWorld world)
    {
        if (ComboPreview is { } preview) { _comboLinks.SetLinks(preview); return; }
        var links = new List<ComboLink>();
        if (_selected is { } id && world.GetBuilding(id) is { } me)
        {
            foreach (var c in world.Combos.Of(id))
                if (world.GetBuilding(c.A == id ? c.B : c.A) is { } other)
                    links.Add(Link(me.Footprint, other.Footprint, ComboLinkKind.Active));
            foreach (var (_, partner, _) in ComboRules.Paused(world, id))
                if (world.GetBuilding(partner) is { } other)
                    links.Add(Link(me.Footprint, other.Footprint, ComboLinkKind.Paused));
        }
        _comboLinks.SetLinks(links);
    }

    /// <summary>A link between the facing edges of two footprints.</summary>
    public static ComboLink Link(Settlement.Core.Geometry.OrientedRect a, Settlement.Core.Geometry.OrientedRect b, ComboLinkKind kind)
    {
        var from = Nearest(a, b.Center);
        var to = Nearest(b, a.Center);
        return new ComboLink(from, to, kind, b);

        static Settlement.Core.Geometry.Vec2 Nearest(Settlement.Core.Geometry.OrientedRect r, Settlement.Core.Geometry.Vec2 p)
        {
            var local = r.ToLocal(p);
            return r.ToWorld(new Settlement.Core.Geometry.Vec2(Math.Clamp(local.X, -r.Width / 2, r.Width / 2), Math.Clamp(local.Y, -r.Depth / 2, r.Depth / 2)));
        }
    }

    /// <summary>How many times the yard decorations were planned (for the automated test).</summary>
    public int DecorUpdates { get; private set; }
    /// <summary>How long the last decor plan took (the bench measures what a change of condition costs).</summary>
    public double DecorMilliseconds { get; private set; }

    /// <summary>Overrides the drawn condition of a building (showcase; null = from its state).</summary>
    public void SetConditionOverride(BuildingId id, BuildingCondition? condition)
    {
        if (_buildings.TryGetValue(id, out var view)) view.ConditionOverride = condition;
    }

    /// <summary>Forces a condition with its wear and soot stages (showcase only).</summary>
    public void SetStagesOverride(BuildingId id, ConditionStages? stages)
    {
        if (_buildings.TryGetValue(id, out var view)) view.StagesOverride = stages;
    }

    public void SetSelected(BuildingId? id)
    {
        if (_selected is { } old && _buildings.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selected = id;
        if (id is { } now && _buildings.TryGetValue(now, out var view)) view.Selected = true;
    }

    public void SetSelectedEnemy(int? id)
    {
        if (_selectedEnemy is { } old && _enemies.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedEnemy = id;
        if (id is { } now && _enemies.TryGetValue(now, out var view)) view.Selected = true;
    }

    /// <summary>Enemies come and go without an event in some paths (tests); mirror the list each frame.</summary>
    public void SetSelectedParty(int? id)
    {
        if (_selectedParty is { } old && _parties.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedParty = id;
        if (id is { } now && _parties.TryGetValue(now, out var view)) view.Selected = true;
    }

    /// <summary>Faction parties are few: their views follow the list every frame.</summary>
    private void SyncParties(GameWorld world, double alpha)
    {
        var parties = world.Diplomacy.Parties;
        foreach (var p in parties)
        {
            if (!_parties.TryGetValue(p.Id, out var view))
            {
                var def = world.Defs.Factions.First(x => x.Id == p.Faction);
                view = PartyView.Create(Units.ParseColour(def.Color), PartyMemberLook(world, p, def));
                view.Name = "Party" + p.Id;
                view.Selected = _selectedParty == p.Id;
                _enemyLayer.AddChild(view);
                _parties[p.Id] = view;
            }
            var ground = p.PreviousPosition + (p.Position - p.PreviousPosition) * alpha;
            view.Position = Units.ToScreen(ground);
            if (view.LastGround is { } last) view.Walked += ground.DistanceTo(last);
            view.LastGround = ground;
            var moving = p.Position.DistanceTo(p.PreviousPosition) > 1e-6;
            var look = PeopleSprites.Look;
            var animName = p.Fighting is not null && !moving ? "fight" : moving ? "walk" : "idle";
            var anim = look.AnimationIndex(animName);
            var animLook = look.Animation(look.Race(world.Defs.Factions.First(x => x.Id == p.Faction).Race), animName);
            var gameTime = (_sim.Clock.CurrentTick + alpha) * _sim.Clock.TickDuration;
            view.SetPose(anim, PersonAnimator.Frame(animLook, moving, view.Walked, gameTime, 0),
                PersonAnimator.FacingOf(p.Position - p.PreviousPosition, view.Facing));
            var max = Settlement.Simulation.World.PartyRules.MaxHp(world, p.Faction) * Math.Max(1, p.Members.Count);
            if (view.Fighting)
                for (var i = p.Members.Count; i < view.Count; i++) AddFallen(view.Fallen(i, GameTime));
            view.Show(Units.PartyCaption(world, p), p.Members.Count, (float)(p.Members.Sum(m => m.Hp) / max), p.Fighting is not null);
        }
        if (_parties.Count == parties.Count) return;
        _goneParties.Clear();
        foreach (var id in _parties.Keys)
            if (parties.All(p => p.Id != id)) _goneParties.Add(id);
        foreach (var id in _goneParties)
        {
            _parties.Remove(id, out var view);
            if (view!.Fighting)
                for (var i = 0; i < view.Count; i++) AddFallen(view.Fallen(i, GameTime));
            view!.QueueFree();
            if (_selectedParty == id) _selectedParty = null;
        }
    }

    /// <summary>
    /// Look of a party's member: the faction's race and colours; soldiers in its gear with the
    /// first carrying the banner; envoys in its cloak, the first with a staff.
    /// </summary>
    private Func<int, PersonLook> PartyMemberLook(GameWorld world, Settlement.Simulation.Diplomacy.Party p, FactionDef def)
    {
        var look = PeopleSprites.Look;
        var race = world.Defs.Race(def.Race);
        var colour = Settlement.Presentation.Colour.Rgb.Parse(def.Color);
        var envoy = p.Kind is Settlement.Simulation.Diplomacy.PartyKind.Envoy or Settlement.Simulation.Diplomacy.PartyKind.Guest;
        var gear = envoy ? new SoldierGear(null, "envoy_cloak", null, null) : look.Soldier("default");
        var seed = world.Seed;
        var partyId = p.Id;
        return i =>
        {
            var key = PersonLooks.PartyMemberKey(partyId, i);
            var person = PersonLooks.For(look, race.Id, AppearanceTypes.For(race, seed, (int)(key % int.MaxValue)), seed, key, gear, colour);
            if (i > 0) return person;
            return envoy ? person with { Weapon = look.Prop(look.EnvoyProp) } : person with { Weapon = look.Prop(look.BannerProp), Shield = null };
        };
    }

    /// <summary>Enemies killed since the last frame (the others that are gone have left).</summary>
    private readonly HashSet<int> _killed = [];
    private readonly List<FallenView> _fallen = [];
    /// <summary>Bodies lying on the map (stage В4).</summary>
    public IReadOnlyList<FallenView> Fallen => _fallen;

    private double GameTime => _sim.Clock.CurrentTick * _sim.Clock.TickDuration;

    private void AddFallen(FallenView? body)
    {
        if (body is null) return;
        _enemyLayer.AddChild(body);
        _fallen.Add(body);
    }

    private readonly Dictionary<SettlerId, FallenView> _bodies = [];
    /// <summary>The settlement's dead who are not buried yet, as they are drawn (stage С2).</summary>
    public IReadOnlyDictionary<SettlerId, FallenView> Bodies => _bodies;

    private int _adultAge;
    private bool IsChild(int? age) => age < _adultAge;

    /// <param name="shrouded">A child's body lies under a cloth.</param>
    private void AddBody(SettlerId id, FallenView body, bool shrouded)
    {
        body.Shrouded = shrouded;
        body.Stays = true;
        _settlerLayer.AddChild(body);
        _bodies[id] = body;
    }

    /// <summary>Bodies lie until somebody carries them off to the cemetery; those of a loaded game or found under a roof appear lying.</summary>
    private void SyncBodies(GameWorld world)
    {
        _adultAge = world.Defs.Population.Life.AdultAge;
        foreach (var body in world.Bodies)
        {
            if (!_bodies.TryGetValue(body.Id, out var view))
            {
                var look = PeopleSprites.Look;
                var person = PersonLooks.For(look, body.RaceId, body.Appearance, world.Seed, body.Id.Value, null, null);
                if (body.Age is { } age) person = PersonLooks.AtAge(look, person, world.Seed, body.Id.Value, age);
                AddBody(body.Id, view = FallenView.Create(Units.ToScreen(body.Position), double.NegativeInfinity, body.Id.Value % 2 == 0, person, PeopleSprites.Standing(person)), shrouded: IsChild(body.Age));
            }
            var carrier = body is { Carried: true, Bearer: { } bearer } ? _settlers.GetValueOrDefault(bearer) : null;
            view.Carried = carrier is not null;
            // Just in front of its bearer, so it is drawn over the arms.
            view.Position = carrier is not null ? carrier.Position + new Vector2(0, 0.1f) : Units.ToScreen(body.Position);
            view.Advance(GameTime);
        }
        if (_bodies.Count == world.BodyCount) return;
        foreach (var id in _bodies.Keys.Where(id => world.GetBody(id) is null).ToList())
        {
            _bodies.Remove(id, out var gone);
            gone!.QueueFree();
        }
    }

    private readonly List<WeddingView> _wedding = [];
    private (long Day, bool Feast, Vec2 Place)? _weddingShown;
    /// <summary>What is set up for today's wedding (stage С3).</summary>
    public IReadOnlyList<WeddingView> Wedding => _wedding;

    /// <summary>No house, tree, bush or rock is drawn where something the size of the wedding arch would stand.</summary>
    private bool InPlainSight(GameWorld world, Vec2 at)
    {
        // Houses nearer to the viewer: about six metres of ground are behind each.
        for (var k = 1; k <= 5; k++)
            foreach (var side in new[] { -0.7, 0, 0.7 })
                if (world.FindBuildingAt(at + new Vec2(k + side, k - side)) is not null) return false;
        var foot = Units.ToScreen(at);
        var (half, high) = (Units.ToPixels(1.1), Units.ToPixels(2.6));
        List<FloraInstance> covering = [];
        _flora.StandingCovering(new Rect2(foot.X - half, foot.Y - high, half * 2, high), covering);
        return covering.Count == 0;
    }

    /// <summary>The arch, the tables and the bonfire stand while the day of the wedding lasts.</summary>
    private void SyncWedding(GameWorld world)
    {
        (long, bool, Vec2)? now = world.Wedding is { } day && day.Day == world.Day ? (day.Day, day.Feast, day.Place) : null;
        if (now != _weddingShown)
        {
            _weddingShown = now;
            foreach (var old in _wedding) old.QueueFree();
            _wedding.Clear();
            if (world.Wedding is { } today && now is not null)
                foreach (var (piece, at) in WeddingDecor.Plan(today.Place, today.Feast, world.Nav.IsWalkable, at => InPlainSight(world, at)))
                {
                    var view = WeddingView.Create(piece, at);
                    _settlerLayer.AddChild(view);
                    _wedding.Add(view);
                }
        }
        foreach (var view in _wedding) view.Advance(GameTime);
    }

    private void SyncEnemies(GameWorld world, double alpha)
    {
        var eyes = Mathf.Snapped((float)_atmosphere.Light.Glow, 0.1f);
        foreach (var e in world.Enemies)
        {
            var def = world.Defs.Enemy(e.DefId);
            if (!_enemies.TryGetValue(e.Id, out var view))
            {
                view = EnemyLooks.For(PeopleSprites.Look, world, e) is { } person
                    ? EnemyView.Create(person, EnemyLooks.NameOf(PeopleSprites.Look, world, e))
                    : EnemyView.Create(BeastSprites.Looks.For(world, e)!, def.Name); // every enemy has a look: checked at start
                view.Name = "Enemy" + e.Id;
                _enemyLayer.AddChild(view);
                _enemies[e.Id] = view;
                view.Selected = _selectedEnemy == e.Id;
            }
            var ground = e.PreviousPosition + (e.Position - e.PreviousPosition) * alpha;
            view.Position = Units.ToScreen(ground);
            PoseEnemy(world, e, def, view, ground, alpha);
            view.HpShare = (float)(e.Hp / _sim.World.EnemyMaxHp(e));
            view.EyeGlow = eyes;
        }
        if (_enemies.Count == world.EnemyCount) return;
        _gone.Clear();
        foreach (var id in _enemies.Keys)
            if (world.GetEnemy(id) is null) _gone.Add(id);
        foreach (var id in _gone)
        {
            _enemies.Remove(id, out var view);
            if (_killed.Contains(id)) AddFallen(view!.Fallen(GameTime));
            view!.QueueFree();
            if (_selectedEnemy == id) _selectedEnemy = null;
        }
        _killed.Clear();
    }

    /// <summary>The figure of an enemy in the pose of what it does, facing the way it goes or what it fights.</summary>
    private void PoseEnemy(GameWorld world, Settlement.Simulation.Military.Enemy e, EnemyDef def, EnemyView view, Vec2 ground, double alpha)
    {
        if (view.LastGround is { } last) view.Walked += ground.DistanceTo(last);
        view.LastGround = ground;
        var target = e.TargetSettler is { } s ? world.GetSettler(s)?.Position : e.TargetBuilding is { } b ? world.GetBuilding(b)?.Position : null;
        var moving = EnemyLooks.IsMoving(e);
        var towards = moving || target is null ? e.Position - e.PreviousPosition : target.Value - e.Position;
        var gameTime = (_sim!.Clock.CurrentTick + alpha) * _sim.Clock.TickDuration;
        if (view.Beast is { } beast)
        {
            var name = Settlement.Presentation.Beasts.BeastLooks.Action(beast.Look, e);
            var index = beast.Look.AnimationIndex(name);
            var steps = beast.Look.Animations[index];
            view.SetBeastPose(index, name == "strike"
                    ? EnemyLooks.StrikeFrame(steps.Frames.Count, e.Cooldown, def.Cooldown)
                    : PersonAnimator.Frame(steps.Frames.Count, steps.Stride, steps.Fps, moving, view.Walked, gameTime, beast.Phase),
                Settlement.Presentation.Beasts.BeastLooks.FacingOf(towards, view.BeastFacing));
        }
        if (view.Person is not { } person) return;
        var look = PeopleSprites.Look;
        var action = EnemyLooks.Action(look, e);
        var anim = look.Animation(person.Race, look.AnimationNames[action.Anim]);
        var fighting = EnemyLooks.IsFighting(e);
        var frame = fighting
            ? EnemyLooks.StrikeFrame(anim.FrameCount, e.Cooldown, def.Cooldown)
            : PersonAnimator.Frame(anim, moving, view.Walked, gameTime, person.Phase);
        view.SetPose(action, frame, PersonAnimator.FacingOf(towards, view.Facing), (GetViewport()?.GetCamera2D()?.Zoom.X ?? 1f) < SimplifiedZoom);
    }

    /// <summary>The enemy whose drawn figure (or disc) covers a canvas point: the one nearest the viewer, then the lower id.</summary>
    public int? EnemyAtCanvas(Vector2 canvas) => _enemies
        .Where(kv => Math.Abs(canvas.X - kv.Value.Position.X) <= kv.Value.HalfWidth && canvas.Y <= kv.Value.Position.Y + kv.Value.HalfWidth
            && canvas.Y >= kv.Value.Position.Y - kv.Value.FigureHeight)
        .OrderByDescending(kv => kv.Value.Position.Y).ThenBy(kv => kv.Key).Select(kv => (int?)kv.Key).FirstOrDefault();

    public void SetSelectedSettler(SettlerId? id)
    {
        if (_selectedSettler is { } old && _settlers.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedSettler = id;
        if (id is { } now && _settlers.TryGetValue(now, out var view))
        {
            if (_sim.World.GetSettler(now) is { } s) view.PersonName = ClanRules.FullName(_sim.World, s);
            view.Selected = true;
        }
    }

    /// <summary>Buildings shown with scaffolding whatever the simulation says (the bench only).</summary>
    public HashSet<BuildingId> ForcedScaffold { get; } = [];
    /// <summary>Buildings lit as if someone were inside (showcase only).</summary>
    public HashSet<BuildingId> ForcedLit { get; } = [];

    /// <summary>Whether builders have begun on a site: something delivered or some work done.</summary>
    private static bool Started(Settlement.Simulation.Construction.ConstructionSite site) =>
        site.WorkDone > 0 || site.Delivered.Values.Any(v => v > 0);

    public void SetDimmed(BuildingId id, bool dimmed)
    {
        if (_buildings.TryGetValue(id, out var view)) view.Dimmed = dimmed;
    }

    private void AddBuilding(Building b)
    {
        var view = BuildingView.Create(_sim.World.Defs.Building(b.DefId), _visuals, _footprintLayer);
        view.Name = b.Id.ToString();
        view.SetIdentity((ulong)b.Id.Value, _sim.World.Seed);
        view.Place(b.Position, b.Rotation);
        if (_sim.World.GetState(b.Id)?.Site is { } site) view.SiteProgress = (float)site.Progress;
        _buildingLayer.AddChild(view);
        view.Selected = _selected == b.Id; // a restored ruin keeps its selection
        _buildings[b.Id] = view;
    }

    private void AddRuin(Ruin r)
    {
        RemoveBuilding(r.Id); // the building's view, if the ruin came first
        var view = BuildingView.Create(_sim!.World.Defs.Building(r.DefId), _visuals, _footprintLayer);
        view.Name = "Ruin" + r.Id;
        view.SetIdentity((ulong)r.Id.Value, _sim.World.Seed); // the building's own look, ruined
        view.Place(r.Position, r.Rotation);
        view.Level = r.Level;
        view.SimStages = _sim.World.StagesOf(r.Id);
        view.Selected = _selected == r.Id; // a selected building stays selected as its ruin
        _buildingLayer.AddChild(view);
        _buildings[r.Id] = view;
    }

    /// <summary>
    /// Building drawn at a canvas point: the nearest to the viewer among those whose silhouette
    /// (walls and roof, or the footprint of a ground-only building) covers it, with its depth.
    /// </summary>
    /// <summary>
    /// The settler drawn nearest a ground point (within <paramref name="radius"/> metres of its feet):
    /// where the figure stands on screen, crowd offset included; people inside a building are found
    /// by <see cref="SettlerAtCanvas"/> when it is open. Ties go to the lower id.
    /// </summary>
    public SettlerId? SettlerAt(Vec2 ground, double radius = 1.5)
    {
        SettlerId? best = null;
        var bestDistance = radius;
        foreach (var (id, v) in _settlers)
        {
            if (!v.Visible || v.LastGround is not { } at) continue;
            var d = (at + v.Offset).DistanceTo(ground);
            if (d < bestDistance || (d == bestDistance && best is { } b && id.Value < b.Value))
            {
                best = id;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// The settler whose drawn figure covers a canvas point (a box from the feet to the top of the
    /// head, as wide as the body). Where figures overlap (a squad, a queue), the one whose upright
    /// axis passes nearest the point wins, then the one nearer the viewer, then the lower id: a
    /// click on someone's feet or body picks them even with a neighbour drawn over them. Bigger
    /// figures (figureScale) are hit on the head and body, not only at the feet.
    /// </summary>
    public SettlerId? SettlerAtCanvas(Vector2 canvas)
    {
        // Those in an opened room first (stage R11d): what stands before it is see-through.
        if (OpenBuilding is { } open && _buildings.TryGetValue(open, out var room))
        {
            var nearest = room.People.Select(p => (p.Key, Distance: p.Value.DistanceTo(canvas - room.Position)))
                .Where(p => p.Distance < 1).OrderBy(p => p.Distance).ThenBy(p => p.Key).Select(p => (long?)p.Key).FirstOrDefault();
            if (nearest is { } inside) return new SettlerId((int)inside);
        }
        SettlerId? best = null;
        var bestY = float.MinValue;
        var bestAxis = float.MaxValue;
        foreach (var (id, v) in _settlers)
        {
            if (!v.Visible || v.Alpha < 0.5f) continue;
            var foot = v.Position;
            var half = Math.Max(Units.ToPixels(PeopleSprites.Look.RadiusOf(v.Person)) * 0.9f, 2f);
            if (Math.Abs(canvas.X - foot.X) > half || canvas.Y > foot.Y + half * 0.6f || canvas.Y < foot.Y - v.FigureHeight - half * 0.3f) continue;
            // Distance to the axis (feet to head), in whole pixels so near ties go to the front figure.
            var below = Math.Max(0, canvas.Y - foot.Y);
            var axis = MathF.Round(MathF.Sqrt((canvas.X - foot.X) * (canvas.X - foot.X) + below * below) * 2) / 2;
            if (axis < bestAxis || (axis == bestAxis && (foot.Y > bestY || (foot.Y == bestY && best is { } b && id.Value < b.Value))))
            {
                best = id;
                bestY = foot.Y;
                bestAxis = axis;
            }
        }
        return best;
    }

    public (BuildingId Id, double Depth)? BuildingAtCanvas(Vector2 canvas)
    {
        var p = new Settlement.Core.Geometry.Vec2(canvas.X, canvas.Y);
        (BuildingId Id, double Depth)? best = null;
        foreach (var (id, view) in _buildings)
        {
            if (!Settlement.Presentation.Iso.ScreenGeometry.ConvexContains(view.Silhouette, p)) continue;
            if (best is null || view.Depth > best.Value.Depth || (view.Depth == best.Value.Depth && id.Value > best.Value.Id.Value))
                best = (id, view.Depth);
        }
        return best;
    }

    private void RemoveBuilding(BuildingId id)
    {
        if (!_buildings.Remove(id, out var view)) return;
        view.QueueFree();
        // The selection itself is the tool controller's: a building replaced by its ruin (or a
        // ruin by the restored building) keeps it under the same id.
    }

    private void RemoveSettler(SettlerId id)
    {
        if (_selectedSettler == id) SetSelectedSettler(null);
        if (_settlers.Remove(id, out var view)) view.QueueFree();
    }

    private void AddCaravan(Caravan c)
    {
        var owner = c.Faction is { } f ? _sim!.World.Defs.Factions.FirstOrDefault(x => x.Id == f)?.Settlement ?? "" : "";
        var view = new CaravanView { Name = "Caravan" + c.Id, Position = Units.ToScreen(c.Position), Merchant = owner };
        _caravanLayer.AddChild(view);
        _caravans[c.Id] = view;
    }

    private void AddSettler(Settler s)
    {
        var view = SettlerView.Create(SettlerLook(s), s.Name, s.Soldier?.Unit);
        view.Name = s.Id.ToString();
        view.Position = Units.ToScreen(s.Position);
        _settlerLayer.AddChild(view);
        _settlers[s.Id] = view;
    }

    /// <summary>A settler's figure: its race and appearance, its own clothes, or its unit's gear in the settlement's colour.</summary>
    private PersonLook SettlerLook(Settler s) =>
        PersonLooks.AtAge(PeopleSprites.Look, PersonLooks.For(PeopleSprites.Look, s.RaceId, s.Appearance, _sim.World.Seed, s.Id.Value,
            s.Soldier is { } soldier ? PeopleSprites.Look.Soldier(soldier.Unit) : null,
            s.Soldier is null ? null : PeopleSprites.Look.SettlementColour), _sim.World.Seed, s.Id.Value, _sim.World.AgeOf(s));

    // =====================================================================
    // People: pose, facing, entering houses, crowds, level of detail
    // =====================================================================

    /// <summary>Below this camera zoom people are drawn with their body and main garment only.</summary>
    public const float SimplifiedZoom = 0.5f;

    private double _lastGameTime = -1;
    private long _crowdTick = -1;
    private readonly List<CrowdLayout.Person> _crowd = new();
    private CrowdLayout _crowdLayout = new();
    private readonly List<SettlerView> _crowdViews = new();

    /// <summary>Settlers spread aside on their spot (for the autotest).</summary>
    public int CrowdSpread { get; private set; }

    /// <summary>CPU time spent on people (bench): whole sync, crowd layout, hidden people; milliseconds, summed.</summary>
    public double PeopleSyncMs, CrowdLayoutMs, HiddenPeopleMs;

    private void SyncSettlers(GameWorld world, double alpha)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var clock = _sim.Clock;
        // Game time: stops on pause, runs faster when the game is sped up.
        var gameTime = (clock.CurrentTick + alpha) * clock.TickDuration;
        var dt = _lastGameTime < 0 ? 0 : Math.Clamp(gameTime - _lastGameTime, 0, 1);
        _lastGameTime = gameTime;
        var zoom = GetViewport()?.GetCamera2D()?.Zoom.X ?? 1f;
        var simplified = zoom < SimplifiedZoom;
        // Far out figures are a few pixels: silhouettes would cost a render pass for nothing.
        var silhouettes = !simplified && _quality.Silhouettes;
        if (_xray.Visible != silhouettes) _xray.Visible = silhouettes;
        var look = PeopleSprites.Look;
        var findHidden = false;
        if (clock.CurrentTick != _crowdTick)
        {
            _crowdTick = clock.CurrentTick;
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SpreadCrowds(world);
            CrowdLayoutMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            findHidden = _quality.Silhouettes;
        }

        var visible = 0;
        _occupied.Clear();
        foreach (var guests in _roomGuests.Values) guests.Clear();
        _torches.Clear();
        var torches = TorchesEnabled && _atmosphere.Light.Glow > TorchGlow;
        foreach (var s in world.Settlers)
        {
            if (!_settlers.TryGetValue(s.Id, out var view)) continue;
            var winter = s.Soldier is null && PersonLooks.WearsWinter(look, world.Seed, s.Id.Value, Season.Cold);
            if (s.Nursed) { view.Visible = false; continue; } // in the cradle or in arms
            var age = world.AgeOf(s);
            var (grey, size) = (PersonLooks.Greyness(look, world.Seed, s.Id.Value, age), look.Growth.At(age));
            if (view.GearUnit != s.Soldier?.Unit || view.Winter != winter || view.Grey != grey || view.Size != size)
            {
                var person = SettlerLook(s);
                view.SetPerson(winter ? PersonLooks.InWinter(look, person) : person, s.Soldier?.Unit);
                view.Winter = winter;
                (view.Grey, view.Size) = (grey, size);
            }
            // Settlers move once per tick; draw them between the last two ticks for smooth motion.
            var p = s.PreviousPosition + (s.Position - s.PreviousPosition) * alpha;
            var moving = s.Position.DistanceTo(s.PreviousPosition) > 1e-6;
            if (view.LastGround is { } last) view.Walked += p.DistanceTo(last);
            view.LastGround = p;

            var step = s.CurrentStep;
            var building = step?.Building is { } bid ? world.GetBuilding(bid) : null;
            var state = new PersonState(step?.Kind, s.Activity, moving, building?.DefId,
                building is null ? null : world.Defs.Building(building.DefId).Category, step?.Resource, s.HasCargo ? s.CargoResource : null);
            var action = PersonAnimator.Choose(look, state);

            // Facing: where it walks; standing, towards the building it works at.
            var dir = moving ? s.Position - s.PreviousPosition
                : building is not null && building.Position.DistanceTo(p) > 0.3 ? building.Position - p : default;
            var facing = PersonAnimator.FacingOf(dir, view.Facing);

            // Going in: fade out at the door; coming out: fade in there and walk off. Rest at home
            // names no building in its step; it leaves the windows dark unless the hearth burns.
            var asleep = action.Inside && step?.Building is null;
            view.Door = view.Door.Next(!action.Inside ? null : step?.Building ?? s.Home, moving, dt);
            // Not yet through the door of an opened room.
            if (_leaving.Contains(s.Id.Value)) view.Door = view.Door with { Presence = 0 };
            if (!asleep && view.Door.Building is { } inside) _occupied.Add(inside);

            if (moving) view.TargetOffset = default;
            var ease = Math.Min(1, dt * 3);
            view.Offset += (view.TargetOffset - view.Offset) * ease;
            view.Position = Units.ToScreen(p + view.Offset);
            view.Lying = s.Activity is SettlerActivity.AwaitingHelp or SettlerActivity.BeingCarried;
            // Just in front of its bearer, so it is drawn over the arms.
            view.InArms = s.Carrier is { } bearerId && _settlers.TryGetValue(bearerId, out _);
            if (view.InArms) view.Position = _settlers[s.Carrier!.Value].Position + new Vector2(0, 0.1f);

            var anim = look.Animation(view.Person.Race, look.AnimationNames[action.Anim]);
            var frame = PersonAnimator.Frame(anim, moving, view.Walked, gameTime, view.Person.Phase);
            if (Sounds is { } sounds)
            {
                var name = look.AnimationNames[action.Anim];
                // The tool lands: heard with the picture, more softly from behind closed doors.
                if (!moving && action.Anim == view.Action.Anim && sounds.Look.Blow(name, building?.DefId) is { } blow
                    && SoundScene.Passed(view.Frame, frame, blow.Frame, anim.FrameCount))
                    sounds.Frame.Cues.Add(new SoundCue(blow.Sound, p, s.Id.Value, action.Inside ? sounds.Look.Indoors : 1));
                if (Hums(s, building, sounds.Look)) sounds.Frame.People.Add(p);
            }
            view.SetPose(action, frame, facing, (float)view.Presence, simplified);
            // In an opened room everyone inside has a place of their own (stage R11d). Between two jobs
            // the last indoor work goes on, so nobody jumps about.
            if (view.Door.Building is { } roomId && _buildings.TryGetValue(roomId, out var roomView) && roomView.Open > 0 && world.GetState(roomId) is { } home)
            {
                if (action.Inside || view.RoomAction is null || view.RoomAction.Value.Building != roomId)
                    view.RoomAction = (roomId, action, asleep && SunHeight < 0);
                var (_, act, sleeps) = view.RoomAction.Value;
                var person = view.Person;
                if (!_roomGuests.TryGetValue(roomId, out var list)) _roomGuests[roomId] = list = [];
                list.Add(new RoomGuest(s.Id.Value, act.Room, act.Room == RoomTask.Work ? home.Workers.IndexOf(s.Id) : home.Residents.Where(id => world.GetSettler(id) is not { Nursed: true }).ToList().IndexOf(s.Id), sleeps,
                    look.HeightOf(person) / look.FigureScale, person.Tint(TintKey.Skin), person.Tint(TintKey.Hair)));
            }
            else view.RoomAction = null;

            // Settlers hiding in buildings and soldiers in towers are not on the map.
            view.Visible = !s.Sheltered && view.Presence > 0;
            // By night people walking outdoors carry a torch (stage R8); soldiers on watch too.
            view.Torch = view.Visible && torches && !simplified && moving && view.Presence > 0.99 && _visuals.Light.Carries(LightKind.Torch, (ulong)s.Id.Value);
            if (view.Torch) _torches.Add((p, (ulong)s.Id.Value));
            if (view.Visible) visible++;
            view.Soldier = s.Soldier is { } soldier ? world.Defs.Unit(soldier.Unit) is { Label.Length: > 0 } unit ? unit.Label : soldier.Unit[..1] : null;
            view.Sick = s.Disease is not null || s.Wound is not null;
            view.Health = (float)s.Health;
        }
        VisibleSettlerCount = visible;
        SyncRooms(world, gameTime, simplified, zoom);
        if (findHidden)
        {
            var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            FindHiddenPeople();
            HiddenPeopleMs += System.Diagnostics.Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        }
        if (_xray.Count + _xray.Foes.Count > 0) _xray.RedrawFigures();
        PeopleSyncMs += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    /// <summary>Hears the world (null = nobody listens).</summary>
    public SoundView? Sounds { get; set; }
    /// <summary>A menu covers the game: time stands though the clock is not paused.</summary>
    public bool Halted { get; set; }

    /// <summary>Awake and out of doors, or a guest of a loud house: part of the hum of the village.</summary>
    private static bool Hums(Settler s, Building? building, SoundLook look) =>
        !s.Sheltered && s.Activity is not (SettlerActivity.Resting or SettlerActivity.Recovering or SettlerActivity.Fading or SettlerActivity.BeingCarried or SettlerActivity.AwaitingHelp)
        && (s.CurrentStep?.Kind != StepKind.Produce || building is not null && look.LoudHouses.Contains(building.DefId));

    /// <summary>From this cold on (0..1, <see cref="SeasonView.Cold"/>) people who come in warm themselves first.</summary>
    private const double ColdOutside = 0.5;
    /// <summary>People still on their way out of an opened room.</summary>
    private readonly HashSet<long> _leaving = [];
    private readonly Dictionary<BuildingId, List<RoomGuest>> _roomGuests = [];
    private readonly Dictionary<BuildingId, (long Tick, RoomStocks Stocks)> _roomStocks = [];

    /// <summary>
    /// Opened rooms (stage R11d): the people inside at their places, the real stocks on the shelves,
    /// the fire. A home's fire burns while the simulation burns its firewood; the simulation knows no
    /// fuel of forges, ovens and public rooms, so theirs burn while somebody is in.
    /// </summary>
    private void SyncRooms(GameWorld world, double gameTime, bool simplified, float zoom)
    {
        var look = PeopleSprites.Look;
        var tick = _sim.Clock.CurrentTick;
        PersonAction? idle = new PersonAction(look.AnimationIndex("idle"), null, null, true);
        _leaving.Clear();
        foreach (var (id, view) in _buildings)
        {
            if (view.Open <= 0 || world.GetState(id) is not { } state)
            {
                _roomStocks.Remove(id);
                continue;
            }
            if (!_roomStocks.TryGetValue(id, out var stocks) || stocks.Tick != tick) _roomStocks[id] = stocks = (tick, RoomStock.Read(world, id));
            IReadOnlyList<RoomGuest> guests = _roomGuests.TryGetValue(id, out var list) ? list : [];
            var shown = RoomOverride?.Invoke(id);
            if (shown is { } o) (guests, stocks.Stocks) = (o.Guests, o.Stocks);
            var home = world.Defs.Building(view.Def.Id).Beds > 0;
            view.SetRoom([.. guests], stocks.Stocks, state.Fire <= 0 && (home ? world.HearthBurns(id, tick) : guests.Count > 0) || ForcedLit.Contains(id),
                Season.Cold >= ColdOutside, key => _settlers.ContainsKey(new SettlerId((int)key)));
            view.MoveAbout(gameTime);
            _leaving.UnionWith(view.Leaving);
            var light = RoomLight(view.Lit);
            var walk = look.AnimationIndex("walk");
            foreach (var (key, person) in view.People)
            {
                if (!_settlers.TryGetValue(new SettlerId((int)key), out var s) || (shown?.Actions.TryGetValue(key, out var forced) == true ? forced : s.RoomAction?.Action ?? (_leaving.Contains(key) ? idle : null)) is not { } action) continue;
                var place = person.Place;
                if (person.Walked is not null)
                    action = action with { Anim = person.Load is null ? walk : look.AnimationIndex("carry"), Tool = null, Cargo = person.Load is { } load ? look.Prop(look.CargoProp(load)) : null };
                else if (place.Seat && action.Seated >= 0) action = action with { Anim = action.Seated };
                else if (place.Pose is { } pose && look.AnimationIndex(pose) is >= 0 and var anim) action = action with { Anim = anim, Tool = null };
                var frame = PersonAnimator.Frame(look.Animation(s.Person.Race, look.AnimationNames[action.Anim]), person.Walked is not null, person.Walked ?? 0, gameTime, s.Person.Phase);
                person.Show(s, action, frame, PersonAnimator.FacingOf(person.Facing, (Facing)(int)(key % 2)), shown is null ? 1 - (float)s.Presence : 1, simplified, light, zoom);
            }
        }
    }

    /// <summary>Forces who and what is in a room (showcase only).</summary>
    public Func<BuildingId, (IReadOnlyList<RoomGuest> Guests, IReadOnlyDictionary<long, PersonAction> Actions, RoomStocks Stocks)?>? RoomOverride { get; set; }

    /// <summary>What a lit room adds to the light of the night, as building.gdshader does for its walls.</summary>
    private Color RoomLight(bool lit)
    {
        var a = PeopleSprites.Ambient;
        if (!lit)
        {
            var dim = (float)(_atmosphere.Light.Glow * _visuals.Interiors.Cutaway.Night);
            float Pale(float light, float ambient) => 1 + (light * 0.8f / Math.Max(ambient, 0.05f) - 1) * dim;
            return new Color(Pale(0.78f, a.R), Pale(0.86f, a.G), Pale(1, a.B));
        }
        var glow = (float)_atmosphere.Light.Glow * 0.75f;
        var w = _visuals.Light.Source(LightKind.Window).Colour;
        float Mix(double window, float ambient) => 1 + (((float)window * 0.55f + 0.45f) * 0.95f / Math.Max(ambient, 0.05f) - 1) * glow;
        return new Color(Mix(w.R, a.R), Mix(w.G, a.G), Mix(w.B, a.B));
    }

    /// <summary>
    /// People hidden by what is drawn after them (nearer the camera): buildings by their drawn
    /// silhouette, trees and bushes by the opaque pixels of their sprites. A person counts as
    /// hidden when most of the figure is covered (<see cref="FigureCover"/>); their pale shapes are
    /// drawn over everything. Everybody is checked (the camera may move while the game is paused).
    /// </summary>
    private void FindHiddenPeople()
    {
        _hiddenPeople.Clear();
        _xray.Begin();
        // Screen boxes of the buildings' outlines, once per tick (most are nowhere near a given person).
        _buildingBoxes.Clear();
        foreach (var b in _buildings.Values)
        {
            if (b.Ghost != GhostState.None || b.Silhouette.Count == 0) continue;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var q in b.Silhouette)
            {
                minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
            }
            _buildingBoxes.Add((b, minX, minY, maxX, maxY));
        }
        foreach (var v in _settlers.Values)
        {
            if (!v.Visible || v.Alpha < 0.5f || !Hidden(v.Position, v.FigureHeight, Units.ToPixels(PeopleSprites.Look.RadiusOf(v.Person)) * 0.8f)) continue;
            _hiddenPeople.Add(v);
            _xray.Add(v, _coverHulls, _coverPlants);
        }
        foreach (var v in _enemies.Values)
            if (Hidden(v.Position, v.FigureHeight, v.HalfWidth * 0.62f)) _xray.Add(v, _coverHulls, _coverPlants);
        _xray.End();

        bool Hidden(Vector2 foot, float height, float half)
        {
            var footV = new Vec2(foot.X, foot.Y);

            // What may cover the figure: buildings sorted after it, and plants whose band is.
            _coverBuildings.Clear();
            foreach (var (b, minX, minY, maxX, maxY) in _buildingBoxes)
                if (b.Position.Y > foot.Y && maxX >= foot.X - half && minX <= foot.X + half && maxY >= foot.Y - height && minY <= foot.Y)
                    _coverBuildings.Add(b);
            _coverPlants.Clear();
            _plantScratch.Clear();
            _flora.StandingCovering(new Rect2(foot.X - half, foot.Y - height, 2 * half, height), _plantScratch);
            foreach (var p in _plantScratch)
                if (FloraView.SortY(p) > foot.Y && _flora.ShowsNow(p)) _coverPlants.Add(p);
            if (_coverBuildings.Count == 0 && _coverPlants.Count == 0) return false;
            var covered = FigureCover.Count(footV, half, height, Covered);
            if (covered < FigureCover.Needed) return false;
            _coverHulls.Clear();
            foreach (var b in _coverBuildings) _coverHulls.Add(b.Silhouette);
            return true;
        }

        bool Covered(Vec2 at)
        {
            foreach (var b in _coverBuildings)
                if (Settlement.Presentation.Iso.ScreenGeometry.ConvexContains(b.Silhouette, at)) return true;
            foreach (var p in _coverPlants)
                if (FigureCover.PlantAlphaAt(_flora.Atlas, p, Units.Iso, at, _flora.LeafOf(p)) > 0.5) return true;
            return false;
        }
    }

    private readonly List<BuildingView> _coverBuildings = new();
    private readonly List<(BuildingView View, double MinX, double MinY, double MaxX, double MaxY)> _buildingBoxes = new();
    private readonly List<IReadOnlyList<Vec2>> _coverHulls = new();
    private readonly List<Settlement.Presentation.Flora.FloraInstance> _coverPlants = new();
    private readonly List<Settlement.Presentation.Flora.FloraInstance> _plantScratch = new();

    /// <summary>Spreads people standing on one spot (workers at a door, a queue at a well) into free places nearby. Once per tick.</summary>
    private void SpreadCrowds(GameWorld world)
    {
        _crowd.Clear();
        _crowdViews.Clear();
        foreach (var s in world.Settlers)
        {
            if (!_settlers.TryGetValue(s.Id, out var view) || s.Sheltered) continue;
            var still = s.Position.DistanceTo(s.PreviousPosition) <= 1e-6 && view.Presence > 0.5;
            _crowd.Add(new CrowdLayout.Person(s.Id.Value, s.Position, PeopleSprites.Look.RadiusOf(view.Person), still));
            _crowdViews.Add(view);
        }
        var offsets = _crowdLayout.Spread(_crowd, world.Nav.IsWalkable, world.Nav.Version);
        var spread = 0;
        for (var i = 0; i < offsets.Length; i++)
        {
            _crowdViews[i].TargetOffset = offsets[i];
            if (offsets[i] != default) spread++;
        }
        CrowdSpread = spread;
    }
}
