using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class AllowTests
{
    private static readonly Val[] Values = Enumerable.Range(0, 5).Select(i => new Val(i)).ToArray();

    /// <summary>Four rows of six days, so that every kind of move is drawn; two cells are pinned.</summary>
    private static Cell[] Grid() => Enumerable.Range(0, 24)
        .Select(i => new Cell { Row = i / 6, Day = i % 6, Locked = i is 3 or 17, Value = i is 3 or 17 ? Values[4] : null! }).ToArray();

    private static bool Fits(Cell cell, Val value) => value.Id != cell.Row && (value.Id + cell.Day) % 4 != 0;

    private static PlanningModel<Cell, Val> Rules(Cell[] cells, Action<Cell>? seen = null) =>
        PlanningModel.For<Cell, Val>(c => c.Value, cells, Values).Pin(c => c.Locked).Sequence(c => c.Row, c => c.Day)
            .Constraints(c =>
            {
                c.ForEach("Seen").Penalize(x =>
                {
                    seen?.Invoke(x);
                    return HardSoftScore.OfSoft(x.Value.Id * (x.Day % 3));
                });
                c.ForEachPair("Same day", key: x => (x.Day, x.Value)).Penalize(HardSoftScore.OfSoft(7));
            });

    [Theory]
    [InlineData("la")]
    [InlineData("tabu")]
    [InlineData("sa")]
    public void OnlyAllowedValuesAreEverTried(string kind)
    {
        var acceptor = kind switch { "la" => Acceptor.LateAcceptance(), "tabu" => Acceptor.Tabu(), _ => Acceptor.SimulatedAnnealing() };
        var cells = Grid();
        var forbidden = new List<string>();
        var model = Rules(cells, x =>
        {
            if (!x.Locked && !Fits(x, x.Value))
            {
                forbidden.Add($"{x} = {x.Value}");
            }
        }).Allow(Fits);

        var result = Solver.Create(model).WithSeed(3).WithAcceptor(acceptor).WithFullAssert().TerminateAfterSteps(2_000).Solve();

        Assert.Empty(forbidden);
        Assert.Equal(2_000, result.Steps);
        Assert.All(cells.Where(c => c.Locked), c => Assert.Same(Values[4], c.Value));      // a pinned value is not questioned
    }

    [Fact]
    public void FindsTheBestAllowedAssignment()
    {
        Cell[] cells = [new() { Day = 0 }, new() { Day = 1 }, new() { Day = 2 }];
        static bool Allowed(Cell c, Val v) => v.Id >= c.Day;
        PlanningModel<Cell, Val> Model() => PlanningModel.For<Cell, Val>(c => c.Value, cells, Values)
            .Constraints(c =>
            {
                c.ForEach("Cost").Penalize(x => HardSoftScore.OfSoft((x.Value.Id * 3) - x.Day));
                c.ForEachPair("Different", key: x => x.Value).Penalize(HardSoftScore.OfHard(1));
            });

        Solver.Create(Model().Allow(Allowed)).WithSeed(1).TerminateAfterSteps(2_000).Solve();

        // The cheapest different values that respect "id >= day" are 0, 1 and 2.
        Assert.Equal([0, 1, 2], cells.Select(c => c.Value.Id));
    }

    [Fact]
    public void SeveralCalls_CombineWithAnd()
    {
        Cell[] cells = [new() { Day = 0 }];
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, Values)
            .Allow((_, v) => v.Id > 1).Allow((_, v) => v.Id < 3)
            .Constraints(c => c.ForEach("Prefers others").Reward(x => HardSoftScore.OfSoft(Math.Abs(x.Value.Id - 2))));

        var result = Solver.Create(model).TerminateAfterSteps(100).Solve();

        Assert.Same(Values[2], cells[0].Value);
        Assert.Equal(0, result.Steps);          // one allowed value: there is nothing to search
    }

    [Fact]
    public void NoAllowedValue_ThrowsNamingTheEntity()
    {
        var cells = Grid();
        var model = Rules(cells).Allow((c, _) => c.Day != 5);
        var exception = Assert.Throws<ArgumentException>(() => Solver.Create(model));
        Assert.Contains(cells[5].ToString()!, exception.Message);
        Assert.Throws<ArgumentNullException>(() => model.Allow(null!));
    }

    [Fact]
    public void AllowingEverything_ChangesNothing()
    {
        static string Run(Func<PlanningModel<Cell, Val>, PlanningModel<Cell, Val>> change)
        {
            var cells = Grid();
            var result = Solver.Create(change(Rules(cells))).WithSeed(5).TerminateAfterSteps(3_000).Solve();
            return result.Score + " " + string.Join(",", cells.Select(c => c.Value.Id));
        }

        Assert.Equal(Run(m => m), Run(m => m.Allow((_, _) => true)));
    }

    [Fact]
    public void StartFromCurrentValues_ReplacesAValueThatIsNotAllowed()
    {
        Cell[] cells = [new() { Day = 0, Value = Values[1] }, new() { Day = 1, Value = Values[4] }];
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, Values).Allow((_, v) => v.Id is 2 or 4).WithCost();

        Solver.Create(model).StartFromCurrentValues().TerminateAfterSteps(0).Solve();

        Assert.Same(Values[2], cells[0].Value);
        Assert.Same(Values[4], cells[1].Value);
    }

    [Fact]
    public void StoppedConstruction_StillUsesAllowedValues()
    {
        var cells = Grid();
        Solver.Create(Rules(cells).Allow(Fits)).TerminateAfterSteps(10).Solve(new CancellationToken(canceled: true));
        Assert.All(cells.Where(c => !c.Locked), c => Assert.True(Fits(c, c.Value), c.ToString()));
    }
}

internal static class AllowTestModels
{
    public static PlanningModel<Cell, Val> WithCost(this PlanningModel<Cell, Val> model) =>
        model.Constraints(c => c.ForEach("Cost").Penalize(x => HardSoftScore.OfSoft(x.Value.Id)));
}
