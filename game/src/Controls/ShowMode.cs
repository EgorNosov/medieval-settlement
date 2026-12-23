using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Game.Controls;

/// <summary>
/// The show (stage R12h): the interface goes, the camera walks through the settlement by itself
/// (<see cref="ShowTour"/> chooses where) and a line tells what it looks at. Any key, click or
/// wheel gives the camera back where it is. The game goes on as it went, also on pause.
/// </summary>
public sealed partial class ShowMode(Main main) : Node
{
    /// <summary>The camera comes this much nearer during a second at one place.</summary>
    private const double Creep = 0.008;

    private GameSimulation? _sim;
    private ShowTour? _tour;
    private HistoryReader? _news;
    private double _at;

    public bool On => _tour is not null;
    public ShowStop? Stop => _tour?.Stop;
    /// <summary>What the line under the picture says.</summary>
    public string Caption { get; private set; } = "";
    public int Stops { get; private set; }

    public void Start(GameSimulation sim)
    {
        if (On) return;
        (_sim, _news, _tour) = (sim, new HistoryReader(sim.World), new ShowTour(sim.World, main.Visuals.Interface.Show));
        Stops = 0;
        main.ShowInterface(false);
        main.Hint.Stays = true;
    }

    public void End()
    {
        if (!On) return;
        _tour = null;
        main.Camera.Lead(null);
        main.WorldView.ShownOpen = null;
        main.Hint.Stays = false;
        main.ShowInterface(true);
    }

    public override void _Process(double delta)
    {
        if (_tour is null || _sim is null) return;
        if (main.Menus.IsOpen)
        {
            End();
            return;
        }
        _at += delta;
        if (_tour.Advance(_news!.News(), delta))
        {
            (_at, Stops) = (0, Stops + 1);
            main.WorldView.ShownOpen = _tour.Stop!.Open;
        }
        if (_tour.Stop is not { } stop) return;
        var w = _sim.World;
        var where = stop.Place.Settler is { } who && main.WorldView.GetSettlerView(who) is { } person ? person.Position : Units.ToScreen(stop.Place.Now(w));
        main.Camera.Lead((where, (float)(stop.Zoom * (1 + Creep * _at)), (float)main.Visuals.Interface.Show.Smooth));
        Caption = Tell(w, stop);
        main.Hint.Say(Caption);
    }

    private static string Tell(GameWorld w, ShowStop stop)
    {
        if (stop.News is { } news) return news.Text;
        if (stop.Place.Settler is { } id && w.GetSettler(id) is { } s)
        {
            var work = s.Workplace is { } at && w.GetBuilding(at) is { } b ? $" · {w.Defs.Building(b.DefId).Name}" : "";
            return $"{s.Name}: {Units.Describe(s.Activity)}{work}";
        }
        if (stop.Place.Building is { } bid && w.GetBuilding(bid) is { } building) return w.Defs.Building(building.DefId).Name;
        var day = w.Day % w.Defs.Calendar.DaysPerYear + 1;
        return $"Рік {YearBook.YearOf(w.Defs, w.Day)}, день {day} · мешканців: {w.SettlerCount}";
    }

    /// <summary>The player takes the camera back. Before everything else, so the key does nothing more.</summary>
    public override void _Input(InputEvent @event)
    {
        if (!On || @event is not (InputEventKey { Pressed: true, Echo: false } or InputEventMouseButton { Pressed: true })) return;
        End();
        GetViewport().SetInputAsHandled();
    }
}
