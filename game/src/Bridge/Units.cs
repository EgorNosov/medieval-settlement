using Godot;
using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.Bridge;

/// <summary>
/// Conversions between simulation world units (metres on the plane) and the Godot canvas.
/// The world is shown in an isometric projection (<see cref="IsoProjection"/>):
/// <list type="bullet">
/// <item><see cref="ToScreen"/> — canvas position of a world point (objects standing on the ground);</item>
/// <item><see cref="ToFlat"/> — "flat pixels" for drawings that lie on the ground: they are drawn in
/// the ground layer, whose <see cref="GroundTransform"/> projects them exactly;</item>
/// <item><see cref="ToWorld"/> — the ground point under a canvas position (picking).</item>
/// </list>
/// </summary>
public static class Units
{
    /// <summary>Canvas pixels per world metre along a ground axis at camera zoom 1.</summary>
    public const float PixelsPerMetre = 4f;

    /// <summary>The one projection used for drawing and for picking.</summary>
    public static readonly IsoProjection Iso = new(PixelsPerMetre);

    /// <summary>Flat pixels → canvas: the affine map of the ground layer.</summary>
    public static readonly Transform2D GroundTransform = new(
        new Vector2((float)(Iso.GroundAxisX.X / PixelsPerMetre), (float)(Iso.GroundAxisX.Y / PixelsPerMetre)),
        new Vector2((float)(Iso.GroundAxisY.X / PixelsPerMetre), (float)(Iso.GroundAxisY.Y / PixelsPerMetre)),
        Vector2.Zero);

    public static Vector2 ToScreen(Vec2 world, double z = 0) => ToGodot(Iso.Project(world, z));
    public static Vec2 ToWorld(Vector2 canvas) => Iso.Unproject(new Vec2(canvas.X, canvas.Y));
    public static Vector2 ToFlat(Vec2 world) => new((float)(world.X * PixelsPerMetre), (float)(world.Y * PixelsPerMetre));
    public static float ToPixels(double metres) => (float)(metres * PixelsPerMetre);

    /// <summary>Canvas offset of a point <paramref name="offset"/> metres away and <paramref name="z"/> metres up (the projection is linear).</summary>
    public static Vector2 ScreenOffset(Vec2 offset, double z = 0) => ToGodot(Iso.Project(offset, z));

    public static Vector2 ToGodot(Vec2 v) => new((float)v.X, (float)v.Y);

    public static Color ParseColour(string hex) => new(hex);
    public static Color ToColor(Settlement.Presentation.Colour.Rgb c) => new((float)c.R, (float)c.G, (float)c.B);

    public static string Describe(PlacementError error, double maxRoadLength = 0) => error switch
    {
        PlacementError.None => "Можна будувати",
        PlacementError.OutOfBounds => "За межами карти",
        PlacementError.BlockedTerrain => "Непридатна місцевість (вода, ліс або гори)",
        PlacementError.OverlapsBuilding => "Перетинається з іншою будівлею",
        PlacementError.OverlapsRoad => "Перетинається з дорогою",
        PlacementError.OverlapsRuin => "Тут руїна — спершу розчистіть її або відновіть будівлю",
        PlacementError.TooShort => "Дорога надто коротка",
        PlacementError.TooLong => maxRoadLength > 0 ? $"Дорога надто довга (макс. {maxRoadLength:0} м)" : "Дорога надто довга",
        PlacementError.NotFound => "Об'єкт не знайдено",
        PlacementError.UnknownDefinition => "Невідомий тип споруди",
        PlacementError.BlockedByResource => "Тут ресурси (ліс, камінь, кущі) — спершу їх мають вибрати",
        PlacementError.CannotMoveCompleted => "Збудовану будівлю не можна перемістити",
        PlacementError.Locked => "Потрібна технологія, якої ще немає",
        PlacementError.NotAvailable => "Тут це недоступно",
        PlacementError.NotEnoughResources => "Бракує ресурсів на складах",
        PlacementError.NoOneAvailable => "Немає вільних мешканців",
        _ => error.ToString(),
    };

    public static string Describe(SettlerActivity activity) => activity switch
    {
        SettlerActivity.Idle => "без діла",
        SettlerActivity.GoingHome => "йде додому",
        SettlerActivity.Departing => "вирушає з посольством",
        SettlerActivity.Resting => "відпочиває",
        SettlerActivity.GoingToWork => "йде на роботу",
        SettlerActivity.Harvesting => "видобуває",
        SettlerActivity.CarryingToStorage => "несе на склад",
        SettlerActivity.FetchingMaterials => "бере матеріали зі складу",
        SettlerActivity.DeliveringMaterials => "несе матеріали на будову",
        SettlerActivity.Building => "будує",
        SettlerActivity.Waiting => "чекає",
        SettlerActivity.FetchingInputs => "несе сировину в майстерню",
        SettlerActivity.Producing => "виготовляє",
        SettlerActivity.CarryingOutputs => "несе вироби на склад",
        SettlerActivity.GettingSupplies => "бере припаси",
        SettlerActivity.Eating => "їсть",
        SettlerActivity.Visiting => "відвідує",
        SettlerActivity.Sowing => "сіє",
        SettlerActivity.Reaping => "збирає врожай",
        SettlerActivity.Researching => "досліджує",
        SettlerActivity.Hiding => "ховається від ворога",
        SettlerActivity.FetchingWater => "несе воду до пожежі",
        SettlerActivity.Extinguishing => "гасить пожежу",
        SettlerActivity.Treating => "лікує",
        SettlerActivity.BeingTreated => "лікується",
        SettlerActivity.Recovering => "лежить із раною",
        SettlerActivity.FetchingBody => "іде по тіло",
        SettlerActivity.CarryingBody => "несе тіло на цвинтар",
        SettlerActivity.Burying => "копає могилу",
        SettlerActivity.Gathering => "чекає на своїх, щоб іти гуртом",
        SettlerActivity.FetchingWounded => "іде по пораненого",
        SettlerActivity.CarryingWounded => "несе пораненого до травниці",
        SettlerActivity.BeingCarried => "на руках у сусіда",
        SettlerActivity.AwaitingHelp => "лежить і чекає на допомогу",
        SettlerActivity.Remembering => "згадує померлих",
        SettlerActivity.Celebrating => "гуляє на весіллі",
        SettlerActivity.Fading => "лежить, доживає віку",
        SettlerActivity.SayingGoodbye => "прощається з близькою людиною",
        SettlerActivity.LyingIn => "лежить після пологів",
        SettlerActivity.Learning => "вчиться ремесла в майстра",
        SettlerActivity.Playing => "грається біля дому",
        SettlerActivity.CarryingWater => "носить воду додому",
        SettlerActivity.Foraging => "збирає ягоди неподалік дому",
        SettlerActivity.Nursed => "на руках у матері або в колисці",
        SettlerActivity.Fighting => "б'ється",
        SettlerActivity.Marching => "йде за наказом",
        SettlerActivity.Garrisoned => "у вежі",
        _ => activity.ToString(),
    };

    public static string Describe(Settlement.Simulation.Military.OrderKind order) => order switch
    {
        Settlement.Simulation.Military.OrderKind.None => "без наказу (захищаються поруч)",
        Settlement.Simulation.Military.OrderKind.Move => "рух",
        Settlement.Simulation.Military.OrderKind.Guard => "охорона",
        Settlement.Simulation.Military.OrderKind.Attack => "атака",
        Settlement.Simulation.Military.OrderKind.Hold => "утримувати позицію",
        Settlement.Simulation.Military.OrderKind.Retreat => "відступ до казарми",
        Settlement.Simulation.Military.OrderKind.Garrison => "гарнізон у вежі",
        _ => order.ToString(),
    };

    public static string Describe(Settlement.Simulation.Farming.FieldStage stage) => stage switch
    {
        Settlement.Simulation.Farming.FieldStage.Fallow => "переліг (чекає посіву)",
        Settlement.Simulation.Farming.FieldStage.Growing => "росте",
        Settlement.Simulation.Farming.FieldStage.Ripe => "дозрів — збирають",
        _ => stage.ToString(),
    };

    public static string Describe(Settlement.Simulation.Buildings.BuildingCondition condition) => condition switch
    {
        Settlement.Simulation.Buildings.BuildingCondition.Intact => "ціла",
        Settlement.Simulation.Buildings.BuildingCondition.Worn => "зношена",
        Settlement.Simulation.Buildings.BuildingCondition.Damaged => "пошкоджена",
        Settlement.Simulation.Buildings.BuildingCondition.Ruin => "руїна",
        _ => condition.ToString(),
    };

    public static string Describe(Settlement.Simulation.Buildings.RepairPriority priority) => priority switch
    {
        Settlement.Simulation.Buildings.RepairPriority.Off => "не ремонтувати",
        Settlement.Simulation.Buildings.RepairPriority.Normal => "звичайний",
        Settlement.Simulation.Buildings.RepairPriority.High => "високий",
        Settlement.Simulation.Buildings.RepairPriority.Urgent => "терміновий",
        _ => priority.ToString(),
    };

    /// <summary>Statuses that are normal pauses rather than problems (no warning mark).</summary>
    public static bool IsQuiet(WorkStatus status) => status is WorkStatus.Ok or WorkStatus.OutOfSeason or WorkStatus.NoFieldWork;

    public static string Describe(WorkStatus status) => status switch
    {
        WorkStatus.Ok => "працює",
        WorkStatus.NoDeposits => "поблизу немає ресурсів",
        WorkStatus.StorageFull => "склади заповнені",
        WorkStatus.NoInputs => "немає сировини",
        WorkStatus.StockLimitReached => "досягнуто ліміту запасу",
        WorkStatus.NoTools => "немає інструментів",
        WorkStatus.Paused => "призупинено",
        WorkStatus.OutOfSeason => "не сезон",
        WorkStatus.NoFieldWork => "на полях немає роботи",
        WorkStatus.NoResearch => "не вибрано дослідження",
        _ => status.ToString(),
    };

    /// <summary>Caption of a faction's party on the map: what it is and whose.</summary>
    public static string PartyCaption(Settlement.Simulation.World.GameWorld w, Settlement.Simulation.Diplomacy.Party p)
    {
        var who = w.Defs.Factions.FirstOrDefault(f => f.Id == p.Faction)?.Settlement ?? p.Faction;
        return p.Kind switch
        {
            Settlement.Simulation.Diplomacy.PartyKind.Guest => $"{w.Defs.Factions.FirstOrDefault(f => f.Id == p.Faction)?.Specialist?.Name ?? "Гість"} · {who}",
            Settlement.Simulation.Diplomacy.PartyKind.Envoy when p.Request?.Kind == Settlement.Simulation.Diplomacy.RequestKind.Song => $"Кобзар · {who}",
            Settlement.Simulation.Diplomacy.PartyKind.Envoy => $"Посланець · {who}",
            Settlement.Simulation.Diplomacy.PartyKind.Reinforcement => $"Підмога · {who}",
            _ => $"Військо · {who}",
        };
    }

    /// <summary>Where a faction's party is going, for the info panel and the diplomacy panel.</summary>
    public static string PartyGoal(Settlement.Simulation.World.GameWorld w, Settlement.Simulation.Diplomacy.Party p)
    {
        if (p.Fighting is not null) return "б'ється з ворожим загоном";
        if (p.Phase == Settlement.Simulation.Diplomacy.PartyPhase.Returning) return "повертається додому";
        if (p.Phase == Settlement.Simulation.Diplomacy.PartyPhase.Staying)
            return $"гостює до дня {p.Until + 1}: {w.Defs.Factions.FirstOrDefault(f => f.Id == p.Faction)?.Specialist?.Does}";
        return p.Kind switch
        {
            Settlement.Simulation.Diplomacy.PartyKind.Guest => "іде до вас на поміч",
            Settlement.Simulation.Diplomacy.PartyKind.Envoy => p.Request?.Kind == Settlement.Simulation.Diplomacy.RequestKind.Song ? "іде до вас співати" : p.Request is not null ? "несе прохання до поселення"
                : p.Offer is not null ? "несе пропозицію до поселення" : "іде до поселення",
            Settlement.Simulation.Diplomacy.PartyKind.Reinforcement => "іде на допомогу поселенню",
            _ => $"іде війною на {w.Defs.Factions.FirstOrDefault(f => f.Id == p.Target)?.Settlement ?? p.Target}",
        };
    }
}
