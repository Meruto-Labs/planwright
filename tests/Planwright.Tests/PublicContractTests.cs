using System.Globalization;
using Planwright.Tests.Constraints;

namespace Planwright.Tests;

/// <summary>What the public API promises about wrong input, cultures and independence of solvers.</summary>
public class PublicContractTests
{
    private static readonly Emp A = new("A"), B = new("B");

    private sealed class Holder
    {
        public static Emp Shared = null!;
        public readonly Emp Fixed = null!;
        public Emp InitOnly { get; init; } = null!;
        public Shift Inner { get; set; } = null!;
    }

    [Fact]
    public void NullArguments_AreRefusedAtTheCall()
    {
        Assert.Throws<ArgumentNullException>(() => PlanningModel.For<Shift, Emp>(null!, [], [A]));
        Assert.Throws<ArgumentNullException>(() => PlanningModel.For<Shift, Emp>(s => s.Employee, null!, [A]));
        Assert.Throws<ArgumentNullException>(() => PlanningModel.For<Shift, Emp>(s => s.Employee, [], null!));
        Assert.Throws<ArgumentNullException>(() => Solver.Create<Shift, Emp>(null!));

        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, [new Shift()], [A, B]);
        Assert.Throws<ArgumentNullException>(() => model.Pin(null!));
        Assert.Throws<ArgumentNullException>(() => model.Constraints(null!));
        Assert.Throws<ArgumentNullException>(() => model.Sequence<int, int>(null!, s => s.Day));
        Assert.Throws<ArgumentNullException>(() => model.Sequence<int, int>(s => s.Day, null!));
        model.Constraints(c =>
        {
            Assert.Throws<ArgumentNullException>(() => c.ForEach("1").Where(null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEach("2").Penalize(null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachPair<Emp>("3", null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachPair("4", s => s.Employee).Where(null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachPair("5", s => s.Employee).Penalize(null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachGroup<Emp>("6", null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachGroup("7", s => s.Employee).Penalize(null!));
            Assert.Throws<ArgumentNullException>(() => c.ForEachGroup("8", s => s.Employee).IncludingKeys(null!));
        });

        var solver = Solver.Create(new TinyRoster().Model);
        Assert.Throws<ArgumentNullException>(() => solver.WithAcceptor(null!));
        Assert.Throws<ArgumentNullException>(() => solver.OnBestSolutionChanged(null!));
        Assert.Throws<ArgumentNullException>(() => solver.TerminateAfterSteps(1).Solve().Explanation.ScoreOf(null!));
    }

    [Fact]
    public void NullEntity_IsNamedInTheError()
    {
        var entity = Assert.Throws<ArgumentException>(() =>
            Solver.Create(PlanningModel.For<Shift, Emp>(s => s.Employee, [new Shift(), null!], [A]).WithAnyConstraint()));
        Assert.Contains("entity list contains null", entity.Message);
    }

    [Fact]
    public void NullInTheValueList_KeepsWorkingForRulesThatHandleIt()
    {
        // Not recommended and against the annotations, but it worked in 0.x, so it is not refused.
        Shift[] shifts = [new() { Day = 1, Employee = B }, new() { Day = 2 }];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [A, B, null!])
            .Constraints(c => c.ForEach("Nobody").Where(s => s.Employee is not null).Penalize(HardSoftScore.OfSoft(1)));
        Assert.Equal(HardSoftScore.Zero, Solver.Create(model).TerminateAfterSteps(200).Solve().Score);
        shifts[0].Employee = B;
        Assert.Equal(HardSoftScore.Zero, Solver.Create(model).StartFromCurrentValues().TerminateAfterSteps(200).Solve().Score);
    }

    [Fact]
    public void VariableThatCannotBeWritten_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Holder, Emp>(h => h.InitOnly, [], [A]));
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Holder, Emp>(h => h.Fixed, [], [A]));
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Holder, Emp>(h => Holder.Shared, [], [A]));
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Holder, Emp>(h => h.Inner.Employee, [], [A]));
    }

    [Fact]
    public void SecondPenalizeOnOneConstraint_IsRefused() =>
        PlanningModel.For<Shift, Emp>(s => s.Employee, [new Shift()], [A]).Constraints(c =>
        {
            var constraint = c.ForEach("Once");
            constraint.Penalize(HardSoftScore.OfSoft(1));
            var exception = Assert.Throws<InvalidOperationException>(() => constraint.Reward(HardSoftScore.OfSoft(1)));
            Assert.Contains("Once", exception.Message);
        });

    [Fact]
    public void ScoreText_DoesNotDependOnTheCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "\u2212";       // as in Swedish
            CultureInfo.CurrentCulture = culture;
            Assert.Equal("-1hard/-20soft", HardSoftScore.Of(-1, -20).ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void ValueTypeVariable_Works()
    {
        var slots = Enumerable.Range(0, 5).Select(_ => new Slot()).ToArray();
        var model = PlanningModel.For<Slot, int>(s => s.Hour, slots, Enumerable.Range(8, 5))
            .Constraints(c => c.ForEachPair("Same hour", key: s => s.Hour).Penalize(HardSoftScore.OfHard(1)));
        var result = Solver.Create(model).StartFromCurrentValues().WithSeed(1).TerminateAfterSteps(5_000).Solve();
        Assert.Equal(HardSoftScore.Zero, result.Score);
        Assert.Equal([8, 9, 10, 11, 12], slots.Select(s => s.Hour).Order());
    }

    private sealed class Slot
    {
        public int Hour { get; set; }
    }

    [Fact]
    public async Task SolversOnTheirOwnEntities_CanRunAtTheSameTime()
    {
        static string Run(int seed)
        {
            var model = new RandomModel(seed);
            var result = Solver.Create(model.Model).WithSeed(9).TerminateAfterSteps(4_000).Solve();
            return result.Score + " " + string.Join(",", model.Cells.Select(c => c.Value.Id));
        }

        int[] seeds = [.. Enumerable.Range(60, 8)];
        var oneByOne = seeds.Select(Run).ToArray();
        var together = await Task.WhenAll(seeds.Select(s => Task.Run(() => Run(s))));
        Assert.Equal(oneByOne, together);
    }

    /// <summary>
    /// Random models with pins, rows, random allowed values and a half-filled start, through every acceptor, with
    /// the score checked after every move.
    /// </summary>
    [Theory]
    [MemberData(nameof(StressSeeds))]
    public void Stress_EveryFeatureTogether(int seed)
    {
        var random = new Random(seed);
        var model = new RandomModel(1_000 + seed);
        var allowed = model.Cells.ToDictionary(c => c, _ => model.Values.Where(_ => random.Next(3) > 0).DefaultIfEmpty(model.Values[0]).ToHashSet());
        var pinned = model.Cells.Where(c => c.Locked).ToDictionary(c => c, c => c.Value);
        foreach (var cell in model.Cells.Where(c => !c.Locked && random.Next(2) == 0))
        {
            cell.Value = null!;
        }

        var solver = Solver.Create(model.Model.Allow((c, v) => allowed[c].Contains(v)))
            .WithSeed((ulong)seed).WithFullAssert().TerminateAfterSteps(400);
        switch (seed % 4)
        {
            case 0: solver.WithAcceptor(Acceptor.Tabu(tenure: 1 + random.Next(5), candidates: 1 + random.Next(10))); break;
            case 1: solver.WithAcceptor(Acceptor.SimulatedAnnealing()); break;
            case 2: solver.StartFromCurrentValues().WithAcceptor(Acceptor.LateAcceptance(1 + random.Next(20))); break;
            default: solver.StartFromCurrentValues(); break;
        }

        var result = solver.Solve();

        var assigned = TestModels.AllAssigned(model.Cells.Length);
        Assert.Equal(result.Score, ScratchEvaluator.Total(model.Snapshot.Constraints, model.Snapshot.Entities, assigned));
        Assert.Equal(result.Score, result.Explanation.Score);
        Assert.All(model.Cells, c => Assert.True(pinned.TryGetValue(c, out var fixedValue)
            ? ReferenceEquals(fixedValue, c.Value)
            : allowed[c].Contains(c.Value), c.ToString()));
    }

    public static TheoryData<int> StressSeeds()
    {
        var data = new TheoryData<int>();
        foreach (int seed in Enumerable.Range(0, 60))
        {
            data.Add(seed);
        }

        return data;
    }
}
