using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Beasts;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// Somebody killed on the map (stage В4): the figure in its last pose tips over, lies and fades
/// (<see cref="FallSettings"/>). Looks only: the simulation has already forgotten them.
/// </summary>
public partial class FallenView : Node2D
{
    private PersonLook? _person;
    private PersonLayer[] _layers = [];
    private BeastFigure? _beast;
    private (int Anim, int Frame, int Facing) _pose;
    private double _start;
    private float _side = 1;
    private FallPose _shown = new(-1, 1, 1);

    public PersonLook? Person => _person;
    public BeastFigure? Beast => _beast;
    public FallPose Pose => _shown;

    /// <param name="toLeft">Which way on the screen the body falls: backwards, away from what it faced.</param>
    public static FallenView Create(Vector2 at, double now, bool toLeft, PersonLook person, ReadOnlySpan<PersonLayer> layers) =>
        new() { Position = at, _start = now, _side = toLeft ? -1 : 1, _person = person, _layers = layers.ToArray() };

    public static FallenView Create(Vector2 at, double now, bool toLeft, BeastFigure beast, int anim, int frame, int facing) =>
        new() { Position = at, _start = now, _side = toLeft ? -1 : 1, _beast = beast, _pose = (anim, frame, facing) };

    /// <summary>Shows the body at a game time; false = it is gone.</summary>
    public bool Advance(double now)
    {
        var fall = PeopleSprites.Look.Fall;
        var pose = fall.At(now - _start, _beast is not { Look.Shape: BeastShape.Quadruped });
        if (pose != _shown)
        {
            _shown = pose;
            QueueRedraw();
        }
        return now - _start < fall.Total;
    }

    public override void _Draw()
    {
        var a = (float)_shown.Alpha;
        var radius = _person is { } p ? PeopleSprites.Look.RadiusOf(p) : _beast!.Look.Radius * BeastSprites.ScaleOf(_beast);
        PeopleSprites.Shadow(this, Vector2.Zero, radius, a);
        DrawSetTransform(Vector2.Zero, Mathf.DegToRad((float)_shown.Angle) * _side, new Vector2(1, (float)_shown.Height));
        if (_person is { } person) PeopleSprites.Draw(this, Vector2.Zero, person, _layers, a);
        else BeastSprites.Draw(this, Vector2.Zero, _beast!, _pose.Anim, _pose.Frame, _pose.Facing, a);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }
}
