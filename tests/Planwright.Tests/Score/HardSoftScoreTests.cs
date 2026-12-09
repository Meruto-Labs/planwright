namespace Planwright.Tests.Score;

public class HardSoftScoreTests
{
    [Fact]
    public void Compare_HardDominatesSoft() =>
        Assert.True(HardSoftScore.Of(-1, 1000) < HardSoftScore.Of(0, -1000));

    [Fact]
    public void Compare_SoftBreaksTies()
    {
        Assert.True(HardSoftScore.Of(0, -5) < HardSoftScore.Of(0, -4));
        Assert.True(HardSoftScore.Of(0, -4) >= HardSoftScore.Of(0, -4));
        Assert.Equal(1, HardSoftScore.Of(0, -4).CompareTo(HardSoftScore.Of(0, -5)));
    }

    [Fact]
    public void Add_Subtract_Negate()
    {
        Assert.Equal(HardSoftScore.Of(4, 6), HardSoftScore.Of(1, 2) + HardSoftScore.Of(3, 4));
        Assert.Equal(HardSoftScore.Of(-2, -2), HardSoftScore.Of(1, 2) - HardSoftScore.Of(3, 4));
        Assert.Equal(HardSoftScore.Of(-1, 2), -HardSoftScore.Of(1, -2));
    }

    [Fact]
    public void Multiply() =>
        Assert.Equal(HardSoftScore.Of(3, -6), HardSoftScore.Of(1, -2) * 3);

    [Fact]
    public void IsFeasible()
    {
        Assert.True(HardSoftScore.Of(0, -9).IsFeasible);
        Assert.False(HardSoftScore.Of(-1, 0).IsFeasible);
        Assert.Equal(HardSoftScore.Of(0, 0), HardSoftScore.Zero);
        Assert.Equal(HardSoftScore.Of(2, 0), HardSoftScore.OfHard(2));
        Assert.Equal(HardSoftScore.Of(0, 2), HardSoftScore.OfSoft(2));
    }

    [Fact]
    public void ToString_Format() =>
        Assert.Equal("0hard/-128soft", HardSoftScore.Of(0, -128).ToString());

    [Fact]
    public void Add_Overflow_Throws() =>
        Assert.Throws<OverflowException>(() => HardSoftScore.Of(long.MaxValue, 0) + HardSoftScore.OfHard(1));
}
