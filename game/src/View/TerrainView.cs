using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Placeholder terrain: one texel per internal cell, shaded by elevation, scaled up with
/// linear filtering so the internal grid is not visible as hard squares.
/// </summary>
public partial class TerrainView : Sprite2D
{
    public void Build(TerrainMap map, DefDatabase defs)
    {
        var image = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rgb8);
        var colours = new Color[defs.Terrains.Count];
        for (var i = 0; i < colours.Length; i++) colours[i] = Units.ParseColour(defs.Terrains[i].Color);

        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            var t = map.TerrainAt(x, y);
            var e = map.ElevationAt(x, y);
            // Light relief shading so hills and depth read at a glance.
            var shade = defs.Terrain(t).Water ? 0.75f + e : 0.8f + 0.45f * (e - 0.4f);
            var c = colours[t];
            image.SetPixel(x, y, new Color(c.R * shade, c.G * shade, c.B * shade));
        }

        Texture = ImageTexture.CreateFromImage(image);
        Centered = false;
        TextureFilter = TextureFilterEnum.Linear;
        var s = Units.ToPixels(map.CellSize);
        Scale = new Vector2(s, s);
    }
}
