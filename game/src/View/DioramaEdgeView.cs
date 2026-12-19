using System.Collections.Generic;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// The map's cut-away sides (<see cref="DioramaEdge"/>) and its shadow on the "table": the world
/// ends like a diorama instead of at a flat line. Drawn once per map, behind everything.
/// </summary>
public partial class DioramaEdgeView : Node2D
{
    private MeshInstance2D? _mesh;

    public int FaceCount { get; private set; }

    public void Build(TerrainMap map, DefDatabase defs, TerrainLook look, TerrainPainter painter, ulong seed)
    {
        var faces = DioramaEdge.Build(map, look.Diorama, painter.Sample, (x, y) => defs.Terrain(map.TerrainAt(x, y)).Water, seed);
        FaceCount = faces.Count;
        // One mesh, so the thousand small faces cost a single draw call.
        var vertices = new List<Vector2>();
        var colours = new List<Color>();
        void Polygon(IReadOnlyList<Vector2> points, Color colour)
        {
            for (var i = 1; i + 1 < points.Count; i++)
            {
                vertices.AddRange([points[0], points[i], points[i + 1]]);
                colours.AddRange([colour, colour, colour]);
            }
        }

        // Shadow of the block on the table: the base outline pushed away from the sun.
        var d = look.Diorama.Depth;
        var w = map.WorldWidth;
        var h = map.WorldHeight;
        var shift = new Vec2(d * 0.35, d * 0.55);
        Polygon(
        [
            Units.ToScreen(new Vec2(0, 0) + shift, -d), Units.ToScreen(new Vec2(w, 0) + shift, -d),
            Units.ToScreen(new Vec2(w, h) + shift, -d), Units.ToScreen(new Vec2(0, h) + shift, -d),
        ], ToColour(look.Diorama.Shadow) with { A = 0.55f });
        foreach (var f in faces)
        {
            var points = new Vector2[f.Points.Length];
            for (var i = 0; i < points.Length; i++) points[i] = Units.ToScreen(new Vec2(f.Points[i].X, f.Points[i].Y), f.Points[i].Z);
            Polygon(points, ToColour(f.Color));
        }
        RenderingServer.SetDefaultClearColor(ToColour(look.Diorama.Background));

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        if (_mesh is null)
        {
            _mesh = new MeshInstance2D { Name = "Mesh" };
            AddChild(_mesh);
        }
        _mesh.Mesh = mesh;
    }

    private static Color ToColour(Rgb c) => new((float)c.R, (float)c.G, (float)c.B);
}
