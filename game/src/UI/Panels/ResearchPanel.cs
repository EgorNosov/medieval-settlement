using System.Text;
using Godot;
using Settlement.Simulation.Commands;

namespace Settlement.Game.UI.Panels;

/// <summary>Technologies: what is being studied and a button per technology.</summary>
public sealed partial class ResearchPanel : SidePanel
{
    private Label _body = null!;
    private VBoxContainer _techs = null!;

    public Label Body => _body;

    protected override string Title => "Дослідження";

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column, wrap: true);
        _techs = new VBoxContainer();
        column.AddChild(_techs);
    }

    public override void Bind() => ClearButtons(_techs, "tech:");

    public override void Refresh()
    {
        var w = World;
        var r = w.Research;
        var schools = w.Buildings.Count(b => w.Defs.Building(b.DefId).Research is not null && w.IsComplete(b.Id));
        var text = new StringBuilder();
        text.AppendLine(schools == 0 ? "Немає школи — дослідження стоять." : $"Шкіл: {schools}");
        text.AppendLine(r.Current is { } cur
            ? $"Досліджується: {w.Defs.Tech(cur).Name} ({r.ProgressOf(cur):0}/{w.Defs.Tech(cur).Cost:0})"
            : "Нічого не досліджується — виберіть технологію.");
        _body.Text = text.Tidy();

        foreach (var tech in w.Defs.Techs)
        {
            var key = "tech:" + tech.Id;
            if (!Buttons.TryGetValue(key, out var button))
            {
                var id = tech.Id;
                AddButton(_techs, key, "", () => { Sim.Enqueue(new SetResearchCommand(id)); RequestRefresh(); });
                button = Buttons[key];
                button.Alignment = HorizontalAlignment.Left;
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            var done = r.IsDone(tech.Id);
            var state = done ? "досліджено"
                : r.Current == tech.Id ? $"{r.ProgressOf(tech.Id):0}/{tech.Cost:0} — зараз"
                : w.CanResearch(tech.Id) ? $"{r.ProgressOf(tech.Id):0}/{tech.Cost:0}"
                : "потрібно: " + string.Join(", ", tech.Requires.Select(q => w.Defs.Tech(q).Name));
            button.Text = $"{tech.Name} [{state}]: {tech.Description}";
            button.Disabled = done || !w.CanResearch(tech.Id) || r.Current == tech.Id;
        }
    }
}
