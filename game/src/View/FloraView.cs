using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Aabb = Settlement.Core.Geometry.Aabb;
using Settlement.Game.Bridge;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Roads;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Draws the natural objects without a node per plant. The map is cut into square tiles whose
/// plants are scattered once (in parallel) and cached; standing objects (trees, bushes, rocks) go
/// into thin depth bands, one MultiMesh each, sorted with buildings and people in the object
/// layer; ground flora and shadows are one MultiMesh per tile under the objects. A change of a
/// cell, a building or a road re-scatters only the tiles it touches.
/// </summary>
public partial class FloraView : Node2D
{
    /// <summary>Tile side in metres.</summary>
    public const double TileSize = 32;
    /// <summary>Depth band width in metres of (x + y): the sorting error against buildings is at most half of it.</summary>
    public const double BandWidth = 3;
    /// <summary>Ground flora is hidden below this camera zoom (a blade of grass is under a pixel there).</summary>
    public const float GroundFloraMinZoom = 1.4f;

    /// <summary>Plant shadows are a pixel or two below this zoom: not drawn.</summary>
    public const float ShadowMinZoom = 0.45f;

    private const int Stride = 16; // Transform2D (8) + colour (4) + custom (4)

    private TerrainMap _map = null!;
    private FloraLook _look = null!;
    private FloraScatter _scatter = null!;
    private FloraAtlas _atlas = null!;
    private FloraObstacles _obstacles = FloraObstacles.None;
    private int _tilesX;
    private int _tilesY;
    private List<FloraInstance>[] _tiles = [];
    private long[] _tileObstacleSignature = [];
    private readonly SortedSet<int> _dirtyTiles = [];
    private readonly SortedSet<int> _dirtyBands = [];
    private MultiMeshInstance2D[] _bands = [];
    private MultiMeshInstance2D[] _groundTiles = [];
    private MultiMeshInstance2D[] _shadowTiles = [];
    private Node2D _groundRoot = null!;
    private Node2D _shadowRoot = null!;
    private Node2D _standingRoot = null!;
    private ArrayMesh _quad = null!;
    private ShaderMaterial _material = null!;
    private ShaderMaterial _shadowMaterial = null!;
    private int[] _bodyRect = [];
    private int[] _shadowRect = [];
    private int[] _firstSprite = [];

    public FloraAtlas Atlas => _atlas;
    public FloraScatter Scatter => _scatter;
    public int TileCount => _tiles.Length;
    public int BandCount => _bands.Length;
    /// <summary>All plants currently cached (standing and ground).</summary>
    public int InstanceCount => _tiles.Sum(t => t.Count);
    public int StandingCount => _bands.Sum(b => b.Multimesh?.InstanceCount ?? 0);
    public int GroundCount => _groundTiles.Sum(b => b.Multimesh?.InstanceCount ?? 0);
    public double AtlasMilliseconds { get; private set; }
    public double ScatterMilliseconds { get; private set; }
    /// <summary>How many times a tile was re-scattered after the first build (for the automated test).</summary>
    public int TileRebuilds { get; private set; }
    public bool GroundFloraVisible => _groundRoot.Visible;

    /// <summary>
    /// Creates the flora under three parents: ground flora and shadows go under the objects,
    /// standing objects into the y-sorted object layer.
    /// </summary>
    public void Attach(Node2D groundParent, Node2D objectParent)
    {
        _groundRoot = new Node2D { Name = "FloraGround" };
        _shadowRoot = new Node2D { Name = "FloraShadows" };
        _standingRoot = new Node2D { Name = "Flora", YSortEnabled = true };
        groundParent.AddChild(_groundRoot);
        groundParent.AddChild(_shadowRoot);
        objectParent.AddChild(_standingRoot);
    }

    public void Build(TerrainMap map, DefDatabase defs, FloraLook look, TerrainPainter painter, ulong seed)
    {
        _map = map;
        _look = look;
        var clock = Stopwatch.StartNew();
        _atlas = FloraSprites.Paint(look, Units.Iso, seed);
        AtlasMilliseconds = clock.Elapsed.TotalMilliseconds;
        _scatter = new FloraScatter(map, defs, look, painter, seed);
        _obstacles = FloraObstacles.None;
        TileRebuilds = 0;

        BuildMaterials();
        foreach (var n in _bands) n.QueueFree();
        foreach (var n in _groundTiles) n.QueueFree();
        foreach (var n in _shadowTiles) n.QueueFree();

        _tilesX = (int)Math.Ceiling(map.WorldWidth / TileSize);
        _tilesY = (int)Math.Ceiling(map.WorldHeight / TileSize);
        _tiles = new List<FloraInstance>[_tilesX * _tilesY];
        _tileObstacleSignature = new long[_tiles.Length];
        _groundTiles = new MultiMeshInstance2D[_tiles.Length];
        _shadowTiles = new MultiMeshInstance2D[_tiles.Length];
        for (var i = 0; i < _tiles.Length; i++)
        {
            _groundTiles[i] = NewInstance($"Ground{i}", _material, _groundRoot);
            _shadowTiles[i] = NewInstance($"Shadow{i}", _shadowMaterial, _shadowRoot);
        }
        var bands = (int)Math.Ceiling((map.WorldWidth + map.WorldHeight) / BandWidth);
        _bands = new MultiMeshInstance2D[bands];
        for (var k = 0; k < bands; k++)
        {
            _bands[k] = NewInstance($"Band{k}", _material, _standingRoot);
            // The y-sort key is the screen Y of the band's middle depth.
            _bands[k].Position = new Vector2(0, (float)((k + 0.5) * BandWidth / 2 * Units.PixelsPerMetre));
        }

        clock.Restart();
        _dirtyTiles.Clear();
        _dirtyBands.Clear();
        for (var i = 0; i < _tiles.Length; i++) _dirtyTiles.Add(i);
        Flush();
        ScatterMilliseconds = clock.Elapsed.TotalMilliseconds;
        TileRebuilds = 0;
    }

    /// <summary>Switches the three flora layers (benchmark breakdown).</summary>
    public void SetLayersVisible(bool standing, bool ground, bool shadows)
    {
        _standingRoot.Visible = standing;
        _groundEnabled = ground;
        _shadowsEnabled = shadows;
    }

    private bool _groundEnabled = true;
    private bool _shadowsEnabled = true;

    /// <summary>Colours every plant like the season tints the ground.</summary>
    public void Tint(Color colour)
    {
        _groundRoot.Modulate = colour;
        _standingRoot.Modulate = colour;
    }

    /// <summary>A cell changed (forest cut, deposit used up): its tiles are re-scattered on the next frame.</summary>
    public void CellChanged(int x, int y)
    {
        if (_scatter is null) return;
        _scatter.CellChanged(x, y);
        MarkTiles(_scatter.AffectedRect(x, y));
    }

    /// <summary>
    /// Buildings or roads changed: plants keep clear of the new shapes. Only tiles whose set of
    /// nearby shapes changed are re-scattered.
    /// </summary>
    public void SetObstacles(IReadOnlyList<OrientedRect> footprints, RoadNetworkShape? roads)
    {
        if (_scatter is null) return;
        _obstacles = new FloraObstacles(footprints, roads);
        var signature = new long[_tiles.Length];
        void Add(Aabb b, long hash)
        {
            var m = FloraObstacles.MaxClearance;
            var tx0 = Math.Max(0, (int)Math.Floor((b.MinX - m) / TileSize));
            var ty0 = Math.Max(0, (int)Math.Floor((b.MinY - m) / TileSize));
            var tx1 = Math.Min(_tilesX - 1, (int)Math.Floor((b.MaxX + m) / TileSize));
            var ty1 = Math.Min(_tilesY - 1, (int)Math.Floor((b.MaxY + m) / TileSize));
            for (var ty = ty0; ty <= ty1; ty++)
            for (var tx = tx0; tx <= tx1; tx++)
                signature[ty * _tilesX + tx] += hash;
        }
        foreach (var f in footprints)
            Add(f.Bounds(), Hash(f.Center.X, f.Center.Y, f.Width * 7 + f.Depth * 13 + f.Rotation * 101));
        if (roads is not null)
        {
            foreach (var path in roads.Paths)
                for (var i = 1; i < path.Points.Count; i++)
                {
                    var a = path.Points[i - 1];
                    var b = path.Points[i];
                    var h = path.Width / 2;
                    Add(new Aabb(Math.Min(a.X, b.X) - h, Math.Min(a.Y, b.Y) - h, Math.Max(a.X, b.X) + h, Math.Max(a.Y, b.Y) + h),
                        Hash(a.X + b.X * 3, a.Y + b.Y * 5, path.Width));
                }
            foreach (var j in roads.Junctions)
                Add(new Aabb(j.Centre.X - j.Radius, j.Centre.Y - j.Radius, j.Centre.X + j.Radius, j.Centre.Y + j.Radius),
                    Hash(j.Centre.X, j.Centre.Y, j.Radius));
        }
        for (var i = 0; i < _tiles.Length; i++)
        {
            if (signature[i] == _tileObstacleSignature[i]) continue;
            _tileObstacleSignature[i] = signature[i];
            _dirtyTiles.Add(i);
        }
    }

    public override void _Process(double delta)
    {
        if (_scatter is null) return;
        if (_dirtyTiles.Count > 0) Flush();
        // Grass and flowers vanish into the ground colour when zoomed out: skip drawing them.
        var zoom = GetViewport()?.GetCamera2D()?.Zoom.X ?? 1f;
        _groundRoot.Visible = _groundEnabled && zoom >= GroundFloraMinZoom;
        _shadowRoot.Visible = _shadowsEnabled && zoom >= ShadowMinZoom;
    }

    /// <summary>Re-scatters the dirty tiles (in parallel) and rebuilds the bands they reach.</summary>
    public void Flush()
    {
        if (_dirtyTiles.Count == 0) return;
        var dirty = _dirtyTiles.ToArray();
        _dirtyTiles.Clear();
        var obstacles = _obstacles;
        var results = new List<FloraInstance>[dirty.Length];
        Parallel.For(0, dirty.Length, k =>
        {
            var i = dirty[k];
            var tx = i % _tilesX;
            var ty = i / _tilesX;
            var list = new List<FloraInstance>();
            _scatter.Scatter(tx * TileSize, ty * TileSize, (tx + 1) * TileSize, (ty + 1) * TileSize, list, obstacles);
            results[k] = list;
        });
        for (var k = 0; k < dirty.Length; k++)
        {
            var i = dirty[k];
            if (_tiles[i] is not null) TileRebuilds++;
            _tiles[i] = results[k];
            FillTile(i);
            var tx = i % _tilesX;
            var ty = i / _tilesX;
            var first = (int)Math.Floor((tx + ty) * TileSize / BandWidth);
            var last = (int)Math.Floor((tx + ty + 2) * TileSize / BandWidth);
            for (var b = first; b <= Math.Min(_bands.Length - 1, last); b++) _dirtyBands.Add(b);
        }
        foreach (var b in _dirtyBands) FillBand(b);
        _dirtyBands.Clear();
    }

    /// <summary>Plants cached for a world rectangle (tests and the showcase).</summary>
    public IEnumerable<FloraInstance> InstancesIn(Aabb area)
    {
        var tx0 = Math.Max(0, (int)Math.Floor(area.MinX / TileSize));
        var ty0 = Math.Max(0, (int)Math.Floor(area.MinY / TileSize));
        var tx1 = Math.Min(_tilesX - 1, (int)Math.Floor(area.MaxX / TileSize));
        var ty1 = Math.Min(_tilesY - 1, (int)Math.Floor(area.MaxY / TileSize));
        for (var ty = ty0; ty <= ty1; ty++)
        for (var tx = tx0; tx <= tx1; tx++)
            foreach (var p in _tiles[ty * _tilesX + tx])
                if (area.Contains(p.Position)) yield return p;
    }

    private void FillTile(int i)
    {
        var ground = new List<FloraInstance>();
        var standing = new List<FloraInstance>();
        foreach (var p in _tiles[i])
            (_look.Species[p.Species].Layer == FloraLayer.Ground ? ground : standing).Add(p);
        ground.Sort((a, b) => (a.X + a.Y).CompareTo(b.X + b.Y));
        Fill(_groundTiles[i], ground, Vector2.Zero, shadow: false);
        Fill(_shadowTiles[i], standing, Vector2.Zero, shadow: true);
    }

    private void FillBand(int b)
    {
        var d0 = b * BandWidth;
        var d1 = d0 + BandWidth;
        var list = new List<FloraInstance>();
        // Tiles whose depth range (x + y) overlaps the band: tx + ty within the band's reach.
        var sMin = (int)Math.Floor(d0 / TileSize) - 1;
        var sMax = (int)Math.Floor(d1 / TileSize);
        for (var s = Math.Max(0, sMin); s <= sMax; s++)
        for (var tx = Math.Max(0, s - _tilesY + 1); tx <= Math.Min(_tilesX - 1, s); tx++)
        {
            var tile = _tiles[(s - tx) * _tilesX + tx];
            if (tile is null) continue;
            foreach (var p in tile)
            {
                var d = p.X + p.Y;
                if (d < d0 || d >= d1 || _look.Species[p.Species].Layer != FloraLayer.Standing) continue;
                list.Add(p);
            }
        }
        list.Sort((a, c) =>
        {
            var o = (a.X + a.Y).CompareTo(c.X + c.Y);
            return o != 0 ? o : a.X.CompareTo(c.X);
        });
        Fill(_bands[b], list, _bands[b].Position, shadow: false);
    }

    private void Fill(MultiMeshInstance2D node, List<FloraInstance> list, Vector2 origin, bool shadow)
    {
        var mm = node.Multimesh;
        var count = 0;
        var buffer = new float[list.Count * Stride];
        foreach (var p in list)
        {
            var sp = _look.Species[p.Species];
            var sprite = _atlas.Sprite(p.Species, p.Variant);
            var rect = shadow ? sprite.Shadow : sprite.Body;
            if (rect.IsEmpty) continue;
            var rectIndex = shadow ? _shadowRect[SpriteId(p)] : _bodyRect[SpriteId(p)];
            var s = p.Scale / (float)rect.PixelsPerScreenPixel;
            var w = rect.Width * s;
            var h = rect.Height * s;
            var foot = Units.ToScreen(p.Position) - origin;
            var flip = p.Flip && !shadow;
            var ax = (float)rect.AnchorX * s;
            var ay = (float)rect.AnchorY * s;
            var o = count * Stride;
            // Transform2D rows: (x.x, y.x, 0, origin.x), (x.y, y.y, 0, origin.y).
            buffer[o] = flip ? -w : w;
            buffer[o + 1] = 0;
            buffer[o + 2] = 0;
            buffer[o + 3] = flip ? foot.X + ax : foot.X - ax;
            buffer[o + 4] = 0;
            buffer[o + 5] = h;
            buffer[o + 6] = 0;
            buffer[o + 7] = foot.Y - ay;
            var tint = 1 + p.Tint * 0.09f;
            buffer[o + 8] = tint;
            buffer[o + 9] = tint;
            buffer[o + 10] = tint * (1 - p.Tint * 0.02f);
            buffer[o + 11] = 1;
            buffer[o + 12] = rectIndex;
            buffer[o + 13] = (float)sp.Sway;
            buffer[o + 14] = (p.Bits & 0xFFFF) / 65536f;
            buffer[o + 15] = (int)sp.Season;
            count++;
        }
        mm.InstanceCount = count;
        if (count > 0)
        {
            if (count * Stride != buffer.Length) Array.Resize(ref buffer, count * Stride);
            mm.Buffer = buffer;
        }
        node.Visible = count > 0;
    }

    private int SpriteId(FloraInstance p) => _firstSprite[p.Species] + p.Variant;

    private void BuildMaterials()
    {
        _quad = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        arrays[(int)Mesh.ArrayType.TexUV] = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        _quad.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        var image = Image.CreateFromData(_atlas.Width, _atlas.Height, false, Image.Format.Rgba8, _atlas.Rgba);
        image.GenerateMipmaps();
        var mask = Image.CreateFromData(_atlas.Width, _atlas.Height, false, Image.Format.Rg8, _atlas.Mask);
        mask.GenerateMipmaps();

        // Rect table: bodies first, then shadows; the shader looks rects up by index.
        var rects = new List<Vector4>();
        _bodyRect = new int[_atlas.Sprites.Count];
        _shadowRect = new int[_atlas.Sprites.Count];
        _firstSprite = new int[_look.Species.Count];
        for (var k = 0; k < _atlas.Sprites.Count; k++)
        {
            var sp = _atlas.Sprites[k];
            if (sp.Variant == 0) _firstSprite[sp.Species] = k;
            _bodyRect[k] = rects.Count;
            rects.Add(Normalised(sp.Body));
            _shadowRect[k] = -1;
            if (sp.Shadow.IsEmpty) continue;
            _shadowRect[k] = rects.Count;
            rects.Add(Normalised(sp.Shadow));
        }
        if (rects.Count > 256) throw new InvalidOperationException($"Flora atlas has {rects.Count} drawings; the shader holds 256.");
        while (rects.Count < 256) rects.Add(Vector4.Zero);

        var shader = GD.Load<Shader>("res://shaders/flora.gdshader");
        _material = new ShaderMaterial { Shader = shader };
        _material.SetShaderParameter("atlas", ImageTexture.CreateFromImage(image));
        _material.SetShaderParameter("mask", ImageTexture.CreateFromImage(mask));
        _material.SetShaderParameter("rects", rects.ToArray());
        _material.SetShaderParameter("atlas_size", new Vector2(_atlas.Width, _atlas.Height));
        _shadowMaterial = (ShaderMaterial)_material.Duplicate();
        _shadowMaterial.SetShaderParameter("shadow", 0.32f);
        _shadowMaterial.SetShaderParameter("min_pixels", 4f);
    }

    private Vector4 Normalised(AtlasRect r) =>
        new((float)r.X / _atlas.Width, (float)r.Y / _atlas.Height, (float)r.Width / _atlas.Width, (float)r.Height / _atlas.Height);

    private MultiMeshInstance2D NewInstance(string name, ShaderMaterial material, Node parent)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = _quad,
        };
        var node = new MultiMeshInstance2D { Name = name, Multimesh = mm, Material = material, Visible = false };
        parent.AddChild(node);
        return node;
    }

    private void MarkTiles(Aabb r)
    {
        var tx0 = Math.Max(0, (int)Math.Floor(r.MinX / TileSize));
        var ty0 = Math.Max(0, (int)Math.Floor(r.MinY / TileSize));
        var tx1 = Math.Min(_tilesX - 1, (int)Math.Floor(r.MaxX / TileSize));
        var ty1 = Math.Min(_tilesY - 1, (int)Math.Floor(r.MaxY / TileSize));
        for (var ty = ty0; ty <= ty1; ty++)
        for (var tx = tx0; tx <= tx1; tx++)
            _dirtyTiles.Add(ty * _tilesX + tx);
    }

    private static long Hash(double a, double b, double c)
    {
        var h = (long)Math.Round(a * 1000) * 0x9E3779B1L ^ (long)Math.Round(b * 1000) * 0x85EBCA77L ^ (long)Math.Round(c * 1000) * 0xC2B2AE3DL;
        return h ^ (h >> 29);
    }
}
