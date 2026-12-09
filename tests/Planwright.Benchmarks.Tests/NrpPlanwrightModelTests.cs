using Planwright.Benchmarks.Nrp;
using static Planwright.Benchmarks.Tests.TestData;

namespace Planwright.Benchmarks.Tests;

public class NrpPlanwrightModelTests
{
    private const int A = 0, B = 1, C = 2;

    /// <summary>Loads a roster into the model's cells and scores it from scratch.</summary>
    private static HardSoftScore Score(NrpInstance instance, int[][] roster)
    {
        var (model, cells, values) = NrpPlanwrightModel.Build(instance);
        foreach (var cell in cells)
        {
            int shift = roster[cell.Employee][cell.Day];
            cell.Shift = values[shift < 0 ? values.Count - 1 : shift];
        }

        var snapshot = model.Snapshot();
        return ScratchEvaluator.Total(snapshot.Constraints, snapshot.Entities, Enumerable.Repeat(true, cells.Count).ToArray());
    }

    private static int[][] RandomRoster(NrpInstance instance, int seed)
    {
        var random = new Random(seed);
        int workChance = 2 + random.Next(7);        // sparse and dense rosters
        return instance.Employees.Select(e => Enumerable.Range(0, instance.HorizonDays)
            .Select(d => e.DaysOff.Contains(d) || random.Next(10) >= workChance ? -1 : random.Next(instance.Shifts.Count))
            .ToArray()).ToArray();
    }

    private static void AssertAgrees(NrpInstance instance, int[][] roster)
    {
        var expected = NrpVerifier.Evaluate(instance, roster);
        var score = Score(instance, roster);
        Assert.Equal(expected.SoftPenalty, -score.Soft);
        Assert.Equal(expected.IsFeasible, score.Hard == 0);
        Assert.True(score.Hard <= 0);
    }

    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        for (int seed = 1; seed <= 30; seed++)
        {
            data.Add(seed);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomRoster_AgreesWithVerifier(int seed) => AssertAgrees(Mini(), RandomRoster(Mini(), seed));

    [Fact]
    public void KnownRosters_AgreeWithVerifier()
    {
        Assert.Equal(HardSoftScore.Of(0, -300), Score(Mini(), FeasibleRoster()));
        int[][][] broken =
        [
            With(C, Off, Off, Off, L, E, Off, Off),     // rotation
            With(A, E, E, E, E, Off, Off, Off),         // max consecutive
            With(C, Off, Off, L, Off, Off, Off, Off),   // min consecutive
            With(B, Off, L, L, Off, E, E, Off),         // min days off
            With(C, Off, Off, Off, Off, L, L, Off),     // weekend (Saturday)
            With(C, Off, Off, Off, Off, Off, Off, L),   // weekend (Sunday)
            With(A, Off, Off, Off, Off, Off, Off, Off), // min minutes
            With(B, Off, L, L, L, Off, Off, Off),       // max shifts of type
        ];
        long[] expectedHard = [-1, -1, -1, -1, -1, -1, -16, -1];   // min minutes: 960 minutes short = 16 hours
        for (int i = 0; i < broken.Length; i++)
        {
            Assert.Equal(expectedHard[i], Score(Mini(), broken[i]).Hard);
            AssertAgrees(Mini(), broken[i]);
        }

        // Short runs that touch the horizon edge are allowed.
        AssertAgrees(Mini(), With(C, L, Off, Off, Off, Off, Off, Off));
        Assert.Equal(0, Score(Mini(), With(C, L, Off, Off, Off, Off, Off, Off)).Hard);
    }

    [Fact]
    public void MaxTotalMinutes_CountedInHours()
    {
        var tight = Mini();
        tight = tight with { Employees = [tight.Employees[0] with { MaxTotalMinutes = 960 }, tight.Employees[1], tight.Employees[2]] };
        Assert.Equal(-8, Score(tight, FeasibleRoster()).Hard);     // 480 minutes over
    }

    [Fact]
    public void DaysOff_ArePinnedToOff()
    {
        var (model, cells, _) = NrpPlanwrightModel.Build(Mini());
        var snapshot = model.Snapshot();
        for (int i = 0; i < cells.Count; i++)
        {
            bool dayOff = (cells[i].Employee == A && cells[i].Day == 6) || (cells[i].Employee == B && cells[i].Day == 0);
            Assert.Equal(dayOff, snapshot.Pinned[i]);
            if (dayOff)
            {
                Assert.False(cells[i].Shift.IsWork);
            }
        }

        Assert.Equal(21, cells.Count);
        Assert.NotNull(snapshot.Rows);
    }

    [Fact]
    public void Solve_MiniInstance_FeasibleAndVerified()
    {
        var instance = Mini();
        var (model, cells, _) = NrpPlanwrightModel.Build(instance);
        var result = Solver.Create(model).WithSeed(1).TerminateAfterSteps(50_000).Solve();
        var evaluation = NrpVerifier.Evaluate(instance, NrpPlanwrightModel.ToRoster(instance, cells));
        Assert.True(evaluation.IsFeasible, string.Join("; ", evaluation.Violations));
        Assert.Equal(0, result.Score.Hard);
        Assert.Equal(evaluation.SoftPenalty, -result.Score.Soft);
        Assert.True(evaluation.SoftPenalty <= 300);
    }

    [Fact]
    public void Solve_MiniInstance_FullAssert_NoCorruption()
    {
        var (model, _, _) = NrpPlanwrightModel.Build(Mini());
        var result = Solver.Create(model).WithSeed(2).WithFullAssert().TerminateAfterSteps(5_000).Solve();
        Assert.Equal(5_000, result.Steps);
    }

    [DataFact(1)]
    public void Instance1_RandomRosters_AgreeWithVerifier() => AssertRandomAgreement(1);

    [DataFact(2)]
    public void Instance2_RandomRosters_AgreeWithVerifier() => AssertRandomAgreement(2);

    [DataFact(3)]
    public void Instance3_RandomRosters_AgreeWithVerifier() => AssertRandomAgreement(3);

    private static void AssertRandomAgreement(int number)
    {
        var instance = BenchmarkData.Load(number);
        for (int seed = 1; seed <= 30; seed++)
        {
            AssertAgrees(instance, RandomRoster(instance, seed));
        }
    }
}
