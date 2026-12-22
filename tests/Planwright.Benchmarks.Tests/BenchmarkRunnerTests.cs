using Planwright.Benchmarks.Nrp;
using Planwright.Benchmarks.Runner;

namespace Planwright.Benchmarks.Tests;

public class BenchmarkRunnerTests
{
    [Fact]
    public void PenaltyAt_UsesBestFeasibleValueUpToThatTime()
    {
        (TimeSpan, long?)[] trajectory =
        [
            (TimeSpan.FromSeconds(1), null), (TimeSpan.FromSeconds(5), 900), (TimeSpan.FromSeconds(30), 700), (TimeSpan.FromSeconds(200), 650),
        ];
        Assert.Null(BenchmarkRunner.PenaltyAt(trajectory, 2));
        Assert.Equal(900, BenchmarkRunner.PenaltyAt(trajectory, 10));
        Assert.Equal(700, BenchmarkRunner.PenaltyAt(trajectory, 60));
        Assert.Equal(650, BenchmarkRunner.PenaltyAt(trajectory, 300));
    }

    [Fact]
    public void PlanwrightLimits_OneRunPerCheckpointUpToTheLimit()
    {
        // The annealing schedule follows the time limit, so every checkpoint gets a run of its own.
        Assert.Equal([10, 60, 300], BenchmarkRunner.PlanwrightLimits(TimeSpan.FromSeconds(300)).Select(t => t.TotalSeconds));
        Assert.Equal([10, 20], BenchmarkRunner.PlanwrightLimits(TimeSpan.FromSeconds(20)).Select(t => t.TotalSeconds));
        Assert.Equal([5], BenchmarkRunner.PlanwrightLimits(TimeSpan.FromSeconds(5)).Select(t => t.TotalSeconds));
        Assert.Equal([10, 60], BenchmarkRunner.PlanwrightLimits(TimeSpan.FromSeconds(60)).Select(t => t.TotalSeconds));
    }

    [Fact]
    public void ParseAcceptor_AcceptsAllKinds_RejectsUnknown()
    {
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("auto"));
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("la"));
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("la:1000"));
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("sa"));
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("sa:50:0.5:200"));
        Assert.NotNull(BenchmarkRunner.ParseAcceptor("tabu:9:32"));
        Assert.Throws<ArgumentException>(() => BenchmarkRunner.ParseAcceptor("genetic"));
    }

    [Fact]
    public void BothSolvers_OnMiniInstance_ProduceVerifiedRecords()
    {
        var instance = TestData.Mini();
        var cpSat = BenchmarkRunner.RunCpSat(instance, 0, 1, "cpsat-1", 1, TimeSpan.FromSeconds(20));
        Assert.True(cpSat.FeasibleAt300);
        Assert.Equal("cpsat-1", cpSat.Solver);
        Assert.NotNull(cpSat.TimeToFeasible);
        long optimum = cpSat.PenaltyAt300!.Value;
        Assert.Equal(optimum, NrpCpSatModel.Solve(instance, TimeSpan.FromSeconds(20), 1, 1).Objective);

        // Planwright stops as soon as it reaches the given best known value, well before the limit.
        // The default Late Acceptance stalls at 200 on this instance (see docs/benchmarks notes); simulated annealing does not.
        var ours = BenchmarkRunner.RunPlanwright(
            instance, 0, 1, TimeSpan.FromSeconds(20), optimum, BenchmarkRunner.ParseAcceptor("sa:20:0.5:50"));
        Assert.True(ours.FeasibleAt300);
        Assert.Equal(optimum, ours.PenaltyAt300);
        Assert.Equal(ours.PenaltyAt300, ours.PenaltyAt60);      // a run shorter than a checkpoint keeps its final value
        Assert.True(ours.TimeToFeasible < TimeSpan.FromSeconds(20));
    }
}
