using Godot;
using Settlement.Simulation.Economy;

namespace Settlement.Game.UI;

/// <summary>What lay in the stores at the end of each of the last days, a bar a day (stage R12d). The hint names the day under the mouse.</summary>
public sealed partial class StockChart : Control
{
    private const float LabelRoom = 16;
    private readonly UiArt _art;
    private readonly List<(long Day, int Amount)> _days = [];
    private int _hover = -1;

    public StockChart() : this(null!) { }

    public StockChart(UiArt art)
    {
        _art = art;
        CustomMinimumSize = new Vector2(0, 84);
        MouseFilter = MouseFilterEnum.Stop;
        MouseExited += () => Hover(-1);
    }

    /// <summary>The days shown, oldest first.</summary>
    public IReadOnlyList<(long Day, int Amount)> Days => _days;

    /// <summary>Days whose stock is known (older saves do not tell).</summary>
    public void Show(IReadOnlyList<DayRecord> history, string resource)
    {
        var days = history.Where(d => d.Stock.ContainsKey(resource)).Select(d => (d.Day, d.Stock[resource])).ToList();
        if (days.SequenceEqual(_days)) return;
        _days.Clear();
        _days.AddRange(days);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion m && _days.Count > 0) Hover(Math.Clamp((int)(m.Position.X / Step), 0, _days.Count - 1));
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        if (_days.Count == 0) return "";
        var (day, amount) = _days[Math.Clamp((int)(atPosition.X / Step), 0, _days.Count - 1)];
        return $"День {day + 1}: {amount}";
    }

    private float Step => Math.Min(Size.X / Math.Max(1, _days.Count), 44);

    private void Hover(int day)
    {
        if (day == _hover) return;
        _hover = day;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_days.Count == 0) return;
        var font = GetThemeDefaultFont();
        var floor = Size.Y - LabelRoom;
        var most = Math.Max(1, _days.Max(d => d.Amount));
        for (var i = 0; i < _days.Count; i++)
        {
            var height = (floor - LabelRoom) * _days[i].Amount / most;
            var bar = new Rect2(i * Step + 1, floor - height, Step - 2, height);
            DrawRect(bar, i == _hover ? _art.Wood.Darkened(0.25f) : _art.Wood);
            // Words only at the ends and at the highest day; the rest are in the hint.
            if (i == 0 || i == _days.Count - 1) Text($"д. {_days[i].Day + 1}", bar, Size.Y - 3, _art.Faint);
            if (i == _days.Count - 1 || _days[i].Amount == most && _days.FindIndex(d => d.Amount == most) == i) Text(_days[i].Amount.ToString(), bar, bar.Position.Y - 3, _art.Ink);
        }
        DrawLine(new Vector2(0, floor), new Vector2(_days.Count * Step, floor), _art.Faint, 1);

        void Text(string words, Rect2 bar, float y, Color colour)
        {
            var width = font.GetStringSize(words, HorizontalAlignment.Left, -1, 12).X;
            DrawString(font, new Vector2(Math.Max(0, bar.GetCenter().X - width / 2), y), words, HorizontalAlignment.Left, -1, 12, colour);
        }
    }
}
