using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class MoveSelectorTests
{
    private static (RandomModel Model, ScoreDirector<Cell, Val> Director, MoveSelector<Cell, Val> Selector) Random(int seed)
    {
        var model = new RandomModel(seed);
        var director = model.NewDirector(new Random(seed), assignAll: true);
        return (model, director, new MoveSelector<Cell, Val>(model.Snapshot, director));
    }

    [Fact]
    public void Selector_NeverTouchesPinned()
    {
        var (model, director, selector) = Random(3);
        var rng = new Xoshiro256(1);
        var move = new Move();
        for (int i = 0; i < 5000; i++)
        {
            Assert.True(selector.TryNext(rng, move));
            for (int k = 0; k < move.Count; k++)
            {
                Assert.False(model.Snapshot.Pinned[move[k].Entity]);
            }

            move.Apply(director);
        }

        director.AssertConsistent();
    }

    [Fact]
    public void Selector_MovesAreEffective()
    {
        var (model, director, selector) = Random(4);
        var rng = new Xoshiro256(2);
        var move = new Move();
        for (int i = 0; i < 3000; i++)
        {
            Assert.True(selector.TryNext(rng, move));
            Assert.True(move.Count > 0);
            var before = Enumerable.Range(0, model.Cells.Length).Select(director.ValueIndexOf).ToArray();
            for (int k = 0; k < move.Count; k++)
            {
                Assert.NotEqual(before[move[k].Entity], move[k].ValueIndex);
            }

            move.Apply(director);
            Assert.NotEqual(before, Enumerable.Range(0, model.Cells.Length).Select(director.ValueIndexOf).ToArray());
        }
    }

    [Fact]
    public void Move_ApplyThenUndo_RestoresAssignmentAndScore()
    {
        var (model, director, selector) = Random(5);
        var rng = new Xoshiro256(3);
        var move = new Move();
        for (int i = 0; i < 2000; i++)
        {
            var before = Enumerable.Range(0, model.Cells.Length).Select(director.ValueIndexOf).ToArray();
            var score = director.Score;
            Assert.True(selector.TryNext(rng, move));
            move.Apply(director);
            move.Undo(director);
            Assert.Equal(before, Enumerable.Range(0, model.Cells.Length).Select(director.ValueIndexOf).ToArray());
            Assert.Equal(score, director.Score);
            if (i % 3 == 0)
            {
                move.Apply(director);
            }
        }

        director.AssertConsistent();
    }

    [Fact]
    public void Selector_BlockMoves_OnlyWithSequence()
    {
        var (_, _, withSequence) = Random(6);
        var rng = new Xoshiro256(4);
        var move = new Move();
        var kinds = new HashSet<MoveKind>();
        for (int i = 0; i < 5000; i++)
        {
            Assert.True(withSequence.TryNext(rng, move));
            kinds.Add(move.Kind);
        }

        Assert.Equal(5, kinds.Count);

        var tiny = new TinyRoster();
        var snap = tiny.Model.Snapshot();
        var director = new ScoreDirector<Shift, Emp>(snap);
        director.LoadAssignment([0, 0, 0, 1]);
        var plain = new MoveSelector<Shift, Emp>(snap, director);
        kinds.Clear();
        for (int i = 0; i < 2000; i++)
        {
            Assert.True(plain.TryNext(rng, move));
            kinds.Add(move.Kind);
        }

        Assert.Equal([MoveKind.Change, MoveKind.Swap], kinds.Order());
    }

    [Fact]
    public void Selector_BlockSwap_SameOrderRangeAcrossTwoRows()
    {
        var (model, director, selector) = Random(7);
        var rng = new Xoshiro256(5);
        var move = new Move();
        int seen = 0;
        for (int i = 0; i < 5000; i++)
        {
            Assert.True(selector.TryNext(rng, move));
            if (move.Kind != MoveKind.BlockSwap)
            {
                continue;
            }

            seen++;
            Assert.True(move.Count % 2 == 0);
            var cells = Enumerable.Range(0, move.Count).Select(k => model.Cells[move[k].Entity]).ToArray();
            Assert.Equal(2, cells.Select(c => c.Row).Distinct().Count());
            Assert.True(cells.Max(c => c.Day) - cells.Min(c => c.Day) < 7);
            for (int k = 0; k < move.Count; k += 2)
            {
                Assert.Equal(cells[k].Day, cells[k + 1].Day);
                Assert.NotEqual(cells[k].Row, cells[k + 1].Row);
                Assert.Equal(director.ValueIndexOf(move[k + 1].Entity), move[k].ValueIndex);
                Assert.Equal(director.ValueIndexOf(move[k].Entity), move[k + 1].ValueIndex);
            }
        }

        Assert.True(seen > 100);
    }

    [Fact]
    public void Selector_RowSwap_TwoCellsOfOneRowExchangeValues()
    {
        var (model, director, selector) = Random(10);
        var rng = new Xoshiro256(8);
        var move = new Move();
        int seen = 0;
        for (int i = 0; i < 5000; i++)
        {
            Assert.True(selector.TryNext(rng, move));
            if (move.Kind != MoveKind.RowSwap)
            {
                continue;
            }

            seen++;
            Assert.Equal(2, move.Count);
            Assert.Equal(model.Cells[move[0].Entity].Row, model.Cells[move[1].Entity].Row);
            Assert.NotEqual(move[0].Entity, move[1].Entity);
            Assert.Equal(director.ValueIndexOf(move[1].Entity), move[0].ValueIndex);
            Assert.Equal(director.ValueIndexOf(move[0].Entity), move[1].ValueIndex);
        }

        Assert.True(seen > 100);
    }

    [Fact]
    public void Selector_BlockChange_OneRowOneValue()
    {
        var (model, _, selector) = Random(8);
        var rng = new Xoshiro256(6);
        var move = new Move();
        int seen = 0;
        for (int i = 0; i < 5000; i++)
        {
            Assert.True(selector.TryNext(rng, move));
            if (move.Kind != MoveKind.BlockChange)
            {
                continue;
            }

            seen++;
            var cells = Enumerable.Range(0, move.Count).Select(k => model.Cells[move[k].Entity]).ToArray();
            Assert.Single(cells.Select(c => c.Row).Distinct());
            Assert.Single(Enumerable.Range(0, move.Count).Select(k => move[k].ValueIndex).Distinct());
            Assert.True(cells.Max(c => c.Day) - cells.Min(c => c.Day) < 7);
        }

        Assert.True(seen > 50);
    }

    [Fact]
    public void Selector_SameSeed_SameMoves()
    {
        static List<string> Sequence()
        {
            var (_, director, selector) = Random(9);
            var rng = new Xoshiro256(77);
            var move = new Move();
            var log = new List<string>();
            for (int i = 0; i < 500; i++)
            {
                selector.TryNext(rng, move);
                log.Add(move.Kind + ":" + string.Join(",", Enumerable.Range(0, move.Count).Select(k => $"{move[k].Entity}>{move[k].ValueIndex}")));
                move.Apply(director);
            }

            return log;
        }

        Assert.Equal(Sequence(), Sequence());
    }

    [Fact]
    public void Selector_NoMovePossible_HasAnyMoveFalse()
    {
        var a = new Emp("A");
        Shift[] shifts = [new(), new()];
        var snap = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a]).WithAnyConstraint().Snapshot();
        var director = new ScoreDirector<Shift, Emp>(snap);
        director.LoadAssignment([0, 0]);
        var selector = new MoveSelector<Shift, Emp>(snap, director);
        Assert.False(selector.HasAnyMove);
        Assert.False(selector.TryNext(new Xoshiro256(1), new Move()));

        Shift[] locked = [new() { Locked = true, Employee = a }];
        var pinned = PlanningModel.For<Shift, Emp>(s => s.Employee, locked, [a, new Emp("B")]).Pin(s => s.Locked)
            .WithAnyConstraint().Snapshot();
        Assert.False(new MoveSelector<Shift, Emp>(pinned, new ScoreDirector<Shift, Emp>(pinned)).HasAnyMove);
    }
}
