using Settlement.Core.Defs;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Military;

namespace Settlement.Tests.Simulation;

/// <summary>Difficulty of a new game (difficulty.json): factors on the start, crops, hunger and threats.</summary>
public class DifficultyTests
{
    private static readonly DefDatabase D = TestData.Defs;

    [Fact]
    public void LevelsGoFromEasyToHardAndTheNormalOneChangesNothing()
    {
        Assert.Equal(["easy", "normal", "hard"], D.Difficulties.Select(d => d.Id));
        Assert.Equal((1, 1, 1, 1, 1), (D.DefaultDifficulty.StartGoods, D.DefaultDifficulty.Harvest, D.DefaultDifficulty.Hunger,
            D.DefaultDifficulty.ThreatChance, D.DefaultDifficulty.RaidSize));
        foreach (var (easier, harder) in D.Difficulties.Zip(D.Difficulties.Skip(1)))
        {
            Assert.True(easier.StartGoods > harder.StartGoods && easier.Harvest > harder.Harvest && easier.Hunger < harder.Hunger);
            Assert.True(easier.ThreatChance < harder.ThreatChance && easier.RaidSize < harder.RaidSize);
        }
        Assert.Equal("normal", new GameSimulation(D, 777).World.Difficulty.Id);
        Assert.Throws<KeyNotFoundException>(() => new GameSimulation(D, 777, difficulty: "nightmare"));
    }

    [Fact]
    public void FoundersBringMoreInAnEasyGameAndCropsYieldMore()
    {
        var wood = D.Difficulties.Select(d => new GameSimulation(D, 777, difficulty: d.Id).World.StockTotal("wood")).ToList();
        Assert.Equal(D.Difficulties.Select(d => (int)Math.Round(D.Start.Resources["wood"] * d.StartGoods)), wood);
        var grain = D.Crop("grain");
        Assert.Equal(grain.YieldPer100M2 * D.Difficulty("hard").Harvest, new GameSimulation(D, 777, difficulty: "hard").World.YieldPer100M2(grain), 6);
    }

    [Fact]
    public void HungerHurtsByTheDifficultyAndThirstDoesNot()
    {
        double Lost(string difficulty, string need)
        {
            var sim = new GameSimulation(D, 777, difficulty: difficulty);
            foreach (var r in new[] { "berries", "bread" }) sim.World.TakeFromStorages(r, 1000, sim.World.Map.StartPosition);
            sim.World.ThreatsEnabled = false;
            var s = sim.World.Settlers.First();
            for (var i = 0; i < 200; i++)
            {
                for (var n = 0; n < s.Needs.Length; n++) s.Needs[n] = D.Needs[n].Id == need ? 0 : 1;
                sim.StepOnce();
            }
            return 1 - s.Health;
        }
        var normal = Lost("normal", "food");
        Assert.True(normal > 0);
        Assert.Equal(D.Difficulty("hard").Hunger, Lost("hard", "food") / normal, 2);
        Assert.Equal(D.Difficulty("easy").Hunger, Lost("easy", "food") / normal, 2);
        Assert.Equal(Lost("normal", "water"), Lost("hard", "water"), 6);
    }

    [Fact]
    public void RaidsAreLargerInAHardGame()
    {
        int Raiders(string difficulty)
        {
            var sim = new GameSimulation(D, 777, difficulty: difficulty);
            var count = 0;
            sim.Events.Subscribe<RaidArrived>(e => count = e.Count);
            sim.Enqueue(new TriggerEventCommand("bandits"));
            for (var i = 0; i < 20; i++) sim.StepOnce();
            return count;
        }
        Assert.Equal((3, 4, 5), (Raiders("easy"), Raiders("normal"), Raiders("hard")));
    }

    [Fact]
    public void TheDifficultyIsSavedAndOldGamesAreNormal()
    {
        var file = SaveFile.Write(new GameSimulation(D, 777, difficulty: "hard"));
        Assert.Equal("hard", SaveFile.Load(D, file).World.Difficulty.Id);
        Assert.Equal("normal", SaveFile.Load(D, SnowAndIceTests.Downgrade(file, 9, w => w.Remove("Difficulty"))).World.Difficulty.Id);
        var unknown = SnowAndIceTests.Downgrade(file, SaveFile.FormatVersion, w => w["Difficulty"] = "nightmare");
        Assert.Equal(SaveError.DataMismatch, Assert.Throws<SaveException>(() => SaveFile.Load(D, unknown)).Error);
    }

    [Fact]
    public void BrokenLevelsAreRefused()
    {
        DefValidationException Broken(DifficultySettings s) => Assert.Throws<DefValidationException>(() => TestData.With(set => set with { Difficulty = s }));
        Assert.Contains("unknown default", Broken(new DifficultySettings { Default = "none" }).Message);
        Assert.Contains("out of range", Broken(new DifficultySettings { Levels = [new DifficultyDef { Id = "normal", Name = "x", Harvest = 0 }] }).Message);
    }
}
