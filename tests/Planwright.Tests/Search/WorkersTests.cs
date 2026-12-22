using System.Collections.Concurrent;
using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class WorkersTests
{
    private static string Plan(RandomModel model) => string.Join(",", model.Cells.Select(c => c.Value.Id));

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    public void StepLimit_GivesTheSameResultEveryTime_AndNoWorseThanOneWorker(int seed)
    {
        (HardSoftScore Score, string Plan) Run(int workers)
        {
            var model = new RandomModel(seed);
            var result = Solver.Create(model.Model).WithSeed(4).WithWorkers(workers).TerminateAfterSteps(3_000).Solve();
            Assert.Equal(3_000L * workers, result.Steps);
            return (result.Score, Plan(model));
        }

        var first = Run(4);
        Assert.Equal(first, Run(4));
        Assert.Equal(first, Run(4));
        Assert.True(first.Score >= Run(1).Score);
    }

    [Fact]
    public void WorkersSearchDifferently()
    {
        // With the same path in every worker, more of them would never help.
        int better = 0;
        for (int seed = 40; seed < 60; seed++)
        {
            var one = Solver.Create(new RandomModel(seed).Model).WithSeed(1).TerminateAfterSteps(60).Solve().Score;
            var many = Solver.Create(new RandomModel(seed).Model).WithSeed(1).WithWorkers(6).TerminateAfterSteps(60).Solve().Score;
            Assert.True(many >= one);
            better += many > one ? 1 : 0;
        }

        Assert.True(better >= 5, $"better on {better} of 20");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void LessThanOneWorker_IsRefused(int workers) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Solver.Create(new SixShifts().Model).WithWorkers(workers));

    [Fact]
    public void Result_IsAboutTheOriginalEntities()
    {
        var model = new RandomModel(35);
        var pinned = model.Cells.Where(c => c.Locked).ToDictionary(c => c, c => c.Value);
        var result = Solver.Create(model.Model).WithWorkers(3).WithFullAssert().TerminateAfterSteps(300).Solve();

        var assigned = TestModels.AllAssigned(model.Cells.Length);
        Assert.Equal(result.Score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
        Assert.Equal(result.Score, result.Explanation.Score);
        Assert.All(result.Explanation.Matches.SelectMany(m => m.Entities), e => Assert.Contains(model.Cells, c => ReferenceEquals(c, e)));
        Assert.All(pinned, p => Assert.Same(p.Value, p.Key.Value));
    }

    private sealed class Tracked
    {
        public static readonly ConcurrentDictionary<int, bool> Threads = new();
        private int _value;
        public Tracked? Original { get; set; }
        public int Id { get; init; }
        public ConcurrentBag<int> SettersOnOriginal { get; } = [];

        public int Value
        {
            get => _value;
            set
            {
                Threads.TryAdd(Environment.CurrentManagedThreadId, true);
                if (ReferenceEquals(this, Original))
                {
                    SettersOnOriginal.Add(Environment.CurrentManagedThreadId);
                }

                _value = value;
            }
        }
    }

    [Fact]
    public void Workers_UseTheirOwnThreadsAndTheirOwnCopies()
    {
        var entities = Enumerable.Range(0, 10).Select(i => new Tracked { Id = i }).ToArray();
        foreach (var entity in entities)
        {
            entity.Original = entity;
        }

        Tracked.Threads.Clear();
        var model = PlanningModel.For<Tracked, int>(t => t.Value, entities, Enumerable.Range(0, 5))
            .Constraints(c => c.ForEachPair("Same", key: t => t.Value).Penalize((a, b) => HardSoftScore.OfSoft(a.Id + b.Id)));
        Solver.Create(model).WithWorkers(4).TerminateAfterSteps(2_000).Solve();

        Assert.Equal(5, Tracked.Threads.Count);         // the caller and four workers
        Assert.All(entities, e => Assert.All(e.SettersOnOriginal, t => Assert.Equal(Environment.CurrentManagedThreadId, t)));
    }

    [Fact]
    public void Callback_RunsOnTheCallingThread_WithTheReportedPlanInTheEntities()
    {
        var model = new RandomModel(36);
        var assigned = TestModels.AllAssigned(model.Cells.Length);
        int caller = Environment.CurrentManagedThreadId;
        var scores = new List<HardSoftScore>();
        var result = Solver.Create(model.Model).WithWorkers(4).TerminateAfterSteps(5_000).OnBestSolutionChanged((score, _) =>
        {
            Assert.Equal(caller, Environment.CurrentManagedThreadId);
            Assert.Equal(score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
            scores.Add(score);
        }).Solve();

        Assert.True(scores.Count >= 2);
        Assert.Equal(scores.Distinct().Order(), scores);        // every report is better than the one before
        Assert.Equal(result.Score, scores[^1]);
    }

    [Fact]
    public void Cancellation_StopsEveryWorker()
    {
        using var cancellation = new CancellationTokenSource();
        var model = new RandomModel(37);
        cancellation.CancelAfter(200);
        var result = Solver.Create(model.Model).WithWorkers(4).TerminateAfterSteps(long.MaxValue).Solve(cancellation.Token);
        Assert.Equal(SolveStatus.Cancelled, result.Status);
        Assert.InRange(result.Elapsed.TotalSeconds, 0.1, 10);
        var assigned = TestModels.AllAssigned(model.Cells.Length);
        Assert.Equal(result.Score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
    }

    [Fact]
    public void TimeLimit_StopsEveryWorker()
    {
        var result = Solver.Create(new RandomModel(38).Model).WithWorkers(4).TerminateAfter(TimeSpan.FromMilliseconds(300)).Solve();
        Assert.Equal(SolveStatus.Completed, result.Status);
        Assert.InRange(result.Elapsed.TotalSeconds, 0.3, 10);
    }

    [Fact]
    public void Target_ReachedByOneWorker_StopsTheOthers()
    {
        var target = Solver.Create(new RandomModel(39).Model).WithSeed(1).TerminateAfterSteps(500).Solve().Score;
        var result = Solver.Create(new RandomModel(39).Model).WithSeed(2).WithWorkers(4)
            .TerminateWhenScoreReaches(target).TerminateAfter(TimeSpan.FromSeconds(60)).Solve();
        Assert.True(result.Score >= target);
        Assert.InRange(result.Elapsed.TotalSeconds, 0, 30);
    }

    [Fact]
    public void FailureInARule_StopsEveryWorkerAndLeavesAWholePlan()
    {
        var six = new SixShifts();
        int calls = 0;
        bool fail = true;
        six.Model.Constraints(c => c.ForEach("Fails").Where(_ => fail && Interlocked.Increment(ref calls) > 5_000
            ? throw new FormatException("rule") : false).Penalize(HardSoftScore.OfSoft(1)));
        var solver = Solver.Create(six.Model).WithWorkers(4).TerminateAfter(TimeSpan.FromSeconds(60));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var exception = Record.Exception(() => solver.Solve());

        Assert.Contains("Fails", exception.Message);
        Assert.IsType<FormatException>(exception.InnerException);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 30);
        fail = false;
        Assert.True(solver.TerminateAfterSteps(100).Solve().Score.IsFeasible);      // usable again
    }

    [Fact]
    public void FailureInTheCallback_StopsEveryWorker()
    {
        int calls = 0;
        var solver = Solver.Create(new RandomModel(36).Model).WithWorkers(4).TerminateAfter(TimeSpan.FromSeconds(60))
            .OnBestSolutionChanged((_, _) => _ = ++calls == 2 ? throw new FormatException("callback") : 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<FormatException>(() => solver.Solve());
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 30);
    }

    private sealed class Wrapper(Cell inner)
    {
        public Val Value
        {
            get => inner.Value;
            set => inner.Value = value;
        }
    }

    [Fact]
    public void VariableStoredOutsideTheEntity_IsRefused()
    {
        // Copies of such an entity would all write to the same place.
        Val[] values = [new(0), new(1), new(2)];
        var cells = Enumerable.Range(0, 4).Select(_ => new Cell { Value = values[1] }).ToArray();
        var model = PlanningModel.For<Wrapper, Val>(w => w.Value, cells.Select(c => new Wrapper(c)), values)
            .Constraints(c => c.ForEachPair("Same", key: w => w.Value).Penalize(HardSoftScore.OfSoft(1)));
        var solver = Solver.Create(model).StartFromCurrentValues().TerminateAfterSteps(100);

        var exception = Assert.Throws<InvalidOperationException>(() => solver.WithWorkers(2).Solve());

        Assert.Contains("WithWorkers", exception.Message);
        Assert.All(cells, c => Assert.Same(values[1], c.Value));
        Assert.Equal(100, solver.WithWorkers(1).Solve().Steps);
    }

    [Fact]
    public void RuleAboutOneParticularObject_IsReported()
    {
        // The copies are other objects, so the rule would silently not apply to them.
        Val[] values = [new(0), new(1)];
        var cells = Enumerable.Range(0, 4).Select(i => new Cell { Day = i }).ToArray();
        var model = PlanningModel.For<Cell, Val>(x => x.Value, cells, values)
            .Constraints(c => c.ForEach("The first one").Where(x => ReferenceEquals(x, cells[0])).Penalize(HardSoftScore.OfSoft(3)));

        var exception = Assert.Throws<InvalidOperationException>(() => Solver.Create(model).WithWorkers(2).TerminateAfterSteps(100).Solve());

        Assert.Contains("copies", exception.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Stress_RepairWithAllowedValues(int seed)
    {
        var random = new Random(seed);
        var model = new RandomModel(2_000 + seed);
        var allowed = model.Cells.Select(_ => model.Values.Where(_ => random.Next(3) > 0).DefaultIfEmpty(model.Values[0]).ToHashSet()).ToArray();
        var indexOf = Enumerable.Range(0, model.Cells.Length).ToDictionary(i => model.Cells[i], i => i);
        var solver = Solver.Create(model.Model.Allow((c, v) => allowed[indexOf[c]].Contains(v)))
            .StartFromCurrentValues().WithSeed((ulong)seed).WithWorkers(3).WithFullAssert();
        var start = solver.TerminateAfterSteps(0).Solve().Score;

        var result = solver.TerminateAfterSteps(300).Solve();

        Assert.True(result.Score >= start);
        Assert.All(model.Cells.Where(c => !c.Locked), c => Assert.Contains(c.Value, allowed[indexOf[c]]));
    }

    [Fact]
    public void UnimprovedLimit_CountsPerWorker()
    {
        var result = Solver.Create(new SixShifts().Model).WithWorkers(3).TerminateAfterUnimprovedSteps(200).Solve();
        Assert.True(result.Steps >= 600);
        Assert.Equal(SolveStatus.Completed, result.Status);
    }
}
