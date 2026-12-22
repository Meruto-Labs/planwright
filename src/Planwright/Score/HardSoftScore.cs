namespace Planwright;

/// <summary>
/// A two-level score. Hard is compared first, then Soft; higher is better.
/// A solution is feasible when Hard is not negative. All arithmetic is checked.
/// </summary>
public readonly record struct HardSoftScore(long Hard, long Soft) : IComparable<HardSoftScore>
{
    /// <summary>Nothing gained, nothing lost.</summary>
    public static HardSoftScore Zero => default;

    /// <summary>A score with only a hard part.</summary>
    public static HardSoftScore OfHard(long hard) => new(hard, 0);

    /// <summary>A score with only a soft part.</summary>
    public static HardSoftScore OfSoft(long soft) => new(0, soft);

    /// <summary>A score with both parts.</summary>
    public static HardSoftScore Of(long hard, long soft) => new(hard, soft);

    /// <summary>True when no hard rule is broken on balance: Hard is zero or more.</summary>
    public bool IsFeasible => Hard >= 0;

    /// <summary>Compares Hard first and Soft only when Hard is equal; the greater score is the better one.</summary>
    public int CompareTo(HardSoftScore other)
    {
        int hard = Hard.CompareTo(other.Hard);
        return hard != 0 ? hard : Soft.CompareTo(other.Soft);
    }

    /// <summary>Adds both parts. Throws <see cref="OverflowException"/> when a part does not fit.</summary>
    public static HardSoftScore operator +(HardSoftScore a, HardSoftScore b) =>
        checked(new(a.Hard + b.Hard, a.Soft + b.Soft));

    /// <summary>Subtracts both parts. Throws <see cref="OverflowException"/> when a part does not fit.</summary>
    public static HardSoftScore operator -(HardSoftScore a, HardSoftScore b) =>
        checked(new(a.Hard - b.Hard, a.Soft - b.Soft));

    /// <summary>Negates both parts.</summary>
    public static HardSoftScore operator -(HardSoftScore a) =>
        checked(new(-a.Hard, -a.Soft));

    /// <summary>Multiplies both parts. Throws <see cref="OverflowException"/> when a part does not fit.</summary>
    public static HardSoftScore operator *(HardSoftScore a, long factor) =>
        checked(new(a.Hard * factor, a.Soft * factor));

    /// <summary>True when <paramref name="a"/> is worse than <paramref name="b"/>.</summary>
    public static bool operator <(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) < 0;

    /// <summary>True when <paramref name="a"/> is better than <paramref name="b"/>.</summary>
    public static bool operator >(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) > 0;

    /// <summary>True when <paramref name="a"/> is not better than <paramref name="b"/>.</summary>
    public static bool operator <=(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) <= 0;

    /// <summary>True when <paramref name="a"/> is not worse than <paramref name="b"/>.</summary>
    public static bool operator >=(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) >= 0;

    /// <summary>For example <c>-1hard/-20soft</c>.</summary>
    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Hard}hard/{Soft}soft");
}
