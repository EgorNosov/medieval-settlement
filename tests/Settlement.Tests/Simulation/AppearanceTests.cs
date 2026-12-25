using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;

namespace Settlement.Tests.Simulation;

/// <summary>Redesign R6: the visual appearance type of settlers, kept apart from the name.</summary>
public class AppearanceTests
{
    [Fact]
    public void AppearanceIsAPureFunctionOfSeedAndId()
    {
        var race = TestData.Defs.Race("human");
        for (var id = 1; id < 50; id++)
            Assert.Equal(AppearanceTypes.For(race, 777, id), AppearanceTypes.For(race, 777, id));
        // Another world gives other people.
        var a = Enumerable.Range(1, 64).Select(id => AppearanceTypes.For(race, 777, id)).ToArray();
        var b = Enumerable.Range(1, 64).Select(id => AppearanceTypes.For(race, 778, id)).ToArray();
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void AllTypesOccurInTheirWeights()
    {
        var race = TestData.Defs.Race("dwarf");
        var counts = Enumerable.Range(1, 4000).Select(id => AppearanceTypes.For(race, 12345, id))
            .GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var total = AppearanceTypes.All.Sum(x => AppearanceTypes.Weight(race, x));
        foreach (var x in AppearanceTypes.All)
            Assert.InRange(counts.GetValueOrDefault(x) / 4000.0, AppearanceTypes.Weight(race, x) / total - 0.03, AppearanceTypes.Weight(race, x) / total + 0.03);

        var onlyNeutral = race with { Appearances = new() { ["masculine"] = 0, ["feminine"] = 0, ["neutral"] = 1 } };
        Assert.All(Enumerable.Range(1, 100), id => Assert.Equal(Appearance.Neutral, AppearanceTypes.For(onlyNeutral, 9, id)));
    }

    [Fact]
    public void TheNameFollowsTheSexAndNotTheLooks()
    {
        var w = TestData.FlatWorld(60);
        var race = w.Defs.Race("human");
        var settlers = Enumerable.Range(0, 64).Select(i => w.AddSettler("human", new Vec2(10 + i % 8, 10 + i / 8))).ToList();
        Assert.All(settlers, s => Assert.Equal(AppearanceTypes.For(race, w.Seed, s.Id.Value), s.Appearance));
        Assert.All(settlers, s => Assert.Contains(s.Name.Split(' ')[0], race.NamesOf(s.Sex)));
        Assert.All(settlers.Where(s => s.Appearance == Appearance.Masculine), s => Assert.Equal(Sex.Male, s.Sex));
        Assert.All(settlers.Where(s => s.Appearance == Appearance.Feminine), s => Assert.Equal(Sex.Female, s.Sex));
    }

    [Fact]
    public void AppearanceDrawsNothingFromTheSimulationsRandomness()
    {
        // Two games that differ only in their settlers' appearance run the same way.
        var plain = new GameSimulation(TestData.Defs, 777);
        var neutral = new GameSimulation(TestData.With(s => s with
        {
            Races = [.. s.Races.Select(r => r with { Appearances = new() { ["masculine"] = 0, ["feminine"] = 0 } })],
        }), 777);
        Assert.All(neutral.World.Settlers, s => Assert.Equal(Appearance.Neutral, s.Appearance));
        for (var i = 0; i < 600; i++) { plain.StepOnce(); neutral.StepOnce(); }
        Assert.Equal(plain.World.Settlers.Select(s => (s.Position, s.Activity)), neutral.World.Settlers.Select(s => (s.Position, s.Activity)));
    }

    [Fact]
    public void AppearanceSurvivesSaveAndLoad()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        sim.Enqueue(new ChangePopulationCommand(12, "forestfolk"));
        sim.StepOnce();
        Assert.Equal(12, sim.World.Settlers.Count(s => s.RaceId == "forestfolk"));
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.Equal(sim.World.Settlers.Select(s => (s.Id, s.Appearance)), loaded.World.Settlers.Select(s => (s.Id, s.Appearance)));
    }

    [Fact]
    public void FormatThreeSavesGetTheAppearanceTheSettlerWasBornWith()
    {
        var sim = new GameSimulation(TestData.Defs, 777, race: "dwarf");
        var file = SaveFile.Write(sim);
        var header = SaveFile.ReadHeader(file);
        var model = JsonNode.Parse(SaveFile.ToJson(SaveFile.ReadModel(file)))!.AsObject();
        foreach (var s in model["World"]!["Settlers"]!.AsArray()) s!.AsObject().Remove("Appearance");

        using var gz = new MemoryStream();
        using (var z = new GZipStream(gz, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(model.ToJsonString()));
        var body = gz.ToArray();
        using var ms = new MemoryStream();
        ms.Write("MSAVE\n"u8);
        ms.Write(JsonSerializer.SerializeToUtf8Bytes(header with { Version = 3, Checksum = Convert.ToHexStringLower(SHA256.HashData(body)) }, SaveFile.Json));
        ms.WriteByte((byte)'\n');
        ms.Write(body);

        var loaded = SaveFile.Load(TestData.Defs, ms.ToArray());
        Assert.Equal(sim.World.Settlers.Select(s => s.Appearance), loaded.World.Settlers.Select(s => s.Appearance));
    }

    [Fact]
    public void AppearanceWeightsAreValidated()
    {
        var ex = Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Races = [.. s.Races.Select(r => r.Id == "human"
                ? r with { Appearances = new() { ["robot"] = 1, ["masculine"] = -1 } }
                : r.Id == "dwarf" ? r with { Appearances = new() { ["masculine"] = 0, ["feminine"] = 0, ["neutral"] = 0 } } : r)],
        }));
        Assert.Contains(ex.Errors, e => e.Contains("robot"));
        Assert.Contains(ex.Errors, e => e.Contains("must not be negative"));
        Assert.Contains(ex.Errors, e => e.Contains("add up to zero"));
    }
}
