using System.Text;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;

namespace Settlement.Game.UI.Panels;

/// <summary>One resource (stage R12c, a click on its icon): how much, who makes it, where it goes and lies.</summary>
public sealed partial class ResourcePanel : SidePanel
{
    /// <summary>Buildings listed per part; the rest are counted.</summary>
    private const int MaxLinks = 8;

    private TextureRect _icon = null!;
    private Label _stock = null!;
    private Label _keeping = null!;
    private Label _makers = null!;
    private StockChart _chart = null!;
    private Label _chartNote = null!;
    private Label _uses = null!;
    private Label _stores = null!;
    private HFlowContainer _makerLinks = null!;
    private HFlowContainer _storeLinks = null!;
    private readonly Dictionary<string, BuildingId> _targets = new();

    public StockChart Chart => _chart;
    public string Resource { get; private set; } = "";
    public string Text => string.Join("\n", _stock.Text, _keeping.Text, _makers.Text, _uses.Text, _stores.Text);

    protected override string Title => "Ресурс";

    protected override void Fill(VBoxContainer column)
    {
        var top = AddRow(column);
        top.AddThemeConstantOverride("separation", 10);
        _icon = UiArt.Picture(null, Shell.Art.Look.BuildingIcon);
        top.AddChild(_icon);
        _stock = AddBody(top, size: 14);
        _keeping = AddBody(column, wrap: true);
        var eat = AddButton(AddRow(column), "eat_seed", "З'їсти насіння", () => { Sim.Enqueue(new SetEatSeedCommand(!World.EatSeed)); RequestRefresh(); },
            "Млин змеле й те зерно, що відкладене на посів. Навесні поля засіють абияк");
        eat.ToggleMode = true;
        _chartNote = Part(column, "Запас за останні дні");
        _chart = new StockChart(Shell.Art);
        column.AddChild(_chart);
        _makers = Part(column, "Звідки береться");
        _makerLinks = Links(column, "res_make");
        _uses = Part(column, "Куди йде");
        _stores = Part(column, "Де лежить");
        _storeLinks = Links(column, "res_store");
    }

    private Label Part(VBoxContainer column, string title)
    {
        column.AddChild(new HSeparator());
        AddBody(column, size: 15).Text = title;
        return AddBody(column, wrap: true);
    }

    private HFlowContainer Links(VBoxContainer column, string key)
    {
        var flow = AddFlow(column);
        for (var i = 0; i < MaxLinks; i++)
        {
            var name = $"{key}:{i}";
            AddButton(flow, name, "", () => { if (_targets.TryGetValue(name, out var id)) Tools.ShowBuilding(id); }, "Показати на карті");
        }
        return flow;
    }

    public void Choose(string resource) => Resource = resource;

    public override void Refresh()
    {
        var w = World;
        if (!w.Defs.TryGetResource(Resource, out _)) return;
        var def = w.Defs.Resource(Resource);
        var report = ResourceReport.Of(w, Resource);
        TitleLabel.Text = def.Name;
        _icon.Texture = Shell.Art.Resource(def);
        _stock.Text = ResourceText.Stock(w, def, Shell.Art.Look);

        Say(_keeping, StoringText.Of(w, Resource));
        Buttons["eat_seed"].Visible = w.Defs.Crops.Any(c => c.Resource == Resource && c.SeedPer100M2 > 0);
        Buttons["eat_seed"].SetPressedNoSignal(w.EatSeed);

        _chart.Show(w.Stats.History, Resource);
        _chart.Visible = _chart.Days.Count > 0;
        Say(_chartNote, _chart.Visible ? "" : "Перший стовпчик з'явиться, коли мине день.");

        // Who stands is a button below; the words are for those not built yet.
        var missing = report.Makers.Where(m => m.Standing.Count == 0).Select(m => m.Def.Name).ToList();
        var makers = new StringBuilder();
        if (report.Makers.Count == 0) makers.AppendLine("Ніхто не виробляє" + (def.Price > 0 ? ": лише торгівля" : "") + ".");
        if (missing.Count > 0) makers.AppendLine("Ще не збудовано: " + string.Join(", ", missing));
        var standing = report.Makers.SelectMany(m => m.Standing.Select(id => (Id: id, m.Def))).ToList();
        if (standing.Count > MaxLinks) makers.AppendLine($"Усього: {standing.Count}, показано {MaxLinks}");
        Say(_makers, makers.Tidy());
        Fill("res_make", standing.Select(x => (x.Id, $"{x.Def.Name}: {Units.Describe(w.GetState(x.Id)!.Status)}")).ToList());

        _uses.Text = report.Uses.Count == 0 ? "Нікуди." : string.Join("\n", report.Uses.Select(u => "• " + ResourceText.Use(w, u)));

        Say(_stores, report.Stores.Count == 0 ? "На складах немає." : report.Stores.Count > MaxLinks ? $"Складів: {report.Stores.Count}, показано {MaxLinks}" : "");
        Fill("res_store", report.Stores.Select(x => (x.Building, $"{Names.Building(w, x.Building)}: {x.Amount}")).ToList());
        _makerLinks.Visible = standing.Count > 0;
        _storeLinks.Visible = report.Stores.Count > 0;
    }

    private void Fill(string key, List<(BuildingId Id, string Text)> items)
    {
        for (var i = 0; i < MaxLinks; i++)
        {
            var name = $"{key}:{i}";
            Buttons[name].Visible = i < items.Count;
            if (i >= items.Count) { _targets.Remove(name); continue; }
            Buttons[name].Text = items[i].Text;
            _targets[name] = items[i].Id;
        }
    }

    private static void Say(Label label, string text)
    {
        label.Text = text;
        label.Visible = text.Length > 0;
    }
}
