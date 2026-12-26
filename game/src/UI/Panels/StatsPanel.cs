using System.Text;
using Godot;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI.Panels;

/// <summary>Population and the economy: what was made and spent today and on an average day.</summary>
public sealed partial class StatsPanel : SidePanel
{
    private Label _body = null!;

    public Label Body => _body;

    protected override string Title => "Економіка";
    public override float Width => 420;

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column);
    }

    public override void Refresh()
    {
        var w = World;
        var stats = w.Stats;
        var text = new StringBuilder();
        text.AppendLine($"Днів минуло: {w.Day}. Прибуло: {stats.TotalArrivals}, народилося: {stats.TotalBirths}, померло: {stats.TotalDeaths}");
        if (w.SettlerCount > 0)
        {
            var ages = w.Settlers.Select(w.AgeOf).ToList();
            text.AppendLine($"Вік: {ages.Min()}–{ages.Max()}, у середньому {ages.Average():0}");
        }
        text.AppendLine(FamilyText.Count(w));
        if (KinText.Council(w) is { Length: > 0 } council) text.AppendLine(council);
        if (SkillText.Count(w) is { Length: > 0 } skills) text.AppendLine(skills);
        var last = stats.History.Count > 0 ? stats.History[^1] : null;
        if (last is not null)
            text.AppendLine($"Учора: населення {last.Population}, настрій {last.AverageMood * 100:0}%, здоров'я {last.AverageHealth * 100:0}%");
        text.AppendLine($"Ресурс: сьогодні +/−  ·  середнє за день +/− ({stats.History.Count} дн.)");
        foreach (var r in w.Defs.Resources)
        {
            var pt = stats.ProducedToday.GetValueOrDefault(r.Id);
            var ct = stats.ConsumedToday.GetValueOrDefault(r.Id);
            var pa = stats.AveragePerDay(r.Id, produced: true);
            var ca = stats.AveragePerDay(r.Id, produced: false);
            if (pt + ct == 0 && pa + ca == 0) continue;
            text.AppendLine($"  {r.Name}: +{pt} / −{ct}  ·  +{pa:0.#} / −{ca:0.#}");
        }
        _body.Text = text.Tidy();
    }
}
