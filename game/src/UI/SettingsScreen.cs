using Godot;
using Settlement.Game.Controls;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI;

/// <summary>
/// The settings in tabs (stage R12e). Each line is a name and a button with the present value; a
/// click takes the next one. A click on a key waits for another key to be pressed.
/// </summary>
public sealed partial class SettingsScreen : VBoxContainer
{
    private const float PageHeight = 330;

    private sealed record Row(string Key, string Name, Func<GameSettings, string> Value);

    private readonly UiArt _art;
    private readonly GraphicsLook _graphics;
    private readonly KeyMap _keys;
    private readonly Dictionary<string, Button> _buttons;
    private readonly List<Row> _rows = [];
    private readonly Dictionary<string, Control> _pages = [];
    private GameSettings _prefs = new();
    private Label _note = null!;
    private KeyAction? _waiting;

    public SettingsScreen() : this(null!, null!, null!, null!) { }

    /// <param name="buttons">Named buttons of the menus.</param>
    public SettingsScreen(UiArt art, GraphicsLook graphics, KeyMap keys, Dictionary<string, Button> buttons) =>
        (_art, _graphics, _keys, _buttons) = (art, graphics, keys, buttons);

    public event Action<GameSettings>? Changed;
    public event Action? BackRequested;
    public event Action? ReportRequested;

    public string Page { get; private set; } = "";
    /// <summary>All lines of all tabs, "name: value".</summary>
    public string Text => string.Join("\n", _rows.Select(r => $"{r.Name}: {r.Value(_prefs)}"));
    public string Note => _note.Text;
    /// <summary>Said when the window is too small for the chosen scale (<see cref="PanelLayout.Scale"/>).</summary>
    private string ScaleNote(GameSettings s)
    {
        var size = GetWindow().Size;
        var real = PanelLayout.Scale(s.UiScale, size.X, size.Y);
        return real < s.UiScale - 0.005 ? $" (у цьому вікні {real * 100:0}%)" : "";
    }

    /// <summary>A key is being chosen: the next one pressed is taken.</summary>
    public bool WaitsForKey => _waiting is not null;
    /// <summary>The tab a button is on.</summary>
    public string? PageOf(string key) => _buttons.TryGetValue(key, out var b) ? _pages.FirstOrDefault(p => p.Value.IsAncestorOf(b)).Key : null;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 10);
        var title = new Label { Text = "Налаштування", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 24);
        AddChild(title);
        var tabs = new HBoxContainer { Alignment = AlignmentMode.Center };
        AddChild(tabs);
        // Every page takes the same room, so the tabs and the button below stay put.
        var room = new MarginContainer { CustomMinimumSize = new Vector2(620, PageHeight) };
        AddChild(room);

        var game = AddPage("game", "Гра");
        AddRow(game, "autosave", "Автозбереження", p => p.AutosaveDays == 0 ? "вимкнено" : p.AutosaveDays == 1 ? "щодня" : $"кожні {p.AutosaveDays} дні",
            p => p.AutosaveDays = GameSettings.Next(GameSettings.AutosaveChoices, p.AutosaveDays));
        AddRow(game, "follow", "Камера сама показує напади й пожежі", p => p.FollowAlarms ? "так" : "ні", p => p.FollowAlarms = !p.FollowAlarms);
        AddRow(game, "interiors", "Інтер'єри вибраної будівлі", p => p.Interiors ? "показувати" : "ні", p => p.Interiors = !p.Interiors);
        game.AddChild(new Label
        {
            Text = "Щось зламалося? Скопіюйте версію гри, назву відеокарти й номер карти, щоб додати їх до повідомлення. Імені та тек там немає.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 0),
        });
        AddButton(game, "set:copy", GameMenus.CopyText, () => { ReportRequested?.Invoke(); _buttons["set:copy"].Text = GameMenus.CopiedText; });

        var graphics = AddPage("graphics", "Графіка");
        AddRow(graphics, "quality", "Якість графіки", p => _graphics.Level(p.Quality).Name, p => p.Quality = _graphics.After(p.Quality).Id,
            "Нижча якість: менше трави, без тіней рослин і силуетів людей за деревами");
        AddRow(graphics, "fullscreen", "Повний екран", p => p.Fullscreen ? "так" : "ні", p => p.Fullscreen = !p.Fullscreen);
        AddRow(graphics, "night", "Темрява ночі", p => $"{p.NightDarkness * 100:0}%", p => p.NightDarkness = GameSettings.Next(GameSettings.NightDarknessChoices, p.NightDarkness));
        AddRow(graphics, "lightning", "Спалахи блискавки", p => p.LightningFlash >= 1 ? "повні" : p.LightningFlash > 0 ? "м'які" : "вимкнено",
            p => p.LightningFlash = GameSettings.Next(GameSettings.LightningChoices, p.LightningFlash));

        var sound = AddPage("sound", "Звук");
        AddVolume(sound, "volume", "Гучність", p => p.Volume, (p, v) => p.Volume = v);
        AddVolume(sound, "volnature", "Природа", p => p.VolumeNature, (p, v) => p.VolumeNature = v, "Вітер, дощ, грім, вода, птахи й цвіркуни");
        AddVolume(sound, "volsettlement", "Поселення", p => p.VolumeSettlement, (p, v) => p.VolumeSettlement = v, "Кузня, сокири, молотки, млин, гомін людей");
        AddVolume(sound, "volevents", "Події", p => p.VolumeEvents, (p, v) => p.VolumeEvents = v, "Дзвін на сполох, пожежа, важливі новини");
        AddVolume(sound, "volinterface", "Кнопки", p => p.VolumeInterface, (p, v) => p.VolumeInterface = v);

        var look = AddPage("interface", "Інтерфейс");
        AddRow(look, "uiscale", "Масштаб інтерфейсу", p => $"{p.UiScale * 100:0}%{ScaleNote(p)}", p => p.UiScale = GameSettings.Next(GameSettings.UiScaleChoices, p.UiScale));
        AddRow(look, "minimap", "Мінікарта", p => p.Minimap ? "показувати" : "ні", p => p.Minimap = !p.Minimap);

        var controls = AddPage("controls", "Керування");
        AddRow(controls, "camspeed", "Швидкість камери", p => $"{p.CameraSpeed:0}", p => p.CameraSpeed = GameSettings.Next(GameSettings.CameraSpeedChoices, p.CameraSpeed));
        var keys = new GridContainer { Columns = 4 };
        keys.AddThemeConstantOverride("h_separation", 10);
        keys.AddThemeConstantOverride("v_separation", 3);
        controls.AddChild(keys);
        foreach (var action in _keys.Actions)
        {
            keys.AddChild(new Label { Text = action.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill });
            AddButton(keys, "key:" + action.Id, "", () => Wait(action)).CustomMinimumSize = new Vector2(110, 0);
        }
        AddButton(controls, "keys:reset", "Клавіші як спочатку", () => { _keys.Reset(); KeysChanged("Усі клавіші як спочатку."); });
        _note = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _note.AddThemeFontSizeOverride("font_size", 13);
        controls.AddChild(_note);

        AddButton(this, "set:back", "Назад", () => BackRequested?.Invoke());
        Open("game");

        VBoxContainer AddPage(string key, string name)
        {
            var page = new VBoxContainer { Name = key, Visible = false };
            page.AddThemeConstantOverride("separation", 6);
            room.AddChild(page);
            _pages[key] = page;
            AddButton(tabs, "tab:" + key, name, () => Open(key)).ToggleMode = true;
            return page;
        }
    }

    public void Bind(GameSettings prefs)
    {
        _prefs = prefs;
        _keys.Load(prefs.Keys, InputActions.IsKey);
        Refresh();
    }

    public void Open(string page)
    {
        Page = page;
        Wait(null);
        _buttons["set:copy"].Text = GameMenus.CopyText;
        foreach (var (key, control) in _pages)
        {
            control.Visible = key == page;
            _buttons["tab:" + key].SetPressedNoSignal(key == page);
        }
    }

    private void AddVolume(VBoxContainer page, string key, string name, Func<GameSettings, float> value, Action<GameSettings, float> set, string hint = "") =>
        AddRow(page, key, name, p => value(p) <= 0 ? "вимкнено" : $"{value(p) * 100:0}%", p => set(p, GameSettings.Next(GameSettings.VolumeChoices, value(p))), hint);

    private void AddRow(VBoxContainer page, string key, string name, Func<GameSettings, string> value, Action<GameSettings> next, string hint = "")
    {
        var line = new HBoxContainer();
        page.AddChild(line);
        line.AddChild(new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = hint, MouseFilter = MouseFilterEnum.Pass });
        var button = AddButton(line, "set:" + key, "", () => { next(_prefs); Save(); });
        button.CustomMinimumSize = new Vector2(180, 0);
        button.TooltipText = hint;
        _rows.Add(new Row("set:" + key, name, value));
    }

    private Button AddButton(Container parent, string key, string text, Action onPressed)
    {
        var button = new Button { Text = text, Name = key.Replace(':', '_'), FocusMode = FocusModeEnum.None };
        button.Pressed += onPressed;
        parent.AddChild(button);
        _buttons[key] = button;
        return button;
    }

    private void Save()
    {
        _prefs.Save();
        Refresh();
        Changed?.Invoke(_prefs);
    }

    private void Refresh()
    {
        foreach (var r in _rows) _buttons[r.Key].Text = r.Value(_prefs);
        foreach (var a in _keys.Actions) _buttons["key:" + a.Id].Text = a == _waiting ? "…" : InputActions.KeyText(Enum.Parse<Key>(_keys[a.Id]));
    }

    private void Wait(KeyAction? action)
    {
        _waiting = action;
        _note.Text = action is null ? "Клацніть клавішу, щоб змінити її. Стрілки, Esc і F9 незмінні. Ctrl+1…5 запам'ятовує місце на карті, Shift+1…5 повертає до нього."
            : $"«{action.Name}»: натисніть нову клавішу. Esc — лишити як є.";
        Refresh();
    }

    private void KeysChanged(string note)
    {
        _prefs.Keys = _keys.Changes();
        Wait(null);
        _note.Text = note;
        Save();
    }

    public override void _Input(InputEvent @event)
    {
        if (_waiting is not { } action || !IsVisibleInTree() || @event is not InputEventKey { Pressed: true, Echo: false } press) return;
        GetViewport().SetInputAsHandled();
        var key = press.PhysicalKeycode;
        if (key == Key.Escape) { Wait(null); return; }
        // The bookmarks need these with a digit.
        if (key is Key.None or Key.Shift or Key.Ctrl or Key.Alt or Key.Meta or Key.Capslock) return;
        if (!_keys.Bind(action.Id, key.ToString(), out var swapped))
        {
            _note.Text = $"{InputActions.KeyText(key)} змінити не можна. Натисніть іншу клавішу.";
            return;
        }
        KeysChanged(swapped is null ? $"«{action.Name}» — {InputActions.KeyText(key)}."
            : $"«{action.Name}» — {InputActions.KeyText(key)}. Натомість «{swapped.Name}» — {InputActions.KeyText(Enum.Parse<Key>(_keys[swapped.Id]))}.");
    }
}
