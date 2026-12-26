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

    /// <summary>Lies until it is taken away instead of fading: one of the settlement's own (stage С2).</summary>
    public bool Stays { get; set; }
    /// <summary>Lies under a cloth: nobody is shown a dead child (stage С3).</summary>
    public bool Shrouded { get; set; }
    private bool _carried;
    /// <summary>In somebody's arms.</summary>
    public bool Carried
    {
        get => _carried;
        set { if (_carried == value) return; _carried = value; QueueRedraw(); }
    }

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
        var age = Stays ? Math.Min(now - _start, fall.Fall) : now - _start;
        var pose = fall.At(age, _beast is not { Look.Shape: BeastShape.Quadruped });
        if (pose != _shown)
        {
            _shown = pose;
            QueueRedraw();
        }
        return Stays || now - _start < fall.Total;
    }

    public override void _Draw()
    {
        var a = (float)_shown.Alpha;
        var radius = _person is { } p ? PeopleSprites.Look.RadiusOf(p) : _beast!.Look.Radius * BeastSprites.ScaleOf(_beast);
        if (!_carried) PeopleSprites.Shadow(this, Vector2.Zero, radius, a);
        // In somebody's arms: as high as the arms, the middle of the body over the bearer.
        var at = _carried ? new Vector2(-_side, -1.5f) * (Units.ToPixels(radius) * 1.6f) : Vector2.Zero;
        if (Shrouded)
        {
            var (w, h) = (Units.ToPixels(radius) * 2.4f, Units.ToPixels(radius) * 1.1f);
            DrawColoredPolygon([at + new Vector2(-w, 0), at + new Vector2(-w * 0.85f, -h * 0.8f), at + new Vector2(-w * 0.3f, -h), at + new Vector2(w * 0.5f, -h * 0.85f), at + new Vector2(w, -h * 0.2f), at + new Vector2(w * 0.8f, h * 0.35f), at + new Vector2(-w * 0.7f, h * 0.35f)], new Color(0.8f, 0.77f, 0.7f, a));
            DrawPolyline([at + new Vector2(-w * 0.8f, -h * 0.35f), at + new Vector2(-w * 0.1f, -h * 0.5f), at + new Vector2(w * 0.8f, -h * 0.1f)], new Color(0.62f, 0.58f, 0.52f, a), 0.8f);
            return;
        }
        DrawSetTransform(at, Mathf.DegToRad((float)_shown.Angle) * _side, new Vector2(1, (float)_shown.Height));
        if (_person is { } person) PeopleSprites.Draw(this, Vector2.Zero, person, _layers, a);
        else BeastSprites.Draw(this, Vector2.Zero, _beast!, _pose.Anim, _pose.Frame, _pose.Facing, a);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }
}
