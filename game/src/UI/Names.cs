using System.Text;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>Words of the interface for ids of the simulation.</summary>
public static class Names
{
    public static string Cause(GameWorld w, string cause) => Chronicle.CauseName(w, cause);

    public static string Event(GameWorld w, string id) => w.Defs.Threats.Events.FirstOrDefault(e => e.Id == id)?.Name ?? id;

    public static string Faction(GameWorld w, string id) => w.Defs.Factions.FirstOrDefault(f => f.Id == id)?.Name ?? id;

    public static string? Building(GameWorld w, BuildingId? id) =>
        id is { } v && w.GetBuilding(v) is { } b ? w.Defs.Building(b.DefId).Name : null;

    public static string Need(GameWorld w, string id) =>
        w.Defs.TryGetNeedIndex(id, out var i) ? w.Defs.Needs[i].Name.ToLowerInvariant() : id;

    /// <summary>A multi-line text for a label: plain line ends, nothing empty at the end.</summary>
    public static string Tidy(this StringBuilder text) => text.ToString().Replace("\r\n", "\n").TrimEnd();
}
