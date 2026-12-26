using System;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// A person at their place in an opened room (stage R11d), a child of the building's room between
/// the furniture behind and before them. Shows what <see cref="WorldView"/> tells it. A sleeper's
/// body is part of the bed's faces: here are only their marks.
/// </summary>
public partial class RoomPersonView : Node2D
{
    private readonly PersonLayer[] _layers = new PersonLayer[PersonDrawList.MaxLayers];
    private int _layerCount;
    private (PersonLook? Person, PersonAction Action, int Frame, Facing Facing, float Alpha, bool Simplified) _shown;
    private (bool Selected, bool Sick, float Health, float Zoom, string Name) _marksShown;
    private string _name = "";
    private Marks? _marks;

    public RoomPlace Place = null!;
    /// <summary>World direction the person looks in (zero = no matter).</summary>
    public Vec2 Facing;
    /// <summary>Size against life size.</summary>
    public double Size = 1;
    /// <summary>Metres walked so far while on the way to another place in the room, null when at one (stage R11e).</summary>
    public double? Walked;
    /// <summary>The resource in their hands on the way (stage R12f).</summary>
    public string? Load;
    /// <summary>A sleeper's head and feet on the canvas, relative to this node.</summary>
    public (Vector2 Head, Vector2 Feet)? Lying;

    public PersonAction Action => _shown.Action;
    public int LayerCount => _layerCount;

    private float Height => _shown.Person is { } p
        ? Units.ToPixels(PeopleSprites.Look.HeightOf(p) / PeopleSprites.Look.FigureScale * Size * Units.Iso.HeightScale) * (Place.Seat ? 0.76f : 1) : 0;
    private float HalfWidth => _shown.Person is { } p ? Math.Max(Units.ToPixels(PeopleSprites.Look.RadiusOf(p) / PeopleSprites.Look.FigureScale * Size) * 1.1f, 1.2f) : 1.2f;

    /// <summary>Middle of the drawn body, relative to this node (to click on it).</summary>
    public Vector2 Middle => Lying is { } l ? (l.Head + l.Feet) / 2 : new Vector2(0, -Height / 2);

    public void Show(SettlerView s, PersonAction action, int frame, Facing facing, float alpha, bool simplified, Color light, float zoom)
    {
        Modulate = light;
        var now = (s.Person, action, frame, facing, Mathf.Snapped(alpha, 0.05f), simplified);
        if (now != _shown)
        {
            _shown = now;
            _layerCount = Lying is null ? PersonDrawList.Build(PeopleSprites.Atlas, PeopleSprites.Look, s.Person, action, frame, facing, _layers, simplified) : 0;
            QueueRedraw();
        }
        _name = s.PersonName;
        var marks = (s.Selected, s.Sick, s.Health, s.Selected ? Mathf.Snapped(zoom, 0.1f) : 0, _name);
        if (marks == _marksShown) return;
        _marksShown = marks;
        _marks?.QueueRedraw();
    }

    /// <summary>How far a point (in the building's space) is from the figure; below 1 = on it.</summary>
    public float DistanceTo(Vector2 point)
    {
        var p = point - Position;
        // Nearest point of the body's axis: feet to head, or along the bed.
        var (a, b) = Lying is { } l ? (l.Head, l.Feet) : (Vector2.Zero, new Vector2(0, -Height));
        var axis = Geometry2D.GetClosestPointToSegment(p, a, b);
        return (p - axis).Length() / (HalfWidth * 1.2f);
    }

    public override void _Ready()
    {
        _marks = new Marks(DrawMarks);
        AddChild(_marks);
    }

    public override void _Draw()
    {
        if (_shown.Person is not { } person || Lying is not null || _shown.Alpha <= 0.01f) return;
        if (!Place.Seat) PeopleSprites.Shadow(this, Vector2.Zero, PeopleSprites.Look.RadiusOf(person) / PeopleSprites.Look.FigureScale * Size, _shown.Alpha * 0.6f);
        PeopleSprites.Draw(this, Vector2.Zero, person, _layers.AsSpan(0, _layerCount), _shown.Alpha, Size);
    }

    private void DrawMarks(Marks m)
    {
        var top = Lying is { } l ? l.Head + new Vector2(0, -2) : new Vector2(0, -Height);
        if (_marksShown.Sick)
        {
            var c = top + new Vector2(-Units.ToPixels(0.5), -1);
            m.DrawLine(c + new Vector2(-1.5f, 0), c + new Vector2(1.5f, 0), SettlerView.SickColour, 1f);
            m.DrawLine(c + new Vector2(0, -1.5f), c + new Vector2(0, 1.5f), SettlerView.SickColour, 1f);
        }
        if (_marksShown.Health < 0.999f)
        {
            var bar = new Rect2(-3, 1.5f, 6, 1.2f);
            m.DrawRect(bar, new Color(0, 0, 0, 0.7f));
            m.DrawRect(bar with { Size = new Vector2(6 * Mathf.Clamp(_marksShown.Health, 0, 1), 1.2f) }, new Color(1 - _marksShown.Health, 0.3f + 0.6f * _marksShown.Health, 0.2f));
        }
        if (!_marksShown.Selected) return;
        var at = Lying is null ? Vector2.Zero : Middle;
        m.DrawSetTransform(at, 0, new Vector2(1, 0.5f));
        m.DrawArc(Vector2.Zero, Lying is null ? HalfWidth * 1.8f : HalfWidth * 3, 0, Mathf.Tau, 24, SettlerView.SelectionColour, 0.8f);
        // The name about as big on screen at any zoom: letters scaled with the room would cover it from close by.
        var small = 1.5f / Mathf.Max(_marksShown.Zoom, 1f);
        m.DrawSetTransform(top + new Vector2(0, -2), 0, new Vector2(small, small));
        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(_name, HorizontalAlignment.Left, -1, 12).X;
        m.DrawString(font, new Vector2(-width / 2, 0), _name, HorizontalAlignment.Left, -1, 12, Colors.White);
        m.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }
}
