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

    [Fact]
    public void WithSteps_ImprovesTheCurrentPlan()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[1] }, new() { Day = 1, Value = Values[2] }, new() { Day = 2 }];

        var result = Solver.Create(CheapestFirst(cells, Values)).StartFromCurrentValues().WithSeed(1)
            .WithFullAssert().TerminateAfterSteps(500).Solve();

        Assert.Equal(HardSoftScore.Zero, result.Score);
    }
}
