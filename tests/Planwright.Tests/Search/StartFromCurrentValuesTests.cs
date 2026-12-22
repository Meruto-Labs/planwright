using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class StartFromCurrentValuesTests
{
    private static readonly Val[] Values = [new(0), new(1), new(2)];

    /// <summary>Costs the id of the value, so construction always picks value 0.</summary>
    private static PlanningModel<Cell, Val> CheapestFirst(Cell[] cells, IEnumerable<Val> values) =>
        PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEach("Cost").Penalize(x => HardSoftScore.OfSoft(x.Value.Id)));

    [Fact]
    public void KeepsWhatEntitiesHold_AndConstructsOnlyTheMissingOnes()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[2] }, new() { Day = 1 }, new() { Day = 2, Value = Values[1] }];

        var result = Solver.Create(CheapestFirst(cells, Values)).StartFromCurrentValues().TerminateAfterSteps(0).Solve();

        Assert.Same(Values[2], cells[0].Value);
        Assert.Same(Values[0], cells[1].Value);
        Assert.Same(Values[1], cells[2].Value);
        Assert.Equal(HardSoftScore.OfSoft(-3), result.Score);
    }

    [Fact]
    public void AValueThatIsNoLongerInTheList_IsReplaced()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[2] }, new() { Day = 1, Value = Values[1] }];

        Solver.Create(CheapestFirst(cells, Values.Take(2))).StartFromCurrentValues().TerminateAfterSteps(0).Solve();

        Assert.Same(Values[0], cells[0].Value);
        Assert.Same(Values[1], cells[1].Value);
    }

    [Fact]
    public void AlreadyCancelled_ReturnsTheCurrentPlan()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[1] }, new() { Day = 1, Value = Values[2] }];

        var result = Solver.Create(CheapestFirst(cells, Values)).StartFromCurrentValues()
            .TerminateAfterSteps(1_000).Solve(new CancellationToken(canceled: true));

        Assert.Equal(SolveStatus.Cancelled, result.Status);
        Assert.Same(Values[1], cells[0].Value);
        Assert.Same(Values[2], cells[1].Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]          // a target selects late acceptance, which needs its restarts here
    public void DefaultAcceptor_LeavesAPlanThatEverySingleMoveMakesWorse(bool withTarget)
    {
        // Both cells are due at the same time. Value 1 can do both, value 2 only cell 0, value 0 is the waiting list.
        // Cell 0 is with value 1 and cell 1 waits. The way out: first move cell 0 to value 2 (worse: it was promised
        // to value 1), then give cell 1 to value 1.
        Cell[] cells = [new() { Day = 0, Value = Values[1] }, new() { Day = 1, Value = Values[0] }];
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, Values)
            .Constraints(c =>
            {
                c.ForEach("Cannot do it").Where(x => x.Day == 1 && x.Value.Id == 2).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("At once", key: x => x.Value).Where((a, _) => a.Value.Id != 0).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("Waits").Where(x => x.Value.Id == 0).Penalize(HardSoftScore.OfSoft(100));
                c.ForEach("Promise broken").Where(x => x.Day == 0 && x.Value.Id != 1).Penalize(HardSoftScore.OfSoft(10));
            });

        var solver = Solver.Create(model).StartFromCurrentValues().WithSeed(1).WithFullAssert().TerminateAfterSteps(20_000);
        var result = (withTarget ? solver.TerminateWhenScoreReaches(HardSoftScore.Zero) : solver).Solve();

        Assert.Equal(HardSoftScore.OfSoft(-10), result.Score);
        Assert.Equal(20_000, result.Steps);
    }

    [Fact]
    public void WithSteps_ImprovesTheCurrentPlan()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[1] }, new() { Day = 1, Value = Values[2] }, new() { Day = 2 }];

        var result = Solver.Create(CheapestFirst(cells, Values)).StartFromCurrentValues().WithSeed(1)
            .WithFullAssert().TerminateAfterSteps(500).Solve();

        Assert.Equal(HardSoftScore.Zero, result.Score);
    }
}
