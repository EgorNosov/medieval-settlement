using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>The storm of a town at the end of a campaign's siege (not a system itself, see <see cref="EmbassySystem"/>): reckoned at once and told in a report.</summary>
internal static class TownBattle
{
    public static void Fight(SimContext c, Embassy e, Faction f, Town town)
    {
        var w = c.World;
        var (d, s) = (w.Defs.Diplomacy, w.Defs.Diplomacy.Campaign);
        var rng = new DeterministicRng(w.Seed ^ ((ulong)e.Id * 0xA0761D6478BD642FUL) ^ ((ulong)w.Day * 0xE7037ED1A0B428DBUL) ^ 0x57043UL);
        var people = EmbassyRules.People(w, e);

        // Whoever broke with the player meanwhile, or lost its warriors, is not there.
        foreach (var a in e.Allies.ToList())
        {
            var ally = w.Diplomacy.Get(a.Faction);
            a.Men = ally is { Alliance: true, Stance: Stance.Peace } ? Math.Min(a.Men, (int)(ally.Strength / d.StrengthPerWarrior)) : 0;
            if (a.Men > 0) continue;
            e.Allies.Remove(a);
            w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, a.Faction)}: обіцяні воїни не прийшли.", bad: true);
        }
        var own = CampaignRules.Worth(w, people);
        var allied = e.Allies.Sum(a => a.Men) * d.StrengthPerWarrior;
        var defence = CampaignRules.Defence(w, f, town, e.SiegeDays);
        var ratio = (own + allied) * (1 + (rng.NextDouble() * 2 - 1) * s.Luck) / Math.Max(1, defence);
        var surrendered = FameRules.Surrenders(w, f, town, e.Aim, own + allied, defence);
        var report = new BattleReport
        {
            Day = w.Day, Faction = f.Id, Town = town.Name, Won = surrendered || ratio >= 1, Surrendered = surrendered, Ours = own, Allied = allied, Theirs = defence, Sent = people.Count, Allies = e.Allies,
        };

        var hit = surrendered ? 0 : report.Won ? s.WonLoss / (ratio * ratio) : s.LostLoss;
        foreach (var x in people)
        {
            var draw = rng.NextDouble();
            if (draw >= hit) continue;
            var last = report.Won && e.People.Count == 1; // somebody is left to take the town
            if (last || draw >= hit / 2 && x.Health > s.Wound)
            {
                x.Health = Math.Max(last ? 0.1 : 0, x.Health - s.Wound);
                x.HarmCause = d.WarEnemy;
                report.Wounded.Add(x.Name);
                continue;
            }
            report.Dead.Add(x.Name);
            e.People.Remove(x.Id.Value);
            w.RemoveAway(x.Id);
            c.Events.Publish(new SettlerDied(x.Id, ClanRules.FullName(w, x), d.WarEnemy, f.Home, w.AgeOf(x), x.Sex));
        }
        foreach (var a in surrendered ? [] : e.Allies)
        {
            a.Lost = (int)Math.Round(a.Men * hit / 2, MidpointRounding.AwayFromZero);
            if (w.Diplomacy.Get(a.Faction) is not { } ally) continue;
            ally.Strength = Math.Max(0, ally.Strength - a.Lost * d.StrengthPerKill);
            FactionLore.Remember(w, ally, report.Won ? DeedKind.FoughtTogether : DeedKind.LostTogether, report.Won ? s.AllyPleased : s.AllySorry, f.Id);
        }
        var garrison = f.Strength * CampaignRules.Garrison(f, town);
        if (!surrendered) f.Strength = Math.Max(0, f.Strength - garrison * (report.Won ? s.DefendersLost : s.DefendersHurt * Math.Min(1, ratio)));

        w.Diplomacy.Battles.Add(report);
        while (w.Diplomacy.Battles.Count > s.ReportsKept) w.Diplomacy.Battles.RemoveAt(0);
        e.Victory = report.Won;
        var losses = $" Полягло: {report.Dead.Count}, поранено: {report.Wounded.Count}.";
        if (report.Won) Take(c, e, f, town, report, own / Math.Max(1e-9, own + allied), rng, losses);
        else w.Log(LogEntry.Battle, $"Штурм відбито: {town.Name} встояв ({DiplomacyRules.Name(w, f.Id)})." + losses, bad: true, major: true);
        // The one who is remembered led the storm: the strongest of those who came through it.
        if (report is { Won: true, Surrendered: false } && EmbassyRules.People(w, e).OrderByDescending(w.AttackOf).ThenBy(x => x.Id.Value).FirstOrDefault() is { } hero) SkillRules.Did(w, hero, "storm");
        c.Events.Publish(new TownStormed(f.Id, town.Name, report.Won));

        if (e.People.Count > 0) return;
        w.Diplomacy.Embassies.Remove(e);
        w.Log(LogEntry.Battle, "З походу ніхто не повернеться: усі полягли.", bad: true, major: true);
    }

    private static void Take(SimContext c, Embassy e, Faction f, Town town, BattleReport report, double part, DeterministicRng rng, string losses)
    {
        var w = c.World;
        var s = w.Defs.Diplomacy.Campaign;
        var coins = w.Defs.Trade.Currency;
        report.Spared = e.Aim == CampaignAim.Spare;
        (report.Fell, report.Tribute) = (town.Capital && !report.Spared, !town.Capital && e.Aim == CampaignAim.Tribute);
        if (report.Tribute)
        {
            town.TributeUntil = w.Day + s.TributeDays;
            Carry(coins, Math.Min(CampaignRules.TownTribute(w, town), (int)f.Wealth));
            f.Wealth -= e.Loot.GetValueOrDefault(coins);
        }
        else if (!report.Spared)
        {
            // A capital holds the whole treasury; the allies take their part of everything.
            var share = town.Capital ? 1 : CampaignRules.Share(f, town);
            var treasure = f.Wealth * share * s.PlunderShare;
            f.Wealth -= treasure;
            Carry(coins, (int)(treasure * part));
            var room = e.People.Count * s.Carry;
            foreach (var (resource, n) in DiplomacyRules.Def(w, f).Goods.OrderByDescending(g => w.Defs.Resource(g.Key).Price).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                var taken = Math.Min(room, (int)Math.Round(n * s.PlunderGoods * (town.Capital ? 1 : 2 * share) * part));
                Carry(resource, taken);
                room -= Math.Max(0, taken);
            }
            town.Population *= 1 - s.TownLoss;
            town.WatchUntil = w.Day + s.WatchDays;
            FameRules.Tell(w, town.Capital ? TaleKind.CapitalRazed : TaleKind.Plundered, f, town);
        }
        report.Loot = new SortedDictionary<string, int>(e.Loot, StringComparer.Ordinal);
        w.Log(LogEntry.Battle, (report.Surrendered ? $"{town.Name} відчиняє браму без бою: вас бояться ({DiplomacyRules.Name(w, f.Id)})." : $"Перемога! {town.Name} взято ({DiplomacyRules.Name(w, f.Id)})." + losses)
            + (report.Spared ? " Місто пощаджено: про це говоритимуть."
                : report.Tribute ? $" Місто платитиме данину: {CampaignRules.TownTribute(w, town)} монет щосезону."
                : e.Loot.Count > 0 ? $" Здобич: {string.Join(", ", e.Loot.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"))}." : ""), major: true);
        if (report.Fell)
        {
            var deals = w.Defs.Diplomacy.Deals;
            CampaignRules.Fall(w, f, rng.NextInt(deals.RefugeesMin, deals.RefugeesMax + 1));
            c.Events.Publish(new FactionFell(f.Id));
        }

        else if (report.Spared)
        {
            // A lord whose capital was given back to him fights no more.
            if (town.Capital)
            {
                DiplomacyRules.MakePeace(w, f);
                c.Events.Publish(new PeaceMade(f.Id));
            }
            FactionLore.Remember(w, f, DeedKind.Spared, w.Defs.Diplomacy.Fame.SparedAttitude);
            FameRules.Tell(w, town.Capital ? TaleKind.CapitalSpared : TaleKind.TownSpared, f, town);
        }

        void Carry(string resource, int n)
        {
            if (n > 0 && e.People.Count > 0) e.Loot[resource] = e.Loot.GetValueOrDefault(resource) + n;
        }
    }
}
