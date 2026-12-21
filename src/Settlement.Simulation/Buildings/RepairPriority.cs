namespace Settlement.Simulation.Buildings;

/// <summary>
/// How a building's repairs are handled (stage R9c). Builders take sites in this order: urgent, then
/// high, then normal repairs together with new buildings and upgrades. High and urgent repairs keep
/// the builder reserve (<c>minBuilders</c>) free; normal ones are done by whoever is free.
/// </summary>
public enum RepairPriority
{
    /// <summary>No repair site opens: the building wears out and may decay to a ruin.</summary>
    Off,
    Normal,
    High,
    Urgent,
}
