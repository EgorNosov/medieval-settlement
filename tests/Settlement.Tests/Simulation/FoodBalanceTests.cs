using Settlement.Balance;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Food balance on several generated maps with threats, from the starting camp to the second year's
/// first harvest (day 62). A few maps keep the suite quick; tools/Settlement.Balance plays dozens
/// (docs/STATUS.md has the figures). One class per way of playing, so they run side by side.
/// </summary>
public abstract class FoodBalance(ITestOutputHelper output)
{
    private protected List<BalanceResult> Play(PlayStyle style, params ulong[] seeds)
    {
        var results = seeds.Select(s => BalanceRun.Play(TestData.Defs, s, style, days: 62)).ToList();
        foreach (var r in results)
            output.WriteLine($"{r.Style} seed {r.Seed}: {r.People} people (most {r.MostPeople}), hungry days {r.StarvedDays}, deaths {string.Join(" ", r.Deaths)}");
        return results;
    }
}

public class CarefulPlayerTests(ITestOutputHelper output) : FoodBalance(output)
{
    [Fact]
    public void AVillageGrowsAndComesThroughTheWinterAndTheSpring()
    {
        var games = Play(PlayStyle.Careful, 102, 107, 9);
        Assert.All(games, g => Assert.True(g.People >= 20, $"seed {g.Seed}: {g.People}"));
        Assert.True(games.Select(g => g.TotalDeaths).Order().ElementAt(1) <= 8, "deaths: " + string.Join(", ", games.Select(g => g.TotalDeaths)));
        // Spoiling, seed and tired soil (stage С1) cost work: one map may ask for a little more.
        Assert.True(games.Average(g => g.FoodWorkShare) < 0.4, "make food: " + string.Join(", ", games.Select(g => $"{g.FoodWorkShare:0%}")));
    }
}

public class SlowPlayerTests(ITestOutputHelper output) : FoodBalance(output)
{
    [Fact]
    public void APlayerWhoActsRarelyHasASmallerVillageThatLives() =>
        Assert.All(Play(PlayStyle.Slow, 102, 107, 9), g => Assert.True(g.People >= 8, $"seed {g.Seed}: {g.People}"));
}

public class CarelessPlayerTests(ITestOutputHelper output) : FoodBalance(output)
{
    /// <summary>Not watching the food costs lives, yet hunger leaves time to do something about it.</summary>
    [Fact]
    public void HungerPunishesButDoesNotWipeOutAVillageInThreeDays()
    {
        var games = Play(PlayStyle.Careless, 102, 107, 9);
        Assert.Contains(games, g => g.Starved > 0);
        foreach (var g in games)
            if (g.AliveAfterHunger(3) is { } alive) Assert.True(alive >= 0.5, $"seed {g.Seed}: {alive:0%} alive after three days");
    }
}

public class RaiderPlayerTests(ITestOutputHelper output) : FoodBalance(output)
{
    /// <summary>War is a way to live, not the best one: a soldier on the march brings less than a worker at home makes, and hardly ever does a faction fall to a young village (one in eight games).</summary>
    [Fact]
    public void PlunderDoesNotPayBetterThanWork()
    {
        var games = Play(PlayStyle.Raider, 1, 5);
        Assert.All(games, g => Assert.True(g.War.Won > 0, $"seed {g.Seed}: no town taken"));
        Assert.All(games, g => Assert.True(g.War.LootPerDayAway < g.War.MadePerPersonDay, $"seed {g.Seed}: loot {g.War.LootPerDayAway:0.0}, work {g.War.MadePerPersonDay:0.0}"));
        Assert.True(games.Sum(g => g.War.Fallen) <= 1, "factions ended: " + string.Join(", ", games.Select(g => g.War.Fallen)));
        Assert.All(games, g => Assert.True(g.People >= 8, $"seed {g.Seed}: {g.People}"));
    }
}
