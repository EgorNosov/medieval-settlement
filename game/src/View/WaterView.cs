using System;
using System.Diagnostics;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Moving light on the water over the baked ground: ripples on ponds and lakes, streaks running
/// with the current on rivers. One sprite in the ground layer with a small data texture
/// (<see cref="WaterSurface"/>); the shader does the animation.
/// </summary>
public partial class WaterView : Sprite2D
{
    /// <summary>Data texels per cell side (the water edge is soft anyway).</summary>
    public const int TexelsPerCell = 2;

    private TerrainMap _map = null!;
    private DefDatabase _defs = null!;
    private TerrainPainter _painter = null!;
    private int _riverTerrain;
    private bool[] _water = [];
    private bool _dirty;
    private ImageTexture? _data;

    public WaterBodies Bodies { get; private set; } = null!;
    /// <summary>The water data texture (flow, depth, share) the ground shader reads too.</summary>
    public Texture2D? Data => _data;
    public double Ice { get; private set; }
    private float _ice = -1, _snow = -1;

    /// <summary>The climate's ice cover and snow (stage R7); where it freezes follows depth and current.</summary>
    public void SetSeason(double ice, double snow, Settlement.Presentation.Seasons.IceLook look)
    {
        var i = (float)Math.Round(ice, 3);
        var s = (float)Math.Round(snow, 3);
        if (i == _ice && s == _snow || Material is not ShaderMaterial m) return;
        if (_ice < 0)
        {
            m.SetShaderParameter("ice_deep", (float)look.Deep);
            m.SetShaderParameter("ice_current", (float)look.Current);
        }
        _ice = i;
        _snow = s;
        Ice = i;
        m.SetShaderParameter("ice", i);
        m.SetShaderParameter("snow", s);
    }
    public double BakeMilliseconds { get; private set; }
    public int Rebuilds { get; private set; }

    public void Build(TerrainMap map, DefDatabase defs, TerrainPainter painter, int riverTerrain)
    {
        _map = map;
        _defs = defs;
        _painter = painter;
        _riverTerrain = riverTerrain;
        _water = new bool[map.Width * map.Height];
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
            _water[y * map.Width + x] = defs.Terrain(map.TerrainAt(x, y)).Water;
        Rebuilds = 0;
        Bake();

        Centered = false;
        TextureFilter = TextureFilterEnum.Linear;
        var s = Units.ToPixels(map.CellSize) / TexelsPerCell;
        Scale = new Vector2(s, s);
        var noise = new NoiseTexture2D
        {
            Width = 256,
            Height = 256,
            Seamless = true,
            GenerateMipmaps = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.03f, Seed = (int)(map.Width * 7 + 13) },
        };
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        material.SetShaderParameter("noise", noise);
        material.SetShaderParameter("world_size", new Vector2((float)map.WorldWidth, (float)map.WorldHeight));
        Material = material;
    }

    /// <summary>A cell changed: when water appeared or vanished, bodies and flow are rebuilt on the next frame.</summary>
    public void CellChanged(int x, int y)
    {
        var i = y * _map.Width + x;
        var water = _defs.Terrain(_map.TerrainAt(x, y)).Water;
        if (water == _water[i]) return;
        _water[i] = water;
        _dirty = true;
    }

    public override void _Process(double delta)
    {
        if (!_dirty) return;
        _dirty = false;
        Rebuilds++;
        Bake();
    }

    private void Bake()
    {
        var clock = Stopwatch.StartNew();
        Bodies = new WaterBodies(_map, _defs, _riverTerrain);
        var bytes = WaterSurface.Bake(_map, _painter, Bodies, TexelsPerCell);
        var image = Image.CreateFromData(_map.Width * TexelsPerCell, _map.Height * TexelsPerCell, false, Image.Format.Rgba8, bytes);
        if (_data is null || _data.GetWidth() != image.GetWidth()) _data = ImageTexture.CreateFromImage(image);
        else _data.Update(image);
        Texture = _data;
        BakeMilliseconds = clock.Elapsed.TotalMilliseconds;
    }
}
