using System.Diagnostics;
using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class RobustnessTests
{
    private static (Cell[] Cells, Val[] Values) Data(int cells, int values) =>
        (Enumerable.Range(0, cells).Select(d => new Cell { Row = 0, Day = d }).ToArray(),
         Enumerable.Range(0, values).Select(i => new Val(i)).ToArray());

    [Fact]
    public void TimeLimit_AlsoStopsASlowConstruction()
    {
        // 600 entities × 3 values × 2 ms per evaluation is several seconds of construction. A full construction
        // evaluates the rule 4 times per entity; one that stops at the limit only places the rest (once each).
        var (cells, values) = Data(600, 3);
        int calls = 0;
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEach("Slow").Penalize(x =>
            {
                calls++;
                long until = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 500);
                while (Stopwatch.GetTimestamp() < until)
                {
                }

                return HardSoftScore.OfSoft(x.Value.Id);
            }));
        var result = Solver.Create(model).TerminateAfter(TimeSpan.FromMilliseconds(200)).Solve();
        Assert.True(calls < 3 * cells.Length, $"{calls} rule evaluations");
        Assert.Equal(SolveStatus.Completed, result.Status);
        Assert.All(cells, c => Assert.NotNull(c.Value));
    }

    [Fact]
    public void ExceptionDuringConstruction_LeavesEntitiesAsTheyWere()
    {
        var (cells, values) = Data(6, 3);
        cells[0].Value = values[2];
        int calls = 0;
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEach("Throws later").Penalize(x =>
                ++calls > 8 ? throw new InvalidOperationException("boom") : HardSoftScore.OfSoft(x.Value.Id)));
        Assert.ThrowsAny<Exception>(() => Solver.Create(model).TerminateAfterSteps(10).Solve());
        Assert.Same(values[2], cells[0].Value);
        Assert.All(cells.Skip(1), c => Assert.Null(c.Value));
    }

    [Fact]
    public void IncludingKeys_NullKey_ThrowsNamingTheConstraint()
    {
        var (cells, values) = Data(2, 2);
        var exception = Assert.Throws<ArgumentException>(() => PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEachGroup("Unused value", key: x => x.Value).IncludingKeys([values[0], null!])
                .Penalize(g => HardSoftScore.OfSoft(g.Count))));
        Assert.Contains("Unused value", exception.Message);
    }

    [Fact]
    public void EmptiedGroups_AreForgotten()
    {
        // The key takes a new value on every move; groups that emptied must not pile up.
        var values = Enumerable.Range(0, 200).Select(i => new Val(i)).ToArray();
        var cells = new[] { new Cell { Row = 0, Day = 0, Value = values[0] }, new Cell { Row = 0, Day = 1, Value = values[0] } };
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEachGroup("By value", key: x => x.Value).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count)));
        var director = new ScoreDirector<Cell, Val>(model.Snapshot());
        director.Assign(0, 0);
        director.Assign(1, 0);
        for (int v = 1; v < 200; v++)
        {
            director.BeginTrial();
            director.ChangeDeferred(0, v);
            director.Flush();
            if (v % 2 == 0)
            {
                director.ChangeDeferred(0, v - 1);
                director.Rollback();
            }

            director.AssertConsistent();
        }

        Assert.True(director.GroupEntryCount <= 4, $"{director.GroupEntryCount} group entries kept");
    }
}
