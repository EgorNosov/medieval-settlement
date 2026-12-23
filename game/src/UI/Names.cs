using System.Text;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>Words of the interface for ids of the simulation.</summary>
public static class Names
{
    public static string Cause(GameWorld w, string cause)
    {
        var defs = w.Defs;
        if (cause == BuildingDestroyed.Fire) return "пожежа";
        if (cause == BuildingDestroyed.Decay) return "занепад";
        if (cause == BuildingDestroyed.Storm) return "буря";
        if (cause == DebugWreckBuildingCommand.Cause) return "налагодження";
        if (cause == ChangeConditionCommand.Cause) return "творчий інструмент";
        if (defs.Threats.Enemies.FirstOrDefault(e => e.Id == cause) is { } enemy) return enemy.Name.ToLowerInvariant();
        if (defs.Threats.Diseases.FirstOrDefault(d => d.Id == cause) is { } disease) return disease.Name.ToLowerInvariant();
        if (defs.TryGetNeedIndex(cause, out var need)) return "брак: " + defs.Needs[need].Name.ToLowerInvariant();
        return cause;
    }

    public static string Event(GameWorld w, string id) => w.Defs.Threats.Events.FirstOrDefault(e => e.Id == id)?.Name ?? id;

    public static string Faction(GameWorld w, string id) => w.Defs.Factions.FirstOrDefault(f => f.Id == id)?.Name ?? id;

    public static string? Building(GameWorld w, BuildingId? id) =>
        id is { } v && w.GetBuilding(v) is { } b ? w.Defs.Building(b.DefId).Name : null;

    public static string Need(GameWorld w, string id) =>
        w.Defs.TryGetNeedIndex(id, out var i) ? w.Defs.Needs[i].Name.ToLowerInvariant() : id;

    /// <summary>A multi-line text for a label: plain line ends, nothing empty at the end.</summary>
    public static string Tidy(this StringBuilder text) => text.ToString().Replace("\r\n", "\n").TrimEnd();
}
