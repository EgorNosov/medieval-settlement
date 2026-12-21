using Settlement.Presentation.Buildings;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>The look of a condition (stage R9e): the simulation's stages become shader intensities.</summary>
public class ConditionLookTests
{
    [Fact]
    public void EachWearStageLooksMoreWornThanTheLast()
    {
        var looks = Enumerable.Range(0, 4).Select(k => ConditionLook.Of(new ConditionStages(BuildingCondition.Intact, k, 0, 3, 3))).ToList();
        Assert.Equal(0, looks[0].Wear);
        for (var k = 1; k < looks.Count; k++) Assert.True(looks[k].Wear > looks[k - 1].Wear + 0.2);
        Assert.Equal(ConditionLook.FullWear, looks[^1].Wear, 6);
        Assert.All(looks, l => Assert.Equal(0, l.Damage));
    }

    [Fact]
    public void SootStagesDarkenAndBurningShowsSootAtOnce()
    {
        var clean = ConditionLook.Of(new ConditionStages(BuildingCondition.Intact, 0, 0, 3, 3));
        var sooty = ConditionLook.Of(new ConditionStages(BuildingCondition.Intact, 0, 2, 3, 3));
        var burning = ConditionLook.Of(new ConditionStages(BuildingCondition.Damaged, 0, 0, 3, 3), burning: true);
        Assert.Equal(0, clean.Soot);
        Assert.True(sooty.Soot > 0.5);
        Assert.Equal(ConditionLook.BurningSoot, burning.Soot);
        Assert.True(burning.Damage > 0);
    }

    [Fact]
    public void ARuinIsTheMostWornAndBroken()
    {
        var ruin = ConditionLook.Of(new ConditionStages(BuildingCondition.Ruin, 3, 0, 3, 3));
        Assert.Equal(1, ruin.Wear);
        Assert.Equal(1, ruin.Damage);
        Assert.True(ruin.Soot > 0);
    }

    [Fact]
    public void TheSameStagesAlwaysLookTheSame() =>
        Assert.Equal(ConditionLook.Of(ConditionLook.Typical(BuildingCondition.Worn)), ConditionLook.Of(ConditionLook.Typical(BuildingCondition.Worn)));
}
