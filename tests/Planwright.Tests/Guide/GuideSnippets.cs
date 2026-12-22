namespace Planwright.Tests.Guide;

public sealed record Worker(string Name, bool Senior);

public sealed class Duty
{
    public required int Day { get; init; }
    public required int Start { get; init; }                // hour of the day
    public required int End { get; init; }
    public bool NeedsSenior { get; init; }
    public bool Locked { get; init; }
    public Worker? Before { get; init; }                    // who had it in the last published plan
    public Worker Worker { get; set; } = null!;             // the planning variable
}

/// <summary>The code of docs/guide.md, in the order of the page. A test compares the two.</summary>
public class GuideSnippets
{
    private static readonly Worker[] workers = [new("Alice", true), new("Ben", false), new("Carol", true), new("David", false)];

    private static Duty[] Duties() => Enumerable.Range(0, 14).Select(day => new Duty
    {
        Day = day, Start = day % 3 == 0 ? 14 : 6, End = day % 3 == 0 ? 22 : 14, NeedsSenior = day % 5 == 0,
        Locked = day < 2, Before = day < 10 ? workers[day % 4] : null, Worker = day < 10 ? workers[day % 4] : null!,
    }).ToArray();

    [Fact]
    public void Rules()
    {
        var duties = Duties();
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers);
        model.Constraints(c =>
        {
            c.ForEach("Senior needed").Where(d => d.NeedsSenior && !d.Worker.Senior).Penalize(HardSoftScore.OfHard(1));
            c.ForEachPair("Overlap", key: d => (d.Worker, d.Day))
                .Where((a, b) => a.Start < b.End && b.Start < a.End)
                .Penalize(HardSoftScore.OfHard(1));
            c.ForEachGroup("At most 40 hours a week", key: d => (d.Worker, Week: d.Day / 7))
                .Penalize(g => HardSoftScore.OfHard(Math.Max(0, g.Members.Sum(d => d.End - d.Start) - 40)));
            c.ForEachGroup("At least three duties", key: d => d.Worker)
                .IncludingKeys(workers)
                .Penalize(g => HardSoftScore.OfSoft(10 * Math.Max(0, 3 - g.Count)));
            c.ForEachGroup("Even workload", key: d => d.Worker).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
            c.ForEachGroup("11 hours of rest", key: d => d.Worker, orderBy: d => (d.Day * 24) + d.Start)
                .Penalize(g =>
                {
                    int broken = 0;
                    for (int i = 1; i < g.Count; i++)
                    {
                        var (earlier, later) = (g.Members[i - 1], g.Members[i]);
                        int rest = ((later.Day - earlier.Day) * 24) + later.Start - earlier.End;
                        broken += rest < 11 ? 1 : 0;
                    }

                    return HardSoftScore.OfHard(broken);
                });
        });
        model.Allow((duty, worker) => worker.Senior || !duty.NeedsSenior);

        var result = Solver.Create(model).WithSeed(1).WithFullAssert().TerminateAfterSteps(500).Solve();

        // 14 duties for four workers: 4, 4, 3 and 3 are the most even split.
        Assert.Equal(HardSoftScore.OfSoft(-50), result.Score);
    }

    [Fact]
    public void Nobody()
    {
        // Five duties on one day for four workers: one stays open.
        var duties = Enumerable.Range(0, 5).Select(_ => new Duty { Day = 0, Start = 6, End = 14 }).ToArray();
        var nobody = new Worker("nobody", Senior: true);
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, [nobody, .. workers])
            .Constraints(c =>
            {
                c.ForEach("Open duty").Where(d => d.Worker == nobody).Penalize(HardSoftScore.OfSoft(1_000));
                c.ForEachPair("Same day", key: d => (d.Worker, d.Day)).Where((a, _) => a.Worker != nobody).Penalize(HardSoftScore.OfHard(1));
            });
        Assert.Equal(HardSoftScore.OfSoft(-1_000), Solver.Create(model).TerminateAfterSteps(5_000).Solve().Score);
    }

    private sealed class RosterCell
    {
        public int Employee { get; init; }
        public int Day { get; init; }
        public string Shift { get; set; } = null!;
    }

    [Fact]
    public void Rows()
    {
        var cells = Enumerable.Range(0, 28).Select(i => new RosterCell { Employee = i / 7, Day = i % 7 }).ToArray();
        var model = PlanningModel.For<RosterCell, string>(cell => cell.Shift, cells, ["off", "day", "night"])
            .Constraints(c => c.ForEachGroup("One night a day", key: x => x.Day)
                .Penalize(g => HardSoftScore.OfHard(Math.Abs(g.Members.Count(x => x.Shift == "night") - 1))));
        model.Sequence(row: cell => cell.Employee, order: cell => cell.Day);
        Assert.Equal(HardSoftScore.Zero, Solver.Create(model).TerminateAfterSteps(5_000).Solve().Score);
    }

    [Fact]
    public void Repair()
    {
        var duties = Duties();
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers)
            .Pin(d => d.Locked)
            .Constraints(c =>
            {
                c.ForEachPair("Same day", key: d => (d.Worker, d.Day)).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("Changed").Where(d => d.Before is not null && d.Worker != d.Before).Penalize(HardSoftScore.OfSoft(5));
            });
        var result = Solver.Create(model)
            .StartFromCurrentValues()
            .TerminateAfter(TimeSpan.FromMilliseconds(200))
            .Solve();
        Assert.Equal(HardSoftScore.Zero, result.Score);
        Assert.All(duties.Where(d => d.Before is not null), d => Assert.Same(d.Before, d.Worker));
    }

    [Fact]
    public void WhyNotAlice()
    {
        var duties = Duties();
        var alice = workers[0];
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers)
            .Constraints(c =>
            {
                c.ForEachPair("Days in a row", key: d => d.Worker).Where((a, b) => Math.Abs(a.Day - b.Day) == 1).Penalize(HardSoftScore.OfHard(1));
                c.ForEachGroup("Even workload", key: d => d.Worker).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
            });
        Assert.Equal(HardSoftScore.OfSoft(-50), Solver.Create(model).TerminateAfterSteps(20_000).Solve().Score);
        var duty = duties.First(d => d.Worker != alice && duties.Any(o => o.Worker == alice && Math.Abs(o.Day - d.Day) == 1));

        var change = model.WhatIf(duty, alice);
        Console.WriteLine(change);                          // the difference, the rules that change, the places that break
        bool possible = change.IsAllowed && !change.IsPinned && change.After.IsFeasible;
        Assert.False(possible);
        Assert.Contains(change.NewMatches, m => m.ConstraintName == "Days in a row" && m.Entities.Contains(duty));

        duty.Worker = alice;
        model.Pin(d => d == duty);
        var around = Solver.Create(model)
            .StartFromCurrentValues()
            .TerminateAfterSteps(20_000)
            .Solve();
        Assert.Same(alice, duty.Worker);
        Assert.Equal(HardSoftScore.OfSoft(-50), around.Score);
    }

    [Fact]
    public void SeveralCores()
    {
        var duties = Duties();
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers)
            .Constraints(c => c.ForEachGroup("Even workload", key: d => d.Worker).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count)));
        var result = Solver.Create(model)
            .WithWorkers(4)
            .TerminateAfterSteps(20_000)            // for each worker
            .Solve();
        Assert.Equal(80_000, result.Steps);
        Assert.Equal(HardSoftScore.OfSoft(-50), result.Score);
    }

    [Fact]
    public async Task WebApplication()
    {
        var duties = Duties();
        var cancellationToken = CancellationToken.None;
        var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers)
            .Constraints(c => c.ForEachGroup("Even workload", key: d => d.Worker).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count)));
        IReadOnlyDictionary<int, string> published = new Dictionary<int, string>();
        var result = await Task.Run(() => Solver.Create(model)
            .TerminateAfter(TimeSpan.FromMilliseconds(200))
            .OnBestSolutionChanged((_, _) => Volatile.Write(ref published, duties.ToDictionary(d => d.Day, d => d.Worker.Name)))
            .Solve(cancellationToken));
        Assert.Equal(SolveStatus.Completed, result.Status);
        Assert.All(duties, d => Assert.Equal(d.Worker.Name, published[d.Day]));
    }
}
