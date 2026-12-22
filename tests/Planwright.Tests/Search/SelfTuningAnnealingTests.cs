using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class SelfTuningAnnealingTests
{
    private sealed class Customer
    {
        public int Id { get; init; }
        public int Load { get; init; }
        public int[] Cost { get; init; } = [];
        public int Depot { get; set; }
    }

    /// <summary>Customers go to depots of limited capacity, as cheaply as possible; <paramref name="scale"/> changes only the units.</summary>
    private static (Customer[] Customers, PlanningModel<Customer, int> Model) Depots(int scale = 1)
    {
        var random = new Random(4);
        var customers = Enumerable.Range(0, 60).Select(i => new Customer
        {
            Id = i, Load = 5 + random.Next(20), Cost = Enumerable.Range(0, 6).Select(_ => 10 + random.Next(500)).ToArray(),
        }).ToArray();
        int capacity = (int)(customers.Sum(c => c.Load) / 0.95 / 6);
        return (customers, PlanningModel.For<Customer, int>(c => c.Depot, customers, Enumerable.Range(0, 6)).Constraints(c =>
        {
            c.ForEach("Cost").Penalize(x => HardSoftScore.OfSoft((long)x.Cost[x.Depot] * scale));
            c.ForEachGroup("Capacity", key: x => x.Depot)
                .Penalize(g => HardSoftScore.OfHard(scale * Math.Max(0, g.Members.Sum(m => m.Load) - capacity)));
        }));
    }

    private static string Run(PlanningModel<Customer, int> model, Customer[] customers, Action<Solver<Customer, int>> configure)
    {
        var solver = Solver.Create(model).WithSeed(3);
        configure(solver);
        solver.Solve();
        return string.Join(",", customers.Select(c => c.Depot));
    }

    private static string Run(Action<Solver<Customer, int>> configure, int scale = 1)
    {
        var (customers, model) = Depots(scale);
        return Run(model, customers, configure);
    }

    /// <summary>A graph with 80 nodes that can be coloured with 20 colours, but not by going downhill only.</summary>
    private static HardSoftScore Colour(int seed, Acceptor? acceptor)
    {
        var random = new Random(8);
        var nodes = Enumerable.Range(0, 80).Select(i => new Customer { Id = i }).ToArray();
        var edge = new bool[80, 80];
        for (int i = 0; i < 80; i++)
        {
            for (int j = 0; j < i; j++)
            {
                edge[i, j] = edge[j, i] = random.NextDouble() < 0.7;
            }
        }

        var model = PlanningModel.For<Customer, int>(n => n.Depot, nodes, Enumerable.Range(0, 20)).Constraints(c =>
            c.ForEachPair("Edge", key: n => n.Depot).Where((a, b) => edge[a.Id, b.Id]).Penalize(HardSoftScore.OfHard(1)));
        var solver = Solver.Create(model).WithSeed((ulong)seed).TerminateAfterSteps(60_000);
        return (acceptor is null ? solver : solver.WithAcceptor(acceptor)).Solve().Score;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Default_BeatsLateAcceptance_WhereWorseMovesAreNeeded(int seed) =>
        Assert.True(Colour(seed, null) > Colour(seed, Acceptor.LateAcceptance()));

    private sealed class Cell
    {
        public int Employee { get; init; }
        public int Day { get; init; }
        public int Wish { get; init; }
        public int Weight { get; init; }
        public int Shift { get; set; }          // 0 is a day off, 1 early, 2 late
    }

    /// <summary>Nine employees, three weeks, three people on every shift, and rules for work stretches that leave little room.</summary>
    private static PlanningModel<Cell, int> TightRoster()
    {
        var random = new Random(3);
        var cells = Enumerable.Range(0, 9 * 21).Select(i => new Cell
        {
            Employee = i / 21, Day = i % 21, Weight = random.Next(4) == 0 ? 100 : 1, Wish = random.Next(3),
        }).ToArray();
        return PlanningModel.For<Cell, int>(x => x.Shift, cells, [0, 1, 2]).Sequence(x => x.Employee, x => x.Day).Constraints(c =>
        {
            c.ForEachGroup("Three per shift", key: x => (x.Day, x.Shift))
                .IncludingKeys(Enumerable.Range(0, 21).SelectMany(d => new[] { (d, 1), (d, 2) }))
                .Penalize(g => HardSoftScore.OfHard(g.Key.Shift == 0 ? 0 : Math.Abs(g.Count - 3)));
            c.ForEachGroup("Stretches", key: x => x.Employee, orderBy: x => x.Day).Penalize(g =>
            {
                long broken = 0;
                foreach (var work in g.Runs(x => x.Shift != 0))
                {
                    broken += Math.Max(0, work.Length - 5) + Math.Max(0, 2 - work.Length);
                }

                foreach (var rest in g.Runs(x => x.Shift == 0))
                {
                    broken += Math.Max(0, 2 - rest.Length);
                }

                for (int i = 1; i < g.Count; i++)
                {
                    broken += g.Members[i - 1].Shift == 2 && g.Members[i].Shift == 1 ? 1 : 0;
                }

                return HardSoftScore.OfHard(broken);
            });
            c.ForEach("Wish").Where(x => x.Shift != x.Wish).Penalize(x => HardSoftScore.OfSoft(x.Weight));
        });
    }

    [Fact]
    public void Default_FindsAFeasiblePlan_WhenTheHardRulesAreTight()
    {
        // Cooling while a hard rule is still broken freezes the search in a plan that cannot be used.
        int feasible = 0;
        Parallel.For(1, 11, seed =>
        {
            if (Solver.Create(TightRoster()).WithSeed((ulong)seed).TerminateAfterSteps(100_000).Solve().Score.IsFeasible)
            {
                Interlocked.Increment(ref feasible);
            }
        });
        Assert.True(feasible >= 8, $"{feasible} of 10 seeds are feasible");
    }

    [Fact]
    public void Default_WithAStepLimit_IsSelfTuningAnnealing() =>
        Assert.Equal(Run(s => s.WithAcceptor(Acceptor.SelfTuningAnnealing()).TerminateAfterSteps(5_000)), Run(s => s.TerminateAfterSteps(5_000)));

    [Theory]
    [InlineData(100)]
    [InlineData(1_000_000)]
    public void UnitsOfTheScore_DoNotMatter(int scale) =>
        Assert.Equal(Run(s => s.TerminateAfterSteps(20_000)), Run(s => s.TerminateAfterSteps(20_000), scale));

    [Fact]
    public void Default_IsLateAcceptance_WhenATargetOrAStreakEndsTheSearch()
    {
        Action<Solver<Customer, int>>[] openEnds =
        [
            s => s.TerminateAfterUnimprovedSteps(3_000),
            s => s.TerminateAfterUnimprovedSteps(3_000).TerminateAfterSteps(20_000),
            s => s.TerminateWhenScoreReaches(HardSoftScore.OfSoft(-1)).TerminateAfterSteps(20_000),
        ];
        Assert.All(openEnds, end => Assert.Equal(
            Run(s =>
            {
                s.WithAcceptor(Acceptor.LateAcceptance());
                end(s);
            }), Run(end)));
    }

    [Fact]
    public void Result_IsTheSameOnEveryPlatform()
    {
        // Recorded once; CI repeats it on Linux and Windows and on every .NET version.
        var (customers, model) = Depots();
        var result = Solver.Create(model).WithSeed(3).TerminateAfterSteps(50_000).Solve();
        string plan = string.Join("", customers.Select(c => c.Depot));
        Assert.Equal(HardSoftScore.OfSoft(-5594), result.Score);
        Assert.True(plan == "325252130032443202100314031421334451045311025234050045355110", plan);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(60)]
    [InlineData(1_500)]
    public void ShortRuns_NeverEndBelowTheStart(int steps)
    {
        var (_, model) = Depots();
        var start = Solver.Create(model).TerminateAfterSteps(0).Solve().Score;
        var result = Solver.Create(model).WithFullAssert().TerminateAfterSteps(steps).Solve();
        Assert.True(result.Score >= start);
        Assert.Equal(steps, result.Steps);
    }

    [Fact]
    public void ALimitThatIsNeverReached_DoesNotSpoilTheResult()
    {
        // "Run until cancelled" is written with a huge limit. The search must not wait for the end of that before it cools.
        var (_, model) = Depots();
        var planned = Solver.Create(model).WithSeed(3).TerminateAfterSteps(100_000).Solve().Score;
        using var cancellation = new CancellationTokenSource();
        long seen = 0;
        var watched = Solver.Create(model.Constraints(c => c.ForEach("Counter").Where(_ =>
        {
            if (++seen > 400_000)
            {
                cancellation.Cancel();
            }

            return false;
        }).Penalize(HardSoftScore.OfSoft(1))));

        var cancelled = watched.WithSeed(3).TerminateAfterSteps(long.MaxValue).Solve(cancellation.Token);

        Assert.Equal(SolveStatus.Cancelled, cancelled.Status);
        Assert.True(cancelled.Score.IsFeasible);
        Assert.True(cancelled.Score.Soft >= planned.Soft * 1.03, $"{cancelled.Score} after {cancelled.Steps} steps against {planned}");
    }

    [Fact]
    public void WithoutAnyLimit_ItStillReachesATarget()
    {
        var (_, model) = Depots();
        var target = Solver.Create(model).WithSeed(1).TerminateAfterSteps(3_000).Solve().Score;
        var result = Solver.Create(model).WithSeed(2).WithAcceptor(Acceptor.SelfTuningAnnealing())
            .TerminateWhenScoreReaches(target).TerminateAfter(TimeSpan.FromSeconds(60)).Solve();
        Assert.True(result.Score >= target);
    }

    [Fact]
    public void TimeLimit_IsKept()
    {
        var (_, model) = Depots();
        var result = Solver.Create(model).TerminateAfter(TimeSpan.FromMilliseconds(300)).Solve();
        Assert.True(result.Score.IsFeasible);
        Assert.InRange(result.Elapsed.TotalMilliseconds, 300, 3_000);
    }

    [Fact]
    public void Repair_WithACapacityViolation_KeepsTheCostLow()
    {
        // Starting from a plan with a broken hard rule, 1.0 traded away the soft score and did not win it back.
        var (customers, model) = Depots();
        var good = Solver.Create(model).WithSeed(1).TerminateAfterSteps(200_000).Solve().Score;
        foreach (var customer in customers.Where(c => c.Id % 15 == 0))
        {
            customer.Depot = (customer.Depot + 1) % 6;
        }

        var repaired = Solver.Create(model).WithSeed(1).StartFromCurrentValues().TerminateAfterSteps(50_000).Solve().Score;

        Assert.True(repaired.IsFeasible);
        Assert.True(repaired.Soft >= good.Soft * 1.05, $"{repaired} against {good}");
    }
}
