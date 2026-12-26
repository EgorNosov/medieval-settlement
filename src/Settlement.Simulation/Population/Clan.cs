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
    /// <summary>The deed it is named after; null = after its trade.</summary>
    public string? Deed { get; set; }
    /// <summary>Settler id of the one who did it.</summary>
    public int? Hero { get; set; }
    /// <summary>Which of the trade's or the deed's names it bears.</summary>
    public int Name { get; set; }
    /// <summary>Most of the family has lived by another trade since this day.</summary>
    public long? DriftsSince { get; set; }
    /// <summary>Its masters of the trade it is named after, living and dead, and which generation of masters each belongs to.</summary>
    public SortedDictionary<int, int> Masters { get; init; } = [];
    /// <summary>It knows a secret of its trade.</summary>
    public bool Secret { get; set; }

    /// <summary>The names it has borne, the oldest first.</summary>
    public List<ClanChapter> Story { get; init; } = [];

    internal Clan Copy() => new() { Id = Id, Skill = Skill, Deed = Deed, Hero = Hero, Name = Name, DriftsSince = DriftsSince, Masters = new(Masters), Secret = Secret, Story = [.. Story] };
}

/// <summary>A name a family got: when, after which trade or deed, and whose.</summary>
public sealed record ClanChapter(long Day, string Family, string? Skill, string? Deed, string Who);

/// <summary>A living master of the settlement, kept so that its death can be told.</summary>
public sealed record MasterRecord(int Id, string Name, Sex Sex, string Skill);

public sealed record SkillRaised(SettlerId Id, string Skill, SkillLevel Level) : IDomainEvent;
/// <summary>Somebody who knows a trade already has come to live here.</summary>
public sealed record SkilledNewcomer(SettlerId Id, string Skill) : IDomainEvent;
public sealed record PupilTaken(SettlerId Child, SettlerId Master, string Skill) : IDomainEvent;
/// <param name="Before">What the family was called until now, if it had a name.</param>
/// <param name="Deed">What for, if not for a trade.</param>
public sealed record ClanNamed(int Clan, string Family, string? Before, SettlerId Member, string? Deed = null) : IDomainEvent;
/// <summary>A family has kept its trade so long that it knows its secret.</summary>
public sealed record SecretFound(int Clan, SettlerId Member) : IDomainEvent;
/// <summary>A master is dead.</summary>
/// <param name="Heir">Who goes on with the trade; null = the skill is lost.</param>
public sealed record MasterGone(MasterRecord Master, SettlerId? Heir) : IDomainEvent;
