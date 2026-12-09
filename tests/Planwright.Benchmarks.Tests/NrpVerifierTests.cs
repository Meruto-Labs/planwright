using Planwright.Benchmarks.Nrp;
using static Planwright.Benchmarks.Tests.TestData;

namespace Planwright.Benchmarks.Tests;

public class NrpVerifierTests
{
    private const int A = 0, B = 1, C = 2;

    private static void AssertSingleViolation(NrpEvaluation evaluation, string keyword)
    {
        Assert.False(evaluation.IsFeasible);
        Assert.Equal(1, evaluation.HardViolations);
        Assert.Contains(keyword, Assert.Single(evaluation.Violations));
    }

    [Fact]
    public void Verify_FeasibleRoster_ZeroViolations_KnownPenalty()
    {
        var evaluation = NrpVerifier.Evaluate(Mini(), FeasibleRoster());
        Assert.True(evaluation.IsFeasible, string.Join("; ", evaluation.Violations));
        Assert.Empty(evaluation.Violations);
        Assert.Equal(300, evaluation.SoftPenalty);
    }

    [Fact]
    public void Verify_ForbiddenSuccession() =>
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(C, Off, Off, Off, L, E, Off, Off)), "cannot follow");

    [Fact]
    public void Verify_MaxConsecutive() =>
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(A, E, E, E, E, Off, Off, Off)), "max consecutive shifts");

    [Fact]
    public void Verify_MinConsecutive_InteriorOnly()
    {
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(C, Off, Off, L, Off, Off, Off, Off)), "min consecutive shifts");
        // A short run that touches the start or the end of the horizon is allowed.
        Assert.True(NrpVerifier.Evaluate(Mini(), With(C, L, Off, Off, Off, Off, Off, Off)).IsFeasible);
        Assert.True(NrpVerifier.Evaluate(Mini() with { Employees = RelaxWeekends(Mini()) }, With(C, Off, Off, Off, Off, Off, Off, L)).IsFeasible);
    }

    [Fact]
    public void Verify_MinConsecutiveDaysOff_InteriorOnly()
    {
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(B, Off, L, L, Off, E, E, Off)), "min consecutive days off");
        // B's single day off on day 0 touches the start: allowed (it is in the feasible roster).
    }

    [Fact]
    public void Verify_MaxWeekends_SaturdayOrSunday()
    {
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(C, Off, Off, Off, Off, L, L, Off)), "max weekends");
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(C, Off, Off, Off, Off, Off, Off, L)), "max weekends");
    }

    [Fact]
    public void Verify_TotalMinutes_MinAndMax()
    {
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(A, Off, Off, Off, Off, Off, Off, Off)), "min total minutes");
        var tight = Mini();
        tight = tight with { Employees = [tight.Employees[0] with { MaxTotalMinutes = 960 }, tight.Employees[1], tight.Employees[2]] };
        AssertSingleViolation(NrpVerifier.Evaluate(tight, FeasibleRoster()), "max total minutes");
    }

    [Fact]
    public void Verify_MaxShiftsPerType() =>
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(B, Off, L, L, L, Off, Off, Off)), "max shifts of type");

    [Fact]
    public void Verify_DaysOff() =>
        AssertSingleViolation(NrpVerifier.Evaluate(Mini(), With(A, E, E, E, Off, Off, E, E)), "day off");

    [Fact]
    public void Verify_Requests_OnAndOff()
    {
        var requestsOnly = Mini() with { Cover = [] };
        Assert.Equal(0, NrpVerifier.Evaluate(requestsOnly, FeasibleRoster()).SoftPenalty);
        Assert.Equal(3, NrpVerifier.Evaluate(requestsOnly, With(A, Off, E, E, Off, Off, Off, Off)).SoftPenalty);
        Assert.Equal(4, NrpVerifier.Evaluate(requestsOnly, With(C, Off, E, E, Off, Off, Off, Off)).SoftPenalty);
    }

    [Fact]
    public void Verify_Cover_UnderAndOver()
    {
        var coverOnly = Mini() with { OnRequests = [], OffRequests = [] };
        Assert.Equal(300, NrpVerifier.Evaluate(coverOnly, FeasibleRoster()).SoftPenalty);
        // C also works E on days 0 and 1: two shifts over cover, weight 1 each.
        Assert.Equal(302, NrpVerifier.Evaluate(coverOnly, With(C, E, E, Off, L, L, Off, Off)).SoftPenalty);
        // C works L on Saturday where none is required: over weight 5 (and breaks hard rules, which is irrelevant here).
        Assert.Equal(305, NrpVerifier.Evaluate(coverOnly, With(C, Off, Off, Off, L, L, L, Off)).SoftPenalty);
    }

    [Fact]
    public void Verify_WrongRosterShape_Throws()
    {
        Assert.Throws<ArgumentException>(() => NrpVerifier.Evaluate(Mini(), [[E], [E], [E]]));
        Assert.Throws<ArgumentException>(() => NrpVerifier.Evaluate(Mini(), With(A, 7, E, E, Off, Off, Off, Off)));
    }

    private static NrpEmployee[] RelaxWeekends(NrpInstance instance) =>
        instance.Employees.Select(e => e with { MaxWeekends = 5 }).ToArray();
}
