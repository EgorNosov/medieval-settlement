using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Beasts;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// An enemy: people (bandits, factions' warriors) as figures from the people atlas in the pose of
/// what they do, beasts from the beast
/// atlas, all with a thin red ring at their feet.
/// TEMP: monsters (the troll) are still a disc with a letter, until stage В3 gives them a figure.
/// </summary>
public partial class EnemyView : Node2D
{
    private static readonly Color Rim = new(0.9f, 0.15f, 0.1f);
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private Color _colour;
    private string _label = "";
    private string _name = "";
    private float _radius;
    private float _hp = 1f;
    private Color? _loot;
    private bool _selected;
    private Marks? _marks;
    private PersonLook? _person;
    private BeastFigure? _beast;
    private int _beastAnim = -1;
    private readonly PersonLayer[] _layers = new PersonLayer[PersonDrawList.MaxLayers];
    private int _layerCount;
    private PersonAction _action = new(-1, null, null, false);
    private int _frame = -1;
    private Facing _facing = Facing.SouthWest;
    private bool _simplified;

    /// <summary>Metres walked (walking frames).</summary>
    public double Walked;
    public Settlement.Core.Geometry.Vec2? LastGround;

    /// <summary>The person drawn; null for a disc.</summary>
    public PersonLook? Person => _person;
    /// <summary>The beast drawn; null for people and discs.</summary>
    public BeastFigure? Beast => _beast;
    public string? BeastAction => _beast is { } b && _beastAnim >= 0 ? b.Look.Animations[_beastAnim].Name : null;
    /// <summary>The beast's way in eighths of a circle.</summary>
    public int BeastFacing { get; private set; } = 2;
    private bool IsDisc => _person is null && _beast is null;
    public PersonAction Action => _action;
    public Facing Facing => _facing;
    public int Frame => _frame;
    /// <summary>Screen height of what is drawn (pixels at zoom 1).</summary>
    public float FigureHeight => _person is { } p ? Units.ToPixels(PeopleSprites.Look.HeightOf(p) * Units.Iso.HeightScale)
        : _beast is { } b ? Units.ToPixels(b.Look.Height * 1.3 * BeastSprites.ScaleOf(b) * Units.Iso.HeightScale) : _radius;
    /// <summary>Half the width of what is drawn.</summary>
    public float HalfWidth => _radius;

    public static EnemyView Create(PersonLook person, string name) =>
        new() { _person = person, _name = name, _radius = Units.ToPixels(PeopleSprites.Look.RadiusOf(person)) * 1.3f };

    public static EnemyView Create(BeastFigure beast, string name) =>
        new() { _beast = beast, _name = name, _radius = Units.ToPixels(beast.Look.Radius * BeastSprites.ScaleOf(beast)) };

    /// <summary>Sets the pose of a beast; redraws only when something visible changed.</summary>
    public void SetBeastPose(int anim, int frame, int facing)
    {
        if (anim == _beastAnim && frame == _frame && facing == BeastFacing) return;
        (_beastAnim, _frame, BeastFacing) = (anim, frame, facing);
        QueueRedraw();
    }

    /// <summary>Sets the pose of a figure; redraws only when something visible changed.</summary>
    public void SetPose(PersonAction action, int frame, Facing facing, bool simplified)
    {
        if (_person is null || action == _action && frame == _frame && facing == _facing && simplified == _simplified) return;
        (_action, _frame, _facing, _simplified) = (action, frame, facing, simplified);
        _layerCount = PersonDrawList.Build(PeopleSprites.Atlas, PeopleSprites.Look, _person, action, frame, facing, _layers, simplified);
        QueueRedraw();
    }

    /// <summary>Bigger enemies (more hit points) are drawn bigger.</summary>
    public static EnemyView Create(Color colour, string label, string name, double maxHp) =>
        new() { _colour = colour, _label = label, _name = name, _radius = Units.ToPixels(Mathf.Clamp(0.6 + maxHp / 400.0, 0.8, 1.8)) };

    /// <summary>Share of hit points left, 0..1.</summary>
    public float HpShare
    {
        get => _hp;
        set { if (Mathf.IsEqualApprox(_hp, value, 0.01f)) return; _hp = value; QueueRedraw(); }
    }

    /// <summary>Colour of stolen goods carried, null when empty-handed.</summary>
    public Color? Loot
    {
        get => _loot;
        set { if (_loot == value) return; _loot = value; QueueRedraw(); }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; QueueRedraw(); }
    }

    public override void _Draw()
    {
        if (_person is { } person)
        {
            PeopleSprites.Shadow(this, Vector2.Zero, PeopleSprites.Look.RadiusOf(person), 1);
            DrawRing();
            PeopleSprites.Draw(this, Vector2.Zero, person, _layers.AsSpan(0, _layerCount), 1);
        }
        else if (_beast is { } beast)
        {
            PeopleSprites.Shadow(this, Vector2.Zero, beast.Look.Radius * BeastSprites.ScaleOf(beast), 1);
            DrawRing();
            BeastSprites.Draw(this, Vector2.Zero, beast, _beastAnim, _frame, BeastFacing);
        }
        else DrawDisc();

        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>The red ring under an enemy's feet: tells foe from settler at a glance, by night as well.</summary>
    private void DrawRing()
    {
        var a = PeopleSprites.Ambient;
        var c = new Color(Rim.R / Mathf.Max(a.R, 0.05f), Rim.G / Mathf.Max(a.G, 0.05f), Rim.B / Mathf.Max(a.B, 0.05f), 0.75f);
        DrawSetTransform(Vector2.Zero, 0, new Vector2(1, 0.5f));
        DrawArc(Vector2.Zero, _radius, 0, Mathf.Tau, 24, c, 1.4f, true);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private void DrawDisc()
    {
        var r = _radius;
        DrawCircle(Vector2.Zero, r, _colour);
        DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 20, Rim, 2f);
        var font = ThemeDB.FallbackFont;
        var size = (int)Mathf.Clamp(r * 1.3f, 8, 20);
        var w = font.GetStringSize(_label, HorizontalAlignment.Left, -1, size).X;
        DrawString(font, new Vector2(-w / 2, size * 0.35f), _label, HorizontalAlignment.Left, -1, size, Colors.White);

        if (_loot is { } loot)
        {
            var s = r * 0.8f;
            var sack = new Rect2(r * 0.4f, -r * 1.3f, s, s);
            DrawRect(sack, loot);
            DrawRect(sack, loot.Darkened(0.5f), filled: false, width: 1f);
        }
    }

    /// <summary>Health bar, selection and name: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        var r = _radius;
        var font = ThemeDB.FallbackFont;
        if (_hp < 0.999f)
        {
            var bar = new Rect2(-r, IsDisc ? -r - 6 : 3, 2 * r, 3);
            m.DrawRect(bar, new Color(0, 0, 0, 0.7f));
            m.DrawRect(bar with { Size = new Vector2(2 * r * Mathf.Clamp(_hp, 0, 1), 3) }, new Color(0.9f, 0.2f, 0.15f));
        }

        if (_selected)
        {
            if (!IsDisc) m.DrawSetTransform(Vector2.Zero, 0, new Vector2(1, 0.5f));
            m.DrawArc(Vector2.Zero, r + 3, 0, Mathf.Tau, 24, SelectionColour, 2f);
            m.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            var nw = font.GetStringSize(_name, HorizontalAlignment.Left, -1, 12).X;
            m.DrawString(font, new Vector2(-nw / 2, IsDisc ? -r - 10 : -FigureHeight - 6), _name, HorizontalAlignment.Left, -1, 12, Colors.White);
        }
    }
}
