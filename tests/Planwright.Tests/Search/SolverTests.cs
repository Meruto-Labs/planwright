using System.Diagnostics;
using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

/// <summary>Six shifts on days [1,1,2,2,3,3], three employees; small enough to enumerate all 729 assignments.</summary>
internal sealed class SixShifts
{
    public Emp[] Employees { get; } = [new("A"), new("B"), new("C")];
    public Shift[] Shifts { get; }
    public PlanningModel<Shift, Emp> Model { get; }

    public SixShifts()
    {
        string[] skills = ["A", "", "B", "", "", "C"];
        Shifts = Enumerable.Range(0, 6).Select(i => new Shift { Day = 1 + (i / 2), Skill = skills[i] }).ToArray();
        var employees = Employees;
        Model = PlanningModel.For<Shift, Emp>(s => s.Employee, Shifts, Employees)
            .Constraints(c =>
            {
                c.ForEach("Skill").Where(s => s.Skill != "" && s.Skill != s.Employee.Name).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Same day", key: s => s.Employee).Where((a, b) => a.Day == b.Day).Penalize(HardSoftScore.OfHard(1));
                c.ForEachGroup("Load squared", key: s => s.Employee).IncludingKeys(employees)
                    .Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
                c.ForEach("Prefers C late").Where(s => s.Employee.Name == "C").Reward(s => HardSoftScore.OfSoft(s.Day));
            });
    }

    public HardSoftScore BruteForceOptimum()
    {
        var snap = Model.Snapshot();
        var assigned = TestModels.AllAssigned(6);
        HardSoftScore best = default;
        for (int code = 0; code < 729; code++)
        {
            int rest = code;
            foreach (var shift in Shifts)
            {
                shift.Employee = Employees[rest % 3];
                rest /= 3;
            }

            var score = ScratchEvaluator.Total(snap.Constraints, snap.Entities, assigned);
            if (code == 0 || score > best)
            {
                best = score;
            }
        }

        return best;
    }

    public string Assignment() => string.Concat(Shifts.Select(s => s.Employee.Name));
}

public class SolverTests
{
    [Fact]
    public void Solve_NoTermination_Throws() =>
        Assert.Throws<InvalidOperationException>(() => Solver.Create(new TinyRoster().Model).Solve());

    [Fact]
    public void Solve_EmptyEntities_ReturnsZeroScore()
    {
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, [], [new Emp("A")]).WithAnyConstraint();
        var result = Solver.Create(model).TerminateAfterSteps(100).Solve();
        Assert.Equal(HardSoftScore.Zero, result.Score);
        Assert.Equal(SolveStatus.Completed, result.Status);
        Assert.Equal(0, result.Steps);
    }

    [Fact]
    public void Solve_AllPinned_ReturnsCurrentScore_NoSteps()
    {
        var a = new Emp("A");
        var b = new Emp("B");
        Shift[] shifts = [new() { Locked = true, Employee = b }, new() { Locked = true, Employee = a }];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a, b]).Pin(s => s.Locked)
            .Constraints(c => c.ForEach("Not B").Where(s => s.Employee == b).Penalize(HardSoftScore.OfHard(1)));
        var result = Solver.Create(model).TerminateAfterSteps(100).Solve();
        Assert.Equal(HardSoftScore.OfHard(-1), result.Score);
        Assert.Equal(0, result.Steps);
        Assert.Same(b, shifts[0].Employee);
    }

    [Fact]
    public void Solve_NeverWorseThanConstruction_UsuallyBetter()
    {
        // TinyRoster's greedy construction is already optimal, so seeded random models are used instead.
        // Late acceptance never ends below its starting score; a start that is a strict local optimum stays put.
        int better = 0;
        var log = new List<string>();
        for (int seed = 20; seed < 30; seed++)
        {
            var reference = new RandomModel(seed);
            var director = new ScoreDirector<Cell, Val>(reference.Snapshot);
            ConstructionHeuristic.Run(director, reference.Snapshot.Pinned, CancellationToken.None);

            var result = Solver.Create(new RandomModel(seed).Model).WithSeed(1).TerminateAfterSteps(5_000).Solve();
            Assert.True(result.Score >= director.Score);
            better += result.Score > director.Score ? 1 : 0;
            log.Add($"{seed}: {director.Score} -> {result.Score}");
        }

        Assert.True(better >= 7, string.Join("; ", log));
    }

    [Fact]
    public void Solve_FindsBruteForceOptimum()
    {
        var optimum = new SixShifts().BruteForceOptimum();
        var result = Solver.Create(new SixShifts().Model).WithSeed(1).TerminateAfterSteps(20_000).Solve();
        Assert.Equal(optimum, result.Score);
        Assert.True(optimum.IsFeasible);
    }

    [Fact]
    public void Solve_SameSeedAndStepLimit_IdenticalAssignments()
    {
        static (string, HardSoftScore, long) Run(ulong seed)
        {
            var model = new RandomModel(21);
            var result = Solver.Create(PlanningModelOf(model)).WithSeed(seed).TerminateAfterSteps(5_000).Solve();
            return (string.Join(",", model.Cells.Select(c => c.Value.Id)), result.Score, result.Steps);
        }

        Assert.Equal(Run(7), Run(7));
        Assert.NotEqual(Run(7).Item1, Run(8).Item1);
    }

    [Fact]
    public void SolveTwice_SameSeed_SameResult()
    {
        var six = new SixShifts();
        var solver = Solver.Create(six.Model).WithSeed(3).TerminateAfterSteps(300);
        var first = solver.Solve();
        string firstAssignment = six.Assignment();
        var second = solver.Solve();
        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Steps, second.Steps);
        Assert.Equal(firstAssignment, six.Assignment());
    }

    [Fact]
    public void SingleValueRange_TerminatesWithoutSpinning()
    {
        var a = new Emp("A");
        Shift[] shifts = [new(), new(), new()];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a]).WithAnyConstraint();
        var watch = Stopwatch.StartNew();
        var result = Solver.Create(model).TerminateAfter(TimeSpan.FromMinutes(10)).Solve();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
        Assert.Equal(0, result.Steps);
        Assert.Equal(HardSoftScore.OfSoft(-3), result.Score);
        Assert.All(shifts, s => Assert.Same(a, s.Employee));
    }

    [Fact]
    public void TerminateAfterSteps_ExactStepCount()
    {
        var result = Solver.Create(new SixShifts().Model).TerminateAfterSteps(1234).Solve();
        Assert.Equal(1234, result.Steps);
        Assert.Equal(SolveStatus.Completed, result.Status);
    }

    [Fact]
    public void TerminateAfterUnimprovedSteps_Stops()
    {
        var result = Solver.Create(new SixShifts().Model).TerminateAfterUnimprovedSteps(500).Solve();
        Assert.True(result.Steps >= 500);
        Assert.True(result.Steps < 1_000_000);
    }

    [Fact]
    public void TerminateWhenScoreReaches_StopsEarly()
    {
        var optimum = new SixShifts().BruteForceOptimum();
        var result = Solver.Create(new SixShifts().Model).WithSeed(1)
            .TerminateWhenScoreReaches(optimum).TerminateAfterSteps(1_000_000).Solve();
        Assert.Equal(optimum, result.Score);
        Assert.True(result.Steps < 1_000_000);
    }

    [Fact]
    public void TerminateAfter_TimeLimit_Respected()
    {
        var result = Solver.Create(new SixShifts().Model).TerminateAfter(TimeSpan.FromMilliseconds(200)).Solve();
        Assert.True(result.Elapsed >= TimeSpan.FromMilliseconds(200));
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(2));
        Assert.True(result.Steps > 0);
    }

    [Fact]
    public void Terminations_InvalidArguments_Throw()
    {
        var solver = Solver.Create(new SixShifts().Model);
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.TerminateAfter(TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.TerminateAfterSteps(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.TerminateAfterUnimprovedSteps(0));
    }

    [Fact]
    public void Cancellation_ReturnsBestSoFar_StatusCancelled()
    {
        var six = new SixShifts();
        using var cts = new CancellationTokenSource();
        long improvements = 0;
        var result = Solver.Create(six.Model).WithSeed(1)
            .OnBestSolutionChanged((_, _) =>
            {
                if (++improvements == 2)
                {
                    cts.Cancel();
                }
            })
            .TerminateAfter(TimeSpan.FromMinutes(10)).Solve(cts.Token);
        Assert.Equal(SolveStatus.Cancelled, result.Status);
        var snap = six.Model.Snapshot();
        Assert.Equal(result.Score, ScratchEvaluator.Total(snap.Constraints, snap.Entities, TestModels.AllAssigned(6)));
    }

    [Fact]
    public void EntitiesHoldBestSolutionOnReturn()
    {
        var model = new RandomModel(22);
        var result = Solver.Create(PlanningModelOf(model)).WithSeed(5).TerminateAfterSteps(3_000).Solve();
        var assigned = TestModels.AllAssigned(model.Cells.Length);
        Assert.Equal(result.Score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
    }

    [Fact]
    public void OnBestSolutionChanged_ScoresStrictlyIncrease()
    {
        var scores = new List<HardSoftScore>();
        var result = Solver.Create(PlanningModelOf(new RandomModel(23))).WithSeed(5)
            .OnBestSolutionChanged((score, elapsed) =>
            {
                Assert.True(elapsed >= TimeSpan.Zero);
                scores.Add(score);
            })
            .TerminateAfterSteps(3_000).Solve();
        Assert.True(scores.Count >= 2);
        for (int i = 1; i < scores.Count; i++)
        {
            Assert.True(scores[i] > scores[i - 1]);
        }

        Assert.Equal(result.Score, scores[^1]);
    }

    [Fact]
    public void OnBestSolutionChanged_EntitiesHoldTheReportedPlan()
    {
        // The callback is the place to copy a plan while the search goes on.
        var model = new RandomModel(23);
        var assigned = TestModels.AllAssigned(model.Cells.Length);
        int calls = 0;
        Solver.Create(model.Model).WithSeed(5).WithAcceptor(Acceptor.SimulatedAnnealing())
            .OnBestSolutionChanged((score, _) =>
            {
                calls++;
                Assert.Equal(score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
            })
            .TerminateAfterSteps(3_000).Solve();
        Assert.True(calls >= 2);
    }

    [Fact]
    public void Solve_WhileTheSameSolverIsRunning_Throws()
    {
        var solver = Solver.Create(new SixShifts().Model).TerminateAfterSteps(100);
        InvalidOperationException? nested = null;
        solver.OnBestSolutionChanged((_, _) =>
        {
            if (nested is null)
            {
                nested = new InvalidOperationException("not refused");
                nested = Record.Exception(() => solver.Solve()) as InvalidOperationException;
            }
        });

        var result = solver.Solve();

        Assert.Contains("already running", nested?.Message);
        Assert.Equal(100, result.Steps);
        Assert.Equal(100, solver.Solve().Steps);        // usable again afterwards
    }

    [Fact]
    public void Solve_AfterAFailure_CanBeCalledAgain()
    {
        var six = new SixShifts();
        bool fail = true;
        var solver = Solver.Create(six.Model).TerminateAfterSteps(10)
            .OnBestSolutionChanged((_, _) => _ = fail ? throw new FormatException("callback") : 0);
        Assert.Throws<FormatException>(() => solver.Solve());
        fail = false;
        Assert.Equal(10, solver.Solve().Steps);
    }

    [Fact]
    public void FullAssert_PassesOnPureModel()
    {
        var result = Solver.Create(PlanningModelOf(new RandomModel(24))).WithSeed(9).WithFullAssert()
            .TerminateAfterSteps(2_000).Solve();
        Assert.Equal(2_000, result.Steps);
    }

    [Fact]
    public void FullAssert_ImpureConstraint_ThrowsScoreCorruption()
    {
        var t = new TinyRoster();
        long calls = 0;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEach("Impure").Penalize(_ => HardSoftScore.OfSoft(++calls % 5)));
        var ex = Assert.Throws<ScoreCorruptionException>(() =>
            Solver.Create(model).WithFullAssert().TerminateAfterSteps(1_000).Solve());
        Assert.Equal("Impure", ex.ConstraintName);
    }

    [Fact]
    public void ConstraintThrowsMidSearch_EntitiesRestoredToBest()
    {
        var six = new SixShifts();
        long evaluations = 0;
        string bestSeen = "";
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, six.Shifts, six.Employees)
            .Constraints(c =>
            {
                c.ForEachGroup("Load squared", key: s => s.Employee).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
                c.ForEach("Fails later").Where(_ => ++evaluations > 400 ? throw new FormatException("late") : false)
                    .Penalize(HardSoftScore.OfSoft(1));
            });
        var solver = Solver.Create(model).WithSeed(2).TerminateAfterSteps(100_000)
            .OnBestSolutionChanged((_, _) => bestSeen = six.Assignment());

        var ex = Assert.Throws<InvalidOperationException>(() => solver.Solve());
        Assert.Contains("Fails later", ex.Message);
        Assert.NotEqual("", bestSeen);
        Assert.Equal(bestSeen, six.Assignment());
    }

    [Fact]
    public void BlockMoves_EscapeMinRunBarrier()
    {
        // Two rows × eight days, values Off/Work. Hard: exactly one row works each day; work runs have even length.
        // Soft: one point per working cell that matches the target (row 0 works days 2,3,6,7; row 1 the rest).
        // Start from the opposite roster. Every single change or swap breaks a hard rule, so strict hill climbing
        // cannot leave it; swapping an aligned two-day block between the rows keeps it feasible.
        var optimum = BarrierModel.BruteForceOptimum();
        Assert.Equal(HardSoftScore.OfSoft(8), optimum);

        var with = new BarrierModel(sequence: true);
        var withResult = Solver.Create(with.Model).StartFromCurrentValues().WithSeed(1).WithAcceptor(Acceptor.LateAcceptance(1))
            .TerminateAfterSteps(20_000).Solve();
        Assert.Equal(optimum, withResult.Score);

        var without = new BarrierModel(sequence: false);
        var withoutResult = Solver.Create(without.Model).StartFromCurrentValues().WithSeed(1).WithAcceptor(Acceptor.LateAcceptance(1))
            .TerminateAfterSteps(20_000).Solve();
        Assert.Equal(HardSoftScore.Zero, withoutResult.Score);
    }

    [Fact]
    public void LateAcceptance_InvalidHistory_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Acceptor.LateAcceptance(0));

    private static PlanningModel<Cell, Val> PlanningModelOf(RandomModel model) => model.Model;
}

internal sealed class BarrierModel
{
    private static readonly Val Off = new(0), Work = new(1);

    public Cell[] Cells { get; }
    public PlanningModel<Cell, Val> Model { get; }

    public BarrierModel(bool sequence)
    {
        // Start: row 0 works days 0,1,4,5 — the opposite of the target.
        Cells = Enumerable.Range(0, 16).Select(i => new Cell
        {
            Row = i / 8, Day = i % 8,
            Value = ((i % 8) / 2 % 2 == 0) == (i / 8 == 0) ? Work : Off,
        }).ToArray();
        Model = PlanningModel.For<Cell, Val>(c => c.Value, Cells, [Off, Work]);
        if (sequence)
        {
            Model.Sequence(c => c.Row, c => c.Day);
        }

        Model.Constraints(c =>
        {
            c.ForEachGroup("One per day", key: x => x.Day)
                .Penalize(g => HardSoftScore.OfHard(Math.Abs(g.Members.Count(m => m.Value == Work) - 1)));
            c.ForEachGroup("Even runs", key: x => x.Row, orderBy: x => x.Day)
                .Penalize(g => HardSoftScore.OfHard(g.Runs(m => m.Value == Work).Count(r => r.Length % 2 == 1)));
            c.ForEach("Target").Where(x => x.Value == Work && ((x.Day / 2 % 2 == 1) == (x.Row == 0)))
                .Reward(HardSoftScore.OfSoft(1));
        });
    }

    public static HardSoftScore BruteForceOptimum()
    {
        var model = new BarrierModel(sequence: false);
        var snap = model.Model.Snapshot();
        var assigned = TestModels.AllAssigned(16);
        HardSoftScore best = default;
        for (int code = 0; code < 1 << 16; code++)
        {
            for (int i = 0; i < 16; i++)
            {
                model.Cells[i].Value = (code >> i & 1) == 1 ? Work : Off;
            }

            var score = ScratchEvaluator.Total(snap.Constraints, snap.Entities, assigned);
            if (code == 0 || score > best)
            {
                best = score;
            }
        }

        return best;
    }
}
