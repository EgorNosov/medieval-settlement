using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Tests.Presentation;

/// <summary>Redesign R6: people drawn per race from data (figures, wardrobe, animations, crowds).</summary>
public class PeopleTests
{
    private static string PeopleFile => Path.Combine(TestData.RepoRoot, "data", "visuals", PeopleLook.FileName);
    private static readonly JsonDocumentOptions JsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static readonly Lazy<PeopleLook> RealLook = new(() => PeopleLook.LoadFromFile(PeopleFile, TestData.Defs));
    private static PeopleLook Look => RealLook.Value;

    // A race the game has never seen, added through data only: races.json gets an entry, people.json
    // a block with its own proportions, features and its own walk; no code knows it.
    private static readonly Lazy<(DefDatabase Defs, PeopleLook Look, PeopleAtlas Atlas)> WithTestRace = new(() =>
    {
        var human = TestData.Defs.Race("human");
        var defs = TestData.With(s => s with
        {
            Races = [.. s.Races, human with { Id = "moorfolk", Name = "Болотяни", Color = "#7a8a9a", MaleNames = ["Ряска", "Осока"], FemaleNames = ["Ряска", "Осока"] }],
        });
        var root = JsonNode.Parse(File.ReadAllText(PeopleFile), documentOptions: JsonOptions)!.AsObject();
        var races = root["races"]!.AsObject();
        var moor = races["forestfolk"]!.DeepClone().AsObject();
        moor["animations"] = "moor";
        moor["ears"] = "large";
        moor["builds"] = new JsonObject
        {
            ["neutral"] = new JsonObject { ["height"] = 1.5, ["head"] = 0.17, ["legs"] = 0.4, ["arms"] = 0.5, ["shoulders"] = 0.5, ["hips"] = 0.3 },
        };
        races["moorfolk"] = moor;
        var sets = root["animationSets"]!.AsObject();
        var walk = sets["common"]!["animations"]!["walk"]!.DeepClone().AsObject();
        walk["stride"] = 0.8;
        sets["moor"] = new JsonObject { ["base"] = "common", ["animations"] = new JsonObject { ["walk"] = walk } };
        var look = PeopleLook.Parse(root.ToJsonString(), defs);
        return (defs, look, PeopleAtlas.Paint(look, new IsoProjection(4)));
    });

    [Fact]
    public void HairGoesGreyWithAgeAndOnlyHair()
    {
        for (var key = 1; key < 40; key++)
        {
            var person = PersonLooks.For(Look, "human", Appearance.Masculine, 777, key);
            Assert.Same(person, PersonLooks.AtAge(Look, person, 777, key, 20));
            var old = PersonLooks.AtAge(Look, person, 777, key, 90);
            Assert.Equal(1, PersonLooks.Greyness(Look, 777, key, 90));
            Assert.Equal(Look.Grey.Colour.Luma, old.Tint(TintKey.Hair).Luma, 9);
            Assert.Equal(person.Tint(TintKey.Skin), old.Tint(TintKey.Skin));
            Assert.True(PersonLooks.Greyness(Look, 777, key, 55) >= PersonLooks.Greyness(Look, 777, key, 45));
        }
        // Nobody is born grey: every hair colour of the races has some colour in it.
        foreach (var race in TestData.Defs.Races)
            Assert.All(Look.Race(race.Id).Palettes[TintKey.Hair], c => Assert.True(Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 0.08, $"{race.Id} {c}"));
        // Not everybody at the same age.
        Assert.True(Enumerable.Range(1, 40).Select(k => PersonLooks.Greyness(Look, 777, k, 50)).Distinct().Count() > 10);
    }

    [Fact]
    public void EveryRaceHasALookAndTheDataIsValid()
    {
        Assert.Equal(TestData.Defs.Races.Select(r => r.Id).Order(), Look.Races.Select(r => r.Id).Order());
        foreach (var race in Look.Races)
        {
            Assert.Equal("biped", race.Rig);
            foreach (var a in AppearanceTypes.All)
            {
                Assert.Contains(race.Parts, p => p.Slot == PersonSlot.Body && p.Appearances.Contains(a));
                Assert.Contains(race.Parts, p => p.Slot == PersonSlot.Legs && p.Appearances.Contains(a));
            }
        }
        foreach (var name in PeopleLook.RequiredAnimations) Assert.True(Look.AnimationIndex(name) >= 0);
    }

    [Fact]
    public void RacesDifferInBodyNotOnlyInColour()
    {
        BuildShape B(string race) => Look.Race(race).Build(Appearance.Masculine);
        var human = B("human"); var dwarf = B("dwarf"); var forest = B("forestfolk");
        Assert.True(dwarf.Height < human.Height && human.Height < forest.Height);
        Assert.True(dwarf.Head > human.Head && dwarf.Legs < human.Legs && dwarf.Hands > human.Hands && dwarf.Shoulders > human.Shoulders);
        Assert.True(forest.Legs > human.Legs && forest.Limbs < human.Limbs);
        Assert.Equal("pointed", Look.Race("forestfolk").Ears);
        Assert.NotEqual(Look.Race("dwarf").AnimationSet, Look.Race("human").AnimationSet);
        // Body types inside a race differ too.
        Assert.NotEqual(Look.Race("human").Build(Appearance.Masculine), Look.Race("human").Build(Appearance.Feminine));
    }

    [Fact]
    public void ForestFolkSkinIsMostlyNatural()
    {
        // The race's green marker colour is not the skin: at most one greenish tone among several.
        var skins = Look.Race("forestfolk").Palettes[TintKey.Skin];
        Assert.True(skins.Count >= 4);
        Assert.True(skins.Count(c => c.G > c.R) <= 1);
    }

    [Fact]
    public void BadDataIsRejectedWithReasons()
    {
        var root = JsonNode.Parse(File.ReadAllText(PeopleFile), documentOptions: JsonOptions)!.AsObject();
        root["races"]!["dwarf"]!["rig"] = "quadruped";
        root["races"]!["human"]!["parts"]!["tunic"]!["kind"] = "spacesuit";
        root["races"]!["human"]!["ears"] = "square";
        root["work"]!.AsArray().Add(new JsonObject { ["step"] = "build", ["anim"] = "moonwalk", ["tool"] = "lightsaber" });
        root["races"]!.AsObject().Remove("forestfolk");
        var ex = Assert.Throws<InvalidDataException>(() => PeopleLook.Parse(root.ToJsonString(), TestData.Defs));
        Assert.Contains("quadruped", ex.Message);
        Assert.Contains("spacesuit", ex.Message);
        Assert.Contains("square", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("moonwalk", ex.Message);
        Assert.Contains("lightsaber", ex.Message);
        Assert.Contains("'forestfolk' of races.json has no look", ex.Message);
    }

    [Fact]
    public void LooksAreStableAndVaried()
    {
        var a = PersonLooks.For(Look, "human", Appearance.Feminine, 777, 5);
        var b = PersonLooks.For(Look, "human", Appearance.Feminine, 777, 5);
        Assert.Equal(a.Parts, b.Parts);
        Assert.Equal(a.Tints, b.Tints);
        Assert.Equal(a.HeightScale, b.HeightScale);

        foreach (var race in Look.Races)
        foreach (var t in AppearanceTypes.All)
        {
            var people = Enumerable.Range(1, 40).Select(k => PersonLooks.For(Look, race.Id, t, 777, k)).ToList();
            Assert.All(people, p => Assert.All(p.Parts, part => Assert.True(part.Weight == 0 || part.Appearances.Contains(t))));
            Assert.All(people, p => Assert.Contains(p.Parts, part => part.Slot == PersonSlot.Body));
            // Visible variety: many different outfits and skin tones in a crowd of forty.
            Assert.True(people.Select(p => string.Join(",", p.Parts.Select(x => x.Id)) + p.Tint(TintKey.Cloth).ToHex()).Distinct().Count() >= 20);
            Assert.True(people.Select(p => p.Tint(TintKey.Skin).ToHex()).Distinct().Count() >= 4);
        }
        // Racial signs stay: most dwarf men have beards, only feminine dresses on human women's list.
        var dwarves = Enumerable.Range(1, 60).Select(k => PersonLooks.For(Look, "dwarf", Appearance.Masculine, 9, k)).ToList();
        Assert.True(dwarves.Count(d => d.Worn(PersonSlot.Beard) is not null) >= 50);
        Assert.DoesNotContain(Enumerable.Range(1, 60).Select(k => PersonLooks.For(Look, "human", Appearance.Masculine, 9, k)),
            p => p.Worn(PersonSlot.Body)?.Kind == "dress");
    }

    [Fact]
    public void SoldiersWearGearInTheirFactionsColour()
    {
        var red = Rgb.Parse("#b03030");
        var gear = Look.Soldier("infantry");
        var s = PersonLooks.For(Look, "dwarf", Appearance.Masculine, 777, PersonLooks.PartyMemberKey(3, 1), gear, red);
        Assert.Equal("helmet", s.Worn(PersonSlot.Headwear)!.Kind);
        Assert.Equal(TintKey.Faction, s.Worn(PersonSlot.Over)!.Tint);
        Assert.Equal(red, s.Tint(TintKey.Faction));
        Assert.NotNull(s.Weapon);
        Assert.Equal(TintKey.Faction, s.Shield!.Tint);
        // Party members do not share settlers' keys.
        Assert.NotEqual(1, PersonLooks.PartyMemberKey(0, 1));
    }

    [Fact]
    public void TheTaskPicksThePoseAndTool()
    {
        PersonAction Do(StepKind? step, SettlerActivity act, bool moving, string? building = null, string? resource = null, string? cargo = null) =>
            PersonAnimator.Choose(Look, new PersonState(step, act, moving, building, building is null ? null : TestData.Defs.Building(building).Category, resource, cargo));
        string Anim(PersonAction a) => Look.AnimationNames[a.Anim];

        var chop = Do(StepKind.Harvest, SettlerActivity.Harvesting, false, "woodcutter", "wood");
        Assert.Equal("chop", Anim(chop));
        Assert.Equal("axe", chop.Tool!.Kind);
        Assert.Equal("mine", Anim(Do(StepKind.Harvest, SettlerActivity.Harvesting, false, "quarry", "stone")));
        // Walking to the tree: no chopping on the way.
        Assert.Equal("walk", Anim(Do(StepKind.MoveTo, SettlerActivity.GoingToWork, true)));
        Assert.Equal("walk", Anim(Do(StepKind.Harvest, SettlerActivity.Harvesting, true, "woodcutter", "wood")));
        var carry = Do(StepKind.MoveTo, SettlerActivity.CarryingToStorage, true, cargo: "wood");
        Assert.Equal("carry", Anim(carry));
        Assert.Equal("log", carry.Cargo!.Kind);
        Assert.Equal("hammer", Anim(Do(StepKind.Build, SettlerActivity.Building, false, "house")));
        Assert.Equal("hammer", Anim(Do(StepKind.Produce, SettlerActivity.Producing, false, "smithy")));
        Assert.Equal("craft", Anim(Do(StepKind.Produce, SettlerActivity.Producing, false, "tailor")));
        Assert.Equal("read", Anim(Do(StepKind.Research, SettlerActivity.Researching, false, "school")));
        // Indoor work (stage R11a): workshops, school, healer, tavern; the woodshed works in the yard.
        foreach (var recipe in TestData.Defs.Recipes)
            Assert.Equal(recipe.Building != "woodshed", Do(StepKind.Produce, SettlerActivity.Producing, false, recipe.Building).Inside);
        Assert.True(Do(StepKind.Research, SettlerActivity.Researching, false, "school").Inside);
        Assert.True(Do(StepKind.Tend, SettlerActivity.Treating, false, "healer").Inside);
        Assert.True(Do(StepKind.Treat, SettlerActivity.BeingTreated, false, "healer").Inside);
        Assert.True(Do(StepKind.Visit, SettlerActivity.Visiting, false, "tavern").Inside);
        Assert.False(Do(StepKind.Visit, SettlerActivity.Visiting, false, "well").Inside);
        Assert.False(Do(StepKind.Build, SettlerActivity.Building, false, "bakery").Inside);
        Assert.False(Do(StepKind.Produce, SettlerActivity.Producing, true, "bakery").Inside);
        Assert.True(Do(StepKind.Wait, SettlerActivity.Resting, false).Inside);
        Assert.False(Do(StepKind.Wait, SettlerActivity.Idle, false).Inside);
        Assert.False(Do(StepKind.MoveTo, SettlerActivity.GoingHome, true).Inside);
        Assert.Equal("idle", Anim(Do(StepKind.Wait, SettlerActivity.Waiting, false)));
    }

    [Fact]
    public void PeopleGoInAndStayInBetweenJobs()
    {
        var bakery = new BuildingId(3);
        var door = Doorway.Outside;
        for (var i = 0; i < 10; i++) door = door.Next(bakery, false, 0.1);
        Assert.Equal(bakery, door.Building);
        Assert.Equal(0, door.Presence);

        // One frame without a job (the plan is made anew), even a long one at high speed: still inside.
        door = door.Next(null, false, 1).Next(bakery, false, 0.1);
        Assert.Equal((bakery, 0.0), (door.Building!.Value, door.Presence));
        // Paused: nothing changes however long it lasts.
        var paused = door.Next(null, false, 0);
        for (var i = 0; i < 100; i++) paused = paused.Next(null, false, 0);
        Assert.Equal(bakery, paused.Building);

        // Nothing to do for longer: out at the door.
        var idle = door;
        for (var i = 0; i < 30; i++) idle = idle.Next(null, false, 0.1);
        Assert.Equal(Doorway.Outside, idle);
        // Walking off: out at once, fading in.
        var leaving = door.Next(null, true, 0.1);
        Assert.Null(leaving.Building);
        Assert.InRange(leaving.Presence, 0.01, 0.5);
        // Someone who stands outdoors without a job never goes in.
        Assert.Equal(Doorway.Outside, Doorway.Outside.Next(null, false, 5));
    }

    [Fact]
    public void FramesFollowDistanceAndGameTime()
    {
        var walk = Look.Animation(Look.Race("human"), "walk");
        // Standing still with no game time passing: the frame does not change.
        Assert.Equal(PersonAnimator.Frame(walk, true, 3.0, 10, 0.2), PersonAnimator.Frame(walk, true, 3.0, 99, 0.2));
        // One stride is one cycle.
        Assert.Equal(PersonAnimator.Frame(walk, true, 1.0, 0, 0), PersonAnimator.Frame(walk, true, 1.0 + walk.Stride, 0, 0));
        Assert.NotEqual(PersonAnimator.Frame(walk, true, 0, 0, 0), PersonAnimator.Frame(walk, true, walk.Stride / 2, 0, 0));
        var chop = Look.Animation(Look.Race("human"), "chop");
        Assert.Equal(PersonAnimator.Frame(chop, false, 0, 5.0, 0.3), PersonAnimator.Frame(chop, false, 50, 5.0, 0.3));
        Assert.NotEqual(PersonAnimator.Frame(chop, false, 0, 5.0, 0), PersonAnimator.Frame(chop, false, 0, 5.0 + 1 / chop.Fps, 0));
    }

    [Fact]
    public void FacingFollowsTheIsoDirections()
    {
        Assert.Equal(Facing.SouthEast, PersonAnimator.FacingOf(new Vec2(1, 0.1), Facing.NorthWest));
        Assert.Equal(Facing.SouthWest, PersonAnimator.FacingOf(new Vec2(0, 1), Facing.NorthWest));
        Assert.Equal(Facing.NorthWest, PersonAnimator.FacingOf(new Vec2(-1, 0), Facing.SouthEast));
        Assert.Equal(Facing.NorthEast, PersonAnimator.FacingOf(new Vec2(0.1, -1), Facing.SouthEast));
        Assert.Equal(Facing.SouthWest, PersonAnimator.FacingOf(new Vec2(0, 0), Facing.SouthWest));
    }

    [Fact]
    public void CrowdsSpreadIntoFreePlaces()
    {
        var spot = new Vec2(10, 10);
        var people = Enumerable.Range(0, 7).Select(i => new CrowdLayout.Person(i, spot, 0.3, true))
            .Append(new CrowdLayout.Person(99, spot, 0.3, false)).ToList();
        bool Passable(Vec2 p) => p.X <= 10.3; // a wall east of the spot
        var offsets = new CrowdLayout().Spread(people, Passable);
        var places = people.Select((p, i) => p.Position + offsets[i]).ToList();
        Assert.Equal(Vec2.Zero, offsets[0]);                 // the lowest key keeps the spot
        Assert.Equal(Vec2.Zero, offsets[7]);                 // a walker is not moved
        Assert.All(offsets, o => Assert.True(o.Length <= 1.5 + 1e-9));
        Assert.All(places.Take(7), p => Assert.True(Passable(p)));
        for (var i = 0; i < 7; i++)
            for (var j = i + 1; j < 7; j++)
                Assert.True(places[i].DistanceTo(places[j]) > 0.4, $"{i} and {j} overlap");
        Assert.Equal(offsets, new CrowdLayout().Spread(people, Passable));
        // Wider people stand further apart.
        var wide = new CrowdLayout().Spread([new(1, spot, 0.5, true), new(2, spot, 0.5, true)], _ => true);
        Assert.True(wide[1].Length >= 0.99);
        // A whole village idle round the store, each on a slightly different spot: nobody stands
        // inside anybody else, not only people on the very same spot.
        var village = Enumerable.Range(0, 120)
            .Select(i => new CrowdLayout.Person(i, spot + new Vec2(i % 7 * 0.13, i % 5 * 0.17), 0.25, true)).ToList();
        var spread = new CrowdLayout().Spread(village, _ => true);
        var at = village.Select((p, i) => p.Position + spread[i]).ToList();
        for (var i = 0; i < at.Count; i++)
            for (var j = i + 1; j < at.Count; j++)
                Assert.True(at[i].DistanceTo(at[j]) >= 0.45 - 1e-9, $"{i} and {j} overlap");
        Assert.All(spread, o => Assert.True(o.Length <= 4 + 1e-9));
    }

    /// <summary>Places (spot + offset) by key.</summary>
    private static Dictionary<long, Vec2> PlacesOf(IReadOnlyList<CrowdLayout.Person> people, Vec2[] offsets) =>
        people.Select((p, i) => (p.Key, At: p.Position + offsets[i])).ToDictionary(x => x.Key, x => x.At);

    private static List<CrowdLayout.Person> Queue(int count, Vec2 spot, int firstKey = 0) =>
        Enumerable.Range(firstKey, count).Select(i => new CrowdLayout.Person(i, spot, 0.3, true)).ToList();

    [Fact]
    public void ACrowdDoesNotDependOnArrivalOrderOrHistory()
    {
        var spot = new Vec2(10, 10);
        var people = Queue(14, spot).Concat(Queue(9, spot + new Vec2(1.2, -0.4), 100)).ToList();
        var reference = PlacesOf(people, new CrowdLayout().Spread(people, _ => true));

        // Another order of the list (the order events or a dictionary would give).
        var rng = new Settlement.Core.Randomness.DeterministicRng(5);
        for (var round = 0; round < 5; round++)
        {
            var shuffled = people.OrderBy(_ => rng.NextDouble()).ToList();
            Assert.Equal(reference, PlacesOf(shuffled, new CrowdLayout().Spread(shuffled, _ => true)));
        }
        // People arriving one by one into a long-lived layout end where a fresh layout puts them.
        var layout = new CrowdLayout();
        for (var n = 1; n <= people.Count; n++)
        {
            var arrived = people.OrderByDescending(p => p.Key).Take(n).ToList();
            layout.Spread(arrived, _ => true);
        }
        Assert.Equal(reference, PlacesOf(people, layout.Spread(people, _ => true)));
        // Reused places (same people, same ground) are the ones a fresh layout gives; new ground
        // (another version) is laid out again.
        Assert.Equal(reference, PlacesOf(people, layout.Spread(people, _ => true)));
        bool Wall(Vec2 p) => p.X <= 10.3;
        Assert.Equal(PlacesOf(people, new CrowdLayout().Spread(people, Wall, 1)), PlacesOf(people, layout.Spread(people, Wall, 1)));
        Assert.All(PlacesOf(people, layout.Spread(people, Wall, 1)).Values.Where(p => p.DistanceTo(spot) > 1e-9 && p.DistanceTo(spot + new Vec2(1.2, -0.4)) > 1e-9),
            p => Assert.True(Wall(p)));
    }

    [Fact]
    public void OnePersonComingOrGoingMovesOnlyAFewOthers()
    {
        var spot = new Vec2(10, 10);
        var people = Queue(24, spot);
        var before = PlacesOf(people, new CrowdLayout().Spread(people, _ => true));
        var moves = new List<int>();
        foreach (var gone in people)
        {
            var left = people.Where(p => p.Key != gone.Key).ToList();
            var after = PlacesOf(left, new CrowdLayout().Spread(left, _ => true));
            moves.Add(left.Count(p => after[p.Key] != before[p.Key]));
        }
        // A newcomer, with a key lower than everybody's (it is placed first).
        var joined = people.Append(new CrowdLayout.Person(-1, spot, 0.3, true)).ToList();
        var withNew = PlacesOf(joined, new CrowdLayout().Spread(joined, _ => true));
        moves.Add(people.Count(p => withNew[p.Key] != before[p.Key]));

        // Someone who walks off with the highest key frees a place and nobody else moves.
        Assert.Equal(0, moves[^2]);
        // Without memory somebody must take a freed place, and whoever's place that was, and so on:
        // the chain stays short (a quarter of the crowd at worst, about two people on average).
        Assert.True(moves.Max() <= 6, $"moves: {string.Join(",", moves)}");
        Assert.True(moves.Average() <= 2.5, $"moves: {string.Join(",", moves)}");
    }

    [Fact]
    public void AVillageCrowdIsTheSameAfterSaveAndLoad()
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(TestData.Defs, 777, creative: true);
        sim.Enqueue(new Settlement.Simulation.Commands.ChangePopulationCommand(30, null));
        for (var t = 0; t < 600; t++) sim.StepOnce();
        var loaded = Settlement.Simulation.Persistence.SaveFile.Load(TestData.Defs, Settlement.Simulation.Persistence.SaveFile.Write(sim));

        Dictionary<long, Vec2> Layout(Settlement.Simulation.Engine.GameSimulation s)
        {
            var people = s.World.Settlers.Where(x => !x.Sheltered)
                .Select(x => new CrowdLayout.Person(x.Id.Value, x.Position, 0.3, x.Position.DistanceTo(x.PreviousPosition) <= 1e-6)).ToList();
            return PlacesOf(people, new CrowdLayout().Spread(people, s.World.Nav.IsWalkable));
        }
        Assert.Equal(Layout(sim), Layout(loaded));
        for (var t = 0; t < 120; t++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(Layout(sim), Layout(loaded));
    }

    [Fact]
    public void AtlasHasEveryPoseOfEveryRace()
    {
        var (_, look, atlas) = WithTestRace.Value;
        foreach (var race in look.Races)
        foreach (var t in AppearanceTypes.All)
        {
            var b = PeopleAtlas.BuildIndex(race, t);
            for (var a = 0; a < look.AnimationNames.Count; a++)
            {
                var anim = look.Animation(race, look.AnimationNames[a]);
                for (var f = 0; f < anim.FrameCount; f++)
                    foreach (var facing in Enum.GetValues<Facing>())
                        Assert.False(atlas.Body(b, a, f, facing).IsEmpty, $"{race.Id} {t} {anim.Name}#{f} {facing}");
            }
            foreach (var p in race.Parts.Where(p => p.Weight > 0 && p.Appearances.Contains(t) && p.Kind != "bald"))
                Assert.False(atlas.Part(b, p, 0, 0, Facing.SouthEast).IsEmpty && atlas.Part(b, p, 0, 0, Facing.NorthWest).IsEmpty, $"{p.Id} {t}");
        }
        Assert.True(atlas.Width * atlas.Height <= 2048 * 8192);
    }

    [Fact]
    public void ANewRaceNeedsOnlyData()
    {
        var (defs, look, atlas) = WithTestRace.Value;
        var moor = look.Race("moorfolk");
        Assert.Equal("large", moor.Ears);
        Assert.Equal(0.8, look.Animation(moor, "walk").Stride);
        Assert.Equal(look.Animation(look.Race("human"), "chop").Frames.SelectMany(f => f), look.Animation(moor, "chop").Frames.SelectMany(f => f)); // shared
        // Painted at its own size: shorter than forest folk, from the same wardrobe.
        int Tall(string race) => atlas.Body(PeopleAtlas.BuildIndex(look.Race(race), Appearance.Masculine), look.AnimationIndex("idle"), 0, Facing.SouthEast).Height;
        Assert.True(Tall("moorfolk") < Tall("forestfolk"));
        var person = PersonLooks.For(look, "moorfolk", Appearance.Feminine, 1, 1);
        Span<PersonLayer> layers = stackalloc PersonLayer[PersonDrawList.MaxLayers];
        var n = PersonDrawList.Build(atlas, look, person, PersonAnimator.Choose(look,
            new PersonState(StepKind.Harvest, SettlerActivity.Harvesting, false, "woodcutter", "production", "wood", null)), 1, Facing.NorthEast, layers);
        Assert.True(n >= 4);
        Assert.Contains("moorfolk", defs.Races.Select(r => r.Id));
    }

    [Fact]
    public void LayersOfAPersonComeInDrawingOrder()
    {
        var (_, look, atlas) = WithTestRace.Value;
        var gear = look.Soldier("infantry");
        var soldier = PersonLooks.For(look, "human", Appearance.Masculine, 3, 3, gear, Rgb.Parse("#3050b0"));
        Span<PersonLayer> layers = stackalloc PersonLayer[PersonDrawList.MaxLayers];
        var walk = PersonAnimator.Choose(look, new PersonState(StepKind.MoveTo, SettlerActivity.Marching, true, null, null, null, null));
        var n = PersonDrawList.Build(atlas, look, soldier, walk, 0, Facing.SouthEast, layers);
        // Body first in skin colour, the faction-coloured shield among the last.
        Assert.Equal(soldier.Tint(TintKey.Skin), layers[0].Tint);
        Assert.Contains(layers[..n].ToArray(), l => l.Tint == Rgb.Parse("#3050b0"));
        var far = PersonDrawList.Build(atlas, look, soldier, walk, 0, Facing.SouthEast, layers, simplified: true);
        Assert.True(far < n && far >= 2);
    }
}
