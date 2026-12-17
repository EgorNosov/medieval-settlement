using Settlement.Core.Time;

namespace Settlement.Tests.Core;

public class GameClockTests
{
    [Fact]
    public void OneSecondAtNormalSpeedProducesTicksPerSecond()
    {
        var clock = new GameClock(ticksPerSecond: 10);
        Assert.Equal(10, clock.Advance(1.0));
        Assert.Equal(10, clock.CurrentTick);
    }

    [Fact]
    public void PausedClockProducesNoTicks()
    {
        var clock = new GameClock(10);
        clock.Pause();
        Assert.Equal(0, clock.Advance(5.0));
        Assert.Equal(0, clock.CurrentTick);
    }

    [Fact]
    public void TimeSpentPausedIsNotCarriedOverAfterResume()
    {
        var clock = new GameClock(10);
        clock.Pause();
        clock.Advance(5.0);
        clock.Resume();
        Assert.Equal(1, clock.Advance(0.1));
    }

    [Fact]
    public void SpeedMultipliesTicks()
    {
        var clock = new GameClock(10);
        clock.SetSpeed(3);
        Assert.Equal(30, clock.Advance(1.0));
    }

    [Fact]
    public void FractionalFramesAccumulate()
    {
        var clock = new GameClock(10);
        var total = 0;
        for (var i = 0; i < 60; i++) total += clock.Advance(1.0 / 60.0);
        Assert.Equal(10, total);
    }

    [Fact]
    public void LongFrameIsCappedAndBacklogDropped()
    {
        var clock = new GameClock(10, maxTicksPerAdvance: 20);
        Assert.Equal(20, clock.Advance(100.0));
        Assert.Equal(1, clock.Advance(0.1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void InvalidSpeedIsRejected(double speed)
    {
        var clock = new GameClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.SetSpeed(speed));
    }

    [Fact]
    public void RestoreTickSetsCounter()
    {
        var clock = new GameClock(10);
        clock.RestoreTick(12345);
        clock.Advance(1.0);
        Assert.Equal(12355, clock.CurrentTick);
    }
}
