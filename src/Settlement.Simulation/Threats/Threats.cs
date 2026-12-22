using Settlement.Core.Events;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.Threats;

/// <summary>One line of the event history shown to the player.</summary>
public sealed record LogEntry(long Day, string EventId, string Text);

/// <summary>A random event happened (raid, disease, fire, hail, migrants).</summary>
public sealed record ThreatStarted(string EventId, string Text) : IDomainEvent;
/// <summary>A forced event found nothing to act on and did not happen.</summary>
public sealed record ThreatImpossible(string EventId) : IDomainEvent;
/// <summary>A building was destroyed: cause "fire", an enemy's id, or <see cref="Decay"/> (stage R9).</summary>
public sealed record BuildingDestroyed(BuildingId Id, string DefId, string Cause) : IDomainEvent
{
    public const string Fire = "fire";
    public const string Decay = "decay";
    public const string Storm = "storm";
}
public sealed record FireStarted(BuildingId Id) : IDomainEvent;
/// <summary>Lightning set this building on fire (a <see cref="FireStarted"/> follows).</summary>
public sealed record LightningStruck(BuildingId Id) : IDomainEvent;
public sealed record FireOut(BuildingId Id) : IDomainEvent;
public sealed record SettlerFellSick(SettlerId Id, string Disease) : IDomainEvent;
public sealed record SettlerRecovered(SettlerId Id, bool Treated) : IDomainEvent;
