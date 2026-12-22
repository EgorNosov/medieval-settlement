using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Presentation.Weather;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// One layer of the air over the view (stage R10e): fog on the ground (<c>low</c>), or fog and the
/// shadows of clouds over everything. A grid mesh kept over the screen (air.gdshader). Hidden when
/// there is nothing to show.
/// </summary>
public partial class AirView : MeshInstance2D
{
    /// <summary>Shadows by night: too faint for those of clouds to be worth drawing.</summary>
    private const float Moonlit = 0.13f;
    private const int Columns = 56, Rows = 32;
    private readonly bool _low;
    private readonly ShaderMaterial _material = new() { Shader = GD.Load<Shader>("res://shaders/air.gdshader") };

    public AirView() : this(false) { }

    public AirView(bool low)
    {
        _low = low;
        Material = _material;
        Visible = false;
        Mesh = Grid();
    }

    public void Bind(TerrainMap map, DefDatabase defs, AirLook look)
    {
        var image = Image.CreateFromData(DampMap.Size, DampMap.Size, false, Image.Format.L8, DampMap.Bake(map, defs));
        _material.SetShaderParameter("damp", ImageTexture.CreateFromImage(image));
        _material.SetShaderParameter("low", _low);
        _material.SetShaderParameter("thickness", (float)(_low ? look.Low : look.High));
        _material.SetShaderParameter("cloud_shadow", (float)look.Shadow);
        _material.SetShaderParameter("fog_colour", Units.ToColor(look.Fog));
        _material.SetShaderParameter("world_size", new Vector2((float)map.WorldWidth, (float)map.WorldHeight));
        _material.SetShaderParameter("moonlit", Moonlit);
        _material.SetShaderParameter("px_per_metre", Units.PixelsPerMetre);
    }

    /// <param name="shadows">Strength of the clouds' shadows now (none by night).</param>
    public void Show(WeatherScene scene, double shadows, Vector2 camera, float zoom, Vector2 screen)
    {
        Visible = scene.Fog > 0.01 || !_low && scene.Patches > 0.01 && shadows > Moonlit;
        if (!Visible) return;
        var size = screen / zoom;
        Position = camera - size / 2;
        Scale = size;
    }

    /// <summary>The unit square as a grid.</summary>
    private static ArrayMesh Grid()
    {
        var points = new Vector2[(Columns + 1) * (Rows + 1)];
        for (var y = 0; y <= Rows; y++)
        for (var x = 0; x <= Columns; x++)
            points[y * (Columns + 1) + x] = new Vector2(x / (float)Columns, y / (float)Rows);
        var indices = new int[Columns * Rows * 6];
        var i = 0;
        for (var y = 0; y < Rows; y++)
        for (var x = 0; x < Columns; x++)
        {
            var a = y * (Columns + 1) + x;
            foreach (var k in new[] { a, a + 1, a + Columns + 2, a, a + Columns + 2, a + Columns + 1 }) indices[i++] = k;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
