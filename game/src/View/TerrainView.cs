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
/// second. Deposits are drawn as objects (trees, rocks, bushes) by <see cref="FloraView"/>.
/// </summary>
public partial class TerrainView : Sprite2D
{
    /// <summary>Seconds between re-bakes of changed cells.</summary>
    private const double RebakeInterval = 0.25;

    private TerrainMap _map = null!;
    private TerrainPainter _painter = null!;
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private readonly List<(int X, int Y)> _dirtyCells = [];
    private bool _dirtyAll;
    private double _sinceRebake;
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
    }

    /// <summary>Lays the baked plant shadows (whole-map opacity texture) on the ground; null or off hides them.</summary>
    public void SetPlantShadows(Texture2D? shadows, bool on)
    {
        if (Material is not ShaderMaterial material) return;
        if (shadows is not null) material.SetShaderParameter("plant_shadows", shadows);
        material.SetShaderParameter("plant_shadow_strength", shadows is not null && on ? 1f : 0f);
    }

    /// <summary>Queues a cell for re-baking after its terrain or deposit changed.</summary>
    public void UpdateCell(int x, int y)
    {
        if (_painter.CellChanged(x, y)) _dirtyAll = true;
        else _dirtyCells.Add((x, y));
    }

    /// <summary>Applies queued cell changes now (normally done in <see cref="_Process"/>).</summary>
    public void FlushChanges()
    {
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
}
