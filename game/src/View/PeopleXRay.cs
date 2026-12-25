using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Flora;

namespace Settlement.Game.View;

/// <summary>
/// Silhouettes of people hidden by a building or a tree drawn over them: a pale shape, so nobody
/// gets lost behind a house or in a wood and a hidden settler can still be found and clicked.
/// The silhouettes are clipped to the shapes that cover the hidden people (the buildings'
/// outlines, the opaque pixels of the tree sprites), so the visible part of a half-hidden figure
/// keeps its own colours and only the hidden part turns pale. One mask holds every covering
/// shape (one extra render pass, not one per person). Drawn above every object; which people are
/// hidden, and by what, <see cref="WorldView"/> works out once per tick. A tree out of leaf covers
/// with its bare branches only (stage R7), so people walking through a winter wood stay in colour.
/// </summary>
public partial class PeopleXRay : Node2D
{
    private const string ShaderCode = @"
shader_type canvas_item;
uniform vec4 silhouette : source_color = vec4(0.93, 0.95, 1.0, 0.45);
void fragment() {
    float a = texture(TEXTURE, UV).a;
    COLOR = vec4(silhouette.rgb, step(0.5, a) * silhouette.a * COLOR.a);
}";

    /// <summary>Draws what covers the hidden people; clips the ghost figures to it.</summary>
    private sealed partial class Mask : Node2D
    {
        public readonly List<IReadOnlyList<Vec2>> Buildings = new();
        public readonly HashSet<IReadOnlyList<Vec2>> BuildingSet = new(ReferenceEqualityComparer.Instance);
        public readonly List<FloraInstance> Plants = new();
        public readonly HashSet<FloraInstance> PlantSet = new();
        public FloraView? Flora;

        public Mask() => ClipChildren = ClipChildrenMode.Only;

        public override void _Draw()
        {
            foreach (var hull in Buildings)
            {
                var points = new Vector2[hull.Count];
                for (var i = 0; i < hull.Count; i++) points[i] = new Vector2((float)hull[i].X, (float)hull[i].Y);
                DrawColoredPolygon(points, Colors.White);
            }
            if (Flora?.AtlasTexture is not { } texture) return;
            foreach (var p in Plants)
            {
                var sprite = Flora.Atlas.Sprite(p.Species, p.Variant);
                var rect = sprite.Body;
                var s = (float)(p.Scale / rect.PixelsPerScreenPixel);
                var dest = new Rect2(-(float)rect.AnchorX * s, -(float)rect.AnchorY * s, rect.Width * s, rect.Height * s);
                DrawSetTransform(Units.ToScreen(p.Position), 0, new Vector2(p.Flip ? -1 : 1, 1));
                // The season's drawing (stage R7): the leafless one, with the crown over it as far as it is in leaf.
                var leaf = (float)Flora.LeafOf(p);
                if (sprite.HasBare && leaf < 0.999f)
                {
                    DrawTextureRectRegion(texture, dest, new Rect2(sprite.Bare.X, sprite.Bare.Y, rect.Width, rect.Height));
                    if (leaf > 0.01f) DrawTextureRectRegion(texture, dest, new Rect2(rect.X, rect.Y, rect.Width, rect.Height), new Color(1, 1, 1, leaf));
                }
                else DrawTextureRectRegion(texture, dest, new Rect2(rect.X, rect.Y, rect.Width, rect.Height));
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
    }

    /// <summary>The hidden people's bare figures, pale.</summary>
    private sealed partial class Ghosts : Node2D
    {
        public readonly List<SettlerView> People = new();

        public override void _Draw()
        {
            foreach (var v in People)
            {
                // A view may have been freed since the last tick (the settler died or a game was loaded).
                if (!IsInstanceValid(v) || !v.Visible || v.LayerCount == 0) continue;
                // The bare figure only (layer 0): clothes over it would add up to a patchy shape.
                PeopleSprites.Draw(this, v.Position, v.Person, v.Layers[..1], v.Alpha);
            }
        }
    }

    /// <summary>The hidden enemies' figures, reddish.</summary>
    private sealed partial class FoeGhosts : Node2D
    {
        public readonly List<EnemyView> Foes = new();

        public override void _Draw()
        {
            foreach (var v in Foes)
                if (IsInstanceValid(v) && v.Visible) v.DrawShape(this, v.Position);
        }
    }

    private static readonly Color FoeColour = new(1f, 0.32f, 0.22f, 0.55f);

    private readonly FoeGhosts _foes = new();
    /// <summary>Enemies hidden behind buildings or trees (stage В4).</summary>
    public IReadOnlyList<EnemyView> Foes => _foes.Foes;

    private readonly Mask _mask = new();
    private readonly Ghosts _ghosts = new();
    private readonly List<bool> _byPlants = new();

    /// <summary>How many silhouettes are drawn (the autotest checks it).</summary>
    public int Count => _ghosts.People.Count;
    public IReadOnlyList<SettlerView> People => _ghosts.People;

    /// <summary>How many of the hidden people trees or bushes cover (with or without a building).</summary>
    public int ByPlants { get; private set; }

    /// <summary>Whether hidden person <paramref name="i"/> is covered by plants.</summary>
    public bool CoveredByPlants(int i) => _byPlants[i];

    public override void _Ready()
    {
        AddChild(_mask);
        _mask.AddChild(_ghosts);
        _mask.AddChild(_foes);
        var shader = new Shader { Code = ShaderCode };
        _ghosts.Material = new ShaderMaterial { Shader = shader };
        var foes = new ShaderMaterial { Shader = shader };
        foes.SetShaderParameter("silhouette", FoeColour);
        _foes.Material = foes;
    }

    public void Bind(FloraView flora) => _mask.Flora = flora;

    /// <summary>Starts a new list of hidden people (once per tick).</summary>
    public void Begin()
    {
        _ghosts.People.Clear();
        _foes.Foes.Clear();
        _byPlants.Clear();
        _mask.Buildings.Clear();
        _mask.BuildingSet.Clear();
        _mask.Plants.Clear();
        _mask.PlantSet.Clear();
        ByPlants = 0;
    }

    /// <summary>Adds a hidden person and what covers them.</summary>
    public void Add(SettlerView view, IReadOnlyList<IReadOnlyList<Vec2>> buildings, IReadOnlyList<FloraInstance> plants)
    {
        _ghosts.People.Add(view);
        _byPlants.Add(plants.Count > 0);
        if (plants.Count > 0) ByPlants++;
        Cover(buildings, plants);
    }

    /// <summary>Adds a hidden enemy and what covers it.</summary>
    public void Add(EnemyView view, IReadOnlyList<IReadOnlyList<Vec2>> buildings, IReadOnlyList<FloraInstance> plants)
    {
        _foes.Foes.Add(view);
        Cover(buildings, plants);
    }

    private void Cover(IReadOnlyList<IReadOnlyList<Vec2>> buildings, IReadOnlyList<FloraInstance> plants)
    {
        foreach (var b in buildings)
            if (_mask.BuildingSet.Add(b)) _mask.Buildings.Add(b);
        foreach (var p in plants)
            if (_mask.PlantSet.Add(p)) _mask.Plants.Add(p);
    }

    /// <summary>Ends the list: the mask and the figures are drawn again.</summary>
    public void End()
    {
        _mask.Visible = _ghosts.People.Count + _foes.Foes.Count > 0;
        _mask.QueueRedraw();
        _ghosts.QueueRedraw();
        _foes.QueueRedraw();
    }

    /// <summary>Forgets everybody (a new map).</summary>
    public void Clear()
    {
        Begin();
        End();
    }

    /// <summary>Redraws the figures (they move every frame; the mask changes once per tick).</summary>
    public void RedrawFigures()
    {
        _ghosts.QueueRedraw();
        _foes.QueueRedraw();
    }
}
