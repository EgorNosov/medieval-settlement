using System;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// A settler drawn as a figure of its race (stage R6): layered sprites from the people atlas,
/// tinted with the person's colours, in the pose of its task. The node sits at the foot, so
/// depth sorting against buildings and plants uses the same ground point as theirs. It only shows
/// what <see cref="WorldView"/> tells it; nothing here decides anything about the settler.
/// </summary>
public partial class SettlerView : Node2D
{
    internal static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);
    internal static readonly Color SickColour = new(0.3f, 0.85f, 0.3f);

    private PersonLook _person = null!;
    private string _name = "";
    private readonly PersonLayer[] _layers = new PersonLayer[PersonDrawList.MaxLayers];
    private int _layerCount;
    private PersonAction _action = new(-1, null, null, false);
    private int _frame = -1;
    private Facing _facing;
    private bool _simplified;
    private float _alpha = 1;
    private bool _selected;
    private string? _soldier;
    private bool _sick;
    private float _health = 1f;
    private Marks? _marks;

    // Presentation-only state kept between frames (WorldView updates it).
    /// <summary>Metres walked so far (drives the walking frames).</summary>
    public double Walked;
    /// <summary>Last drawn ground position (to measure walking).</summary>
    public Vec2? LastGround;
    /// <summary>Current crowd offset (metres), eased towards <see cref="TargetOffset"/>.</summary>
    public Vec2 Offset;
    public Vec2 TargetOffset;
    /// <summary>In a building, at its door or outside (stage R11a).</summary>
    public Doorway Door = Doorway.Outside;
    /// <summary>What the person does in the opened building they are in (stage R11d), null elsewhere.</summary>
    public (Settlement.Simulation.Buildings.BuildingId Building, PersonAction Action, bool Asleep)? RoomAction;
    /// <summary>Written over the selected person, so it is brought up to date when somebody is selected or the families' names change.</summary>
    public string PersonName
    {
        get => _name;
        set { if (_name == value) return; _name = value; _marks?.QueueRedraw(); }
    }
    /// <summary>0 = fully inside a building (hidden) .. 1 = outside.</summary>
    public double Presence => Door.Presence;

    public PersonLook Person => _person;
    /// <summary>Wears winter clothes now (stage R7, looks only).</summary>
    public bool Winter { get; set; }
    /// <summary>How grey the drawn hair is, 0..1.</summary>
    public double Grey { get; set; }
    /// <summary>Drawn size against a grown-up's: children are smaller (С3).</summary>
    public double Size { get; set; } = 1;
    public Facing Facing => _facing;
    public PersonAction Action => _action;
    public int Frame => _frame;
    public float Alpha => _alpha;
    public int LayerCount => _layerCount;
    public ReadOnlySpan<PersonLayer> Layers => _layers.AsSpan(0, _layerCount);
    public bool Simplified => _simplified;
    /// <summary>Times the figure was redrawn (the bench and the autotest check it stays low).</summary>
    public int Redraws { get; private set; }

    /// <summary>Unit whose gear the figure wears (null = civilian clothes).</summary>
    public string? GearUnit { get; private set; }

    public static SettlerView Create(PersonLook person, string name, string? gearUnit) => new() { _person = person, _name = name, GearUnit = gearUnit };

    /// <summary>Changes the look (a settler joined or left the army).</summary>
    public void SetPerson(PersonLook person, string? gearUnit)
    {
        _person = person;
        GearUnit = gearUnit;
        _action = new PersonAction(-1, null, null, false);
        QueueRedraw();
        _marks?.QueueRedraw();
    }

    /// <summary>Sets the pose; rebuilds the layers and redraws only when something visible changed.</summary>
    public void SetPose(PersonAction action, int frame, Facing facing, float alpha, bool simplified)
    {
        alpha = Mathf.Clamp(alpha, 0, 1);
        if (action == _action && frame == _frame && facing == _facing && simplified == _simplified && Mathf.Abs(alpha - _alpha) < 0.04f
            && (alpha > 0 || _alpha == 0))
            return;
        (_action, _frame, _facing, _alpha, _simplified) = (action, frame, facing, alpha, simplified);
        _layerCount = PersonDrawList.Build(PeopleSprites.Atlas, PeopleSprites.Look, _person, action, frame, facing, _layers, simplified);
        QueueRedraw();
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; _marks?.QueueRedraw(); }
    }

    /// <summary>Letter of the soldier's unit, null for a civilian (the gear itself is in the figure).</summary>
    public string? Soldier
    {
        get => _soldier;
        set { if (_soldier == value) return; _soldier = value; _marks?.QueueRedraw(); }
    }

    public bool Sick
    {
        get => _sick;
        set { if (_sick == value) return; _sick = value; _marks?.QueueRedraw(); }
    }

    /// <summary>Health 0..1; a bar is drawn below full health.</summary>
    public float Health
    {
        get => _health;
        set { if (Mathf.IsEqualApprox(_health, value, 0.01f)) return; _health = value; _marks?.QueueRedraw(); }
    }

    /// <summary>Badly wounded: lies on the ground, or in the arms of the neighbour who carries it.</summary>
    public bool Lying
    {
        get => _lying;
        set { if (_lying == value) return; _lying = value; QueueRedraw(); }
    }

    /// <summary>In somebody's arms (while <see cref="Lying"/>).</summary>
    public bool InArms
    {
        get => _inArms;
        set { if (_inArms == value) return; _inArms = value; QueueRedraw(); }
    }

    private bool _lying, _inArms;

    /// <summary>
    /// Carries a torch (stage R8: walking outdoors by night). The flame is drawn with the figure, its
    /// colour divided by the ambient so the scene light leaves it bright; its pool of light on the
    /// ground is drawn with the others (LightPoolsView).
    /// </summary>
    public bool Torch
    {
        get => _torch;
        set
        {
            if (_torch == value) return;
            _torch = value;
            QueueRedraw();
        }
    }

    private bool _torch;
    private static readonly Color TorchStick = new(0.22f, 0.15f, 0.09f);
    private static readonly Color TorchFlame = new(1f, 0.62f, 0.25f, 0.9f);
    private static readonly Color TorchCore = new(1f, 0.9f, 0.6f);

    /// <summary>The torch held up at the side: a short stick and its flame.</summary>
    private void DrawTorch()
    {
        var h = FigureHeight;
        var side = Units.ToPixels(PeopleSprites.Look.RadiusOf(_person)) * 1.05f;
        var hand = new Vector2(side, -h * 0.55f);
        var tip = hand + new Vector2(side * 0.25f, -h * 0.28f);
        DrawLine(hand, tip, TorchStick, Mathf.Max(1f, h * 0.05f));
        var size = Mathf.Max(1.2f, h * 0.065f);
        var a = PeopleSprites.Ambient;
        Color Shine(Color c) => new(c.R / Mathf.Max(a.R, 0.05f), c.G / Mathf.Max(a.G, 0.05f), c.B / Mathf.Max(a.B, 0.05f), c.A * _alpha);
        DrawCircle(tip + new Vector2(0, -size * 0.6f), size, Shine(TorchFlame), true, -1, true);
        DrawCircle(tip + new Vector2(0, -size * 0.5f), size * 0.5f, Shine(TorchCore), true, -1, true);
    }

    /// <summary>Screen height of the figure (pixels at zoom 1), for marks above the head.</summary>
    public float FigureHeight => Units.ToPixels(PeopleSprites.Look.HeightOf(_person) * Units.Iso.HeightScale);

    public override void _Ready()
    {
        _marks = new Marks(DrawMarks);
        AddChild(_marks);
    }

    /// <summary>The figure and its shadow, lit by the scene light.</summary>
    public override void _Draw()
    {
        Redraws++;
        var radius = PeopleSprites.Look.RadiusOf(_person);
        if (_alpha > 0.01f)
        {
            if (!_inArms) PeopleSprites.Shadow(this, Vector2.Zero, radius, _alpha);
            if (_lying)
            {
                // As the fallen lie (FallenView), in the arms at their height.
                var pose = PeopleSprites.Look.Fall.At(PeopleSprites.Look.Fall.Fall, true);
                DrawSetTransform(_inArms ? new Vector2(-1, -1.5f) * (Units.ToPixels(radius) * 1.6f) : Vector2.Zero,
                    Mathf.DegToRad((float)pose.Angle), new Vector2(1, (float)pose.Height));
            }
            PeopleSprites.Draw(this, Vector2.Zero, _person, _layers.AsSpan(0, _layerCount), _alpha);
            if (_lying) DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            if (_torch) DrawTorch();
        }
    }

    /// <summary>Sickness, health bar, selection and name: drawn over the figure, never darkened by night.</summary>
    private void DrawMarks(Marks m)
    {
        var radius = PeopleSprites.Look.RadiusOf(_person);
        var top = -FigureHeight;
        var font = ThemeDB.FallbackFont;
        if (_sick)
        {
            var c = new Vector2(-Units.ToPixels(0.6), top - 3);
            m.DrawLine(c + new Vector2(-3, 0), c + new Vector2(3, 0), SickColour, 2f);
            m.DrawLine(c + new Vector2(0, -3), c + new Vector2(0, 3), SickColour, 2f);
        }
        var r = Units.ToPixels(radius) * 1.3f;
        if (_health < 0.999f)
        {
            var bar = new Rect2(-r, 3, 2 * r, 2.5f);
            m.DrawRect(bar, new Color(0, 0, 0, 0.7f));
            m.DrawRect(bar with { Size = new Vector2(2 * r * Mathf.Clamp(_health, 0, 1), 2.5f) },
                new Color(1 - _health, 0.3f + 0.6f * _health, 0.2f));
        }
        if (_selected)
        {
            m.DrawSetTransform(Vector2.Zero, 0, new Vector2(1, 0.5f));
            m.DrawArc(Vector2.Zero, r + 3, 0, Mathf.Tau, 24, SelectionColour, 2f);
            m.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            var label = _soldier is { } letter ? $"{_name} [{letter}]" : _name;
            var width = font.GetStringSize(label, HorizontalAlignment.Left, -1, 12).X;
            m.DrawString(font, new Vector2(-width / 2, top - 6), label, HorizontalAlignment.Left, -1, 12, Colors.White);
        }
    }
}
