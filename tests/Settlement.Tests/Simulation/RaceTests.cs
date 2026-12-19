using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Stage 8: races with their own traits (GDD §2.1).</summary>
public class RaceTests
{
    [Fact]
    public void RacesWorkAtTheirOwnSpeed()
    {
        var w = TestData.FlatWorld(60);
        var quarry = w.AddBuilding("quarry", new Vec2(20, 20), 0, complete: true).Id;
        var site = w.AddBuilding("quarry", new Vec2(40, 40), 0).Id;
        var dwarf = w.Defs.Race("dwarf");

        Assert.Equal(dwarf.WorkSpeed["quarry"], w.RaceWorkFactor("dwarf", quarry));
        Assert.Equal(dwarf.WorkSpeed["construction"], w.RaceWorkFactor("dwarf", site));
        Assert.Equal(w.Defs.Race("forestfolk").WorkSpeed["quarry"], w.RaceWorkFactor("forestfolk", quarry));
        Assert.Equal(1, w.RaceWorkFactor("human", quarry));
        Assert.Equal(1, w.RaceWorkFactor("dwarf", null));

        // A building without its own entry takes its category's multiplier.
        var farm = w.Defs.Buildings.First(b => b.Category == "agricultural" && !dwarf.WorkSpeed.ContainsKey(b.Id));
        var field = w.AddBuilding(farm.Id, new Vec2(10, 45), 0, complete: true).Id;
        Assert.Equal(dwarf.WorkSpeed["agricultural"], w.RaceWorkFactor("dwarf", field));
    }

    [Fact]
    public void NeedsRunDownAtTheRacesRate()
    {
        var w = TestData.FlatWorld(40);
        var human = w.AddSettler("human", new Vec2(10, 10));
        var dwarf = w.AddSettler("dwarf", new Vec2(12, 10));
        var warmth = w.Defs.Needs.Select((n, i) => (n, i)).First(x => x.n.Id == "warmth").i;

        new NeedsSystem().Tick(new SimContext(w, new EventBus(), 5, 0.1));

        var humanDrop = 1 - human.Needs[warmth];
        var dwarfDrop = 1 - dwarf.Needs[warmth];
        Assert.True(humanDrop > 0);
        Assert.Equal(humanDrop * w.Defs.Race("dwarf").NeedRates["warmth"], dwarfDrop, 9);
    }

    [Fact]
    public void RacesFightWithTheirOwnStrength()
    {
        var w = TestData.FlatWorld(40);
        var human = w.AddSettler("human", new Vec2(10, 10));
        var dwarf = w.AddSettler("dwarf", new Vec2(12, 10));
        var d = w.Defs.Race("dwarf");
        Assert.Equal(w.MaxHpOf(human) * d.HpMultiplier, w.MaxHpOf(dwarf), 9);
        Assert.Equal(w.AttackOf(human) * d.AttackMultiplier, w.AttackOf(dwarf), 9);

        // Equal damage hurts the sturdier dwarf less.
        w.HurtSettler(human, 10, "test");
        w.HurtSettler(dwarf, 10, "test");
        Assert.True(dwarf.Health > human.Health);
    }

    [Fact]
    public void FriendlyFactionsSendMigrantsOfTheirRace()
    {
        GameWorld World(double chance, int attitude)
        {
            var defs = TestData.With(s => s with { Diplomacy = s.Diplomacy with { ForeignMigrantChance = chance } });
            var w = new GameSimulation(defs, 777).World;
            foreach (var f in w.Diplomacy.Factions) f.Attitude = attitude;
            return w;
        }

        var always = World(1, 50);
        var friendRaces = always.Diplomacy.Factions.Select(f => DiplomacyRules.Def(always, f).Race).ToHashSet();
        var seen = new List<string>();
        for (var day = 0; day < 40; day++)
        {
            always.Day = day;
            seen.Add(DiplomacyRules.MigrantRace(always));
        }
        Assert.All(seen, r => Assert.Contains(r, friendRaces));
        Assert.Contains(seen, r => r != always.PlayerRace);

        // Deterministic: the same state gives the same race.
        always.Day = 7;
        Assert.Equal(DiplomacyRules.MigrantRace(always), DiplomacyRules.MigrantRace(always));

        // No chance, or no faction friendly enough, or friends at war: only the player's race.
        Assert.Equal("human", DiplomacyRules.MigrantRace(World(0, 50)));
        Assert.Equal("human", DiplomacyRules.MigrantRace(World(1, 0)));
        var war = World(1, 50);
        foreach (var f in war.Diplomacy.Factions) f.Stance = Stance.War;
        Assert.Equal("human", DiplomacyRules.MigrantRace(war));
    }

    [Fact]
    public void TheFoundersRaceIsChosenForANewGame()
    {
        var sim = new GameSimulation(TestData.Defs, 777, race: "dwarf");
        Assert.Equal("dwarf", sim.World.PlayerRace);
        Assert.NotEmpty(sim.World.Settlers);
        Assert.All(sim.World.Settlers, s => Assert.Equal("dwarf", s.RaceId));
        Assert.Throws<KeyNotFoundException>(() => new GameSimulation(TestData.Defs, 777, race: "elf"));

        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.Equal("dwarf", loaded.World.PlayerRace);
    }

    [Fact]
    public void RaceDataIsValidated()
    {
        var ex = Assert.Throws<Settlement.Core.Defs.DefValidationException>(() => TestData.With(s => s with
        {
            Races = [.. s.Races.Select(r => r.Id == "dwarf"
                ? r with { WorkSpeed = new() { ["castle_of_glass"] = 1.2, ["quarry"] = 0 }, NeedRates = new() { ["beer"] = 1 }, HpMultiplier = 0 }
                : r)],
            Start = s.Start with { Race = "elf" },
            Diplomacy = s.Diplomacy with { ForeignMigrantChance = 2 },
        }));
        Assert.Contains(ex.Errors, e => e.Contains("castle_of_glass"));
        Assert.Contains(ex.Errors, e => e.Contains("quarry"));
        Assert.Contains(ex.Errors, e => e.Contains("beer"));
        Assert.Contains(ex.Errors, e => e.Contains("hp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ex.Errors, e => e.Contains("elf"));
        Assert.Contains(ex.Errors, e => e.Contains("foreignMigrantChance"));
    }

    [Fact]
    public void FormatTwoSavesTakeTheFoundersRaceFromTheFirstSettler()
    {
        var sim = new GameSimulation(TestData.Defs, 777, race: "forestfolk");
        var file = SaveFile.Write(sim);
        var header = SaveFile.ReadHeader(file);
        var model = JsonNode.Parse(SaveFile.ToJson(SaveFile.ReadModel(file)))!.AsObject();
        model["World"]!.AsObject().Remove("PlayerRace");

        using var gz = new MemoryStream();
        using (var z = new GZipStream(gz, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(model.ToJsonString()));
        var body = gz.ToArray();
        using var ms = new MemoryStream();
        ms.Write("MSAVE\n"u8);
        ms.Write(JsonSerializer.SerializeToUtf8Bytes(header with { Version = 2, Checksum = Convert.ToHexStringLower(SHA256.HashData(body)) }, SaveFile.Json));
        ms.WriteByte((byte)'\n');
        ms.Write(body);

        var loaded = SaveFile.Load(TestData.Defs, ms.ToArray());
        Assert.Equal("forestfolk", loaded.World.PlayerRace);
    }
}
