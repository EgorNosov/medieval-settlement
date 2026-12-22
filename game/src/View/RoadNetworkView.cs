using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// All roads as one mesh in the ground layer, built from <see cref="RoadNetworkShape"/>: joined
/// ends, rounded turns, junction squares, cobbles near buildings fading to dirt tracks outside.
/// Rebuilt when roads or buildings change.
/// </summary>
public partial class RoadNetworkView : Node2D
{
    private const int CapSegments = 8;
    private const int JunctionSegments = 20;

    private MeshInstance2D _mesh = null!;
    private ShaderMaterial _material = null!;

    private Func<Vec2, double> _paving = _ => 0;

    public RoadNetworkShape? Shape { get; private set; }

    /// <summary>Paving share a road would get at a point with the current buildings.</summary>
    public double PavingAt(Vec2 p) => _paving(p);
    public int Builds { get; private set; }

    public override void _Ready()
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/road.gdshader") };
        _material.SetShaderParameter("noise", SoftNoise.Texture);
        _mesh = new MeshInstance2D { Name = "Mesh", Material = _material };
        AddChild(_mesh);
    }

    public void Rebuild(GameWorld world, VisualCatalog visuals)
    {
        var look = visuals.Roads;
        SetLook(look);
        var segments = world.Roads.Select(r => new RoadSegment(r.Id.Value, r.Start, r.End, world.Defs.Road(r.DefId).Width)).ToList();
        var footprints = world.Buildings
            .Where(b => visuals.Building(b.DefId).HasMass)
            .Select(b => b.Footprint)
            .ToList();
        _paving = RoadPaving.NearFootprints(footprints, look);
        Shape = RoadNetworkShape.Build(segments, look, _paving);
        _mesh.Mesh = BuildMesh(Shape, look);
        Builds++;
    }

    private float _snow = -1, _wet = -1;

    /// <summary>The season on the roads (stage R7): snow cover and how wet the dirt is, 0..1. Set only on a change.</summary>
    public void SetSeason(double snow, double wet, Settlement.Presentation.Seasons.SeasonLook look)
    {
        var s = (float)Math.Round(snow, 3);
        var w = (float)Math.Round(wet, 3);
        if (s == _snow && w == _wet) return;
        if (_snow < 0)
        {
            _material.SetShaderParameter("snow_light", Units.ToColor(look.Snow));
            _material.SetShaderParameter("snow_shade", Units.ToColor(look.SnowShade));
        }
        _snow = s;
        _wet = w;
        _material.SetShaderParameter("snow", s);
        _material.SetShaderParameter("wet", w);
    }

    /// <summary>Snow cover the roads show now (for checks).</summary>
    public double Snow => Math.Max(_snow, 0);

    /// <summary>Paving share of the drawn road nearest to a point (for checks), or null with no roads.</summary>
    public double? PavedNear(Vec2 p)
    {
        if (Shape is null) return null;
        double? best = null;
        var bestDistance = double.MaxValue;
        foreach (var path in Shape.Paths)
            for (var i = 0; i < path.Points.Count; i++)
            {
                var d = path.Points[i].DistanceTo(p);
                if (d < bestDistance) { bestDistance = d; best = path.Paved[i]; }
            }
        return best;
    }

    private void SetLook(RoadLook look)
    {
        static Color C(Rgb c) => new((float)c.R, (float)c.G, (float)c.B);
        _material.SetShaderParameter("px_per_metre", Units.PixelsPerMetre);
        _material.SetShaderParameter("cobble_size", look.CobbleSize);
        _material.SetShaderParameter("dirt_color", C(look.Dirt));
        _material.SetShaderParameter("dirt_dark", C(look.DirtDark));
        _material.SetShaderParameter("rut_color", C(look.Rut));
        _material.SetShaderParameter("cobble_light", C(look.CobbleLight));
        _material.SetShaderParameter("cobble_dark", C(look.CobbleDark));
        _material.SetShaderParameter("mortar_color", C(look.Mortar));
    }

    private static ArrayMesh? BuildMesh(RoadNetworkShape shape, RoadLook look)
    {
        var vertices = new List<Vector2>();
        var uvs = new List<Vector2>();
        var colours = new List<Color>();
        var indices = new List<int>();

        int Vertex(Vec2 world, float across, float paved, float plaza, float edge)
        {
            vertices.Add(Units.ToFlat(world));
            uvs.Add(new Vector2(across, 0));
            colours.Add(new Color(paved, plaza, edge, 1));
            return vertices.Count - 1;
        }

        foreach (var path in shape.Paths)
        {
            var half = path.Width / 2;
            var outer = half + look.SoftEdge;
            var edge = (float)(half / outer);
            var n = path.Points.Count;
            var left = new int[n];
            var right = new int[n];
            for (var i = 0; i < n; i++)
            {
                var prev = path.Points[Math.Max(0, i - 1)];
                var next = path.Points[Math.Min(n - 1, i + 1)];
                var t = (next - prev).Normalized();
                var normal = new Vec2(-t.Y, t.X);
                var paved = (float)path.Paved[i];
                left[i] = Vertex(path.Points[i] + normal * outer, -1, paved, 0, edge);
                right[i] = Vertex(path.Points[i] - normal * outer, 1, paved, 0, edge);
                if (i == 0) continue;
                indices.AddRange([left[i - 1], right[i - 1], right[i], left[i - 1], right[i], left[i]]);
            }
            if (path.CapStart) Cap(path.Points[0], path.Points[0] - path.Points[1], outer, (float)path.Paved[0], edge);
            if (path.CapEnd) Cap(path.Points[^1], path.Points[^1] - path.Points[^2], outer, (float)path.Paved[^1], edge);
        }

        // Junction squares on top of the strips that meet there.
        foreach (var j in shape.Junctions)
        {
            var outer = j.Radius + look.SoftEdge;
            var centre = Vertex(j.Centre, 0, (float)j.Paved, 1, (float)(j.Radius / outer));
            var first = vertices.Count;
            for (var k = 0; k < JunctionSegments; k++)
            {
                var a = Math.Tau * k / JunctionSegments;
                Vertex(j.Centre + new Vec2(Math.Cos(a), Math.Sin(a)) * outer, 1, (float)j.Paved, 1, (float)(j.Radius / outer));
            }
            for (var k = 0; k < JunctionSegments; k++)
                indices.AddRange([centre, first + k, first + (k + 1) % JunctionSegments]);
        }

        if (indices.Count == 0) return null;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;

        // Half disc rounding a dead end, facing away from the road.
        void Cap(Vec2 at, Vec2 outward, double radius, float paved, float edge)
        {
            var dir = outward.Normalized();
            var side = new Vec2(-dir.Y, dir.X);
            var centre = Vertex(at, 0, paved, 1, edge);
            var first = vertices.Count;
            for (var k = 0; k <= CapSegments; k++)
            {
                var a = Math.PI * k / CapSegments;
                Vertex(at + (side * Math.Cos(a) + dir * Math.Sin(a)) * radius, 1, paved, 1, edge);
            }
            for (var k = 0; k < CapSegments; k++) indices.AddRange([centre, first + k, first + k + 1]);
        }
    }
}
