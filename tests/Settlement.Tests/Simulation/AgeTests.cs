using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;

namespace Settlement.Tests.Simulation;

/// <summary>Realism stage С3: everybody has a sex and an age.</summary>
public class AgeTests
{
    private static LifeSettings Life => TestData.Defs.Population.Life;

    [Fact]
    public void NewcomersComeGrownUpAndOfDifferentAges()
    {
        var w = TestData.FlatWorld(60);
        var ages = Enumerable.Range(0, 200).Select(_ => w.AgeOf(w.AddSettler("human", new Vec2(10, 10)))).ToList();
        Assert.All(ages, a => Assert.InRange(a, Life.NewcomerAge[0], Life.NewcomerAge[1]));
        Assert.True(ages.Distinct().Count() > 15);
    }

    [Fact]
    public void AYearOfLifePassesInItsDays()
    {
        var w = TestData.FlatWorld(60);
        var people = Enumerable.Range(0, 20).Select(_ => w.AddSettler("human", new Vec2(10, 10))).ToList();
        var before = people.Select(w.AgeOf).ToList();
        w.Day += (long)(Life.DaysPerYear * 3);
        Assert.Equal(before.Select(a => a + 3), people.Select(w.AgeOf));
        // Those who come later are no older for it.
        Assert.InRange(w.AgeOf(w.AddSettler("human", new Vec2(10, 10))), Life.NewcomerAge[0], Life.NewcomerAge[1]);
    }

    [Fact]
    public void SexAndAgesCanBeAskedFor()
    {
        var w = TestData.FlatWorld(60);
        for (var i = 0; i < 30; i++)
        {
            var sex = i % 2 == 0 ? Sex.Male : Sex.Female;
            var s = w.AddSettler("dwarf", new Vec2(10, 10), sex, [17, 24]);
            Assert.Equal(sex, s.Sex);
            Assert.InRange(w.AgeOf(s), 17, 24);
            Assert.NotEqual(sex == Sex.Male ? Appearance.Feminine : Appearance.Masculine, s.Appearance);
            Assert.Contains(s.Name.Split(' ')[0], w.Defs.Race("dwarf").NamesOf(sex));
        }
    }

    [Fact]
    public void NobodySharesANameWithTheLivingOrTheUnburied()
    {
        var w = TestData.FlatWorld(60);
        var people = Enumerable.Range(0, 80).Select(_ => w.AddSettler("human", new Vec2(10, 10))).ToList();
        Assert.Equal(80, people.Select(s => s.Name).Distinct().Count());
        // As long as there are names left nobody gets a number.
        Assert.Equal(16, people.Count(s => s.Sex == Sex.Male && !s.Name.Contains(' ')));
        w.Die(people[0], "food", 1);
        Assert.NotEqual(people[0].Name, w.AddSettler("human", new Vec2(10, 10), people[0].Sex).Name);
        w.RemoveBody(people[0].Id);
        Assert.Contains(Enumerable.Range(0, 40).Select(_ => w.AddSettler("human", new Vec2(10, 10), people[0].Sex).Name), n => n == people[0].Name);
    }

    [Fact]
    public void TheDeadKeepTheirAge()
    {
        var w = TestData.FlatWorld(60);
        var s = w.AddSettler("human", new Vec2(10, 10));
        var age = w.AgeOf(s);
        w.Die(s, "food", 1);
        w.Day += 60;
        Assert.Equal(age, w.GetBody(s.Id)!.Age);
    }

    [Fact]
    public void SexAndBirthSurviveSaveAndLoad()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.Equal(sim.World.Settlers.Select(s => (s.Id, s.Sex, s.Born)), loaded.World.Settlers.Select(s => (s.Id, s.Sex, s.Born)));
    }

    [Fact]
    public void PeopleOfOlderSavesGetAnAgeOnce()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var model = SaveFile.ReadModel(SaveFile.Write(sim));
        foreach (var s in model.World.Settlers) (s.Sex, s.Born) = (null, null);
        var loaded = Snapshot.Restore(TestData.Defs, model).World;
        Assert.All(loaded.Settlers, s => Assert.InRange(loaded.AgeOf(s), Life.NewcomerAge[0], Life.NewcomerAge[1]));
        // The same as a new game gives: a pure roll of the seed and the id.
        Assert.Equal(sim.World.Settlers.Select(s => (s.Sex, s.Born)), loaded.Settlers.Select(s => (s.Sex, s.Born)));
    }

    [Theory]
    [InlineData(1, "1 рік")]
    [InlineData(3, "3 роки")]
    [InlineData(11, "11 років")]
    [InlineData(14, "14 років")]
    [InlineData(21, "21 рік")]
    [InlineData(34, "34 роки")]
    [InlineData(40, "40 років")]
    [InlineData(112, "112 років")]
    public void AgesInWords(int n, string text) => Assert.Equal(text, AgeWords.Years(n));
}
