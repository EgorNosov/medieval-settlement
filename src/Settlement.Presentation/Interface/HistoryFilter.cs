using Settlement.Core.Defs;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Threats;

namespace Settlement.Presentation.Interface;

/// <summary>What part of the settlement's history to read (stage R12e).</summary>
public enum HistoryKind { All, Trouble, Building, Diplomacy }

public static class HistoryFilter
{
    /// <summary>
    /// Whether a line belongs to a part. Parts overlap: a declared war is both trouble and
    /// diplomacy, and the end of a raid belongs to the trouble it ends.
    /// </summary>
    public static bool Shows(DefDatabase defs, LogEntry e, HistoryKind kind) => kind switch
    {
        HistoryKind.Trouble => e.Bad || IsWar(e) || defs.Threats.Events.Any(x => x.Id == e.EventId && x.Kind != ThreatKind.Migrants),
        HistoryKind.Building => Chronicle.IsBuilding(e.EventId),
        HistoryKind.Diplomacy => e.EventId is LogEntry.Diplomacy or LogEntry.Battle or LogEntry.Theft || IsWar(e),
        _ => true,
    };

    private static bool IsWar(LogEntry e) => e.EventId.StartsWith(LogEntry.War, StringComparison.Ordinal);
}
