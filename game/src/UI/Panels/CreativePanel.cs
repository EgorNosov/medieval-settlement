using Godot;
using Settlement.Core.Defs;
using Settlement.Simulation.Commands;

namespace Settlement.Game.UI.Panels;

/// <summary>Tools of creative games: resources, weather, seasons, people, threats.</summary>
public sealed partial class CreativePanel : SidePanel
{
    private Label _body = null!;
    private int _resource;

    public Label Body => _body;
    /// <summary>Resource the panel adds or removes.</summary>
    public string Resource => Defs.Resources[_resource].Id;

    protected override string Title => "Творчість";

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column);
        var crRow1 = AddRow(column);
        AddButton(crRow1, "cr:infinite", "Нескінченні ресурси", () => Send(new SetInfiniteResourcesCommand(!World.Creative.InfiniteResources)));
        AddButton(crRow1, "cr:threats", "Напади", () => Send(new SetThreatsCommand(!World.ThreatsEnabled)));
        var crRow2 = AddRow(column);
        AddButton(crRow2, "cr:season", "Пора року", () => Send(new SetSeasonCommand(NextIndex(World.Creative.Season, Defs.Seasons.Count))));
        AddButton(crRow2, "cr:weather", "Погода", () => Send(new SetWeatherCommand(NextIndex(World.Creative.Weather, Defs.Weather.Count))));
        AddButton(crRow2, "cr:snow", "Сніг", () => Send(new SetSnowCommand(NextStep(World.Creative.Snow, Defs.Creative.SnowSteps))));
        AddButton(crRow2, "cr:time", "Час доби", () => Send(new SetTimeOfDayCommand(NextPhase(World.Creative.TimeOfDay))));
        // Strength of the weather and the wind (stage R10f).
        var crWind = AddRow(column);
        AddButton(crWind, "cr:strength", "Сила погоди", () => Send(new SetWeatherStrengthCommand(NextStep(World.Creative.Intensity, Defs.Creative.WeatherSteps))));
        AddButton(crWind, "cr:wind", "Вітер", () => Send(new SetWindCommand(World.Creative.WindAngle, NextStep(World.Creative.Wind, Defs.Creative.WindSteps))));
        AddButton(crWind, "cr:wind_turn", "Напрям вітру", () => Send(new SetWindCommand(NextAngle(World.Creative.WindAngle, Defs.Creative.WindTurn), World.Creative.Wind)));
        var crRow3 = AddRow(column);
        AddButton(crRow3, "cr:res_prev", "<", () => { StepResource(-1); Refresh(); });
        AddButton(crRow3, "cr:res_next", ">", () => { StepResource(1); Refresh(); });
        AddButton(crRow3, "cr:res_add", "+50", () => Send(new AddResourceCommand(Resource, 50)));
        AddButton(crRow3, "cr:res_remove", "−50", () => Send(new AddResourceCommand(Resource, -50)));
        var crRow4 = AddRow(column);
        AddButton(crRow4, "cr:pop_add", "Мешканці +5", () => Send(new ChangePopulationCommand(5)));
        AddButton(crRow4, "cr:pop_remove", "Мешканці −5", () => Send(new ChangePopulationCommand(-5)));
        var crRow5 = AddRow(column);
        AddButton(crRow5, "cr:research_all", "Усі технології", () => Send(new ResearchAllCommand()));
        AddButton(crRow5, "cr:finish_all", "Добудувати все", () => Send(new FinishAllConstructionCommand()));
    }

    public override void Bind() => _resource = 0;

    private void Send(IGameCommand command)
    {
        Sim.Enqueue(command);
        RequestRefresh();
    }

    /// <summary>Following the clock → dawn → day → dusk → night → following the clock.</summary>
    private static DayPhase? NextPhase(DayPhase? current) =>
        current is { } p ? (p == DayPhase.Night ? null : p + 1) : DayPhase.Dawn;

    private static string PhaseName(DayPhase p) => p switch
    {
        DayPhase.Dawn => "світанок",
        DayPhase.Day => "день",
        DayPhase.Dusk => "вечір",
        _ => "ніч",
    };

    /// <summary>Cycles null (automatic) → 0 → 1 → … → last → null.</summary>
    private static int? NextIndex(int? current, int count) => current is { } i ? (i + 1 < count ? i + 1 : null) : 0;

    /// <summary>Next value of a list of steps, then none (back to the climate's own), then the first again.</summary>
    private static double? NextStep(double? current, IReadOnlyList<double> steps)
    {
        if (current is not { } v) return steps.Count > 0 ? steps[0] : null;
        for (var i = 0; i < steps.Count; i++)
            if (Math.Abs(steps[i] - v) < 1e-9) return i + 1 < steps.Count ? steps[i + 1] : null;
        return null;
    }

    /// <summary>Turns a fixed wind by a step (degrees) from 0; after a full round back to the weather's own.</summary>
    private static double? NextAngle(double? current, double turn)
    {
        if (current is not { } a) return 0;
        var next = (Mathf.RadToDeg(a) + 360 + 1e-6) % 360 + turn;
        return next > 360 - 1e-3 ? null : Mathf.DegToRad(Math.Round(next, 3));
    }

    private void StepResource(int step)
    {
        var n = Defs.Resources.Count;
        _resource = ((_resource + step) % n + n) % n;
    }

    public override void Refresh()
    {
        var w = World;
        var c = w.Creative;
        _body.Text =
            "Будівництво безкоштовне й миттєве.\n" +
            $"Нескінченні ресурси: {(c.InfiniteResources ? "так" : "ні")}   Напади й події: {(w.ThreatsEnabled ? "увімкнено" : "вимкнено")}\n" +
            $"Пора року: {(c.Season is { } s ? w.Defs.Seasons[s].Name : "за календарем")} ({w.Season.Name})\n" +
            $"Погода: {(c.Weather is { } x ? w.Defs.Weather[x].Name + (w.Defs.WeatherPossible(x, w.Climate.Season) ? "" : " — не в цю пору") : "випадкова")} ({w.Weather.Name})\n" +
            $"Сила погоди: {(c.Intensity is { } si ? $"{si:P0}" : "випадкова")}   Вітер: {(c.Wind is { } wi ? $"{wi:P0}" : "за погодою")}, напрям: {(c.WindAngle is not null ? "обрано" : "за погодою")}\n" +
            $"Сніг: {(c.Snow is { } sn ? $"{sn:P0}" + (w.Defs.SnowCanLie(w.Climate.Season) ? "" : " — не в цю пору") : "за погодою")} ({w.Climate.Snow:P0}), лід {w.Climate.Ice:P0}\n" +
            $"Час доби: {(c.TimeOfDay is { } tod ? PhaseName(tod) : "за годинником")}\n" +
            $"Ресурс: {w.Defs.Resources[_resource].Name} — на складах {w.StockTotal(Resource)}\n" +
            $"Мешканців: {w.SettlerCount}";
    }
}
