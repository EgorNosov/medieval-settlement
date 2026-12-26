using Settlement.Core.Defs;
using Settlement.Core.Events;

namespace Settlement.Simulation.Population;

/// <summary>How well somebody knows a trade.</summary>
public enum SkillLevel { Novice, Journeyman, Master }

/// <summary>A family called after its trade (realism stage С3). A line that has no name yet is not listed. Plain data.</summary>
public sealed class Clan
{
    /// <summary>Settler id of the one the line begins with.</summary>
    public int Id { get; init; }
    public string Skill { get; set; } = "";
    /// <summary>Which of the trade's names it bears.</summary>
    public int Name { get; set; }
    /// <summary>Most of the family has lived by another trade since this day.</summary>
    public long? DriftsSince { get; set; }
}

/// <summary>A living master of the settlement, kept so that its death can be told.</summary>
public sealed record MasterRecord(int Id, string Name, Sex Sex, string Skill);

public sealed record SkillRaised(SettlerId Id, string Skill, SkillLevel Level) : IDomainEvent;
public sealed record PupilTaken(SettlerId Child, SettlerId Master, string Skill) : IDomainEvent;
/// <param name="Before">What the family was called until now, if it had a name.</param>
public sealed record ClanNamed(int Clan, string Family, string? Before, SettlerId Member) : IDomainEvent;
/// <summary>A master is dead.</summary>
/// <param name="Heir">Who goes on with the trade; null = the skill is lost.</param>
public sealed record MasterGone(MasterRecord Master, SettlerId? Heir) : IDomainEvent;
