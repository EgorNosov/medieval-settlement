using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Presentation.Noise;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// The ground: a texture baked by <see cref="TerrainPainter"/> (natural biome borders, coasts and
/// relief from the cells and the seed), drawn in the ground layer with mipmaps and a fine detail
/// shader. Cells changed by the simulation are re-baked in small rectangles, at most a few times a
/// second. A child overlay marks harvestable deposits with dots in the resource's colour.
/// </summary>
public partial class TerrainView : Sprite2D
{
    /// <summary>Overlay texels per cell side; the centre texel of each cell carries the dot.</summary>
    private const int DepositScale = 5;
    /// <summary>Seconds between re-bakes of changed cells.</summary>
    private const double RebakeInterval = 0.25;

    private TerrainMap _map = null!;
    private TerrainPainter _painter = null!;
    private Color[] _resourceColours = [];
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private Image _depositImage = null!;
    private ImageTexture _depositTexture = null!;
    private Sprite2D _deposits = null!;
    private readonly List<(int X, int Y)> _dirtyCells = [];
    private bool _dirtyAll;
    private bool _depositsDirty;
    private double _sinceRebake;
    private ulong _jitterSeed;
    private float _detail = -1;

    /// <summary>Painter of the current map (texel colours for checks and screenshots).</summary>
    public TerrainPainter Painter => _painter;
    /// <summary>Size of the baked ground texture in texels.</summary>
    public Vector2I TextureSize => new(_image.GetWidth(), _image.GetHeight());
    /// <summary>Time the last full bake took.</summary>
    public double BakeMilliseconds { get; private set; }
    /// <summary>Partial re-bakes done after cell changes (for the automated test).</summary>
    public int Rebakes { get; private set; }

    public void Build(TerrainMap map, DefDatabase defs, TerrainLook look, ulong seed)
    {
        _map = map;
        _painter = new TerrainPainter(map, defs, look, seed);
        _jitterSeed = seed * 31 + 7;
        _resourceColours = new Color[defs.Resources.Count];
        for (var i = 0; i < _resourceColours.Length; i++) _resourceColours[i] = Units.ParseColour(defs.Resources[i].Color);
        _dirtyCells.Clear();
        _dirtyAll = false;

        var clock = Stopwatch.StartNew();
        var w = _painter.TextureWidth;
        var h = _painter.TextureHeight;
        var rgb = new byte[w * h * 3];
        _painter.Bake(0, 0, w, h, rgb);
        _image = Image.CreateFromData(w, h, false, Image.Format.Rgb8, rgb);
        _texture = ImageTexture.CreateFromImage(WithMipmaps(_image));
        BakeMilliseconds = clock.Elapsed.TotalMilliseconds;

        Texture = _texture;
        Centered = false;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        var s = Units.ToPixels(map.CellSize) / _painter.TexelsPerCell;
        Scale = new Vector2(s, s);
        var shader = GD.Load<Shader>("res://shaders/terrain_detail.gdshader");
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("texels", new Vector2(w, h));
        Material = material;
        _detail = -1;

        _depositImage = Image.CreateEmpty(map.Width * DepositScale, map.Height * DepositScale, false, Image.Format.Rgba8);
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
            _depositImage.SetPixel(x * DepositScale + JitterX(x, y), y * DepositScale + JitterY(x, y), DepositColour(x, y));
        if (_deposits is null)
        {
            _deposits = new Sprite2D { Name = "Deposits", Centered = false, TextureFilter = TextureFilterEnum.Nearest };
            AddChild(_deposits);
        }
        _depositTexture = ImageTexture.CreateFromImage(_depositImage);
        _deposits.Texture = _depositTexture;
        // The parent scales texels to pixels; deposit texels are a third of a cell.
        var ds = (float)_painter.TexelsPerCell / DepositScale;
        _deposits.Scale = new Vector2(ds, ds);
    }

    public bool ShowDeposits
    {
        get => _deposits?.Visible ?? false;
        set { if (_deposits is not null) _deposits.Visible = value; }
    }

    /// <summary>Queues a cell for re-baking after its terrain or deposit changed.</summary>
    public void UpdateCell(int x, int y)
    {
        _depositImage.SetPixel(x * DepositScale + JitterX(x, y), y * DepositScale + JitterY(x, y), DepositColour(x, y));
        _depositsDirty = true;
        if (_painter.CellChanged(x, y)) _dirtyAll = true;
        else _dirtyCells.Add((x, y));
    }

    /// <summary>Remaining amount visible on screen for the cell (for the automated test).</summary>
    public float DepositAlphaAt(int x, int y) =>
        _depositImage.GetPixel(x * DepositScale + JitterX(x, y), y * DepositScale + JitterY(x, y)).A;

    // TEMP: deposits are dots until stage R3 draws trees, rocks and bushes. Each dot sits on a
    // seeded random spot inside its cell, so the dots do not line up into the cell grid.
    private int JitterX(int x, int y) => (int)(LatticeHash.Hash(x, y, _jitterSeed) % DepositScale);
    private int JitterY(int x, int y) => (int)(LatticeHash.Hash(x, y, _jitterSeed + 1) % DepositScale);

    /// <summary>Applies queued cell changes now (normally done in <see cref="_Process"/>).</summary>
    public void FlushChanges()
    {
        if (_depositsDirty)
        {
            _depositTexture.Update(_depositImage);
            _depositsDirty = false;
        }
        if (!_dirtyAll && _dirtyCells.Count == 0) return;

        if (_dirtyAll)
        {
            var w = _painter.TextureWidth;
            var h = _painter.TextureHeight;
            var rgb = new byte[w * h * 3];
            _painter.Bake(0, 0, w, h, rgb);
            _image = Image.CreateFromData(w, h, false, Image.Format.Rgb8, rgb);
        }
        else
        {
            foreach (var (cx, cy) in _dirtyCells)
            {
                var (x, y, w, h) = _painter.TexelRectAround(cx, cy);
                var rgb = new byte[w * h * 3];
                _painter.Bake(x, y, w, h, rgb);
                var patch = Image.CreateFromData(w, h, false, Image.Format.Rgb8, rgb);
                _image.BlitRect(patch, new Rect2I(0, 0, w, h), new Vector2I(x, y));
            }
        }
        _texture.Update(WithMipmaps(_image));
        _dirtyCells.Clear();
        _dirtyAll = false;
        Rebakes++;
    }

    public override void _Process(double delta)
    {
        if (_painter is null) return;
        // Grain only when a texel covers a few screen pixels.
        var texelPixels = GetGlobalTransformWithCanvas().X.Length();
        var detail = Mathf.Clamp((texelPixels - 2f) / 3f, 0f, 1f);
        if (Math.Abs(detail - _detail) > 0.02f && Material is ShaderMaterial shader)
        {
            _detail = detail;
            shader.SetShaderParameter("detail", detail);
        }
        _sinceRebake += delta;
        if (_sinceRebake < RebakeInterval) return;
        _sinceRebake = 0;
        FlushChanges();
    }

    private static Image WithMipmaps(Image source)
    {
        var copy = (Image)source.Duplicate();
        copy.GenerateMipmaps();
        return copy;
    }

    private Color DepositColour(int x, int y)
    {
        var d = _map.Deposits;
        if (!d.HasDeposit(x, y)) return new Color(0, 0, 0, 0);
        var c = _resourceColours[d.ResourceAt(x, y)];
        return c.Lightened(0.1f) with { A = 0.7f };
    }
}
