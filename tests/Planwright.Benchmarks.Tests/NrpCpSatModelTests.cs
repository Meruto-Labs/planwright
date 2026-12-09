using Planwright.Benchmarks.Nrp;

namespace Planwright.Benchmarks.Tests;

public class NrpCpSatModelTests
{
    [Fact]
    public void MiniInstance_OptimalAndVerified()
    {
        var instance = TestData.Mini();
        var run = NrpCpSatModel.Solve(instance, TimeSpan.FromSeconds(20), workers: 1, seed: 1);

        Assert.True(run.Feasible);
        Assert.True(run.ProvenOptimal);
        var evaluation = NrpVerifier.Evaluate(instance, run.Roster!);
        Assert.True(evaluation.IsFeasible, string.Join("; ", evaluation.Violations));
        Assert.Equal(evaluation.SoftPenalty, run.Objective);
        Assert.True(run.Objective <= 300);
        Assert.NotEmpty(run.Trajectory);
        Assert.Equal(run.Objective, run.Trajectory[^1].Objective);
    }

    [Fact]
    public void MiniInstance_OptimumNotWorseThanPlanwright()
    {
        var instance = TestData.Mini();
        var cpSat = NrpCpSatModel.Solve(instance, TimeSpan.FromSeconds(20), workers: 1, seed: 1);
        var (model, cells, _) = NrpPlanwrightModel.Build(instance);
        var planwright = Solver.Create(model).WithSeed(1).TerminateAfterSteps(50_000).Solve();

        Assert.True(cpSat.ProvenOptimal);
        Assert.Equal(0, planwright.Score.Hard);
        // The proven optimum is a lower bound for any feasible roster, including ours.
        Assert.True(cpSat.Objective <= -planwright.Score.Soft, $"CP-SAT {cpSat.Objective}, Planwright {-planwright.Score.Soft}");
        Assert.True(NrpVerifier.Evaluate(instance, NrpPlanwrightModel.ToRoster(instance, cells)).IsFeasible);
    }

    [Fact]
    public void InfeasibleInstance_ReportsNotFeasible()
    {
        var instance = TestData.Mini();
        // Nobody may work more than zero minutes, but A and B must work at least 960.
        instance = instance with { Employees = instance.Employees.Select(e => e with { MaxTotalMinutes = 0 }).ToArray() };
        var run = NrpCpSatModel.Solve(instance, TimeSpan.FromSeconds(20), workers: 1, seed: 1);
        Assert.False(run.Feasible);
        Assert.Null(run.Roster);
        Assert.Empty(run.Trajectory);
    }

    [DataFact(1)]
    public void Instance1_Reaches607()
    {
        // 607 is the best known (and proven optimal) value published for Instance1. Reaching exactly that value with a
        // verified roster is outside evidence that the parser, the verifier and this model agree with the benchmark.
        var instance = BenchmarkData.Load(1);
        var run = NrpCpSatModel.Solve(instance, TimeSpan.FromSeconds(60), workers: 8, seed: 1);
        Assert.True(run.Feasible);
        var evaluation = NrpVerifier.Evaluate(instance, run.Roster!);
        Assert.True(evaluation.IsFeasible, string.Join("; ", evaluation.Violations));
        Assert.Equal(607, evaluation.SoftPenalty);
        Assert.Equal(607, run.Objective);
    }
}
