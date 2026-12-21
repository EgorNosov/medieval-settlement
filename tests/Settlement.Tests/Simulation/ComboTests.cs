using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Building combinations (redesign stage R5): rules, bonuses, caps, updates, save/load.</summary>
public class ComboTests
{
    // Woodcutter 6 x 6 at (50, 50) spans x 47..53; a woodshed (5 x 4) at x = 58 spans 55.5..60.5: gap 2.5 m.
    private static readonly Vec2 Cutter = new(50, 50);
    private static readonly Vec2 NearShed = new(58, 50);
    private static readonly Vec2 FarShed = new(70, 50);

    private static GameSimulation Sim(DefDatabase? defs = null) => new(TestData.FlatWorld(defs ?? TestData.Defs));

    private static Building Add(GameSimulation sim, string def, Vec2 at, bool complete = true) =>
        sim.World.AddBuilding(def, at, 0, complete);

    /// <summary>Delivers everything and does all the work on a site, then finishes it.</summary>
    private static void Finish(GameSimulation sim, BuildingId id)
    {
        var site = sim.World.GetState(id)!.Site!;
        site.Restore(site.Required, new Dictionary<string, int>(), site.WorkRequired);
        Assert.True(sim.World.CompleteConstruction(id));
    }

    private static void Step(GameSimulation sim, int ticks = 1)
    {
        for (var i = 0; i < ticks; i++) sim.StepOnce();
    }

    private static void Run(GameSimulation sim, IGameCommand command)
    {
        sim.Enqueue(command);
        sim.StepOnce();
    }

    [Fact]
    public void GapBetweenFootprints()
    {
        var a = new OrientedRect(new Vec2(0, 0), 6, 6, 0);
        Assert.Equal(2.5, a.GapTo(new OrientedRect(new Vec2(8, 0), 5, 4, 0)), 6);
        Assert.Equal(0, a.GapTo(new OrientedRect(new Vec2(4, 0), 5, 4, 0)));
        Assert.Equal(Math.Sqrt(2), a.GapTo(new OrientedRect(new Vec2(5, 5), 2, 2, 0)), 6);
        // A rotated neighbour: a 2 x 2 square turned 45° with its corner pointing at the edge.
        Assert.Equal(1, a.GapTo(new OrientedRect(new Vec2(4 + Math.Sqrt(2), 0), 2, 2, Math.PI / 4)), 6);
    }

    [Fact]
    public void PairWithinReachIsActiveAndGivesItsBonuses()
    {
        var sim = Sim();
        var cutter = Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        Step(sim);

        var combo = Assert.Single(sim.World.Combos.Active);
        Assert.Equal("timber_yard", combo.Combo);
        Assert.Equal((cutter.Id, shed.Id), (combo.A, combo.B));
        Assert.Equal(2.5, combo.Gap, 6);

        var rule = TestData.Defs.Combo("timber_yard");
        var shedSpeed = rule.Bonuses.Single(b => b.Kind == ComboBonusKind.WorkSpeed).Amount;
        var cutterCarry = (int)rule.Bonuses.Single(b => b.Kind == ComboBonusKind.Carry).Amount;
        Assert.Equal(1 + shedSpeed, sim.World.WorkSpeedOf(shed.Id), 9);
        Assert.Equal(1, sim.World.WorkSpeedOf(cutter.Id), 9);
        Assert.Equal(TestData.Defs.Population.CarryCapacity + cutterCarry, sim.World.CarryCapacityOf(cutter.Id));
        Assert.Equal(TestData.Defs.Population.CarryCapacity, sim.World.CarryCapacityOf(shed.Id));
    }

    [Fact]
    public void PairOutOfReachIsNotActive()
    {
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", FarShed);
        Step(sim);
        Assert.Empty(sim.World.Combos.Active);
        Assert.True(sim.World.Combos.BonusOf(shed.Id).IsNone);
        Assert.Equal(1, sim.World.WorkSpeedOf(shed.Id));
    }

    [Fact]
    public void ConstructionSiteDoesNotCount()
    {
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed, complete: false);
        Step(sim);
        Assert.Empty(sim.World.Combos.Active);
        Finish(sim, shed.Id);
        Step(sim);
        Assert.Single(sim.World.Combos.Active);
    }

    [Fact]
    public void DemolitionEndsTheCombinationAndRaisesEvents()
    {
        var sim = Sim();
        var started = new List<ComboActivated>();
        var stopped = new List<ComboDeactivated>();
        sim.Events.Subscribe<ComboActivated>(started.Add);
        sim.Events.Subscribe<ComboDeactivated>(stopped.Add);
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        Step(sim, 3);
        Assert.Single(started);
        Assert.Empty(stopped);

        Run(sim, new DemolishBuildingCommand(shed.Id));
        Step(sim);
        Assert.Empty(sim.World.Combos.Active);
        Assert.Equal("timber_yard", Assert.Single(stopped).Combo.Combo);
        Assert.True(sim.World.Combos.BonusOf(shed.Id).IsNone);
    }

    [Fact]
    public void MovingASiteAwayAndBackUpdatesTheCombination()
    {
        // Only construction sites can be moved; the site finishes after each move to count.
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed, complete: false);
        Run(sim, new MoveBuildingCommand(shed.Id, FarShed, 0));
        Finish(sim, shed.Id);
        Step(sim);
        Assert.Empty(sim.World.Combos.Active);

        // A finished building is placed anew closer: same rule, same result as never moved.
        var near = Add(sim, "woodshed", NearShed);
        Step(sim);
        Assert.Equal(near.Id, Assert.Single(sim.World.Combos.Active).B);
    }

    [Fact]
    public void MoveOfASiteIntoReachActivatesOnceFinished()
    {
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", FarShed, complete: false);
        Run(sim, new MoveBuildingCommand(shed.Id, NearShed, 0));
        Finish(sim, shed.Id);
        Step(sim);
        Assert.Equal(shed.Id, Assert.Single(sim.World.Combos.Active).B);
    }

    [Fact]
    public void DamageBelowTheThresholdPausesTheCombinationAndRepairRestoresIt()
    {
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        Step(sim);
        var state = sim.World.GetState(shed.Id)!;
        var maxHp = TestData.Defs.Building("woodshed").Hp;
        var share = TestData.Defs.Condition.DamagedBelow;

        state.Hp = maxHp * share - 1;
        ComboRules.Refresh(sim.World);
        Assert.Empty(sim.World.Combos.Active);
        // Damaged (stage R9): no combination bonus, and the damaged penalty instead.
        Assert.Equal(1 - TestData.Defs.Condition.DamagedWorkPenalty, sim.World.WorkSpeedOf(shed.Id), 9);

        state.Hp = maxHp * share;
        ComboRules.Refresh(sim.World);
        Assert.Single(sim.World.Combos.Active);
    }

    [Fact]
    public void BurningBuildingIsOutOfTheCombination()
    {
        var sim = Sim();
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        ComboRules.Refresh(sim.World);
        var state = sim.World.GetState(shed.Id)!;
        state.Fire = 0.3;
        ComboRules.Refresh(sim.World);
        Assert.Empty(sim.World.Combos.Active);
        state.Fire = 0;
        ComboRules.Refresh(sim.World);
        Assert.Single(sim.World.Combos.Active);
    }

    [Fact]
    public void DuplicatesDoNotStackTheBonus()
    {
        // Two woodsheds next to one woodcutter: maxPerA = 1, so only the nearer pairs up and the
        // woodcutter's carry bonus is counted once.
        var sim = Sim();
        var cutter = Add(sim, "woodcutter", Cutter);
        var near = Add(sim, "woodshed", NearShed);
        var other = Add(sim, "woodshed", new Vec2(50, 56.5)); // gap 1.5 m below
        ComboRules.Refresh(sim.World);
        var combo = Assert.Single(sim.World.Combos.Active);
        Assert.Equal(other.Id, combo.B); // the nearer one
        Assert.True(sim.World.Combos.BonusOf(near.Id).IsNone);
        Assert.Equal(1, sim.World.Combos.BonusOf(cutter.Id).Carry);
    }

    [Fact]
    public void BuildingGetsARuleBonusOnceEvenWithManyPartners()
    {
        // A well may serve up to 4 houses, but one house next to two wells gets the bonus once.
        var sim = Sim();
        var house = Add(sim, "house", new Vec2(50, 50));
        Add(sim, "well", new Vec2(56, 50));
        Add(sim, "well", new Vec2(44, 50));
        ComboRules.Refresh(sim.World);
        var rule = TestData.Defs.Combo("well_street");
        Assert.Single(sim.World.Combos.Of(house.Id), c => c.Combo == rule.Id);
        var mood = rule.Bonuses.Single().Amount;
        Assert.Equal(mood, sim.World.Combos.BonusOf(house.Id).Mood, 9);
    }

    [Fact]
    public void OneWellServesAtMostMaxPerBHouses()
    {
        var sim = Sim();
        var rule = TestData.Defs.Combo("well_street");
        Add(sim, "well", new Vec2(50, 50));
        // Houses all around the well, each within reach.
        var houses = new List<Building>();
        foreach (var p in new[] { new Vec2(42, 50), new Vec2(58, 50), new Vec2(50, 42), new Vec2(50, 58), new Vec2(42, 58), new Vec2(58, 42) })
            houses.Add(Add(sim, "house", p));
        ComboRules.Refresh(sim.World);
        Assert.Equal(rule.MaxPerB, sim.World.Combos.Active.Count(c => c.Combo == rule.Id));
        Assert.Equal(rule.MaxPerB, houses.Count(h => !sim.World.Combos.BonusOf(h.Id).IsNone));
    }

    [Fact]
    public void SumOfBonusesIsCapped()
    {
        // A cap lower than one rule's bonus: the building gets the cap.
        var defs = TestData.With(s => s with { Combos = s.Combos with { MaxWorkSpeed = 0.04 } });
        var sim = Sim(defs);
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        ComboRules.Refresh(sim.World);
        Assert.Equal(0.04, sim.World.Combos.BonusOf(shed.Id).WorkSpeed, 9);
        Assert.Equal(1.04, sim.World.WorkSpeedOf(shed.Id), 9);
    }

    [Fact]
    public void ShippedCapsKeepEveryBuildingWithinLimits()
    {
        // Whatever stands around, no building can exceed the caps in combos.json.
        var settings = TestData.Defs.CombosSettings;
        var sim = Sim();
        Add(sim, "smithy", new Vec2(50, 50));
        Add(sim, "smelter", new Vec2(58, 50));
        Add(sim, "weaponsmith", new Vec2(42, 50));
        ComboRules.Refresh(sim.World);
        Assert.Equal(2, sim.World.Combos.Active.Count);
        foreach (var b in sim.World.Buildings)
        {
            var bonus = sim.World.Combos.BonusOf(b.Id);
            Assert.InRange(bonus.WorkSpeed, 0, settings.MaxWorkSpeed);
            Assert.InRange(bonus.Carry, 0, settings.MaxCarry);
            Assert.InRange(bonus.Mood, 0, settings.MaxMood);
        }
    }

    [Fact]
    public void DisabledCombosGiveNothing()
    {
        var defs = TestData.With(s => s with { Combos = s.Combos with { Enabled = false } });
        var sim = Sim(defs);
        Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        Step(sim);
        Assert.Empty(sim.World.Combos.Active);
        Assert.Equal(1, sim.World.WorkSpeedOf(shed.Id));
    }

    [Fact]
    public void ResultDoesNotDependOnPlacementOrder()
    {
        static List<(string, Vec2, Vec2, double)> Build(bool reversed)
        {
            var sim = Sim();
            var plan = new List<(string, Vec2)>
            {
                ("woodcutter", Cutter), ("woodshed", NearShed), ("woodshed", new Vec2(50, 56.5)),
                ("house", new Vec2(70, 70)), ("well", new Vec2(76, 70)), ("house", new Vec2(82, 70)),
            };
            if (reversed) plan.Reverse();
            foreach (var (def, p) in plan) Add(sim, def, p);
            ComboRules.Refresh(sim.World);
            return sim.World.Combos.Active
                .Select(c => (c.Combo, sim.World.GetBuilding(c.A)!.Position, sim.World.GetBuilding(c.B)!.Position, c.Gap))
                .OrderBy(x => x.Combo).ThenBy(x => x.Item2.X).ThenBy(x => x.Item2.Y).ThenBy(x => x.Item3.X).ThenBy(x => x.Item3.Y)
                .ToList();
        }
        Assert.Equal(Build(false), Build(true));
    }

    [Fact]
    public void ResidentsOfAHouseByAWellAreHappier()
    {
        double MoodWith(bool well)
        {
            var sim = Sim();
            var house = Add(sim, "house", new Vec2(50, 50));
            if (well) Add(sim, "well", new Vec2(56, 50));
            var s = sim.World.AddSettler("human", new Vec2(50, 56));
            s.Home = house.Id;
            s.Needs[TestData.Defs.NeedIndex("food")] = 0.2; // an unhappy settler, so the bonus is not lost at mood 1
            Step(sim, 6);
            return s.Mood;
        }
        var bonus = TestData.Defs.Combo("well_street").Bonuses.Single().Amount;
        var without = MoodWith(false);
        var with = MoodWith(true);
        Assert.Equal(Math.Min(1, without + bonus), with, 6);
    }

    [Fact]
    public void LoadedGameHasTheSameCombinationsAndContinuesIdentically()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var start = sim.World.Map.StartPosition;
        var cutter = Place(sim, "woodcutter", start + new Vec2(20, 0));
        var shed = Place(sim, "woodshed", sim.World.GetBuilding(cutter)!.Position + new Vec2(0, 7.5));
        Finish(sim, cutter);
        Finish(sim, shed);
        for (var i = 0; i < 40; i++) sim.StepOnce();
        Assert.Contains(sim.World.Combos.Active, c => c.Combo == "timber_yard");

        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.Equal(sim.World.Combos.Active, loaded.World.Combos.Active);
        Assert.Equal(sim.World.Combos.BonusOf(shed), loaded.World.Combos.BonusOf(shed));

        for (var i = 0; i < 200; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(SaveFile.ToJson(Snapshot.Capture(sim)), SaveFile.ToJson(Snapshot.Capture(loaded)));
        Assert.Equal(sim.World.Combos.Active, loaded.World.Combos.Active);
    }

    private static BuildingId Place(GameSimulation sim, string def, Vec2 near)
    {
        for (var r = 0; r < 40; r++)
        for (var a = 0; a < 16; a++)
        {
            var p = near + new Vec2(Math.Cos(a * Math.PI / 8), Math.Sin(a * Math.PI / 8)) * (r * 0.5);
            if (sim.World.CheckBuildingPlacement(def, p, 0) != PlacementError.None) continue;
            return sim.World.AddBuilding(def, p, 0).Id;
        }
        throw new InvalidOperationException("no room for " + def);
    }

    [Fact]
    public void PreviewListsPartnersAPlannedBuildingWouldPairWith()
    {
        var sim = Sim();
        var cutter = Add(sim, "woodcutter", Cutter);
        ComboRules.Refresh(sim.World);
        var near = ComboRules.Preview(sim.World, "woodshed", NearShed, 0);
        var (rule, partner, gap) = Assert.Single(near);
        Assert.Equal("timber_yard", rule.Id);
        Assert.Equal(cutter.Id, partner);
        Assert.Equal(2.5, gap, 6);
        Assert.Empty(ComboRules.Preview(sim.World, "woodshed", FarShed, 0));

        // A woodcutter already paired is not offered again (maxPerA = 1) unless the new shed is nearer.
        Add(sim, "woodshed", NearShed);
        ComboRules.Refresh(sim.World);
        Assert.Empty(ComboRules.Preview(sim.World, "woodshed", new Vec2(50, 59), 0));
        Assert.Single(ComboRules.Preview(sim.World, "woodshed", new Vec2(50, 55.5), 0));
    }

    [Fact]
    public void DescriptionsNameTheBuildingsAndBonuses()
    {
        var rule = TestData.Defs.Combo("timber_yard");
        var condition = ComboRules.DescribeCondition(TestData.Defs, rule);
        Assert.Contains("Хатина лісоруба", condition);
        Assert.Contains("Дровітня", condition);
        Assert.Contains("6 м", condition);
        var bonuses = ComboRules.DescribeBonuses(TestData.Defs, rule).ToList();
        Assert.Contains(bonuses, b => b.StartsWith("Дровітня") && b.Contains("10 %"));
        Assert.Contains(bonuses, b => b.StartsWith("Хатина лісоруба") && b.Contains("+1 од."));
    }

    [Theory]
    [InlineData("unknown building")]
    [InlineData("bad within")]
    [InlineData("no bonus")]
    [InlineData("mood on a workshop")]
    [InlineData("duplicate id")]
    [InlineData("fractional carry")]
    public void InvalidCombosAreRejected(string problem)
    {
        var good = TestData.Defs.Combo("timber_yard");
        var bad = problem switch
        {
            "unknown building" => good with { B = "no_such_building" },
            "bad within" => good with { Within = -1 },
            "no bonus" => good with { Bonuses = [] },
            "mood on a workshop" => good with { Bonuses = [new ComboBonusDef { Kind = ComboBonusKind.Mood, Target = ComboTarget.A, Amount = 0.02 }] },
            "duplicate id" => good,
            "fractional carry" => good with { Bonuses = [new ComboBonusDef { Kind = ComboBonusKind.Carry, Target = ComboTarget.A, Amount = 0.5 }] },
            _ => throw new ArgumentException(problem),
        };
        Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Combos = s.Combos with
            {
                Combos = problem == "duplicate id" ? [.. s.Combos.Combos, bad] : [.. s.Combos.Combos.Where(c => c.Id != good.Id), bad],
            },
        }));
    }

    [Fact]
    public void ShippedCombosAreValidAndModest()
    {
        var defs = TestData.Defs;
        Assert.True(defs.Combos.Count >= 10);
        Assert.InRange(defs.CombosSettings.MaxWorkSpeed, 0.01, 0.3);
        Assert.InRange(defs.CombosSettings.MaxCarry, 1, 3);
        Assert.InRange(defs.CombosSettings.MaxMood, 0.01, 0.1);
        foreach (var c in defs.Combos)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.False(string.IsNullOrWhiteSpace(c.Description));
        }
    }

    [Fact]
    public void PausedCombinationsExplainWhy()
    {
        var sim = Sim();
        var cutter = Add(sim, "woodcutter", Cutter);
        var shed = Add(sim, "woodshed", NearShed);
        ComboRules.Refresh(sim.World);
        Assert.Empty(ComboRules.Paused(sim.World, cutter.Id));

        sim.World.GetState(shed.Id)!.Fire = 0.5;
        ComboRules.Refresh(sim.World);
        var (rule, partner, reason) = Assert.Single(ComboRules.Paused(sim.World, cutter.Id));
        Assert.Equal(("timber_yard", shed.Id), (rule.Id, partner));
        Assert.Contains("горить", reason);

        sim.World.GetState(shed.Id)!.Fire = 0;
        sim.World.GetState(shed.Id)!.Hp = 10;
        ComboRules.Refresh(sim.World);
        Assert.Contains("пошкоджена", Assert.Single(ComboRules.Paused(sim.World, cutter.Id)).Reason);
        Assert.Contains("ця будівля", Assert.Single(ComboRules.Paused(sim.World, shed.Id)).Reason);

        // Healthy again, plus a second shed further away: the cutter has its pair, so for the
        // cutter nothing is missing, while the far shed learns that its partner is taken.
        sim.World.GetState(shed.Id)!.Hp = TestData.Defs.Building("woodshed").Hp;
        var second = Add(sim, "woodshed", new Vec2(50, 58));
        ComboRules.Refresh(sim.World);
        Assert.Empty(ComboRules.Paused(sim.World, cutter.Id));
        Assert.Contains("вже має", Assert.Single(ComboRules.Paused(sim.World, second.Id)).Reason);
    }
}
