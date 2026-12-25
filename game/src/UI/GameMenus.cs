using System;
using System.Collections.Generic;
using Godot;
using Settlement.Core.Defs;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Persistence;

namespace Settlement.Game.UI;

/// <summary>
/// Full-screen menus over the game: main menu (new game, creative mode, load, settings, quit),
/// game menu (Esc / "Меню": resume, save, load, settings, main menu), save/load slot lists and
/// settings. Pure presentation: actions are raised as events and handled by <see cref="Main"/>.
/// </summary>
public partial class GameMenus : CanvasLayer
{
    public const string CopyText = "Скопіювати дані для повідомлення";
    public const string CopiedText = "Скопійовано. Вставте в повідомлення: Ctrl+V";

    public enum Screen { None, Main, Game, Save, Load, Settings, Factions, Crash }

    /// <summary>Which version this is, under the buttons of the main menu (players name it when they report a fault).</summary>
    public Label Version { get; private set; } = null!;
    /// <summary>The village behind the main menu.</summary>
    public MenuBackdrop Backdrop { get; private set; } = null!;
    /// <summary>The player wants to see the log of the session that broke off.</summary>
    public event Action? LogRequested;
    /// <summary>The player wants the facts for a message about a problem in the clipboard.</summary>
    public event Action? ReportRequested;
    private string? _latest;
    private ColorRect _shade = null!;
    private VBoxContainer _crash = null!;
    private Control _crashed = null!;
    private Control _root = null!;
    private Control _factions = null!, _main = null!;
    private Control _game = null!;
    private Control _slots = null!;
    private Control _settings = null!;
    private Label _slotsTitle = null!;
    private VBoxContainer _slotList = null!;
    private Label _note = null!;
    private SettingsScreen _settingsScreen = null!;
    private LineEdit _seed = null!;
    private Screen _back = Screen.Main;
    private Func<IReadOnlyList<SlotInfo>> _listSlots = () => [];
    private Func<long, string> _dayText = day => $"день {day + 1}";
    private IReadOnlyList<RaceDef> _races = [];
    private int _race;
    private Label _raceInfo = null!;
    private IReadOnlyList<DifficultyDef> _difficulties = [];
    private int _difficulty;
    private Label _difficultyInfo = null!, _gameInfo = null!;

    /// <summary>Seed (null = random), creative mode, the founders' race and the difficulty.</summary>
    public event Action<ulong?, bool, string?, string?, IReadOnlyList<string>>? NewGameRequested;
    public event Action<string>? LoadRequested;
    public event Action<string>? SaveRequested;
    public event Action? ResumeRequested;
    /// <summary>The camera is to walk by itself (from the game menu).</summary>
    public event Action? ShowModeRequested;
    public event Action? MainMenuRequested;
    public event Action<GameSettings>? SettingsChanged;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();
    public Screen Current { get; private set; } = Screen.None;
    public bool IsOpen => Current != Screen.None;
    public LineEdit SeedField => _seed;
    public Label Note => _note;
    public SettingsScreen Settings => _settingsScreen;
    /// <summary>The race the next new game's founders are of (null before <see cref="Bind"/>).</summary>
    public string? ChosenRace => _races.Count > 0 ? _races[_race].Id : null;
    public Label RaceInfo => _raceInfo;
    /// <summary>The difficulty of the next new game (null before <see cref="Bind"/>).</summary>
    public string? ChosenDifficulty => _difficulties.Count > 0 ? _difficulties[_difficulty].Id : null;
    public Label DifficultyInfo => _difficultyInfo;
    /// <summary>The factions of the next new game.</summary>
    public FactionPicker Factions { get; } = new() { Name = "Factions" };
    /// <summary>What kind of game is being played, in the game menu.</summary>
    public Label GameInfo => _gameInfo;

    /// <summary>Theme; set before the menus enter the tree.</summary>
    public required UiArt Art { get; init; }
    public required GraphicsLook Graphics { get; init; }
    public required Settlement.Presentation.Light.SmokeLook Smoke { get; init; }
    /// <summary>The keys, changed on the settings screen.</summary>
    public required KeyMap Keys { get; init; }

    public override void _Ready()
    {
        Layer = 10;
        _root = new Control { Name = "Menus", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false, Theme = Art.Theme };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        Backdrop = new MenuBackdrop { Name = "Backdrop" };
        _root.AddChild(Backdrop);
        Backdrop.SetLook(Art.Look.Menu, Smoke);
        Backdrop.ShowMonth(DateTime.Now.Month);
        _shade = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore };
        _shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_shade);

        // ----- Main menu -----
        var main = Panel("MainMenu", out _main);
        _main.AnchorRight = 0.56f; // to the left, so that the village is seen beside it
        var title = new Label { Text = "Сполох", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 34);
        main.AddChild(title);
        main.AddChild(new Label { Text = "Симулятор середньовічного поселення", HorizontalAlignment = HorizontalAlignment.Center });
        main.AddChild(new HSeparator());
        // Slots first, so that a save that cannot be read leaves the player at the list with the reason.
        AddButton(main, "menu:continue", "Продовжити", () =>
        {
            if (_latest is not { } slot) return;
            Show(Screen.Load);
            LoadRequested?.Invoke(slot);
        });
        var seedRow = new HBoxContainer();
        main.AddChild(seedRow);
        seedRow.AddChild(new Label { Text = "Seed карти:" });
        _seed = new LineEdit { Name = "Seed", PlaceholderText = "випадковий", CustomMinimumSize = new Vector2(200, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        seedRow.AddChild(_seed);
        AddButton(main, "menu:race", "Раса", () => ChooseRace(_race + 1));
        _raceInfo = new Label { Name = "RaceInfo", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
        _raceInfo.AddThemeFontSizeOverride("font_size", 13);
        main.AddChild(_raceInfo);
        AddButton(main, "menu:difficulty", "Складність", () => ChooseDifficulty(_difficulty + 1));
        _difficultyInfo = new Label { Name = "DifficultyInfo", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
        _difficultyInfo.AddThemeFontSizeOverride("font_size", 13);
        main.AddChild(_difficultyInfo);
        AddButton(main, "menu:factions", "Фракції", () => Show(Screen.Factions));
        AddButton(main, "menu:new", "Нова гра", () => NewGameRequested?.Invoke(ParseSeed(), false, ChosenRace, ChosenDifficulty, Factions.Chosen));
        AddButton(main, "menu:creative", "Творчість (вільне будівництво)", () => NewGameRequested?.Invoke(ParseSeed(), true, ChosenRace, ChosenDifficulty, Factions.Chosen));
        AddButton(main, "menu:load", "Завантажити", () => Show(Screen.Load));
        var last = new HBoxContainer();
        main.AddChild(last);
        AddButton(last, "menu:settings", "Налаштування", () => Show(Screen.Settings));
        AddButton(last, "menu:quit", "Вихід", () => GetTree().Quit());
        foreach (var key in new[] { "menu:settings", "menu:quit" }) Buttons[key].SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Version = new Label { Name = "Version", Text = $"Версія {ProjectSettings.GetSetting("application/config/version")}", HorizontalAlignment = HorizontalAlignment.Center };
        Version.AddThemeFontSizeOverride("font_size", 13);
        main.AddChild(Version);

        // ----- After a crash -----
        _crash = Panel("CrashNotice", out _crashed);
        var crashTitle = new Label { Text = "Минулого разу гра закрилася раптово", HorizontalAlignment = HorizontalAlignment.Center };
        crashTitle.AddThemeFontSizeOverride("font_size", 24);
        _crash.AddChild(crashTitle);
        _crash.AddChild(new Label
        {
            Text = "Якщо ви самі вимкнули комп'ютер, усе гаразд. Якщо ж гра впала, надішліть розробникам журнал: він підкаже, що сталося."
                + "\nУ журналі може бути ім'я вашого користувача Windows, більше нічого особистого. Сама гра нічого не надсилає.\nВаші збереження на місці.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0),
        });
        AddButton(_crash, "crash:folder", "Показати журнал у теці", () => LogRequested?.Invoke());
        AddButton(_crash, "crash:copy", CopyText, () => { ReportRequested?.Invoke(); Buttons["crash:copy"].Text = CopiedText; });
        AddButton(_crash, "crash:close", "Далі до гри", () => Show(Screen.Main));

        // ----- Factions of the next game -----
        var factions = Panel("FactionChoice", out _factions);
        var factionsTitle = new Label { Text = "Фракції нового світу", HorizontalAlignment = HorizontalAlignment.Center };
        factionsTitle.AddThemeFontSizeOverride("font_size", 24);
        factions.AddChild(factionsTitle);
        factions.AddChild(Factions);
        Factions.Changed += () => Buttons["menu:factions"].Text = $"Фракції: {Factions.Summary}";
        AddButton(factions, "factions:back", "Назад", () => Show(Screen.Main));

        // ----- Game menu -----
        var game = Panel("GameMenu", out _game);
        var gameTitle = new Label { Text = "Меню (гра на паузі)", HorizontalAlignment = HorizontalAlignment.Center };
        gameTitle.AddThemeFontSizeOverride("font_size", 24);
        game.AddChild(gameTitle);
        _gameInfo = new Label { Name = "GameInfo", HorizontalAlignment = HorizontalAlignment.Center };
        game.AddChild(_gameInfo);
        AddButton(game, "game:resume", "Продовжити", () => ResumeRequested?.Invoke());
        AddButton(game, "game:save", "Зберегти", () => Show(Screen.Save));
        AddButton(game, "game:load", "Завантажити", () => Show(Screen.Load));
        AddButton(game, "game:settings", "Налаштування", () => Show(Screen.Settings));
        AddButton(game, "game:show", "Режим показу", () => ShowModeRequested?.Invoke());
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
        _settingsScreen = new SettingsScreen(Art, Graphics, Keys, Buttons);
        _settingsScreen.Changed += prefs => SettingsChanged?.Invoke(prefs);
        _settingsScreen.BackRequested += () => Show(_back);
        _settingsScreen.ReportRequested += () => ReportRequested?.Invoke();
        settings.AddChild(_settingsScreen);
    }

    /// <summary>Where slot lists come from, and the current preferences.</summary>
    public void Bind(Func<IReadOnlyList<SlotInfo>> listSlots, GameSettings prefs, Func<long, string> dayText, IReadOnlyList<RaceDef> races, string startRace,
        IReadOnlyList<DifficultyDef> difficulties, string startDifficulty, IReadOnlyList<FactionDef> factions)
    {
        _listSlots = listSlots;
        _settingsScreen.Bind(prefs);
        _dayText = dayText;
        _races = races;
        var start = 0;
        for (var i = 0; i < races.Count; i++)
            if (races[i].Id == startRace) start = i;
        ChooseRace(start);
        _difficulties = difficulties;
        ChooseDifficulty(Math.Max(0, difficulties.ToList().FindIndex(d => d.Id == startDifficulty)));
        Factions.Bind(factions, Buttons);
    }

    /// <summary>Selects the difficulty by index (wrapping), and shows what it means.</summary>
    public void ChooseDifficulty(int index)
    {
        if (_difficulties.Count == 0) return;
        _difficulty = ((index % _difficulties.Count) + _difficulties.Count) % _difficulties.Count;
        Buttons["menu:difficulty"].Text = $"Складність: {_difficulties[_difficulty].Name}";
        _difficultyInfo.Text = _difficulties[_difficulty].Description;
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
        _factions.Visible = screen == Screen.Factions;
        _crashed.Visible = screen == Screen.Crash;
        // The village of the menu, clear behind the main menu and darker behind the others; in a game its own world shows.
        Backdrop.Visible = _back == Screen.Main && Backdrop.Pictures > 0;
        _shade.Color = new Color(0.06f, 0.06f, 0.08f, screen == Screen.Main && Backdrop.Visible ? (float)Art.Look.Menu.Shade : Backdrop.Visible ? 0.55f : 0.82f);
        _slots.Visible = screen is Screen.Save or Screen.Load;
        _settings.Visible = screen == Screen.Settings;
        if (screen is Screen.Save or Screen.Load) FillSlots(screen == Screen.Save);
        if (screen == Screen.Main) OfferLatest();
        if (screen == Screen.Settings) _settingsScreen.Open(_settingsScreen.Page);
        if (screen != Screen.Save && screen != Screen.Load) _note.Text = "";
    }

    /// <summary>"Continue" says which game it opens, and is not there while nothing is saved.</summary>
    private void OfferLatest()
    {
        var latest = SaveStore.Latest(_listSlots());
        _latest = latest?.Slot;
        var button = Buttons["menu:continue"];
        button.Visible = latest is not null;
        if (latest?.Header is { } h) button.Text = $"Продовжити: {(h.Creative ? "творчість, " : "")}{_dayText(h.Day)}, мешканців {h.Population}";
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
                ? $"{name}: {(h.Creative ? "творчість, " : "")}{(h.Nickname is { } nick ? $"«{nick}», " : "")}{_dayText(h.Day)}, мешканців {h.Population} — {h.SavedAt}"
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
