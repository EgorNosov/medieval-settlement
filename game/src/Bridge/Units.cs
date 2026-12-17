using Godot;
using Settlement.Core.Geometry;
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
        PlacementError.TooShort => "Дорога надто коротка",
        PlacementError.TooLong => maxRoadLength > 0 ? $"Дорога надто довга (макс. {maxRoadLength:0} м)" : "Дорога надто довга",
        PlacementError.NotFound => "Об'єкт не знайдено",
        PlacementError.UnknownDefinition => "Невідомий тип споруди",
        _ => error.ToString(),
    };
}
