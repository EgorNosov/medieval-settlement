using Settlement.Core.Defs;
using Settlement.Core.Events;

namespace Settlement.Simulation.Population;

/// <summary>What is remembered of a dead one, for the family tree (realism stage С3). Plain data.</summary>
/// <param name="FullName">With the family's name of that time and the nickname.</param>
/// <param name="Skill">The trade it knew best.</param>
public sealed record Ancestor(int Id, string Name, string FullName, Sex Sex, int Age, long DiedOn, string Cause, int? Mother, int? Father, int? Spouse, string? Skill);

/// <param name="Id">Why it is called so.</param>
/// <param name="Name">Which of the names it is.</param>
public sealed record Nickname(string Id, int Name);

/// <summary>Old age has laid somebody down for the last days.</summary>
/// <param name="LostSkill">A trade nobody would go on with.</param>
public sealed record ElderFades(SettlerId Id, string? LostSkill) : IDomainEvent;
/// <summary>Too old to be a soldier any longer.</summary>
public sealed record ElderRetired(SettlerId Id) : IDomainEvent;
public sealed record NicknameGiven(SettlerId Id) : IDomainEvent;
