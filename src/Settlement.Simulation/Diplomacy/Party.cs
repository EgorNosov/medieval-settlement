using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Diplomacy;

public enum PartyKind
{
    /// <summary>Brings a request or an offer to the settlement and goes home.</summary>
    Envoy,
    /// <summary>Marches through on the way to a town of a faction its own faction is at war with.</summary>
    Army,
    /// <summary>An ally's warriors coming to help against an attack on the settlement.</summary>
    Reinforcement,
    /// <summary>Merchants on the roads of the wider world (only a <see cref="Journey"/>; on the local map they are a Trade.Caravan).</summary>
    Caravan,
    /// <summary>One specialist of a friendly faction who stays in the settlement for some days and helps (Ф4).</summary>
    Guest,
    /// <summary>The horde coming for the tribute it was refused: a raid, not a war (only a <see cref="Journey"/>, Ф5).</summary>
    Band,
}

public enum PartyPhase { Going, Returning, Staying }

/// <summary>One person of a party: its hit points and attack cooldown.</summary>
public sealed class PartyMember
{
    public double Hp { get; set; }
    public double Cooldown { get; set; }
}

/// <summary>
/// A group of a faction's people walking the map together (stage 8): one position and one path, several
/// members. Its fighters are the faction's war enemy (diplomacy.json warEnemy) with the faction's race traits.
/// Plain data: saved as it is with the diplomacy state.
/// </summary>
public sealed class Party
{
    public int Id { get; set; }
    public string Faction { get; set; } = "";
    public PartyKind Kind { get; set; }
    public PartyPhase Phase { get; set; }
    /// <summary>For an army: the faction whose town it marches on.</summary>
    public string? Target { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 PreviousPosition { get; set; }
    /// <summary>The map edge where it came from and goes back to.</summary>
    public Vec2 Home { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    public Vec2 PathGoal { get; set; }
    public double RepathTimer { get; set; }
    public List<PartyMember> Members { get; set; } = [];
    public int InitialCount { get; set; }
    /// <summary>Members lost so far.</summary>
    public int Lost { get; set; }
    /// <summary>The party it is fighting now (another faction's).</summary>
    public int? Fighting { get; set; }
    /// <summary>What an envoy carries (handed over on arrival).</summary>
    public DiplomaticRequest? Request { get; set; }
    public DiplomaticOffer? Offer { get; set; }
    /// <summary>The player attacked it: it turns into enemies on the next tick (envoys included).</summary>
    public bool Hostile { get; set; }
    /// <summary>The player's squad that attacks it (retargeted to the enemies it turns into).</summary>
    public int? AttackedBySquad { get; set; }
    public long StartDay { get; set; }
    /// <summary>For a guest: the day it leaves, and the last day it was fed.</summary>
    public long Until { get; set; }
    public long FedDay { get; set; }
}

public sealed record PartySpawned(int Party) : IDomainEvent;
public sealed record PartyRemoved(int Party) : IDomainEvent;
/// <summary>A party of one faction wiped out another faction's party on the map.</summary>
public sealed record FactionBattle(string Winner, string Loser, int WinnerLost, int LoserLost) : IDomainEvent;
