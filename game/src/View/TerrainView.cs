using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Placeholder terrain: one texel per internal cell, shaded by elevation, scaled up with
/// linear filtering so the internal grid is not visible as hard squares.
/// A child overlay marks harvestable deposits with dots in the resource's colour.
/// </summary>
public partial class TerrainView : Sprite2D
{
    /// <summary>Overlay texels per cell side; the centre texel of each cell carries the dot.</summary>
    private const int DepositScale = 3;

    private TerrainMap _map = null!;
    private DefDatabase _defs = null!;
    private Color[] _terrainColours = [];
    private Color[] _resourceColours = [];
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private Image _depositImage = null!;
    private ImageTexture _depositTexture = null!;
    private Sprite2D _deposits = null!;

    public void Build(TerrainMap map, DefDatabase defs)
    {
        _map = map;
        _defs = defs;
        _terrainColours = new Color[defs.Terrains.Count];
        for (var i = 0; i < _terrainColours.Length; i++) _terrainColours[i] = Units.ParseColour(defs.Terrains[i].Color);
        _resourceColours = new Color[defs.Resources.Count];
        for (var i = 0; i < _resourceColours.Length; i++) _resourceColours[i] = Units.ParseColour(defs.Resources[i].Color);

        _image = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rgb8);
        _depositImage = Image.CreateEmpty(map.Width * DepositScale, map.Height * DepositScale, false, Image.Format.Rgba8);
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            _image.SetPixel(x, y, TerrainColour(x, y));
            _depositImage.SetPixel(x * DepositScale + 1, y * DepositScale + 1, DepositColour(x, y));
        }

        _texture = ImageTexture.CreateFromImage(_image);
        Texture = _texture;
        Centered = false;
        TextureFilter = TextureFilterEnum.Linear;
        var s = Units.ToPixels(map.CellSize);
        Scale = new Vector2(s, s);

        if (_deposits is null)
        {
            _deposits = new Sprite2D { Name = "Deposits", Centered = false, TextureFilter = TextureFilterEnum.Nearest };
            AddChild(_deposits);
        }
        _depositTexture = ImageTexture.CreateFromImage(_depositImage);
        _deposits.Texture = _depositTexture;
        _deposits.Scale = new Vector2(1f / DepositScale, 1f / DepositScale); // parent already scales to cells
    }

    public bool ShowDeposits
    {
        get => _deposits?.Visible ?? false;
        set { if (_deposits is not null) _deposits.Visible = value; }
    }

    /// <summary>Redraws one cell after its terrain or deposit changed.</summary>
    public void UpdateCell(int x, int y)
    {
        _image.SetPixel(x, y, TerrainColour(x, y));
        _depositImage.SetPixel(x * DepositScale + 1, y * DepositScale + 1, DepositColour(x, y));
        _texture.Update(_image);
        _depositTexture.Update(_depositImage);
    }

    /// <summary>Remaining amount visible on screen for the cell (for the automated test).</summary>
    public float DepositAlphaAt(int x, int y) => _depositImage.GetPixel(x * DepositScale + 1, y * DepositScale + 1).A;

    private Color TerrainColour(int x, int y)
    {
        var t = _map.TerrainAt(x, y);
        var e = _map.ElevationAt(x, y);
        // Light relief shading so hills and depth read at a glance.
        var shade = _defs.Terrain(t).Water ? 0.75f + e : 0.8f + 0.45f * (e - 0.4f);
        var c = _terrainColours[t];
        return new Color(c.R * shade, c.G * shade, c.B * shade);
    }

    private Color DepositColour(int x, int y)
    {
        var d = _map.Deposits;
        if (!d.HasDeposit(x, y)) return new Color(0, 0, 0, 0);
        var c = _resourceColours[d.ResourceAt(x, y)];
        return c.Lightened(0.15f) with { A = 0.95f };
    }
}
