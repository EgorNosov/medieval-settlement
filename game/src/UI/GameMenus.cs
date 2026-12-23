using System;
using System.Collections.Generic;
using Godot;
using Settlement.Core.Defs;
using Settlement.Simulation.Persistence;

namespace Settlement.Game.UI;

/// <summary>
/// Full-screen menus over the game: main menu (new game, creative mode, load, settings, quit),
/// game menu (Esc / "Меню": resume, save, load, settings, main menu), save/load slot lists and
/// settings. Pure presentation: actions are raised as events and handled by <see cref="Main"/>.
/// </summary>
public partial class GameMenus : CanvasLayer
{
    public enum Screen { None, Main, Game, Save, Load, Settings }

    private Control _root = null!;
    private Control _main = null!;
    private Control _game = null!;
    private Control _slots = null!;
    private Control _settings = null!;
    private Label _slotsTitle = null!;
    private VBoxContainer _slotList = null!;
    private Label _note = null!;
    private Label _settingsBody = null!;
    private LineEdit _seed = null!;
    private Screen _back = Screen.Main;
    private Func<IReadOnlyList<SlotInfo>> _listSlots = () => [];
    private GameSettings _prefs = new();
    private Func<long, string> _dayText = day => $"день {day + 1}";
    private IReadOnlyList<RaceDef> _races = [];
    private int _race;
    private Label _raceInfo = null!;

    /// <summary>Seed (null = random), creative mode, and the founders' race.</summary>
    public event Action<ulong?, bool, string?>? NewGameRequested;
    public event Action<string>? LoadRequested;
    public event Action<string>? SaveRequested;
    public event Action? ResumeRequested;
    public event Action? MainMenuRequested;
    public event Action<GameSettings>? SettingsChanged;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();
    public Screen Current { get; private set; } = Screen.None;
    public bool IsOpen => Current != Screen.None;
    public LineEdit SeedField => _seed;
    public Label Note => _note;
    public Label SettingsBody => _settingsBody;
    /// <summary>The race the next new game's founders are of (null before <see cref="Bind"/>).</summary>
    public string? ChosenRace => _races.Count > 0 ? _races[_race].Id : null;
    public Label RaceInfo => _raceInfo;

    /// <summary>Theme; set before the menus enter the tree.</summary>
    public required UiArt Art { get; init; }

    public override void _Ready()
    {
        Layer = 10;
        _root = new Control { Name = "Menus", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false, Theme = Art.Theme };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        var shade = new ColorRect { Color = new Color(0.06f, 0.06f, 0.08f, 0.82f), MouseFilter = Control.MouseFilterEnum.Ignore };
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(shade);

        // ----- Main menu -----
        var main = Panel("MainMenu", out _main);
        var title = new Label { Text = "Medieval Settlement", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 34);
        main.AddChild(title);
        main.AddChild(new Label { Text = "Симулятор середньовічного поселення", HorizontalAlignment = HorizontalAlignment.Center });
        main.AddChild(new HSeparator());
        var seedRow = new HBoxContainer();
        main.AddChild(seedRow);
        seedRow.AddChild(new Label { Text = "Seed карти:" });
        _seed = new LineEdit { Name = "Seed", PlaceholderText = "випадковий", CustomMinimumSize = new Vector2(200, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        seedRow.AddChild(_seed);
        AddButton(main, "menu:race", "Раса", () => ChooseRace(_race + 1));
        _raceInfo = new Label { Name = "RaceInfo", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
        _raceInfo.AddThemeFontSizeOverride("font_size", 13);
        main.AddChild(_raceInfo);
        AddButton(main, "menu:new", "Нова гра", () => NewGameRequested?.Invoke(ParseSeed(), false, ChosenRace));
        AddButton(main, "menu:creative", "Творчість (вільне будівництво)", () => NewGameRequested?.Invoke(ParseSeed(), true, ChosenRace));
        AddButton(main, "menu:load", "Завантажити", () => Show(Screen.Load));
        AddButton(main, "menu:settings", "Налаштування", () => Show(Screen.Settings));
        AddButton(main, "menu:quit", "Вихід", () => GetTree().Quit());

        // ----- Game menu -----
        var game = Panel("GameMenu", out _game);
        var gameTitle = new Label { Text = "Меню (гра на паузі)", HorizontalAlignment = HorizontalAlignment.Center };
        gameTitle.AddThemeFontSizeOverride("font_size", 24);
        game.AddChild(gameTitle);
        AddButton(game, "game:resume", "Продовжити", () => ResumeRequested?.Invoke());
        AddButton(game, "game:save", "Зберегти", () => Show(Screen.Save));
        AddButton(game, "game:load", "Завантажити", () => Show(Screen.Load));
        AddButton(game, "game:settings", "Налаштування", () => Show(Screen.Settings));
        AddButton(game, "game:mainmenu", "Головне меню", () => MainMenuRequested?.Invoke());

        // ----- Save / load slots -----
        var slots = Panel("Slots", out _slots);
        _slotsTitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _slotsTitle.AddThemeFontSizeOverride("font_size", 24);
        slots.AddChild(_slotsTitle);
        _slotList = new VBoxContainer();
        slots.AddChild(_slotList);
        _note = new Label { Name = "Note", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
        _note.AddThemeColorOverride("font_color", Art.Bad);
        slots.AddChild(_note);
        AddButton(slots, "slots:back", "Назад", () => Show(_back));

        // ----- Settings -----
        var settings = Panel("Settings", out _settings);
        var setTitle = new Label { Text = "Налаштування", HorizontalAlignment = HorizontalAlignment.Center };
        setTitle.AddThemeFontSizeOverride("font_size", 24);
        settings.AddChild(setTitle);
        _settingsBody = new Label();
        settings.AddChild(_settingsBody);
        var choices = new GridContainer { Columns = 2 };
        choices.AddThemeConstantOverride("h_separation", 10);
        choices.AddThemeConstantOverride("v_separation", 8);
        settings.AddChild(choices);
        AddButton(choices, "set:fullscreen", "Повний екран", () => Change(p => p.Fullscreen = !p.Fullscreen));
        AddButton(choices, "set:autosave", "Автозбереження", () => Change(p => p.AutosaveDays = GameSettings.Next(GameSettings.AutosaveChoices, p.AutosaveDays)));
        AddButton(choices, "set:uiscale", "Масштаб інтерфейсу", () => Change(p => p.UiScale = GameSettings.Next(GameSettings.UiScaleChoices, p.UiScale)));
        AddButton(choices, "set:camspeed", "Швидкість камери", () => Change(p => p.CameraSpeed = GameSettings.Next(GameSettings.CameraSpeedChoices, p.CameraSpeed)));
        AddButton(choices, "set:night", "Темрява ночі", () => Change(p => p.NightDarkness = GameSettings.Next(GameSettings.NightDarknessChoices, p.NightDarkness)));
        AddButton(choices, "set:lightning", "Спалахи блискавки", () => Change(p => p.LightningFlash = GameSettings.Next(GameSettings.LightningChoices, p.LightningFlash)));
        AddButton(choices, "set:interiors", "Інтер'єри", () => Change(p => p.Interiors = !p.Interiors));
        AddButton(choices, "set:minimap", "Мінікарта", () => Change(p => p.Minimap = !p.Minimap));
        AddButton(choices, "set:follow", "Камера до тривоги", () => Change(p => p.FollowAlarms = !p.FollowAlarms));
        foreach (var child in choices.GetChildren()) ((Control)child).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        AddButton(settings, "set:back", "Назад", () => Show(_back));
    }

    /// <summary>Where slot lists come from, and the current preferences.</summary>
    public void Bind(Func<IReadOnlyList<SlotInfo>> listSlots, GameSettings prefs, Func<long, string> dayText, IReadOnlyList<RaceDef> races, string startRace)
    {
        _listSlots = listSlots;
        _prefs = prefs;
        _dayText = dayText;
        _races = races;
        var start = 0;
        for (var i = 0; i < races.Count; i++)
            if (races[i].Id == startRace) start = i;
        ChooseRace(start);
    }

    /// <summary>Selects the founders' race by index (wrapping), and shows what it is good at.</summary>
    public void ChooseRace(int index)
    {
        if (_races.Count == 0) return;
        _race = ((index % _races.Count) + _races.Count) % _races.Count;
        var race = _races[_race];
        Buttons["menu:race"].Text = $"Раса засновників: {race.Name}";
        _raceInfo.Text = race.Description;
    }

    /// <summary>
    /// Opens a screen (None closes the menus). Save, load and settings return to the screen they were
    /// opened from: the main menu, or the game menu during a game.
    /// </summary>
    public void Show(Screen screen)
    {
        if (screen is Screen.Main or Screen.Game) _back = screen;
        Current = screen;
        _root.Visible = screen != Screen.None;
        _main.Visible = screen == Screen.Main;
        _game.Visible = screen == Screen.Game;
        _slots.Visible = screen is Screen.Save or Screen.Load;
        _settings.Visible = screen == Screen.Settings;
        if (screen is Screen.Save or Screen.Load) FillSlots(screen == Screen.Save);
        if (screen == Screen.Settings) RefreshSettings();
        if (screen != Screen.Save && screen != Screen.Load) _note.Text = "";
    }

    public void ShowNote(string text) => _note.Text = text;

    public void RefreshSlots()
    {
        if (Current is Screen.Save or Screen.Load) FillSlots(Current == Screen.Save);
    }

    private void FillSlots(bool saving)
    {
        _slotsTitle.Text = saving ? "Зберегти гру" : "Завантажити гру";
        foreach (var key in new List<string>(Buttons.Keys))
            if (key.StartsWith("slot:")) Buttons.Remove(key);
        foreach (var child in _slotList.GetChildren())
        {
            _slotList.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var slot in _listSlots())
        {
            if (saving && slot.Auto) continue;
            var name = slot.Auto ? "Авто " + slot.Slot[4..] : "Слот " + slot.Slot[4..];
            var text = slot.Header is { } h
                ? $"{name}: {(h.Creative ? "творчість, " : "")}{_dayText(h.Day)}, мешканців {h.Population} — {h.SavedAt}"
                : slot.Problem is not null ? $"{name}: пошкоджено" : $"{name}: порожньо";
            var id = slot.Slot;
            AddButton(_slotList, "slot:" + id, text, () =>
            {
                if (saving) SaveRequested?.Invoke(id);
                else LoadRequested?.Invoke(id);
            });
            Buttons["slot:" + id].Disabled = !saving && slot.Header is null && slot.Problem is null;
            Buttons["slot:" + id].Alignment = HorizontalAlignment.Left;
        }
    }

    private void Change(Action<GameSettings> change)
    {
        change(_prefs);
        _prefs.Save();
        RefreshSettings();
        SettingsChanged?.Invoke(_prefs);
    }

    private void RefreshSettings()
    {
        _settingsBody.Text =
            $"Повний екран: {(_prefs.Fullscreen ? "так" : "ні")}\n" +
            $"Автозбереження: {(_prefs.AutosaveDays == 0 ? "вимкнено" : _prefs.AutosaveDays == 1 ? "щодня" : $"кожні {_prefs.AutosaveDays} дні")}\n" +
            $"Масштаб інтерфейсу: {_prefs.UiScale * 100:0}%\n" +
            $"Швидкість камери: {_prefs.CameraSpeed:0}\n" +
            $"Темрява ночі: {_prefs.NightDarkness * 100:0}%\n" +
            $"Спалахи блискавки: {(_prefs.LightningFlash >= 1 ? "повні" : _prefs.LightningFlash > 0 ? "м'які" : "вимкнено")}\n" +
            $"Інтер'єри вибраної будівлі: {(_prefs.Interiors ? "показувати" : "ні")}\n" +
            $"Мінікарта: {(_prefs.Minimap ? "показувати" : "ні")}\n" +
            $"Камера сама показує напади й пожежі: {(_prefs.FollowAlarms ? "так" : "ні")}";
    }

    private ulong? ParseSeed() => ulong.TryParse(_seed.Text.Trim(), out var s) && s > 0 ? s : null;

    private VBoxContainer Panel(string name, out Control holder)
    {
        var center = new CenterContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(600, 0) };
        center.AddChild(panel);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);
        holder = center;
        return box;
    }

    private void AddButton(Container parent, string key, string text, Action onPressed)
    {
        var button = new Button { Text = text, Name = key.Replace(':', '_'), FocusMode = Control.FocusModeEnum.None };
        button.Pressed += onPressed;
        parent.AddChild(button);
        Buttons[key] = button;
    }
}
