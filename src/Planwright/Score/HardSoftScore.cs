namespace Planwright;

/// <summary>
/// A two-level score. Hard is compared first, then Soft; higher is better.
/// A solution is feasible when Hard is not negative. All arithmetic is checked.
/// </summary>
public readonly record struct HardSoftScore(long Hard, long Soft) : IComparable<HardSoftScore>
{
    public static HardSoftScore Zero => default;

    public static HardSoftScore OfHard(long hard) => new(hard, 0);

    public static HardSoftScore OfSoft(long soft) => new(0, soft);

    public static HardSoftScore Of(long hard, long soft) => new(hard, soft);

    public bool IsFeasible => Hard >= 0;

    public int CompareTo(HardSoftScore other)
    {
        int hard = Hard.CompareTo(other.Hard);
        return hard != 0 ? hard : Soft.CompareTo(other.Soft);
    }

    public static HardSoftScore operator +(HardSoftScore a, HardSoftScore b) =>
        checked(new(a.Hard + b.Hard, a.Soft + b.Soft));

    public static HardSoftScore operator -(HardSoftScore a, HardSoftScore b) =>
        checked(new(a.Hard - b.Hard, a.Soft - b.Soft));

    public static HardSoftScore operator -(HardSoftScore a) =>
        checked(new(-a.Hard, -a.Soft));

    public static HardSoftScore operator *(HardSoftScore a, long factor) =>
        checked(new(a.Hard * factor, a.Soft * factor));

    public static bool operator <(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) < 0;

    public static bool operator >(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) > 0;

    public static bool operator <=(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) <= 0;

    public static bool operator >=(HardSoftScore a, HardSoftScore b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Hard}hard/{Soft}soft";
}
