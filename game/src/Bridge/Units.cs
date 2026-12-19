using Godot;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.Bridge;

/// <summary>Conversions between simulation world units (metres) and Godot canvas pixels.</summary>
public static class Units
{
    /// <summary>Canvas pixels per world metre at camera zoom 1.</summary>
    public const float PixelsPerMetre = 4f;

    public static Vector2 ToPixels(Vec2 v) => new((float)(v.X * PixelsPerMetre), (float)(v.Y * PixelsPerMetre));
    public static Vec2 ToWorld(Vector2 px) => new(px.X / PixelsPerMetre, px.Y / PixelsPerMetre);
    public static float ToPixels(double metres) => (float)(metres * PixelsPerMetre);

    public static Color ParseColour(string hex) => new(hex);

    public static string Describe(PlacementError error, double maxRoadLength = 0) => error switch
    {
        PlacementError.None => "Можна будувати",
        PlacementError.OutOfBounds => "За межами карти",
        PlacementError.BlockedTerrain => "Непридатна місцевість (вода, ліс або гори)",
        PlacementError.OverlapsBuilding => "Перетинається з іншою будівлею",
        PlacementError.OverlapsRoad => "Перетинається з дорогою",
        PlacementError.FactionOutpost => "Тут табір іншої фракції",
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
        return p.Kind switch
        {
            Settlement.Simulation.Diplomacy.PartyKind.Envoy => p.Request is not null ? "несе прохання до поселення"
                : p.Offer is not null ? "несе пропозицію до поселення" : "іде до поселення",
            Settlement.Simulation.Diplomacy.PartyKind.Reinforcement => "іде на допомогу поселенню",
            _ => $"іде війною на {w.Defs.Factions.FirstOrDefault(f => f.Id == p.Target)?.Settlement ?? p.Target}",
        };
    }
}
