using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Presentation.People;

namespace Settlement.Game.Debug;

/// <summary>
/// Showcase only: people posed on the ground for close-up pictures (every race, appearance,
/// facing and work pose), drawn with the same atlas and layer list as the settlers.
/// </summary>
public partial class PeopleGallery : Node2D
{
    public readonly record struct Figure(PersonLook Person, string Anim, int Frame, Facing Facing, Vec2 At, PropLook? Tool = null, PropLook? Cargo = null);

    private readonly List<Figure> _figures = new();
    private readonly PersonLayer[] _layers = new PersonLayer[PersonDrawList.MaxLayers];

    public void Add(Figure f)
    {
        _figures.Add(f);
        QueueRedraw();
    }

    public void Clear()
    {
        _figures.Clear();
        QueueRedraw();
    }

    public override void _Draw()
    {
        var look = PeopleSprites.Look;
        // Back to front, like the y-sorted layer.
        foreach (var f in _figures.OrderBy(f => f.At.X + f.At.Y))
        {
            var foot = Units.ToScreen(f.At);
            var action = new PersonAction(look.AnimationIndex(f.Anim), f.Tool, f.Cargo, false);
            var frame = f.Frame % look.Animation(f.Person.Race, f.Anim).FrameCount;
            var n = PersonDrawList.Build(PeopleSprites.Atlas, look, f.Person, action, frame, f.Facing, _layers);
            PeopleSprites.Shadow(this, foot, f.Person.Race.Build(f.Person.Appearance).Radius, 1);
            PeopleSprites.Draw(this, foot, f.Person, _layers.AsSpan(0, n), 1);
        }
    }
}
