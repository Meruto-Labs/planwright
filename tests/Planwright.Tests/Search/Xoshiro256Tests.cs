namespace Planwright.Tests.Search;

public class Xoshiro256Tests
{
    [Fact]
    public void SplitMix64_Seed0_ReferenceVector()
    {
        ulong state = 0;
        Assert.Equal(0xE220A8397B1DCDAFUL, Xoshiro256.SplitMix64(ref state));
        Assert.Equal(0x6E789E6AA1B965F4UL, Xoshiro256.SplitMix64(ref state));
        Assert.Equal(0x06C45D188009454FUL, Xoshiro256.SplitMix64(ref state));
        Assert.Equal(0xF88BB8A8724C81ECUL, Xoshiro256.SplitMix64(ref state));
    }

    [Fact]
    public void Xoshiro_Seed0_FirstOutputs()
    {
        var rng = new Xoshiro256(0);
        Assert.Equal(0x99EC5F36CB75F2B4UL, rng.NextULong());
        Assert.Equal(0xBF6E1F784956452AUL, rng.NextULong());
        Assert.Equal(0x1A5F849D4933E6E0UL, rng.NextULong());
    }

    [Fact]
    public void NextInt_InRange_And_Deterministic()
    {
        var a = new Xoshiro256(123);
        var b = new Xoshiro256(123);
        var seen = new bool[7];
        for (int i = 0; i < 10_000; i++)
        {
            int x = a.NextInt(7);
            Assert.InRange(x, 0, 6);
            Assert.Equal(x, b.NextInt(7));
            seen[x] = true;
        }

        Assert.All(seen, Assert.True);
        Assert.Equal(0, a.NextInt(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.NextInt(0));
        Assert.NotEqual(new Xoshiro256(1).NextULong(), new Xoshiro256(2).NextULong());
    }

    [Fact]
    public void NextDouble_InUnitInterval()
    {
        var rng = new Xoshiro256(5);
        double sum = 0;
        for (int i = 0; i < 10_000; i++)
        {
            double x = rng.NextDouble();
            Assert.True(x >= 0.0 && x < 1.0);
            sum += x;
        }

        Assert.InRange(sum / 10_000, 0.45, 0.55);
    }
}
