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
        material.SetShaderParameter("noise", SoftNoise.Texture);
        material.SetShaderParameter("world_size", new Vector2((float)map.WorldWidth, (float)map.WorldHeight));
        Material = material;
        _detail = -1;
        _ground = new(-1, -1, -1, -1);
        _snow = -1;
    }

    /// <summary>The ground small, for the map in the corner: as at the start of the game; the water in its own colour and with alpha 0 (the seasons there are <see cref="UI.MinimapGround"/>'s).</summary>
    public ImageTexture Overview(DefDatabase defs, Color water)
    {
        const int side = 384;
        var small = (Image)_image.Duplicate();
        small.Convert(Image.Format.Rgba8);
        small.Resize(side, side, Image.Interpolation.Trilinear);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                if (defs.Terrains[_map.TerrainAtWorld(new Settlement.Core.Geometry.Vec2((x + 0.5) * _map.WorldWidth / side, (y + 0.5) * _map.WorldHeight / side))].Water)
                    small.SetPixel(x, y, small.GetPixel(x, y).Lerp(water, 0.75f) with { A = 0 });
        small.GenerateMipmaps();
        return ImageTexture.CreateFromImage(small);
    }

    /// <summary>Lays the baked plant shadows (whole-map opacity texture) on the ground; null or off hides them.</summary>
    public void SetPlantShadows(Texture2D? shadows, bool on)
    {
        if (Material is not ShaderMaterial material) return;
        if (shadows is not null) material.SetShaderParameter("plant_shadows", shadows);
        material.SetShaderParameter("plant_shadow_strength", shadows is not null && on ? 1f : 0f);
    }

    /// <summary>Colours of the seasons on the ground and the canopy map they read (stage R7).</summary>
    public void SetSeasonLook(Settlement.Presentation.Seasons.SeasonLook look, Texture2D? canopy)
    {
        if (Material is not ShaderMaterial m) return;
        var g = look.Ground;
        m.SetShaderParameter("seasonal", true);
        if (canopy is not null) m.SetShaderParameter("canopy", canopy);
        m.SetShaderParameter("turn_dark", Units.ToColor(g.TurnDark));
        m.SetShaderParameter("turn_light", Units.ToColor(g.TurnLight));
        m.SetShaderParameter("fresh_colour", Units.ToColor(g.FreshColour));
        m.SetShaderParameter("litter_dark", Units.ToColor(g.LitterDark));
        m.SetShaderParameter("litter_light", Units.ToColor(g.LitterLight));
        m.SetShaderParameter("snow_colour", Units.ToColor(look.Snow));
        m.SetShaderParameter("snow_shade", Units.ToColor(look.SnowShade));
    }

    /// <summary>The ground's state in the year and the snow cover (a few numbers; nothing is re-baked).</summary>
    public void SetSeason(Settlement.Presentation.Seasons.GroundState g, double snow, double ice, double leafyShadow)
    {
        if (Material is not ShaderMaterial m) return;
        if (Math.Abs(leafyShadow - LeafyShadow) > 1e-4)
        {
            LeafyShadow = leafyShadow;
            m.SetShaderParameter("leafy_shadow", (float)leafyShadow);
        }
        if (g == _ground && Math.Abs(snow - _snow) < 1e-4 && Math.Abs(ice - _ice) < 1e-4) return;
        _ground = g;
        _snow = snow;
        _ice = ice;
        m.SetShaderParameter("ice", (float)ice);
        m.SetShaderParameter("ground_turn", (float)g.Turn);
        m.SetShaderParameter("ground_fresh", (float)g.Fresh);
        m.SetShaderParameter("ground_litter", (float)g.Litter);
        m.SetShaderParameter("ground_wet", (float)g.Wet);
        m.SetShaderParameter("snow", (float)snow);
    }
    private Settlement.Presentation.Seasons.GroundState _ground = new(-1, -1, -1, -1);
    private double _snow = -1, _ice = -1;
    /// <summary>Snow and ice as last shown, 0..1.</summary>
    public double Snow => Math.Max(0, _snow);
    public double Ice => Math.Max(0, _ice);

    /// <summary>Switches the seasons on the ground on or off (bench).</summary>
    public void SetSeasonal(bool on)
    {
        if (Material is ShaderMaterial m) m.SetShaderParameter("seasonal", on);
    }

    /// <summary>The water data texture (from <see cref="WaterView"/>) and the ice rule: no snow on open water, ice by depth.</summary>
    public void SetWater(Texture2D? data, Settlement.Presentation.Seasons.IceLook ice)
    {
        if (Material is not ShaderMaterial m) return;
        m.SetShaderParameter("has_water", data is not null);
        if (data is not null) m.SetShaderParameter("water_data", data);
        m.SetShaderParameter("ice_deep", (float)ice.Deep);
        m.SetShaderParameter("ice_current", (float)ice.Current);
        m.SetShaderParameter("ice_colour", Units.ToColor(ice.Colour));
    }
    public Settlement.Presentation.Seasons.GroundState Ground => _ground;
    /// <summary>Weight of the shadows of leafy trees now (1 in full leaf).</summary>
    public double LeafyShadow { get; private set; } = 1;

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
