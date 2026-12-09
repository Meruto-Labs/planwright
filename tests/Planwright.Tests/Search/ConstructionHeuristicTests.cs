using Planwright.Tests.Constraints;

namespace Planwright.Tests.Search;

public class ConstructionHeuristicTests
{
    [Fact]
    public void Construction_AssignsAllUnpinned_Greedy()
    {
        // Reference: replay the greedy rule with the from-scratch evaluator on a second copy of the model.
        var reference = new TinyRoster();
        var refSnap = reference.Model.Snapshot();
        var assigned = new bool[4];
        var expected = new int[4];
        Emp[] values = [reference.A, reference.B];
        for (int i = 0; i < 4; i++)
        {
            assigned[i] = true;
            HardSoftScore best = default;
            for (int v = 0; v < 2; v++)
            {
                reference.Shifts[i].Employee = values[v];
                var score = ScratchEvaluator.Total(refSnap.Constraints, refSnap.Entities, assigned);
                if (v == 0 || score > best)
                {
                    best = score;
                    expected[i] = v;
                }
            }

            reference.Shifts[i].Employee = values[expected[i]];
        }

        var t = new TinyRoster();
        var snap = t.Model.Snapshot();
        var director = new ScoreDirector<Shift, Emp>(snap);
        Assert.True(ConstructionHeuristic.Run(director, snap.Pinned, CancellationToken.None));

        Assert.Equal(expected, Enumerable.Range(0, 4).Select(director.ValueIndexOf).ToArray());
        Assert.Equal(ScratchEvaluator.Total(refSnap.Constraints, refSnap.Entities, assigned), director.Score);
        // By hand: S0→A; S1→B (both cost one hard point, B has the lower soft cost); S2→A; S3→A.
        Assert.Equal([0, 1, 0, 0], expected);
        Assert.Equal(HardSoftScore.Of(-1, -10), director.Score);
        director.AssertConsistent();
    }

    [Fact]
    public void Construction_KeepsPinned_And_IsDeterministic()
    {
        static int[] Build()
        {
            var model = new RandomModel(11);
            var before = model.Cells.Select(c => c.Value).ToArray();
            var director = new ScoreDirector<Cell, Val>(model.Snapshot);
            Assert.True(ConstructionHeuristic.Run(director, model.Snapshot.Pinned, CancellationToken.None));
            for (int i = 0; i < model.Cells.Length; i++)
            {
                Assert.True(director.IsAssigned(i));
                if (model.Snapshot.Pinned[i])
                {
                    Assert.Same(before[i], model.Cells[i].Value);
                }
            }

            director.AssertConsistent();
            return Enumerable.Range(0, model.Cells.Length).Select(director.ValueIndexOf).ToArray();
        }

        Assert.Equal(Build(), Build());
    }

    [Fact]
    public void Construction_HonorsCancellation()
    {
        var model = new RandomModel(12);
        var director = new ScoreDirector<Cell, Val>(model.Snapshot);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.False(ConstructionHeuristic.Run(director, model.Snapshot.Pinned, cts.Token));
        // The solution is still complete so that the solver can return it.
        Assert.All(Enumerable.Range(0, model.Cells.Length), i => Assert.True(director.IsAssigned(i)));
        director.AssertConsistent();
    }
}
