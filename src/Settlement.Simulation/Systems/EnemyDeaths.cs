using Settlement.Simulation.Military;

namespace Settlement.Simulation.Systems;

/// <summary>Shared rule for an enemy's death, used by every system that deals damage (not a system itself).</summary>
internal static class EnemyDeaths
{
    /// <summary>Removes a dead enemy; goods it carried go back to the nearest storages.</summary>
    public static void Kill(SimContext c, Enemy target)
    {
        var w = c.World;
        if (!w.RemoveEnemy(target.Id)) return;
        if (target.LootResource is { } res && target.LootAmount > 0) w.AddToStorages(res, target.LootAmount, target.Position);
        if (w.Raids.FirstOrDefault(r => r.Id == target.Raid) is { } raid)
        {
            raid.Killed++;
            // A faction's warrior killed: that faction's army is smaller.
            if (raid.Faction is { } id && w.Diplomacy.Get(id) is { } faction)
                faction.Strength = Math.Max(0, faction.Strength - w.Defs.Diplomacy.StrengthPerKill);
        }
        c.Events.Publish(new EnemyKilled(target.Id, target.DefId));
        c.Events.Publish(new EnemyRemoved(target.Id));
    }
}
