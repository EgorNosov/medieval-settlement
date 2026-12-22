using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Condition of buildings (redesign stage R9b): wear, decay, soot, the one condition rule and its effects.</summary>
public class BuildingConditionTests
{
    private static DefDatabase D => TestData.Defs;
    private static ConditionSettings C => D.Condition;
    private static double TicksPerDay(GameSimulation sim) => D.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond;

    /// <summary>A flat world with no random events (fire and raids would disturb the measures).</summary>
    private static GameSimulation Sim(DefDatabase? defs = null)
    {
        defs ??= new DefDatabase(TestData.NoStorms.Set with { Threats = TestData.Defs.Threats with { Enabled = false } });
        return new GameSimulation(TestData.FlatWorld(defs));
    }

    private static Building House(GameSimulation sim, Vec2? at = null) => sim.World.AddBuilding("house", at ?? new Vec2(50, 50), 0, complete: true);

    private static void Days(GameSimulation sim, double days)
    {
        var ticks = (int)Math.Round(days * TicksPerDay(sim));
        for (var i = 0; i < ticks; i++) sim.StepOnce();
    }

    [Theory]
    [InlineData(0.0, 1.0, false, BuildingCondition.Intact)]
    [InlineData(0.49, 1.0, false, BuildingCondition.Intact)]
    [InlineData(0.5, 1.0, false, BuildingCondition.Worn)]
    [InlineData(1.0, 0.6, false, BuildingCondition.Worn)]
    [InlineData(0.0, 0.59, false, BuildingCondition.Damaged)]
    [InlineData(0.9, 0.3, false, BuildingCondition.Damaged)]
    [InlineData(0.0, 1.0, true, BuildingCondition.Damaged)]
    public void ConditionFollowsWearHitPointsAndFire(double wear, double hpShare, bool burning, BuildingCondition expected)
    {
        var def = D.Building("house");
        var state = new BuildingState { Wear = wear, Hp = def.Hp * hpShare, Fire = burning ? 0.3 : 0 };
        var settings = new ConditionSettings { WornAt = 0.5, DamagedBelow = 0.6 };
        Assert.Equal(expected, BuildingConditionRules.Of(def, state, settings));
    }

    [Fact]
    public void ThresholdsComeFromTheData()
    {
        var def = D.Building("house");
        var state = new BuildingState { Wear = 0.3, Hp = def.Hp * 0.7 };
        Assert.Equal(BuildingCondition.Intact, BuildingConditionRules.Of(def, state, new ConditionSettings { WornAt = 0.5, DamagedBelow = 0.6 }));
        Assert.Equal(BuildingCondition.Worn, BuildingConditionRules.Of(def, state, new ConditionSettings { WornAt = 0.25, DamagedBelow = 0.6 }));
        Assert.Equal(BuildingCondition.Damaged, BuildingConditionRules.Of(def, state, new ConditionSettings { WornAt = 0.25, DamagedBelow = 0.8 }));
    }

    [Fact]
    public void WearGrowsDayByDayAtTheSeasonsRate()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        Days(sim, 4);
        var expected = 4 * sim.World.Season.Wear * BuildingConditionRules.WearRate(sim.World.Seed, house.Id, C) / D.WearDaysOf(D.Building("house"));
        Assert.Equal(expected, state.Wear, 3);
        Assert.Equal(BuildingCondition.Intact, sim.World.ConditionOf(house.Id));
    }

    [Fact]
    public void WearDependsOnTheBuildingTypeAndFieldsNeverWear()
    {
        var sim = Sim();
        var house = House(sim);
        var wall = sim.World.AddBuilding("stone_wall", new Vec2(70, 70), 0, complete: true);
        var field = sim.World.AddBuilding("field", new Vec2(30, 80), 0, complete: true);
        Days(sim, 3);
        var w = sim.World;
        Assert.True(w.GetState(house.Id)!.Wear > 0);
        double Rate(BuildingId id) => BuildingConditionRules.WearRate(w.Seed, id, C);
        Assert.Equal(w.GetState(house.Id)!.Wear / Rate(house.Id) * D.WearDaysOf(D.Building("house")) / D.WearDaysOf(D.Building("stone_wall")) * Rate(wall.Id),
            w.GetState(wall.Id)!.Wear, 6);
        Assert.True(w.GetState(wall.Id)!.Wear < w.GetState(house.Id)!.Wear);
        Assert.Equal(0, w.GetState(field.Id)!.Wear);
    }

    [Fact]
    public void EachBuildingWearsAtItsOwnFixedRateWithinTheSpread()
    {
        var rates = Enumerable.Range(1, 400).Select(i => BuildingConditionRules.WearRate(777, new BuildingId(i), C)).ToList();
        Assert.All(rates, r => Assert.InRange(r, 1 - C.WearSpread, 1 + C.WearSpread));
        Assert.True(rates.Max() - rates.Min() > C.WearSpread, "rates spread over the range");
        Assert.InRange(rates.Average(), 0.98, 1.02);
        Assert.Equal(rates[5], BuildingConditionRules.WearRate(777, new BuildingId(6), C));
        Assert.NotEqual(BuildingConditionRules.WearRate(777, new BuildingId(6), C), BuildingConditionRules.WearRate(778, new BuildingId(6), C));
        Assert.Equal(1, BuildingConditionRules.WearRate(777, new BuildingId(6), C with { WearSpread = 0 }));
    }

    [Fact]
    public void FinishingAnUpgradeRenewsTheBuilding()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        state.Wear = 0.8;
        sim.World.StartUpgrade(house.Id);
        Assert.Equal(0.8, state.Wear, 2);
        Assert.True(sim.World.FinishUpgradeNow(house.Id));
        Assert.Equal(2, state.Level);
        Assert.Equal(0, state.Wear);
        Assert.Equal(BuildingCondition.Intact, sim.World.ConditionOf(house.Id));
    }

    [Fact]
    public void ASiteDoesNotWear()
    {
        var sim = Sim();
        var site = sim.World.AddBuilding("house", new Vec2(50, 50), 0, complete: false);
        Days(sim, 2);
        Assert.Equal(0, sim.World.GetState(site.Id)!.Wear);
    }

    [Fact]
    public void WearStandsStillOnPauseAndRunsFasterOnSpeedUp()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        sim.Clock.Pause();
        sim.Update(600);
        Assert.Equal(0, state.Wear);
        sim.Clock.Resume();
        sim.Update(1); // one real second at x1
        var slow = state.Wear;
        var fast = Sim();
        var other = House(fast);
        fast.Clock.SetSpeed(3);
        fast.Update(1);
        Assert.True(slow > 0);
        Assert.Equal(slow * 3, fast.World.GetState(other.Id)!.Wear, 9);
    }

    [Fact]
    public void AWornBuildingWorksAsUsual()
    {
        var sim = Sim();
        var cutter = sim.World.AddBuilding("woodcutter", new Vec2(50, 50), 0, complete: true);
        var speed = sim.World.WorkSpeedOf(cutter.Id);
        sim.World.GetState(cutter.Id)!.Wear = 0.9;
        Assert.Equal(BuildingCondition.Worn, sim.World.ConditionOf(cutter.Id));
        Assert.Equal(speed, sim.World.WorkSpeedOf(cutter.Id));
    }

    [Fact]
    public void ADamagedBuildingWorksSlowerByThePenaltyInTheData()
    {
        var sim = Sim();
        var cutter = sim.World.AddBuilding("woodcutter", new Vec2(50, 50), 0, complete: true);
        var state = sim.World.GetState(cutter.Id)!;
        var full = sim.World.WorkSpeedOf(cutter.Id);
        state.Hp = D.Building("woodcutter").Hp * C.DamagedBelow - 1;
        Assert.Equal(BuildingCondition.Damaged, sim.World.ConditionOf(cutter.Id));
        Assert.Equal(full * (1 - C.DamagedWorkPenalty), sim.World.WorkSpeedOf(cutter.Id), 9);

        var other = Sim(TestData.With(s => s with { Condition = s.Condition with { DamagedWorkPenalty = 0.4 }, Threats = s.Threats with { Enabled = false } }));
        var b = other.World.AddBuilding("woodcutter", new Vec2(50, 50), 0, complete: true);
        other.World.GetState(b.Id)!.Hp = 1;
        Assert.Equal(full * 0.6, other.World.WorkSpeedOf(b.Id), 9);
    }

    [Fact]
    public void AWornOutBuildingDecaysToDamagedAndThenIsDestroyed()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        var hp = state.Hp;
        state.Wear = 0.999;
        Days(sim, 1);
        Assert.Equal(1, state.Wear);
        Assert.True(state.Hp < hp, "a worn-out building loses hit points");
        Assert.Equal(hp * (1 - C.DecayPerDay), state.Hp, 0);

        var destroyed = new List<BuildingDestroyed>();
        using var _ = sim.Events.Subscribe<BuildingDestroyed>(destroyed.Add);
        var damagedDay = -1.0;
        for (var day = 1; day <= 1 / C.DecayPerDay + 2 && sim.World.GetBuilding(house.Id) is not null; day++)
        {
            Days(sim, 1);
            if (damagedDay < 0 && sim.World.GetBuilding(house.Id) is not null && sim.World.ConditionOf(house.Id) == BuildingCondition.Damaged)
                damagedDay = day + 1;
        }
        Assert.InRange(damagedDay, (1 - C.DamagedBelow) / C.DecayPerDay - 1, (1 - C.DamagedBelow) / C.DecayPerDay + 2);
        Assert.Null(sim.World.GetBuilding(house.Id));
        Assert.Equal(BuildingDestroyed.Decay, Assert.Single(destroyed).Cause);
    }

    [Fact]
    public void ABuildingNotYetWornOutDoesNotDecay()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        state.Wear = 0.8;
        var hp = state.Hp;
        Days(sim, 2);
        Assert.Equal(hp, state.Hp);
    }

    [Fact]
    public void FireLeavesSootAfterItIsOut()
    {
        var sim = Sim();
        var house = House(sim);
        var state = sim.World.GetState(house.Id)!;
        Assert.True(sim.World.Ignite(house.Id));
        sim.StepOnce();
        for (var i = 0; i < 50; i++) sim.StepOnce();
        var fire = state.Fire;
        Assert.True(state.Scorch >= fire - 1e-9 && state.Scorch > 0);
        state.Fire = 0;
        for (var i = 0; i < 20; i++) sim.StepOnce();
        Assert.True(state.Scorch > 0, "soot stays after the fire");
    }

    [Fact]
    public void CombinationsFollowTheSameCondition()
    {
        var sim = Sim();
        var cutter = sim.World.AddBuilding("woodcutter", new Vec2(50, 50), 0, complete: true);
        var shed = sim.World.AddBuilding("woodshed", new Vec2(58, 50), 0, complete: true);
        ComboRules.Refresh(sim.World);
        Assert.Single(sim.World.Combos.Active);
        var state = sim.World.GetState(shed.Id)!;

        state.Wear = 1; // worn: still takes part
        ComboRules.Refresh(sim.World);
        Assert.Equal(BuildingCondition.Worn, sim.World.ConditionOf(shed.Id));
        Assert.Single(sim.World.Combos.Active);

        state.Hp = D.Building("woodshed").Hp * C.DamagedBelow - 1; // damaged: out
        ComboRules.Refresh(sim.World);
        Assert.Empty(sim.World.Combos.Active);
        Assert.False(ComboRules.Eligible(sim.World, shed.Id));

        state.Hp = D.Building("woodshed").Hp; // whole again: back in
        ComboRules.Refresh(sim.World);
        Assert.Single(sim.World.Combos.Active);
        Assert.True(ComboRules.Eligible(sim.World, cutter.Id));
    }

    [Fact]
    public void TheSameDaysGiveTheSameWear()
    {
        double Run()
        {
            var sim = Sim();
            var house = House(sim);
            Days(sim, 2.5);
            return sim.World.GetState(house.Id)!.Wear;
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void WearAndSootAreSavedAndAFormat6SaveLoadsAsNew()
    {
        var sim = new GameSimulation(D, 777);
        var b = sim.World.Buildings.First(x => sim.World.IsComplete(x.Id));
        var state = sim.World.GetState(b.Id)!;
        state.Wear = 0.62;
        state.Scorch = 0.4;
        var file = SaveFile.Write(sim);
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(file).Version);
        var loaded = SaveFile.Load(D, file);
        var again = loaded.World.GetState(b.Id)!;
        Assert.Equal(0.62, again.Wear);
        Assert.Equal(0.4, again.Scorch);
        Assert.Equal(BuildingCondition.Worn, loaded.World.ConditionOf(b.Id));

        // A format-6 body has neither field: the building is as good as new and clean.
        var old = SnowAndIceTests.Downgrade(file, 6, w =>
        {
            foreach (var x in w["Buildings"]!.AsArray()) { x!.AsObject().Remove("Wear"); x.AsObject().Remove("Scorch"); }
        });
        var migrated = SaveFile.Load(D, old);
        Assert.Equal(0, migrated.World.GetState(b.Id)!.Wear);
        Assert.Equal(0, migrated.World.GetState(b.Id)!.Scorch);
    }

    [Fact]
    public void ConditionDataIsValidated()
    {
        var bad = Assert.Throws<DefValidationException>(() =>
            TestData.With(s => s with { Condition = s.Condition with { WornAt = 0, DamagedWorkPenalty = 1, WearDays = 0, DecayPerDay = -1 } }));
        Assert.Contains(bad.Errors, e => e.Contains("wornAt"));
        Assert.Contains(bad.Errors, e => e.Contains("damagedWorkPenalty"));
        Assert.Contains(bad.Errors, e => e.Contains("wearDays"));
        Assert.Contains(bad.Errors, e => e.Contains("decayPerDay"));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.24, 0)]
    [InlineData(0.25, 1)]
    [InlineData(0.5, 2)]
    [InlineData(0.74, 2)]
    [InlineData(1.0, 3)]
    public void TheLookShowsWearInTheStagesOfTheData(double wear, int stage)
    {
        var sim = Sim();
        var b = House(sim);
        sim.World.GetState(b.Id)!.Wear = wear;
        var stages = sim.World.StagesOf(b.Id);
        Assert.Equal(stage, stages.Wear);
        Assert.Equal(C.WearStages.Count, stages.WearSteps);
        Assert.Equal(sim.World.ConditionOf(b.Id), stages.Condition);
        Assert.Equal(0, stages.Soot);
    }

    [Fact]
    public void SootStagesFollowTheStrongestFireAndARepairWipesThem()
    {
        var sim = Sim();
        var b = House(sim);
        var state = sim.World.GetState(b.Id)!;
        state.Scorch = C.SootStages[1];
        Assert.Equal(2, sim.World.StagesOf(b.Id).Soot);
        state.Scorch = 1;
        Assert.Equal(C.SootStages.Count, sim.World.StagesOf(b.Id).Soot);
        sim.World.StartRepair(b.Id);
        sim.World.CompleteRepair(b.Id);
        Assert.Equal(new ConditionStages(BuildingCondition.Intact, 0, 0, C.WearStages.Count, C.SootStages.Count), sim.World.StagesOf(b.Id));
    }

    [Fact]
    public void ARuinShowsTheLastWearStageAndSootOnlyAfterAFire()
    {
        var sim = Sim();
        var burnt = House(sim);
        var decayed = House(sim, new Vec2(80, 50));
        sim.World.DestroyBuilding(burnt.Id, BuildingDestroyed.Fire);
        sim.World.DestroyBuilding(decayed.Id, BuildingDestroyed.Decay);
        Assert.Equal(new ConditionStages(BuildingCondition.Ruin, 3, 3, 3, 3), sim.World.StagesOf(burnt.Id));
        Assert.Equal(new ConditionStages(BuildingCondition.Ruin, 3, 0, 3, 3), sim.World.StagesOf(decayed.Id));
        Assert.Equal(default, sim.World.StagesOf(new BuildingId(999)));
    }

    [Fact]
    public void StagesMustRise()
    {
        var bad = Assert.Throws<DefValidationException>(() =>
            TestData.With(s => s with { Condition = s.Condition with { WearStages = [0.5, 0.3], SootStages = [] } }));
        Assert.Contains(bad.Errors, e => e.Contains("wearStages"));
        Assert.Contains(bad.Errors, e => e.Contains("sootStages"));
    }

    [Fact]
    public void TheCreativeToolStepsThroughTheStagesAndCanMakeARuin()
    {
        var sim = new GameSimulation(D, 777, creative: true);
        var b = House(sim, sim.World.Map.StartPosition + new Vec2(20, 20));
        var state = sim.World.GetState(b.Id)!;
        state.RepairPriority = RepairPriority.Off; // no repair site in the way
        void Use(ConditionTool tool) { sim.Enqueue(new ChangeConditionCommand(b.Id, tool)); sim.StepOnce(); }

        foreach (var stage in C.WearStages) { Use(ConditionTool.Age); Assert.Equal(stage, state.Wear, 6); }
        Use(ConditionTool.Age);
        Assert.Equal(C.WearStages[^1], state.Wear, 6); // stays at the last stage
        Assert.Equal(BuildingCondition.Worn, sim.World.ConditionOf(b.Id));
        Use(ConditionTool.Soot);
        Assert.Equal(1, sim.World.StagesOf(b.Id).Soot);
        Use(ConditionTool.Renew);
        Assert.Equal((0.0, 0.0), (state.Wear, state.Scorch));

        var hp = D.Building("house").Hp;
        Use(ConditionTool.Damage);
        Assert.Equal(hp * (1 - D.Creative.DamageStep), state.Hp, 6);
        for (var k = 0; k < 10 && sim.World.GetBuilding(b.Id) is not null; k++) Use(ConditionTool.Damage);
        Assert.Equal(ChangeConditionCommand.Cause, sim.World.GetRuin(b.Id)?.Cause);
    }

    [Fact]
    public void TheCreativeToolIsOnlyForCreativeGames()
    {
        var sim = Sim();
        var b = House(sim);
        sim.Enqueue(new ChangeConditionCommand(b.Id, ConditionTool.Age));
        sim.StepOnce();
        Assert.Equal(0, sim.World.GetState(b.Id)!.Wear, 3);
    }
}
