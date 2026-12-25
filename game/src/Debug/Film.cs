using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.Debug;

/// <summary>
/// The film about the game: scenes with titles, each played by the running game. Started with
/// godot --path game --write-movie FILE.avi --fixed-fps 30 -- --film --scenes=a,b [--seed=N].
/// Prints "FILM name first last" with the frames of every scene, so the preparations between them
/// can be cut out, and quits. Villages are set up with the creative tools; what people then do is
/// the simulation's own. docs/STATUS.md tells how to put the film together.
/// </summary>
public partial class Film : Node
{
    private const double Fade = 0.4;

    private Main _main = null!;
    private ColorRect _black = null!;
    private PanelContainer _plate = null!;
    private Label _title = null!, _text = null!, _big = null!;
    private long _frame, _first;
    private string _scene = "";
    private ulong _seed = 777;
    private Vec2 _heart;
    private string? _stills;
    private int _still;
    private double _nextStill;

    private GameWorld World => _main.Sim.World;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        var layer = new CanvasLayer { Layer = 20 };
        AddChild(layer);
        _plate = new PanelContainer { Theme = _main.Hud.Art.Theme, Visible = false };
        layer.AddChild(_plate);
        var column = new VBoxContainer();
        _plate.AddChild(column);
        _title = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _title.AddThemeFontSizeOverride("font_size", 26);
        _text = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _text.AddThemeFontSizeOverride("font_size", 17);
        column.AddChild(_title);
        column.AddChild(_text);
        _big = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _big.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _big.AddThemeFontSizeOverride("font_size", 64);
        _big.AddThemeColorOverride("font_outline_color", Colors.Black);
        _big.AddThemeConstantOverride("outline_size", 14);
        layer.AddChild(_big);
        _black = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        _black.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_black);
        _ = RunSafely(OS.GetCmdlineUserArgs());
    }

    public override void _Process(double delta) => _frame++;

    private async Task RunSafely(string[] args)
    {
        try
        {
            // Pictures of the scenes without titles, one every two seconds, in place of a film (for the site).
            _stills = args.FirstOrDefault(a => a.StartsWith("--stills="))?["--stills=".Length..];
            if (_stills is not null) System.IO.Directory.CreateDirectory(_stills);
            if (args.FirstOrDefault(a => a.StartsWith("--seed=")) is { } s) _seed = ulong.Parse(s["--seed=".Length..]);
            var scenes = new Dictionary<string, Func<Task>>
            {
                ["title"] = Title, ["build"] = Build, ["work"] = Work, ["rooms"] = Rooms, ["day"] = Day, ["seasons"] = Seasons,
                ["weather"] = Weather, ["fire"] = Fire, ["war"] = War, ["neighbours"] = Neighbours, ["panels"] = Panels,
                ["year"] = Year, ["show"] = Show, ["site"] = Site, ["menu_spring"] = () => Menu("spring", 2500), ["menu_summer"] = () => Menu("summer", 9000),
            ["menu_autumn"] = () => Menu("autumn", 3000), ["menu_winter"] = () => Menu("winter", 3000),
            };
            foreach (var (name, scene) in TrailerScenes()) scenes[name] = scene;
            _clean = args.Contains("--clean");
            _main.Camera.MaxZoom = _clean ? 20 : 7; // nearer than in the game: people are small on a film
            await Frames(5);
            foreach (var name in args.First(a => a.StartsWith("--scenes="))["--scenes=".Length..].Split(',')) await scenes[name]();
            GD.Print("FILM done");
            GetTree().Quit(0);
        }
        catch (Exception ex)
        {
            GD.PrintErr("FILM failed: " + ex);
            GetTree().Quit(1);
        }
    }

    // ----- Scenes -----

    private async Task Title()
    {
        await Village();
        Look(_heart, 0.3f);
        Begin("title");
        _big.Text = "Medieval Settlement";
        await Hold(3.5, _ => Lead(_heart, 0.45f, 3));
        _big.Text = "";
        Say("Поселення, що живе своїм життям", "Кожен мешканець має ім'я, дім, роботу й потреби");
        await Hold(6.5, _ => Lead(_heart, 1.7f, 2.2f));
        await Finish();
    }

    private async Task Build()
    {
        _main.StartNewGame(_seed);
        var sim = _main.Sim;
        _heart = World.Map.StartPosition;
        _main.Settings.FollowAlarms = false;
        // The first clear hours of the game.
        for (var i = 0; i < 9000 && (i < 100 || World.Weather.Id != "clear" || sim.Clock.CurrentTick % 3000 > 1200); i++) sim.StepOnce();
        sim.Clock.SetSpeed(3);
        sim.Clock.Resume();
        Look(_heart, 2.2f);
        Begin("build");
        Say("Будівництво", "Гравець лише позначає місце: матеріали носять і будують самі люди", top: true);
        var plan = new Queue<string>(["house", "woodcutter", "house"]);
        var built = new List<Vec2>();
        await Hold(20, t =>
        {
            if (plan.Count > 0 && t > (3 - plan.Count) * 1.5 + 0.8 && Free(plan.Peek(), _heart, 9, 9.5) is { } at)
            {
                sim.Enqueue(new PlaceBuildingCommand(plan.Dequeue(), at, 0));
                built.Add(at);
            }
            Lead(built.Count == 0 ? _heart : (_heart + built[0]) * 0.5, t < 8 ? 2.4f : 3f, 2);
        });
        await Finish();
    }

    private async Task Work()
    {
        // The fields are still bare when the spring comes.
        await Village("winter", 200);
        Season("spring");
        await Live(100);
        _main.Sim.Clock.SetSpeed(1);
        Say("Робота", "");
        (string Title, SettlerActivity[] What)[] shots =
        [
            ("Лісоруби й збирачі беруть те, що росте навколо", [SettlerActivity.Harvesting]),
            ("Навесні сіють, восени жнуть", [SettlerActivity.Sowing]),
            ("Усе носять руками: зі складу в майстерню й назад", [SettlerActivity.CarryingToStorage, SettlerActivity.CarryingOutputs, SettlerActivity.FetchingInputs]),
        ];
        foreach (var (words, what) in shots)
        {
            Settler? who = null;
            for (var i = 0; i < 9000 && who is null; i++)
            {
                _main.Sim.StepOnce();
                if (i % 10 == 0) who = World.Settlers.FirstOrDefault(s => what.Contains(s.Activity) && (s.Activity == SettlerActivity.Sowing || !Hidden(s.Position))
                    && (s.Activity is not (SettlerActivity.Harvesting or SettlerActivity.Sowing) || s.CurrentStep?.Kind is StepKind.Harvest or StepKind.Sow && s.Timer > 1));
            }
            if (who is null) { GD.Print($"FILM skip: {words}"); continue; }
            await Frames(3);
            Look(who.Position, 4.2f);
            Begin("work");
            Say("Робота", words);
            await Hold(5, _ => Follow(who, 5.5f));
            await Finish();
        }
    }

    private async Task Rooms()
    {
        await Village();
        foreach (var id in new[] { "flour", "iron", "wood" }) _main.Sim.Enqueue(new AddResourceCommand(id, 40));
        await Live(300);
        foreach (var (def, words) in new[]
                 {
                     ("bakery", "Пекарня: борошно стає хлібом"), ("smithy", "Кузня: коваль ходить між горном, ковадлом і полицями"),
                     ("tavern", "Таверна: сюди приходять відпочити"),
                 })
        {
            var view = _main.WorldView;
            Building? found = null;
            for (var i = 0; i < 6000 && found is null; i += 20)
            {
                for (var k = 0; k < 20; k++) _main.Sim.StepOnce();
                await Frames(1);
                found = World.Buildings.FirstOrDefault(b => b.DefId == def && view.PeopleInside(b.Id).Count > 0);
            }
            if (found is null) { GD.Print($"FILM skip: nobody in {def}"); continue; }
            Look(found.Position - new Vec2(1, 1), 5f);
            Begin("rooms");
            Say("Життя всередині", words);
            await Hold(6, t =>
            {
                if (t > 0.8) view.ShownOpen = found.Id;
                Lead(found.Position - new Vec2(1, 1), 6.5f, 1.2f);
            });
            await Finish();
            view.ShownOpen = null;
        }
    }

    private async Task Day()
    {
        await Village();
        var sim = _main.Sim;
        Season("winter");
        await Live(3000);
        var cal = World.Defs.Calendar;
        var perDay = (long)(cal.SecondsPerDay * sim.Clock.TicksPerSecond);
        await Hour(15);
        sim.Clock.SetSpeed(cal.SecondsPerDay * 0.75 / 12);
        Look(_heart, 1.6f);
        Begin("day");
        await Hold(12, _ =>
        {
            var hour = (cal.DayStart + (double)sim.Clock.CurrentTick / perDay) % 1 * 24;
            Say("День і ніч", $"{(int)hour:00}:00 · узимку в домах топлять: світяться вікна, з коминів іде дим");
            Lead(_heart, 2.1f, 5);
        });
        await Finish();
    }

    private async Task Seasons()
    {
        await Village();
        foreach (var (id, words) in new[]
                 {
                     ("spring", "Навесні все зеленіє, люди сіють поля"), ("summer", "Улітку росте хліб, дні найдовші"), ("autumn", "Восени жовкне листя"),
                     ("winter", "Узимку замерзає вода, хліб не росте, а дім треба топити"),
                 })
        {
            Season(id);
            await Live(400);
            _main.Sim.Clock.SetSpeed(1);
            Look(_heart, 1.35f);
            Begin("seasons");
            Say(World.Defs.Seasons.First(s => s.Id == id).Name, words);
            await Hold(4, _ => Lead(_heart, 1.6f, 4));
            await Finish();
        }
    }

    private async Task Weather()
    {
        await Village();
        var sim = _main.Sim;
        var settle = (int)(World.Defs.Climate.Fronts.CreativeTransitionSeconds * sim.Clock.TicksPerSecond) + 2;
        foreach (var (id, season, phase, words) in new[]
                 {
                     ("rain", "spring", DayPhase.Day, "Дощ мочить землю й гасить пожежі"), ("storm", "autumn", DayPhase.Day, "Буря ламає старі будівлі"),
                     ("thunder", "summer", DayPhase.Night, "Блискавка може запалити дім"), ("fog", "autumn", DayPhase.Day, "У тумані далеко не видно й лучникам"),
                     ("blizzard", "winter", DayPhase.Day, "Завірюха замітає дороги"),
                 })
        {
            Season(season);
            sim.Enqueue(new SetTimeOfDayCommand(phase));
            var index = World.Defs.Weather.ToList().FindIndex(w => w.Id == id);
            sim.Enqueue(new SetWeatherCommand(index));
            sim.Enqueue(new SetWeatherStrengthCommand(1));
            sim.Enqueue(new SetWindCommand(-0.4, World.Defs.Weather[index].Wind[1]));
            await Live(settle, calm: false);
            sim.Clock.SetSpeed(1);
            Look(_heart, 1.9f);
            await Frames(20);
            Begin("weather");
            Say(World.Defs.Weather[index].Name, words);
            var struck = 0;
            await Hold(4, t =>
            {
                if (id == "thunder" && t > 0.8 + struck * 1.7) _main.WorldView.Weather.Strike(_heart + new Vec2(-14 + struck++ * 22, -10));
                Lead(_heart, 2.1f, 4);
            });
            await Finish();
        }
    }

    private async Task Fire()
    {
        await Village();
        var sim = _main.Sim;
        Season("summer");
        await Live(600);
        sim.Enqueue(new SetThreatsCommand(true));
        // Lightning strikes where it will: wait for a house in the middle of the village.
        Building? burning = null;
        for (var i = 0; i < 12000 && burning is null; i++)
        {
            if (i % 50 == 0) sim.Enqueue(new TriggerEventCommand("lightning"));
            sim.StepOnce();
            burning = World.Buildings.FirstOrDefault(b => World.GetState(b.Id)!.Burning && b.Position.DistanceTo(_heart) < 34);
        }
        if (burning is null) { GD.Print("FILM skip: no fire"); return; }
        for (var i = 0; i < 60; i++) sim.StepOnce();
        sim.Clock.SetSpeed(2);
        Look(burning.Position, 2.2f);
        Begin("fire");
        await Hold(9, Watch);
        await Finish();
        // The rest of the fire is a long walk with buckets: on to its end.
        for (var i = 0; i < 6000 && World.GetState(burning.Id) is { Burning: true }; i++) sim.StepOnce();
        for (var i = 0; i < 300; i++) sim.StepOnce();
        await Frames(3);
        Begin("fire");
        await Hold(6, Watch);
        await Finish();

        void Watch(double _)
        {
            var state = World.GetState(burning.Id);
            var words = state is null ? "Не вдалося врятувати: лишилася руїна, її можна відновити"
                : state.Burning ? "Люди біжать до колодязя й носять воду" : state.Repair is not null ? "Погасили! Тепер будівлю лагодять" : "Погасили! На стінах лишилася кіптява";
            Say("Пожежа", words);
            Lead(burning.Position, 3.8f, 2);
        }
    }

    private async Task War()
    {
        await Village();
        var sim = _main.Sim;
        Season("summer");
        await Live(600);
        foreach (var (id, n) in new[] { ("weapons", 6), ("bows", 4), ("spears", 6) }) sim.Enqueue(new AddResourceCommand(id, n));
        sim.StepOnce();
        if (World.Buildings.FirstOrDefault(b => b.DefId == "barracks") is not { } barracks) { GD.Print("FILM skip: no barracks"); return; }
        foreach (var unit in new[] { "infantry", "archer", "infantry", "archer", "infantry", "archer" })
        {
            sim.Enqueue(new TrainSoldierCommand(barracks.Id, unit));
            sim.StepOnce();
        }
        sim.Enqueue(new SetThreatsCommand(true));
        sim.Enqueue(new TriggerEventCommand("bandits"));
        for (var i = 0; i < 200 && World.EnemyCount == 0; i++) sim.StepOnce();
        Vec2 Foes() => new(World.Enemies.Average(e => e.Position.X), World.Enemies.Average(e => e.Position.Y));
        for (var i = 0; i < 6000 && World.EnemyCount > 0 && World.Settlers.Where(s => s.IsSoldier).Min(s => s.Position.DistanceTo(Foes())) > 32; i++)
        {
            if (Foes().DistanceTo(_heart) < 90) Order();
            sim.StepOnce();
        }
        if (World.EnemyCount == 0) { GD.Print("FILM skip: no raid"); return; }
        var last = Foes();
        void Order()
        {
            if (World.Enemies.OrderBy(e => e.Position.DistanceTo(barracks.Position)).FirstOrDefault() is { } foe)
                foreach (var squad in World.Squads.Values.Where(s => s.Order.Kind != OrderKind.Attack || World.GetEnemy(s.Order.Enemy ?? -1) is null))
                    sim.Enqueue(new SquadOrderCommand(squad.Id, OrderKind.Attack, Enemy: foe.Id));
        }
        sim.Clock.SetSpeed(2);
        Marks.Show(GetViewport(), !_clean);
        Look(last, _clean ? 5 : 2.6f);
        Begin("war");
        var over = 0.0;
        await Hold(32, _ =>
        {
            Order();
            var fled = World.Enemies.All(e => e.Leaving);
            if (fled) over += GetProcessDeltaTime();
            if (!fled) last = Foes();
            Say("Напад", !fled ? "Бандити йдуть грабувати склади. Загін із казарми виходить назустріч" : World.EnemyCount > 0 ? "Відбилися: решта бандитів тікає" : "Напад відбито");
            Lead(last, _clean ? 9 : _stills is null ? 3.8f : 6.5f, 2);
        }, () => over > 4);
        await Finish();
        Marks.Show(GetViewport(), false);
    }

    private async Task Neighbours()
    {
        await Village();
        var sim = _main.Sim;
        Season("summer");
        await Live(300);
        for (var i = 0; i < 40000 && World.Caravans.Count == 0; i++) sim.StepOnce();
        sim.Clock.SetSpeed(1);
        ShowHud(true);
        if (World.Caravans.FirstOrDefault() is { } first && World.GetBuilding(first.Post) is { } post)
        {
            for (var i = 0; i < 4000 && World.Caravans.Contains(first) && first.Position.DistanceTo(post.Position) > 22; i++) sim.StepOnce();
            _main.Hud.OpenSide("trade");
            await Frames(20);
            Look(first.Position, 2.4f);
            Begin("neighbours");
            Say("Торгівля", "Караван приходить до торгового пункту: гравець каже, що купити й що продати", top: true);
            await Hold(7, _ => Lead(first.Position, 2.6f, 1.5f));
            await Finish();
        }
        else GD.Print("FILM skip: no caravan");
        _main.Hud.OpenSide("diplomacy");
        await Frames(20);
        var shown = _main.Hud.SelectedFaction!.Id;
        var road = World.Diplomacy.Get(shown)!.Home;
        Look(road, 1.6f);
        await Frames(20);
        Begin("neighbours");
        Say("Сусіди", "Чотири фракції зі своєю думкою про вас: дарунки, договори, союз або війна", top: true);
        await Hold(6, _ => Lead(road, 2f, 3));
        await Finish();
        _main.Hud.OpenSide(null);
        ShowHud(false);
    }

    private async Task Panels()
    {
        await Village();
        await Live(4000);
        _main.Sim.Clock.SetSpeed(1);
        ShowHud(true);
        var hud = _main.Hud;
        foreach (var (open, close, title, words) in new (Action, Action, string, string)[]
                 {
                     (() => Press("res:bread"), () => hud.OpenSide(null), "Запаси", "Звідки взялося, куди пішло і на скільки вистачить"),
                     (() => hud.OpenSide("research"), () => hud.OpenSide(null), "Дослідження", "Школа відкриває мурування, торгівлю, сівозміну й цехи"),
                     (() => Press("filter:wear"), () => Press("filter:wear"), "Мапа з фільтрами", "Знос будівель, настрій людей, заповненість складів"),
                 })
        {
            open();
            Look(_heart, 1.5f);
            await Frames(25);
            Begin("panels");
            Say(title, words, top: true);
            await Hold(4.5, _ => Lead(_heart, 1.6f, 4));
            await Finish();
            close();
        }
        ShowHud(false);
    }

    /// <summary>A year of an ordinary game, really lived through: no creative tools.</summary>
    private async Task Year()
    {
        _main.StartNewGame(_seed);
        _main.Settings.AutosaveDays = 0;
        var sim = _main.Sim;
        _heart = World.Map.StartPosition;
        var plan = new Queue<string>(["woodcutter", "gatherer", "house", "house", "farm", "field", "field", "field", "mill", "bakery", "gatherer", "woodshed", "house", "house", "quarry", "tailor", "house", "tavern", "woodcutter", "school", "house"]);
        var perYear = World.Defs.Calendar.DaysPerYear * World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond;
        while (sim.Clock.CurrentTick < perYear - 20)
        {
            // One thing after another, as a careful player would.
            if (sim.Clock.CurrentTick % 300 == 0)
                foreach (var b in World.Buildings)
                {
                    // Few hands: food first, one worker is enough at the rest.
                    var food = b.DefId is "farm" or "gatherer" or "mill" or "bakery";
                    if (food && World.GetState(b.Id)!.Priority != 5) sim.Enqueue(new SetBuildingPriorityCommand(b.Id, 5));
                    var most = World.SettlerCount < 16 && b.DefId is not ("farm" or "gatherer") ? 1 : World.Defs.Building(b.DefId).Workers;
                    if (World.Defs.Building(b.DefId).Workers > 0 && World.GetState(b.Id) is { } s && s.WorkerLimit != most) sim.Enqueue(new SetWorkerLimitCommand(b.Id, most));
                }
            var early = plan.Count > 10 || World.StockValueFor("food") > World.SettlerCount * 3;
            if (sim.Clock.CurrentTick % 300 == 0 && plan.Count > 0 && early && World.Buildings.Count(b => World.GetState(b.Id)!.Site is not null) < 2
                && World.Defs.Building(plan.Peek()).Cost.All(c => World.StockTotal(c.Key) >= c.Value) && Free(plan.Peek(), _heart, 10, 10.5) is { } at)
                sim.Enqueue(new PlaceBuildingCommand(plan.Dequeue(), at, 0));
            sim.StepOnce();
        }
        foreach (var e in World.EventLog) if (e.EventId is not ("diplomacy" or "battle")) GD.Print($"FILM day {e.Day + 1}: {e.Text} x{e.Count}");
        GD.Print($"FILM year: {World.SettlerCount} people, {World.Buildings.Count()} buildings, {plan.Count} not built");
        sim.Clock.SetSpeed(1);
        sim.Clock.Resume();
        Look(_heart, 1.4f);
        await Frames(100);
        Begin("year");
        Say("Літопис", "Щороку поселення отримує сторінку, а рік — назву за головною подією", top: true);
        await Hold(7, _ => Lead(_heart, 1.6f, 4));
        await Finish();
    }

    private async Task Show()
    {
        await Village();
        await Live(1500);
        _main.Sim.Clock.SetSpeed(1);
        Look(_heart, 1.2f);
        Begin("show");
        _main.ShowMode.Start(_main.Sim);
        Say("Режим показу", "Камера сама гуляє поселенням і зупиняється там, де щось діється", top: true);
        await Hold(6);
        _plate.Visible = false;
        await Hold(24);
        _main.ShowMode.End();
        ShowHud(false);
        _main.WorldView.ShownOpen = null;
        _big.Text = "Medieval Settlement";
        await Hold(4.5, _ => Lead(_heart, 0.5f, 2.5f));
        await Finish();
        _big.Text = "";
    }

    // ----- Setting up -----

    /// <summary>A village of every trade with people of all races, made with the creative tools, on a clear day.</summary>
    private async Task Village(string season = "summer", int lived = 2000)
    {
        if (_main.HasGame && World.Creative.Enabled) return;
        _main.StartNewGame(_seed, creative: true);
        var sim = _main.Sim;
        var world = World;
        _heart = world.Map.StartPosition;
        _main.WorldView.ShowWarnings = false;
        ShowHud(false);
        sim.Enqueue(new SetThreatsCommand(false));
        sim.Enqueue(new ResearchAllCommand());
        sim.StepOnce();
        Season(season); // before the fields: in winter nobody sows
        sim.StepOnce();
        // Streets from the storehouse first; the buildings then keep off them.
        var road = world.Defs.Roads[0].Id;
        for (var k = 0; k < 8; k++)
        {
            var dir = new Vec2(Math.Cos(k * Math.Tau / 8 + 0.2), Math.Sin(k * Math.Tau / 8 + 0.2));
            for (var len = 48.0; len >= 16; len -= 4)
            {
                if (world.CheckRoadPlacement(road, _heart + dir * 9, _heart + dir * (9 + len)) != PlacementError.None) continue;
                sim.Enqueue(new PlaceRoadCommand(road, _heart + dir * 9, _heart + dir * (9 + len)));
                sim.StepOnce();
                break;
            }
        }
        foreach (var def in new[]
                 {
                     "tavern", "smithy", "bakery", "house", "house", "well", "house", "mill", "house", "school", "trading_post", "farm", "field", "field",
                     "house", "woodcutter", "house", "barracks", "watchtower", "house", "gatherer", "woodshed", "tailor", "house", "smelter", "healer", "house", "well",
                 })
        {
            if (Free(def, _heart, 12, 10.5) is not { } at) { GD.Print($"FILM no room for {def}"); continue; }
            sim.Enqueue(new PlaceBuildingCommand(def, at, 0));
            sim.StepOnce();
        }
        sim.Enqueue(new FinishAllConstructionCommand());
        foreach (var race in world.Defs.Races) sim.Enqueue(new ChangePopulationCommand(8, race.Id));
        // Full stores would leave the workshops idle: a little of everything.
        sim.Enqueue(new SetInfiniteResourcesCommand(false));
        sim.StepOnce();
        foreach (var r in world.Defs.Resources)
        {
            // Goods with many made already would stop their makers too.
            var keep = r.Needs.Count > 0 ? 70 : r.Id == "tools" ? 8 : 40;
            for (var guard = 0; guard < 50 && world.StockTotal(r.Id) > keep; guard++)
            {
                sim.Enqueue(new AddResourceCommand(r.Id, -(int)Math.Min(world.Defs.Creative.MaxResourcePerCommand, world.StockTotal(r.Id) - keep)));
                sim.StepOnce();
            }
        }
        Season(season);
        await Live(lived);
    }

    /// <summary>The nearest free place around a point, with room between the buildings; those who gather need something to gather.</summary>
    private Vec2? Free(string def, Vec2 round, double from, double gap)
    {
        for (var ring = from; ring < 140; ring += 3)
        for (var k = 0; k < 32; k++)
        {
            var a = k * Math.Tau / 32 + ring;
            var p = round + new Vec2(Math.Cos(a), Math.Sin(a)) * ring;
            if (World.CheckBuildingPlacement(def, p, 0) == PlacementError.None && World.Buildings.All(b => b.Position.DistanceTo(p) > gap) && Plenty(p)) return p;
        }
        return null;

        bool Plenty(Vec2 p)
        {
            if (World.Defs.Building(def).Harvest is not { } h) return true;
            var (map, near, found) = (World.Map, h.Radius * 0.7, 0);
            var reach = (int)(near / map.CellSize);
            var (cx, cy) = map.CellOf(p);
            for (var y = cy - reach; y <= cy + reach; y++)
            for (var x = cx - reach; x <= cx + reach; x++)
                if (map.InBounds(x, y) && map.CellCenter(x, y).DistanceTo(p) <= near && map.Deposits.HasDeposit(x, y)
                    && World.Defs.Resources[map.Deposits.ResourceAt(x, y)].Id == h.Resource) found++;
            return found >= 12;
        }
    }

    private void Season(string id)
    {
        var sim = _main.Sim;
        sim.Enqueue(new SetSeasonCommand(World.Defs.Seasons.ToList().FindIndex(s => s.Id == id)));
        sim.Enqueue(new SetSnowCommand(id == "winter" ? 0.75 : 0));
    }

    /// <summary>Lets the village live so many ticks, then goes on by itself; on a clear day unless told otherwise.</summary>
    private async Task Live(int ticks, bool calm = true)
    {
        var sim = _main.Sim;
        if (calm)
        {
            sim.Enqueue(new SetWeatherCommand(World.Defs.Weather.ToList().FindIndex(w => w.Id == "clear")));
            sim.Enqueue(new SetTimeOfDayCommand(DayPhase.Day));
        }
        for (var i = 0; i < ticks; i++) sim.StepOnce();
        sim.Clock.Resume();
        await Frames(20);
    }

    /// <summary>A building just in front of a spot hides it.</summary>
    private bool Hidden(Vec2 p) => World.Buildings.Any(b => !World.Defs.Building(b.DefId).Walkable && b.Position - p is var d && d.X + d.Y is > 0 and < 16 && Math.Abs(d.X - d.Y) < 9);

    private void ShowHud(bool shown)
    {
        _main.ShowInterface(shown);
        _main.Hint.Say("");
    }

    private void Press(string button) => _main.Hud.Buttons[button].EmitSignal(BaseButton.SignalName.Pressed);

    // ----- Camera, titles, time -----

    /// <summary>The trailer shows the same piece of the world at any size of the picture: its zooms are for one 1280 wide.</summary>
    private float Near(float zoom) => _clean ? zoom * GetViewport().GetVisibleRect().Size.X / 1280 : zoom;

    private void Look(Vec2 at, float zoom)
    {
        zoom = Near(zoom);
        _main.Camera.Lead(null);
        _main.Camera.Zoom = new Vector2(zoom, zoom);
        _main.Camera.CenterOn(Units.ToScreen(at));
    }

    private void Lead(Vec2 at, float zoom, float smooth) => _main.Camera.Lead((Units.ToScreen(at), Near(zoom), smooth));

    private void Follow(Settler who, float zoom)
    {
        if (_main.WorldView.GetSettlerView(who.Id) is { } view) _main.Camera.Lead((view.Position, Near(zoom), 1.2f));
    }

    private void Say(string title, string text, bool top = false)
    {
        if (_clean) return;
        (_title.Text, _text.Text) = (title, text);
        _plate.Visible = true;
        _plate.ResetSize();
        var screen = GetViewport().GetVisibleRect().Size;
        _plate.Position = new Vector2((screen.X - _plate.Size.X) / 2, top ? _main.Hud.TopBar.Size.Y + 14 : screen.Y - _plate.Size.Y - 36);
    }

    private void Begin(string scene)
    {
        _scene = scene;
        _first = _frame + 1;
        _left = 0;
        _nextStill = 1.5;
    }

    private double _left;

    /// <summary>So many seconds of the film; the first ones of a scene come out of the dark.</summary>
    private async Task Hold(double seconds, Action<double>? each = null, Func<bool>? until = null)
    {
        for (var t = 0.0; t < seconds && until?.Invoke() != true; t += GetProcessDeltaTime())
        {
            each?.Invoke(t);
            _left += GetProcessDeltaTime();
            _black.Color = new Color(0, 0, 0, _clean ? 0 : (float)Math.Clamp(1 - _left / Fade, 0, 1));
            await Frames(1);
            if (_stills is null || _left < _nextStill) continue;
            _nextStill += 2;
            var plate = _plate.Visible;
            await Still($"{_scene}_{_still++:00}");
            (_plate.Visible, _big.Visible) = (plate, true);
        }
    }

    private async Task Finish()
    {
        for (var t = 0.0; t < Fade && !_clean; t += GetProcessDeltaTime())
        {
            _black.Color = new Color(0, 0, 0, (float)(t / Fade));
            await Frames(1);
        }
        _black.Color = Colors.Black;
        GD.Print($"FILM {_scene} {_first} {_frame}");
        _plate.Visible = false;
        _main.Camera.Lead(null);
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
