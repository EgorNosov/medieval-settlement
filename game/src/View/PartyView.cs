using System.Collections.Generic;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// A faction's party on the map (stage 8, figures since R6): its people as figures of the faction's
/// race in the faction's colours (soldiers in its gear, the first one with the banner; envoys in
/// cloaks with a staff), in the same small column as before, with a caption and a health bar.
/// </summary>
public partial class PartyView : Node2D
{
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private Color _colour;
    private string _caption = "";
    private int _count;
    private float _hp = 1f;
    private bool _selected;
    private Marks? _marks;
    private bool _fighting;
    private readonly List<PersonLook> _people = new();
    private Func<int, PersonLook> _makePerson = null!;
    private int _anim = -1;
    private int _frame;
    private Facing _facing = Facing.SouthWest;
    private readonly PersonLayer[] _layers = new PersonLayer[PersonDrawList.MaxLayers];

    /// <summary>Metres walked (walking frames).</summary>
    public double Walked;
    public Settlement.Core.Geometry.Vec2? LastGround;

    public string Caption => _caption;
    public int Count => _count;
    public Facing Facing => _facing;
    public int Anim => _anim;
    public IReadOnlyList<PersonLook> People => _people;

    /// <param name="makePerson">Look of member number i (stable for the party).</param>
    public static PartyView Create(Color colour, Func<int, PersonLook> makePerson) => new() { _colour = colour, _makePerson = makePerson };

    /// <summary>Updates what is drawn; redraws only on a change.</summary>
    public void Show(string caption, int count, float hpShare, bool fighting)
    {
        if (caption == _caption && count == _count && Mathf.IsEqualApprox(hpShare, _hp, 0.01f) && fighting == _fighting) return;
        (_caption, _count, _hp, _fighting) = (caption, count, hpShare, fighting);
        while (_people.Count < count) _people.Add(_makePerson(_people.Count));
        QueueRedraw();
    }

    /// <summary>Pose of the whole party (they walk and fight together).</summary>
    public void SetPose(int anim, int frame, Facing facing)
    {
        if (anim == _anim && frame == _frame && facing == _facing) return;
        (_anim, _frame, _facing) = (anim, frame, facing);
        QueueRedraw();
    }

    private bool _far;
    /// <summary>Seen from afar: no caption (the selected party keeps it).</summary>
    public bool Far
    {
        get => _far;
        set { if (_far == value) return; _far = value; QueueRedraw(); }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; QueueRedraw(); }
    }

    public bool Fighting => _fighting;

    /// <summary>The body of member <paramref name="i"/>, who has just been killed.</summary>
    public FallenView? Fallen(int i, double now)
    {
        if (_anim < 0 || i >= _people.Count || i >= _count) return null;
        var n = PersonDrawList.Build(PeopleSprites.Atlas, PeopleSprites.Look, _people[i], new PersonAction(_anim, null, null, false), 0, _facing, _layers);
        return FallenView.Create(Position + Slot(i), now, _facing is Facing.SouthEast or Facing.NorthEast, _people[i], _layers.AsSpan(0, n));
    }

    private Vector2 Slot(int i)
    {
        var spread = 2f * Units.PixelsPerMetre;
        // A small column: two abreast.
        return new Vector2((i % 2 - 0.5f) * spread, (i / 2 - (_count - 1) / 4f) * spread);
    }

    public override void _Draw()
    {
        var s = Units.PixelsPerMetre;
        var spread = 2f * s;
        if (_anim >= 0 && PeopleSprites.Ready)
        {
            var look = PeopleSprites.Look;
            // Back to front within the column.
            for (var i = 0; i < _count && i < _people.Count; i++)
            {
                var person = _people[i];
                var action = new PersonAction(_anim, null, null, false);
                var anim = look.Animation(person.Race, look.AnimationNames[_anim]);
                var frame = _frame % anim.FrameCount;
                var n = PersonDrawList.Build(PeopleSprites.Atlas, look, person, action, frame, _facing, _layers);
                PeopleSprites.Shadow(this, Slot(i), PeopleSprites.Look.RadiusOf(person), 1);
                PeopleSprites.Draw(this, Slot(i), person, _layers.AsSpan(0, n), 1);
            }
        }
        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>Selection, fight ring, caption and strength bar: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        var s = Units.PixelsPerMetre;
        var spread = 2f * s;
        if (_selected) m.DrawArc(Vector2.Zero, (_count / 2 + 2) * spread, 0, Mathf.Tau, 28, SelectionColour, 2f);
        if (_fighting) m.DrawArc(Vector2.Zero, (_count / 2 + 1.5f) * spread, 0, Mathf.Tau, 28, new Color(0.9f, 0.2f, 0.1f, 0.8f), 1.5f);

        if (Far && !_selected) return;
        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(_caption, HorizontalAlignment.Left, -1, 12).X;
        var y = (_count + 1) / 2 * spread / 2 + 1.4f * s;
        m.DrawString(font, new Vector2(-width / 2, y + 10), _caption, HorizontalAlignment.Left, -1, 12, Colors.White);
        var bar = new Rect2(-width / 4, y + 13, width / 2, 3);
        m.DrawRect(bar, new Color(0.2f, 0.2f, 0.2f));
        m.DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * _hp, bar.Size.Y)), new Color(0.3f, 0.85f, 0.3f));
    }
}
