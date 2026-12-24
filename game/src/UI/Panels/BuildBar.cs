using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Simulation.Military;

namespace Settlement.Game.UI.Panels;

/// <summary>The bar at the bottom: categories and tools, buildings of the open category, what the mouse does now.</summary>
public sealed partial class BuildBar : HudPanel
{
    private HFlowContainer _tabs = null!;
    private HFlowContainer _buildings = null!;
    private Label _mode = null!;

    /// <summary>Category whose building buttons are shown.</summary>
    public string? OpenCategory { get; private set; }

    public string ModeText => _mode.Text;

    protected override void Build()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        GrowVertical = GrowDirection.Begin;
        var column = new VBoxContainer();
        AddChild(column);
        // Rows that wrap: at a larger interface scale nothing runs off the screen.
        _tabs = AddFlow(column);
        _buildings = AddFlow(column);
        _mode = AddLabel(column, "");
        _mode.AddThemeColorOverride("font_color", Shell.Art.Faint);
        _mode.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; // a long hint must not push the bar under the small map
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
        AddButton(_tabs, "tool:grove", "Гай", () => Tools.SetMode(ToolMode.Grove)).TooltipText = "Позначити місце, де лісоруби поблизу садитимуть дерева";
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
            var button = AddButton(_buildings, "build:" + id, "", () =>
            {
                if (def.Wall) Tools.BeginWall(id);
                else Tools.BeginPlacing(id);
            });
            Dress(button, def);
        }
        foreach (var (key, button) in Buttons)
            if (key.StartsWith("cat:")) button.ButtonPressed = key == "cat:" + categoryId;
        Refresh();
    }

    /// <summary>A picture of the building, what it makes in the corner; the words are in the hint and, under the mouse, in the line below.</summary>
    private void Dress(Button button, BuildingDef def)
    {
        var size = Shell.Art.Look.BuildingIcon;
        button.Icon = Shell.Art.Building(def);
        button.ExpandIcon = true;
        button.IconAlignment = HorizontalAlignment.Center;
        button.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        button.CustomMinimumSize = new Vector2(size + 16, size + 8);
        if (World.ProductsOf(def).ToList() is [var product])
        {
            var badge = UiArt.Picture(Shell.Art.Resource(Defs.Resource(product)), Shell.Art.Look.ResourceIcon * 0.85f);
            badge.Name = "Makes";
            button.AddChild(badge);
            badge.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight, margin: 1);
        }
        button.MouseEntered += () => _mode.Text = BuildingText.OfPlan(World, def).Replace("\n", " · ");
        button.MouseExited += ShowMode;
    }

    /// <summary>Hints of the open category; buildings whose technology is missing are disabled.</summary>
    public override void Refresh()
    {
        foreach (var (key, button) in Buttons)
        {
            if (!key.StartsWith("build:")) continue;
            var def = Defs.Building(key[6..]);
            button.Disabled = !World.Research.IsDone(def.RequiresTech);
            button.TooltipText = BuildingText.OfPlan(World, def);
            if (button.GetNodeOrNull<TextureRect>("Makes") is { } badge) badge.Modulate = new Color(1, 1, 1, button.Disabled ? 0.35f : 1);
        }
    }

    /// <summary>What a click does in the present mode.</summary>
    public void ShowMode()
    {
        var defs = Defs;
        _mode.Text = Tools.Mode switch
        {
            ToolMode.Select => "Режим: вибір. Клацніть на будівлю або мешканця, щоб побачити інформацію.",
            ToolMode.PlaceBuilding => $"Будівництво: {defs.Building(Tools.BuildingDefId!).Name}. ЛКМ — поставити, {InputActions.Text(InputActions.RotateLeft)}/{InputActions.Text(InputActions.RotateRight)} — повернути, ПКМ — скасувати.",
            ToolMode.MoveBuilding => $"Переміщення: ЛКМ — нове місце, {InputActions.Text(InputActions.RotateLeft)}/{InputActions.Text(InputActions.RotateRight)} — повернути, ПКМ — скасувати.",
            ToolMode.Road => "Дорога: ЛКМ — початок, ЛКМ — кінець (можна продовжувати). ПКМ — обірвати.",
            ToolMode.Grove => "Гай: ЛКМ — один кут, ЛКМ — інший; почати з позначеного — зняти. ПКМ — скасувати.",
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
