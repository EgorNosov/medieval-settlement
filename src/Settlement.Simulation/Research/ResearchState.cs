using Settlement.Core.Events;

namespace Settlement.Simulation.Research;

/// <summary>Technologies: the one being researched, progress and what is done.</summary>
public sealed class ResearchState
{
    public string? Current { get; internal set; }
    public SortedDictionary<string, double> Progress { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Done { get; } = new(StringComparer.Ordinal);

    public bool IsDone(string? techId) => techId is null || Done.Contains(techId);
    public double ProgressOf(string techId) => Progress.GetValueOrDefault(techId);
}

public sealed record TechResearched(string Tech) : IDomainEvent;
