using System;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Game.Debug;
using Settlement.Game.UI;
using Settlement.Game.View;
using Settlement.Simulation.Engine;

namespace Settlement.Game;

/// <summary>
/// Composition root: loads definitions, creates the simulation and wires the
/// presentation nodes to it. Drives the simulation once per frame.
///
/// Command-line user arguments (after "--"):
///   --seed=N        start with a fixed map seed
///   --autotest      run the scripted UI test (see Debug/AutoTest.cs) and quit
///   --shots=DIR     where the autotest stores screenshots
/// </summary>
public partial class Main : Node2D
{
    private DefDatabase _defs = null!;

    public GameSimulation Sim { get; private set; } = null!;
    public WorldView WorldView { get; private set; } = null!;
    public CameraController Camera { get; private set; } = null!;
    public ToolController Tools { get; private set; } = null!;
    public Hud Hud { get; private set; } = null!;

    public override void _Ready()
    {
        InputActions.Register();

        try
        {
            _defs = DefDatabase.LoadFromDirectory(DataPaths.DefsDirectory());
        }
        catch (DefValidationException ex)
        {
            GD.PushError(ex.Message);
            AddChild(new Label { Text = "Помилка в даних гри:\n" + ex.Message, Position = new Vector2(20, 20) });
            return;
        }

        WorldView = new WorldView { Name = "WorldView" };
        Tools = new ToolController { Name = "Tools" };
        Camera = new CameraController { Name = "Camera" };
        Hud = new Hud { Name = "Hud" };
        AddChild(WorldView);
        AddChild(Tools);
        AddChild(Camera);
        AddChild(Hud);
        Camera.MakeCurrent();
        Hud.NewMapRequested += () => StartNewGame(NewRandomSeed());

        var args = OS.GetCmdlineUserArgs();
        ulong? seed = null;
        foreach (var a in args)
            if (a.StartsWith("--seed=") && ulong.TryParse(a["--seed=".Length..], out var s)) seed = s;
        StartNewGame(seed ?? NewRandomSeed());

        if (Array.IndexOf(args, "--autotest") >= 0) AddChild(new AutoTest { Name = "AutoTest" });
    }

    public void StartNewGame(ulong seed)
    {
        Sim = new GameSimulation(_defs, seed);
        WorldView.Bind(Sim);
        Tools.Bind(Sim, WorldView);
        Hud.Bind(Sim, Tools);

        var map = Sim.World.Map;
        Camera.SetMapBounds(new Vector2(Units.ToPixels(map.WorldWidth), Units.ToPixels(map.WorldHeight)));
        Camera.Zoom = Vector2.One;
        Camera.CenterOn(Units.ToPixels(map.StartPosition));
        Hud.ShowMessage($"Нова карта, seed {seed}");
        GD.Print($"New game: seed={seed}, map {map.Width}x{map.Height} cells ({map.WorldWidth:0} x {map.WorldHeight:0} m), start={map.StartPosition}");
    }

    public override void _Process(double delta)
    {
        Sim?.Update(delta);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Sim is null) return;
        if (@event.IsActionPressed(InputActions.TogglePause)) Sim.Clock.TogglePause();
        else if (@event.IsActionPressed(InputActions.Speed1)) SetSpeed(1);
        else if (@event.IsActionPressed(InputActions.Speed2)) SetSpeed(2);
        else if (@event.IsActionPressed(InputActions.Speed3)) SetSpeed(3);
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void SetSpeed(double speed)
    {
        Sim.Clock.SetSpeed(speed);
        Sim.Clock.Resume();
    }

    // The seed itself is player input, so a non-deterministic source is fine here.
    private static ulong NewRandomSeed() => (ulong)System.Random.Shared.NextInt64(1, int.MaxValue);
}
