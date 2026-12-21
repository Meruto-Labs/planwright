using Planwright.Tests.Constraints;

namespace Planwright.Tests.Explain;

public class ScoreExplanationTests
{
    /// <summary>TinyRoster with every shift pinned, so the explanation describes exactly S0=A,S1=A,S2=A,S3=B.</summary>
    private static (TinyRoster Roster, ScoreExplanation Explanation) PinnedTiny()
    {
        var t = new TinyRoster();
        var result = Solver.Create(t.Model.Pin(_ => true)).TerminateAfterSteps(10).Solve();
        return (t, result.Explanation);
    }

    [Fact]
    public void Explanation_SumOfConstraintsEqualsScore()
    {
        var model = new RandomModel(31);
        var result = Solver.Create(model.Model).WithSeed(2).TerminateAfterSteps(2_000).Solve();
        var e = result.Explanation;
        Assert.Equal(result.Score, e.Score);
        Assert.Equal(result.Score, e.Constraints.Aggregate(HardSoftScore.Zero, (sum, c) => sum + c.Score));
        Assert.Equal(result.Score, e.Matches.Aggregate(HardSoftScore.Zero, (sum, m) => sum + m.Score));
        Assert.Equal(7, e.Constraints.Count);
        Assert.Equal(e.Matches.Count, e.Constraints.Sum(c => c.MatchCount));
        Assert.DoesNotContain(e.Matches, m => m.Score == HardSoftScore.Zero);
    }

    [Fact]
    public void Explanation_TinyRoster_Summaries()
    {
        var (_, e) = PinnedTiny();
        Assert.Equal(HardSoftScore.Of(-2, -10), e.Score);
        Assert.Equal(
            [
                new ConstraintSummary("Not B", HardSoftScore.OfHard(-1), 1),
                new ConstraintSummary("Same day", HardSoftScore.OfHard(-1), 1),
                new ConstraintSummary("Load squared", HardSoftScore.OfSoft(-10), 2),
            ],
            e.Constraints);
    }

    [Fact]
    public void Explanation_ZeroConstraint_StillListed()
    {
        var a = new Emp("A");
        Shift[] shifts = [new() { Employee = a }];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a]).Pin(_ => true)
            .Constraints(c => c.ForEach("Never").Where(_ => false).Penalize(HardSoftScore.OfHard(1)));
        var e = Solver.Create(model).TerminateAfterSteps(1).Solve().Explanation;
        Assert.Equal([new ConstraintSummary("Never", HardSoftScore.Zero, 0)], e.Constraints);
        Assert.Empty(e.Matches);
    }

    [Fact]
    public void Explanation_ScoreOf_Entity()
    {
        var (t, e) = PinnedTiny();
        // S3: "Not B" -1 hard, and it is the only member of group B: -1 soft.
        Assert.Equal(HardSoftScore.Of(-1, -1), e.ScoreOf(t.Shifts[3]));
        // S0: pair with S1 -1 hard, member of group A: -9 soft.
        Assert.Equal(HardSoftScore.Of(-1, -9), e.ScoreOf(t.Shifts[0]));
        Assert.Equal(HardSoftScore.Of(0, -9), e.ScoreOf(t.Shifts[2]));
    }

    [Fact]
    public void Explanation_ScoreOf_UnknownObject_Zero()
    {
        var (_, e) = PinnedTiny();
        Assert.Equal(HardSoftScore.Zero, e.ScoreOf(new Shift()));
        Assert.Equal(HardSoftScore.Zero, e.ScoreOf("not an entity"));
    }

    [Fact]
    public void ToString_ListsEveryConstraint_AndEveryBrokenHardRule()
    {
        var (_, e) = PinnedTiny();
        string[] expected =
        [
            "-2hard/-10soft",
            "  Not B         -1hard/0soft   1 match(es)",
            "  Same day      -1hard/0soft   1 match(es)",
            "  Load squared  0hard/-10soft  2 match(es)",
            "BROKEN: Not B: S(day 3)",
            "BROKEN: Same day: S(day 1), S(day 1)",
        ];
        Assert.Equal(string.Join(Environment.NewLine, expected), e.ToString());
    }

    [Fact]
    public void ToString_ManyBrokenRules_IsCutOff()
    {
        var a = new Emp("A");
        var shifts = Enumerable.Range(0, 25).Select(d => new Shift { Day = d }).ToArray();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a])
            .Constraints(c => c.ForEach("Always").Penalize(HardSoftScore.OfHard(1)));
        var lines = Solver.Create(model).TerminateAfterSteps(1).Solve().Explanation.ToString()!.Split(Environment.NewLine);
        Assert.Equal(20, lines.Count(l => l.StartsWith("BROKEN: ", StringComparison.Ordinal)));
        Assert.Equal("... and 5 more broken", lines[^1]);
    }

    [Fact]
    public void Explanation_ReflectsBestSolution_NotLastStep()
    {
        // Simulated annealing at a high temperature wanders, so the last step is rarely the best one.
        var model = new RandomModel(32);
        var result = Solver.Create(model.Model).WithSeed(3)
            .WithAcceptor(Acceptor.SimulatedAnnealing(startTemperature: 1_000, endTemperature: 900, hardWeight: 1))
            .TerminateAfterSteps(3_000).Solve();
        var assigned = TestModels.AllAssigned(model.Cells.Length);
        var scratch = ScratchEvaluator.Matches(model.Snapshot.Constraints, model.Snapshot.Entities, assigned);
        Assert.Equal(
            ScoreDirectorTests.Signature(scratch, model.Cells),
            ScoreDirectorTests.Signature(result.Explanation.Matches, model.Cells));
        Assert.Equal(result.Score, result.Explanation.Score);
    }
}
