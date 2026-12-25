using System;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Buildings;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Game.Debug;
using Settlement.Game.UI;
using Settlement.Game.View;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;

namespace Settlement.Game;

/// <summary>
/// Composition root: loads definitions and settings, shows the main menu, creates or loads the
/// simulation and wires the presentation nodes to it. Drives the simulation once per frame and
/// writes autosaves.
///
/// Command-line user arguments (after "--"):
///   --seed=N        put N into the main menu's seed field; "new map" then picks seeds that
///                   follow from N (the same maps every run: the autotest relies on it)
///   --saves=DIR     folder for save slots (default user://saves)
///   --autotest      run the scripted UI test (see Debug/AutoTest.cs) and quit
///   --shots=DIR     where the autotest stores screenshots
/// </summary>
public partial class Main : Node2D
{
    private DefDatabase _defs = null!;
    public DefDatabase Defs => _defs;
    /// <summary>How things look (data/visuals), read by the view only.</summary>
    public VisualCatalog Visuals { get; private set; } = null!;
    private long _lastAutosaveDay;
    private bool _wasPaused;
    private SessionMark? _session;
    private KeyMap _keys = null!;
    private ScreenHint _hint = null!;
    private ShowMode _show = null!;
    /// <summary>The camera walking by itself.</summary>
    public ShowMode ShowMode => _show;
    public ScreenHint Hint => _hint;
    private CameraBookmarks _bookmarks = null!;

    public GameSimulation Sim { get; private set; } = null!;
    /// <summary>A game is running or loaded (false while the main menu is shown at start).</summary>
    public bool HasGame => Sim is not null;
    public WorldView WorldView { get; private set; } = null!;
    public SoundView Sound { get; private set; } = null!;
    public CameraController Camera { get; private set; } = null!;
    public ToolController Tools { get; private set; } = null!;
    public Hud Hud { get; private set; } = null!;
    public GameMenus Menus { get; private set; } = null!;
    public SaveStore Saves { get; private set; } = null!;
    public GameSettings Settings { get; private set; } = null!;
    /// <summary>Slot of the last autosave written in this session (for the autotest).</summary>
    public string? LastAutosave { get; private set; }

    public override void _Ready()
    {
        _keys = InputActions.Keys();
        InputActions.Apply(_keys);

        try
        {
            _defs = DefDatabase.LoadFromDirectory(DataPaths.DefsDirectory());
            Visuals = VisualCatalog.LoadFromDirectory(DataPaths.VisualsDirectory(), _defs);
            // People are painted on a worker thread while the menu is up; the first map waits for it.
            var visuals = DataPaths.VisualsDirectory();
            var people = Settlement.Presentation.People.PeopleLook.LoadFromFile(System.IO.Path.Combine(visuals, Settlement.Presentation.People.PeopleLook.FileName), _defs);
            var beasts = Settlement.Presentation.Beasts.BeastLooks.LoadFromFile(System.IO.Path.Combine(visuals, Settlement.Presentation.Beasts.BeastLooks.FileName), _defs);
            if (Settlement.Presentation.People.EnemyLooks.Undrawn(_defs, people, beasts) is { Count: > 0 } undrawn)
                throw new System.IO.InvalidDataException($"No look in people.json or beasts.json for enemies: {string.Join(", ", undrawn)}");
            View.PeopleSprites.Start(people);
            View.BeastSprites.Start(beasts);
        }
        catch (Exception ex) when (ex is DefValidationException or System.IO.InvalidDataException or System.Text.Json.JsonException)
        {
            GD.PushError(ex.Message);
            AddChild(new Label { Text = "Помилка в даних гри:\n" + ex.Message, Position = new Vector2(20, 20) });
            return;
        }

        var args = OS.GetCmdlineUserArgs();
        var autotest = Array.IndexOf(args, "--autotest") >= 0;
        if (!autotest) FormerHome.Bring(System.IO.Path.Combine(OS.GetDataDir(), OS.GetName() == "Windows" ? "Godot" : "godot", "app_userdata", "Medieval Settlement"), ProjectSettings.GlobalizePath("user://"));
        string? savesDir = null;
        ulong? seed = null;
        foreach (var a in args)
        {
            if (a.StartsWith("--seed=") && ulong.TryParse(a["--seed=".Length..], out var s)) seed = s;
            if (a.StartsWith("--saves=")) savesDir = a["--saves=".Length..];
        }
        _seedChain = seed;
        // The autotest never touches the player's own saves.
        Saves = new SaveStore(savesDir ?? ProjectSettings.GlobalizePath(autotest ? "user://autotest_saves" : "user://saves"));
        Settings = autotest || Array.IndexOf(args, "--film") >= 0 ? new GameSettings() : GameSettings.Load();

        Sound = new SoundView { Name = "Sound" };
        AddChild(Sound);
        Sound.Load(Visuals.Sound);
        // Every button clicks, also those made later.
        GetTree().NodeAdded += node => { if (node is BaseButton button) button.Pressed += () => Sound.Say("click"); };
        WorldView = new WorldView { Name = "WorldView", Sounds = Sound };
        Tools = new ToolController { Name = "Tools" };
        Camera = new CameraController { Name = "Camera" };
        var art = new UiArt(Visuals);
        Hud = new Hud { Name = "Hud", Visible = false, Art = art, Night = () => WorldView.Atmosphere.Light.Glow };
        Menus = new GameMenus { Name = "Menus", Art = art, Graphics = Visuals.Graphics, Smoke = Visuals.Light.Smoke, Keys = _keys };
        AddChild(WorldView);
        AddChild(Tools);
        AddChild(Camera);
        AddChild(Hud);
        AddChild(Menus);
        _hint = new ScreenHint { Name = "Hint" };
        AddChild(_hint);
        _show = new ShowMode(this) { Name = "ShowMode" };
        AddChild(_show);
        Camera.MakeCurrent();
        GetWindow().SizeChanged += ApplyUiScale;

        Hud.NewMapRequested += () => StartNewGame(NewRandomSeed(), Sim.World.Creative.Enabled, Sim.World.PlayerRace, Sim.World.Difficulty.Id, [.. Sim.World.Diplomacy.Factions.Select(f => f.Id)]);
        Hud.MenuRequested += OpenGameMenu;
        Tools.LookAtRequested += at => Camera.CenterOn(Units.ToScreen(at));
        Menus.NewGameRequested += (s, creative, race, difficulty, factions) => StartNewGame(s ?? NewRandomSeed(), creative, race, difficulty, factions);
        Menus.LoadRequested += LoadSlot;
        Menus.SaveRequested += SaveSlot;
        Menus.ResumeRequested += CloseGameMenu;
        Menus.ShowModeRequested += () => { CloseGameMenu(); _show.Start(Sim); };
        Menus.MainMenuRequested += () => Menus.Show(GameMenus.Screen.Main);
        Menus.SettingsChanged += ApplySettings;
        Hud.MinimapToggled += () =>
        {
            Settings.Minimap = !Settings.Minimap;
            Settings.Save();
            ApplySettings(Settings);
        };
        _bookmarks = new CameraBookmarks(Settings.Bookmarks);
        Hud.Map.Minimap.Bookmarks = () => _bookmarks.Of(Sim.World.Seed);
        Hud.ImportantNews += () => Sound.Say("news");
        Hud.AlarmRaised += at => { if (!_show.On) Camera.GlideTo(Units.ToScreen(at)); };
        Menus.Bind(Saves.List, Settings, DayText, _defs.Races, _defs.Start.Race, _defs.Difficulties, _defs.DefaultDifficulty.Id, _defs.Factions);
        ApplySettings(Settings);

        if (seed is { } fixedSeed) Menus.SeedField.Text = fixedSeed.ToString();
        Menus.LogRequested += ShowLastLog;
        Menus.ReportRequested += () => DisplayServer.ClipboardSet(Report().Text());
        Menus.Show(GameMenus.Screen.Main);
        // Tools of the developers are stopped anyhow, and that is no crash.
        if (!new[] { "--autotest", "--bench", "--showcase", "--film" }.Any(args.Contains))
        {
            _session = new SessionMark(ProjectSettings.GlobalizePath("user://"), System.Environment.ProcessId, GameRuns);
            if (_session.Begin()) Menus.Show(GameMenus.Screen.Crash);
        }

        if (autotest) AddChild(new AutoTest { Name = "AutoTest" });
        if (Array.IndexOf(args, "--bench") >= 0)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            AddChild(new Debug.Bench { Name = "Bench" });
        }
        if (Array.IndexOf(args, "--showcase") >= 0) AddChild(new Debug.Showcase { Name = "Showcase" });
        if (Array.IndexOf(args, "--film") >= 0) AddChild(new Debug.Film { Name = "Film" });
    }

    /// <summary>A process of this number, and it is a game: numbers are given again to other programs.</summary>
    private static bool GameRuns(int id)
    {
        try
        {
            using var other = System.Diagnostics.Process.GetProcessById(id);
            using var own = System.Diagnostics.Process.GetCurrentProcess();
            return !other.HasExited && other.ProcessName == own.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Opens the folder of logs at the log of the session before this one.</summary>
    private void ShowLastLog()
    {
        var logs = ProjectSettings.GlobalizePath("user://logs");
        OS.ShellShowInFileManager(SessionMark.LastLog(logs, "godot.log") ?? logs);
    }

    /// <summary>The facts for a message about a problem: of the game played now, or of the one saved last.</summary>
    public ProblemReport Report()
    {
        var size = DisplayServer.WindowGetSize();
        var game = Sim?.World is { } w
            ? new ProblemReport.PlayedGame(w.Seed, DayText(w.Day), w.SettlerCount, w.Creative.Enabled, w.Difficulty.Name)
            : SaveStore.Latest(Saves.List())?.Header is { } h ? new ProblemReport.PlayedGame(h.Seed, DayText(h.Day), h.Population, h.Creative, Saved: true) : null;
        return new ProblemReport
        {
            Version = (string)ProjectSettings.GetSetting("application/config/version"), System = $"{OS.GetName()} {OS.GetVersion()}",
            Video = RenderingServer.GetVideoAdapterName(), Driver = RenderingServer.GetCurrentRenderingDriverName(),
            Window = $"{size.X}×{size.Y}", Quality = Menus.Graphics.Level(Settings.Quality).Name, Game = game,
        };
    }

    public override void _ExitTree() => _session?.End();

    public void StartNewGame(ulong seed, bool creative = false, string? race = null, string? difficulty = null, System.Collections.Generic.IReadOnlyCollection<string>? factions = null)
    {
        Bind(new GameSimulation(_defs, seed, creative: creative, race: race, difficulty: difficulty, factions: factions));
        Hud.ShowMessage(creative ? $"Творчість: нова карта, seed {seed}" : $"Нова карта, seed {seed}");
        GD.Print($"New game: seed={seed}, creative={creative}, race={Sim.World.PlayerRace}, map {Sim.World.Map.Width}x{Sim.World.Map.Height} cells, start={Sim.World.Map.StartPosition}");
    }

    private void Bind(GameSimulation sim)
    {
        Sim = sim;
        WorldView.Bind(Sim, Visuals);
        Sound.Bind(Sim.World);
        Tools.Bind(Sim, WorldView);
        Hud.Bind(Sim, Tools);
        _show.End();
        ShowInterface(true);
        _lastAutosaveDay = Sim.World.Day;

        var map = Sim.World.Map;
        Camera.SetMapBounds(map.WorldWidth, map.WorldHeight);
        Camera.Zoom = Vector2.One;
        Camera.CenterOn(Units.ToScreen(map.StartPosition));
        Menus.Show(GameMenus.Screen.None);
    }

    public void SaveSlot(string slot)
    {
        if (Sim is null) return;
        try
        {
            Saves.Save(Sim, slot, SavedAt());
            Menus.RefreshSlots();
            Menus.ShowNote($"Збережено: {slot}");
            Hud.ShowMessage("Гру збережено");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Menus.ShowNote("Не вдалося зберегти: " + ex.Message);
        }
    }

    public void LoadSlot(string slot)
    {
        try
        {
            var sim = Saves.Load(_defs, slot);
            sim.Clock.Pause();
            Bind(sim);
            Hud.ShowMessage($"Завантажено: {DayText(sim.World.Day)} (пауза — {InputActions.Text(InputActions.TogglePause)}, щоб продовжити)");
        }
        catch (SaveException ex)
        {
            Menus.ShowNote(ex.Error switch
            {
                SaveError.Corrupted => "Збереження пошкоджене (контрольна сума не збігається).",
                SaveError.UnsupportedVersion => "Збереження з новішої версії гри.",
                SaveError.DataMismatch => "Збереження не відповідає поточним даним гри.",
                SaveError.Missing => "Слот порожній.",
                _ => "Це не файл збереження.",
            });
        }
        catch (System.IO.IOException ex)
        {
            Menus.ShowNote("Не вдалося прочитати файл: " + ex.Message);
        }
    }

    public void OpenGameMenu()
    {
        if (Sim is null || Menus.IsOpen) return;
        _wasPaused = Sim.Clock.IsPaused;
        Sim.Clock.Pause();
        Menus.GameInfo.Text = Sim.World.Creative.Enabled ? "Творчість" : $"Складність: {Sim.World.Difficulty.Name}";
        Menus.Show(GameMenus.Screen.Game);
    }

    private void CloseGameMenu()
    {
        Menus.Show(GameMenus.Screen.None);
        if (!_wasPaused) Sim.Clock.Resume();
    }

    /// <summary>The chosen interface scale, or the largest at which the panels fit the window.</summary>
    public void ApplyUiScale()
    {
        var size = GetWindow().Size;
        GetTree().Root.ContentScaleFactor = (float)PanelLayout.Scale(Settings.UiScale, size.X, size.Y);
    }

    private void ApplySettings(GameSettings s)
    {
        var fullscreen = DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;
        if (s.Fullscreen != fullscreen)
            DisplayServer.WindowSetMode(s.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
        ApplyUiScale();
        Sound.SetVolumes(s);
        Camera.PanSpeed = s.CameraSpeed;
        InputActions.Apply(_keys);
        Hud.MinimapShown = s.Minimap;
        Hud.FollowAlarms = s.FollowAlarms;
        if (WorldView is null) return;
        WorldView.NightDarkness = s.NightDarkness;
        WorldView.Weather.FlashStrength = s.LightningFlash;
        WorldView.InteriorsEnabled = s.Interiors;
        WorldView.Quality = Visuals.Graphics.Level(s.Quality);
    }

    public override void _Process(double delta)
    {
        Camera.KeysEnabled = !Menus.IsOpen;
        WorldView.Halted = Menus.IsOpen;
        if (Sim is null) Sound.Hear(null, WorldView, true, delta);
        if (Sim is null || Menus.IsOpen) return;
        Sim.Update(delta);
        Autosave();
    }

    /// <summary>Writes an autosave when a new game day starts (every N days, see settings).</summary>
    private void Autosave()
    {
        var day = Sim.World.Day;
        if (Settings.AutosaveDays <= 0 || day == _lastAutosaveDay || day % Settings.AutosaveDays != 0) return;
        _lastAutosaveDay = day;
        try
        {
            LastAutosave = Saves.AutoSave(Sim, SavedAt());
            Hud.ShowMessage("Автозбереження");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Hud.ShowMessage("Автозбереження не вдалося: " + ex.Message);
        }
    }

    /// <summary>Hides the panels and every mark over the world (stage R12e), to look at the settlement alone or to take a picture.</summary>
    public void ShowInterface(bool shown)
    {
        Hud.Visible = shown;
        View.Marks.Show(GetViewport(), shown);
        if (!shown) _hint.Say($"Інтерфейс сховано. {InputActions.Text(InputActions.HideInterface)} або Esc — повернути.");
        else _hint.Say("");
    }

    /// <summary>
    /// Hiding the interface (Esc too brings it back). Ctrl and a digit remember the view, Shift and the digit bring it back. Before the other keys:
    /// the digits alone set the speed.
    /// </summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (Sim is null || Menus.IsOpen || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (@event.IsActionPressed(InputActions.ShowMode))
        {
            _show.Start(Sim);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event.IsActionPressed(InputActions.HideInterface) || !Hud.Visible && @event.IsActionPressed(InputActions.Cancel))
        {
            ShowInterface(!Hud.Visible);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.CtrlPressed == key.ShiftPressed) return;
        var number = (int)(key.PhysicalKeycode - Key.Key0);
        if (number is < 1 or > CameraBookmarks.Count) return;
        GetViewport().SetInputAsHandled();
        var seed = Sim.World.Seed;
        if (key.CtrlPressed)
        {
            var at = Units.Iso.Unproject(new Vec2(Camera.Position.X, Camera.Position.Y));
            _bookmarks.Set(seed, number, new CameraBookmark(at.X, at.Y, Camera.Zoom.X));
            Settings.Save();
            Hud.ShowMessage($"Місце {number} запам'ятовано. Shift+{number} — повернутися сюди");
        }
        else if (_bookmarks.Of(seed).TryGetValue(number, out var mark))
        {
            Camera.Zoom = Vector2.One * Mathf.Clamp((float)mark.Zoom, Camera.MinZoom, Camera.MaxZoom);
            Camera.CenterOn(Units.ToScreen(mark.At));
        }
        else Hud.ShowMessage($"Місця {number} ще немає. Ctrl+{number} запам'ятає те, що на екрані");
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Sim is null || Menus.IsOpen) return;
        if (@event.IsActionPressed(InputActions.TogglePause)) Sim.Clock.TogglePause();
        else if (@event.IsActionPressed(InputActions.Speed1)) SetSpeed(1);
        else if (@event.IsActionPressed(InputActions.Speed2)) SetSpeed(2);
        else if (@event.IsActionPressed(InputActions.Speed3)) SetSpeed(3);
        else if (@event.IsActionPressed(InputActions.Cancel) || @event.IsActionPressed(InputActions.GameMenu)) OpenGameMenu();
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void SetSpeed(double speed)
    {
        Sim.Clock.SetSpeed(speed);
        Sim.Clock.Resume();
    }

    private string DayText(long day)
    {
        var perYear = _defs.Calendar.DaysPerYear;
        return $"рік {day / perYear + 1}, день {day % perYear + 1}";
    }

    // Wall-clock time is only a label for the player; the simulation never sees it.
    private static string SavedAt() => DateTime.Now.ToString("yyyy-MM-dd HH:mm");

    // The seed itself is player input, so a non-deterministic source is fine here; with --seed=N
    // on the command line new maps follow from N instead, so a run can be repeated exactly.
    private ulong? _seedChain;
    private ulong NewRandomSeed()
    {
        if (_seedChain is not { } previous) return (ulong)System.Random.Shared.NextInt64(1, int.MaxValue);
        var z = previous + 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        var next = z % int.MaxValue + 1;
        _seedChain = next;
        return next;
    }
}
