using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class AcceptorTests
{
    private static Acceptor Of(string kind) => kind switch
    {
        "tabu" => Acceptor.Tabu(),
        "sa" => Acceptor.SimulatedAnnealing(),
        "la" => Acceptor.LateAcceptance(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory]
    [InlineData("tabu")]
    [InlineData("sa")]
    [InlineData("la")]
    public void Acceptor_FindsBruteForceOptimum(string kind)
    {
        var optimum = new SixShifts().BruteForceOptimum();
        var result = Solver.Create(new SixShifts().Model).WithSeed(1).WithAcceptor(Of(kind))
            .TerminateAfterSteps(50_000).TerminateWhenScoreReaches(optimum).Solve();
        Assert.Equal(optimum, result.Score);
    }

    [Theory]
    [InlineData("tabu")]
    [InlineData("sa")]
    [InlineData("la")]
    public void Acceptor_Deterministic(string kind)
    {
        (string, HardSoftScore) Run()
        {
            var model = new RandomModel(41);
            var result = Solver.Create(model.Model).WithSeed(11).WithAcceptor(Of(kind)).TerminateAfterSteps(1_500).Solve();
            return (string.Join(",", model.Cells.Select(c => c.Value.Id)), result.Score);
        }

        Assert.Equal(Run(), Run());
    }

    [Theory]
    [InlineData("tabu")]
    [InlineData("sa")]
    public void Acceptor_FullAssert_NoCorruption(string kind)
    {
        var result = Solver.Create(new RandomModel(42).Model).WithSeed(4).WithAcceptor(Of(kind)).WithFullAssert()
            .TerminateAfterSteps(300).Solve();
        Assert.Equal(300, result.Steps);
    }

    [Fact]
    public void Acceptor_InvalidParameters_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.Tabu(tenure: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.Tabu(candidates: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.SimulatedAnnealing(startTemperature: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.SimulatedAnnealing(startTemperature: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.SimulatedAnnealing(endTemperature: 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.SimulatedAnnealing(startTemperature: 1, endTemperature: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.SimulatedAnnealing(hardWeight: 0));
    }

    [Fact]
    public void SimulatedAnnealing_TemperatureFollowsProgress()
    {
        Assert.Equal(100.0, SimulatedAnnealingAcceptor.Temperature(100, 0.01, 0.0), 9);
        Assert.Equal(1.0, SimulatedAnnealingAcceptor.Temperature(100, 0.01, 0.5), 9);     // geometric: sqrt(100 × 0.01)
        Assert.Equal(0.01, SimulatedAnnealingAcceptor.Temperature(100, 0.01, 1.0), 9);
        Assert.Equal(0.01, SimulatedAnnealingAcceptor.Temperature(100, 0.01, 7.0), 9);    // clamped
    }

    [Fact]
    public void SimulatedAnnealing_WithTimeLimit_ReachesOptimum()
    {
        var optimum = new SixShifts().BruteForceOptimum();
        var result = Solver.Create(new SixShifts().Model).WithSeed(1).WithAcceptor(Acceptor.SimulatedAnnealing())
            .TerminateAfter(TimeSpan.FromMilliseconds(500)).Solve();
        Assert.Equal(optimum, result.Score);
    }

    [Fact]
    public void SimulatedAnnealing_WithoutTimeOrStepLimit_StillSearches()
    {
        // No progress to follow: the schedule repeats in cycles instead.
        var optimum = new SixShifts().BruteForceOptimum();
        var result = Solver.Create(new SixShifts().Model).WithSeed(1).WithAcceptor(Acceptor.SimulatedAnnealing())
            .TerminateWhenScoreReaches(optimum).TerminateAfterUnimprovedSteps(3_000_000).Solve();
        Assert.Equal(optimum, result.Score);
    }

    [Fact]
    public void Tabu_AllCandidatesTabu_StillProgressesOrStops()
    {
        var a = new Emp("A");
        var b = new Emp("B");
        Shift[] shifts = [new(), new()];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a, b])
            .Constraints(c => c.ForEachGroup("Load", key: s => s.Employee).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count)));
        var result = Solver.Create(model).WithAcceptor(Acceptor.Tabu(tenure: 100, candidates: 4))
            .TerminateAfterSteps(1_000).Solve();
        Assert.Equal(1_000, result.Steps);
        Assert.Equal(HardSoftScore.OfSoft(-2), result.Score);
    }

    [Fact]
    public void Tabu_EscapesLocalOptimum_ThatStrictHillClimbingCannot()
    {
        // The barrier model has no non-worsening single move; tabu search takes the best non-tabu move even if worse.
        var optimum = BarrierModel.BruteForceOptimum();
        var hill = Solver.Create(new BarrierModel(sequence: false).Model).StartFromCurrentValues()
            .WithAcceptor(Acceptor.LateAcceptance(1)).TerminateAfterSteps(20_000).Solve();
        Assert.Equal(HardSoftScore.Zero, hill.Score);

        var tabu = Solver.Create(new BarrierModel(sequence: false).Model).StartFromCurrentValues().WithSeed(1)
            .WithAcceptor(Acceptor.Tabu()).TerminateAfterSteps(20_000).TerminateWhenScoreReaches(optimum).Solve();
        Assert.True(tabu.Score > HardSoftScore.Zero, tabu.Score.ToString());
    }

    [Fact]
    public void Tabu_CancelledInsideAStep_StopsWithoutFinishingIt()
    {
        // One step samples 200,000 moves. The token is cancelled while the first step is under way.
        using var cts = new CancellationTokenSource();
        var a = new Emp("A");
        var b = new Emp("B");
        Shift[] shifts = [new() { Day = 1 }, new() { Day = 2 }];
        int evaluations = 0;
        int afterCancel = 0;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a, b])
            .Constraints(c => c.ForEach("Counts").Penalize(s =>
            {
                afterCancel += cts.IsCancellationRequested ? 1 : 0;
                if (++evaluations == 1_000)
                {
                    cts.Cancel();
                }

                return HardSoftScore.OfSoft(s.Employee == a ? 1 : 2);
            }));

        var result = Solver.Create(model).WithAcceptor(Acceptor.Tabu(candidates: 200_000)).TerminateAfterSteps(3).Solve(cts.Token);

        Assert.Equal(SolveStatus.Cancelled, result.Status);
        Assert.Equal(0, result.Steps);
        Assert.True(afterCancel < 200, $"{afterCancel} evaluations after the cancellation");
        Assert.Equal(HardSoftScore.OfSoft(-2), result.Score);
        Assert.All(shifts, s => Assert.Same(a, s.Employee));
    }

    [Fact]
    public void Tabu_TimeLimitInsideAStep_StopsWithoutFinishingIt()
    {
        // One step of 500 moves at 1 ms or more each takes at least half a second; the limit is 50 ms. The rule is slow
        // only once the search has started, so that the limit does not already pass during construction.
        bool searching = false;
        var a = new Emp("A");
        var b = new Emp("B");
        Shift[] shifts = [new() { Day = 1 }, new() { Day = 2 }];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a, b])
            .Constraints(c => c.ForEach("Slow").Penalize(s =>
            {
                Thread.Sleep(searching ? 1 : 0);
                return HardSoftScore.OfSoft(s.Employee == a ? 1 : 2);
            }));

        var result = Solver.Create(model).WithAcceptor(Acceptor.Tabu(candidates: 500))
            .OnBestSolutionChanged((_, _) => searching = true)
            .TerminateAfter(TimeSpan.FromMilliseconds(50)).TerminateAfterSteps(1).Solve();

        Assert.Equal(SolveStatus.Completed, result.Status);
        Assert.Equal(0, result.Steps);
        Assert.Equal(HardSoftScore.OfSoft(-2), result.Score);
    }

    [Fact]
    public void SearchProgress_StepLimitDecidesWheneverItIsSet()
    {
        // The clock must not steer a step-limited run, or the same seed would give different results.
        Assert.Equal(0.1, Solver.SearchProgress(timeShare: 0.9, stepShare: 0.1));
        Assert.Equal(0.3, Solver.SearchProgress(timeShare: null, stepShare: 0.3));
        Assert.Equal(0.9, Solver.SearchProgress(timeShare: 0.9, stepShare: null));
        Assert.Null(Solver.SearchProgress(timeShare: null, stepShare: null));
    }

    [Fact]
    public void SimulatedAnnealing_StepLimitWithATimeLimit_SameResultAsStepLimitAlone()
    {
        (string, HardSoftScore) Run(bool withTimeLimit)
        {
            var model = new RandomModel(41);
            var solver = Solver.Create(model.Model).WithSeed(11).WithAcceptor(Acceptor.SimulatedAnnealing()).TerminateAfterSteps(20_000);
            if (withTimeLimit)
            {
                solver.TerminateAfter(TimeSpan.FromMinutes(10));
            }

            var result = solver.Solve();
            return (string.Join(",", model.Cells.Select(c => c.Value.Id)), result.Score);
        }

        Assert.Equal(Run(withTimeLimit: false), Run(withTimeLimit: true));
    }
}
