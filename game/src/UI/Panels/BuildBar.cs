using Godot;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Simulation.Military;

namespace Settlement.Game.UI.Panels;

/// <summary>The bar at the bottom: categories and tools, buildings of the open category, what the mouse does now.</summary>
public sealed partial class BuildBar : HudPanel
{
    private HBoxContainer _tabs = null!;
    private HBoxContainer _buildings = null!;
    private Label _mode = null!;

    /// <summary>Category whose building buttons are shown.</summary>
    public string? OpenCategory { get; private set; }

    protected override void Build()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        GrowVertical = GrowDirection.Begin;
        var column = new VBoxContainer();
        AddChild(column);
        _tabs = AddRow(column);
        _tabs.AddThemeConstantOverride("separation", 6);
        _buildings = AddRow(column);
        _buildings.AddThemeConstantOverride("separation", 6);
        _mode = AddLabel(column, "");
        _mode.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));
    }

    public override void Bind()
    {
        ClearButtons(_tabs, "cat:", "tool:");
        // Tabs only for categories that have buildings, in data order.
        foreach (var category in Defs.Categories.Where(c => Defs.Buildings.Any(b => b.Category == c.Id)))
        {
            var id = category.Id;
            AddButton(_tabs, "cat:" + id, category.Name, () => ShowCategory(id));
        }
        _tabs.AddChild(new VSeparator());
        AddButton(_tabs, "tool:road", Defs.Roads[0].Name, () => Tools.SetMode(ToolMode.Road));
        AddButton(_tabs, "tool:demolish", "Знесення", () => Tools.SetMode(ToolMode.Demolish));
        AddButton(_tabs, "tool:select", "Вибір", () => Tools.SetMode(ToolMode.Select));
        ShowCategory(Defs.Buildings[0].Category);
    }

    /// <summary>Shows the build buttons of one category (like clicking its tab).</summary>
    private void ShowCategory(string categoryId)
    {
        OpenCategory = categoryId;
        ClearButtons(_buildings, "build:");
        foreach (var def in Defs.Buildings.Where(b => b.Category == categoryId))
        {
            var id = def.Id;
            AddButton(_buildings, "build:" + id, def.Name, () =>
            {
                if (def.Wall) Tools.BeginWall(id);
                else Tools.BeginPlacing(id);
            });
        }
        foreach (var (key, button) in Buttons)
            if (key.StartsWith("cat:")) button.ButtonPressed = key == "cat:" + categoryId;
        Refresh();
    }

    /// <summary>Build buttons of buildings whose technology is missing are disabled.</summary>
    public override void Refresh()
    {
        foreach (var (key, button) in Buttons)
        {
            if (!key.StartsWith("build:")) continue;
            var def = Defs.Building(key[6..]);
            var locked = !World.Research.IsDone(def.RequiresTech);
            button.Disabled = locked;
            button.TooltipText = locked ? $"Потрібна технологія: {Defs.Tech(def.RequiresTech!).Name}" : "";
        }
    }

    /// <summary>What a click does in the present mode.</summary>
    public void ShowMode()
    {
        var defs = Defs;
        _mode.Text = Tools.Mode switch
        {
            ToolMode.Select => "Режим: вибір. Клацніть на будівлю або мешканця, щоб побачити інформацію.",
            ToolMode.PlaceBuilding => $"Будівництво: {defs.Building(Tools.BuildingDefId!).Name}. ЛКМ — поставити, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.MoveBuilding => "Переміщення: ЛКМ — нове місце, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.Road => "Дорога: ЛКМ — початок, ЛКМ — кінець (можна продовжувати). ПКМ — обірвати.",
            ToolMode.Demolish => "Знесення: ЛКМ по будівлі або дорозі.",
            ToolMode.Wall => $"{defs.Building(Tools.BuildingDefId!).Name}: ЛКМ — початок, ЛКМ — кінець лінії. ПКМ — скасувати.",
            ToolMode.SquadOrder => Tools.PendingOrder switch
            {
                OrderKind.Attack => "Наказ «атака»: клацніть по ворогу. ПКМ — скасувати.",
                OrderKind.Garrison => "Наказ «у вежу»: клацніть по вежі. ПКМ — скасувати.",
                _ => $"Наказ «{Units.Describe(Tools.PendingOrder)}»: клацніть місце на карті. ПКМ — скасувати.",
            },
            _ => "",
        };
    }
}
