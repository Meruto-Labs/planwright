namespace Planwright.Tests.Constraints;

public sealed class Val(int id)
{
    public int Id { get; } = id;
    public override string ToString() => $"V{Id}";
}

public sealed class Cell
{
    public int Row { get; init; }
    public int Day { get; init; }
    public int Skill { get; init; }
    public bool Locked { get; init; }
    public Val Value { get; set; } = null!;
    public override string ToString() => $"C({Row},{Day})";
}

/// <summary>A seeded random model that uses every constraint shape, including pins and ordered groups.</summary>
internal sealed class RandomModel
{
    public Cell[] Cells { get; }
    public Val[] Values { get; }
    public ModelSnapshot<Cell, Val> Snapshot { get; }
    public PlanningModel<Cell, Val> Model { get; }

    public RandomModel(int seed)
    {
        var random = new Random(seed);
        int valueCount = random.Next(2, 7);
        Values = Enumerable.Range(0, valueCount).Select(i => new Val(i)).ToArray();
        var cells = new List<Cell>();
        int rows = random.Next(2, 6);
        int days = random.Next(4, 9);
        for (int r = 0; r < rows; r++)
        {
            for (int d = 0; d < days; d++)
            {
                if (cells.Count >= 40 || (cells.Count >= 8 && random.Next(5) == 0))
                {
                    continue;
                }

                bool locked = random.Next(5) == 0;
                cells.Add(new Cell
                {
                    Row = r, Day = d, Skill = random.Next(10), Locked = locked,
                    Value = Values[random.Next(valueCount)],
                });
            }
        }

        // Shuffle so that entity order differs from (row, day) order.
        Cells = cells.OrderBy(_ => random.Next()).ToArray();
        var values = Values;
        Model = PlanningModel.For<Cell, Val>(c => c.Value, Cells, Values)
            .Pin(c => c.Locked)
            .Sequence(c => c.Row, c => c.Day)
            .Constraints(c =>
            {
                c.ForEach("Skill clash").Where(x => x.Value.Id == x.Skill % values.Length).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("Late value").Reward(x => HardSoftScore.OfSoft(x.Value.Id * x.Day));
                c.ForEachPair("Same value same day", key: x => x.Value).Where((a, b) => a.Day == b.Day)
                    .Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Day spread", key: x => x.Day)
                    .Penalize((a, b) => HardSoftScore.OfSoft(Math.Abs(a.Value.Id - b.Value.Id) * (a.Row + 1)));
                c.ForEachGroup("Value load", key: x => (x.Value, Bucket: x.Day % 3))
                    .Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
                c.ForEachGroup("Row runs", key: x => x.Row, orderBy: x => x.Day)
                    .Penalize(g =>
                    {
                        long hard = 0, soft = 0;
                        foreach (var run in g.Runs(x => x.Value.Id != 0))
                        {
                            hard += Math.Max(0, run.Length - 3);
                            soft += run.Length == 1 ? g.Members[run.Start].Day + 1 : 0;
                        }

                        return HardSoftScore.Of(hard, soft);
                    });
                c.ForEachGroup("Unused value", key: x => x.Value).IncludingKeys(values)
                    .Penalize(g => HardSoftScore.OfSoft(g.Count == 0 ? 5 : 0));
            });
        Snapshot = Model.Snapshot();
    }

    public ScoreDirector<Cell, Val> NewDirector(Random random, bool assignAll)
    {
        var director = new ScoreDirector<Cell, Val>(Snapshot);
        for (int i = 0; assignAll && i < Cells.Length; i++)
        {
            if (!director.IsAssigned(i))
            {
                director.Assign(i, random.Next(Values.Length));
            }
        }

        return director;
    }

    public int RandomUnpinned(Random random)
    {
        while (true)
        {
            int i = random.Next(Cells.Length);
            if (!Snapshot.Pinned[i])
            {
                return i;
            }
        }
    }
}

public class ScoreDirectorRandomizedTests
{
    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        for (int seed = 1; seed <= 20; seed++)
        {
            data.Add(seed);
        }

        return data;
    }

    private static void AssertMatchesEqualScratch(RandomModel model, ScoreDirector<Cell, Val> director)
    {
        var assigned = Enumerable.Range(0, model.Cells.Length).Select(director.IsAssigned).ToArray();
        var scratch = ScratchEvaluator.Matches(model.Snapshot.Constraints, model.Snapshot.Entities, assigned);
        Assert.Equal(
            ScoreDirectorTests.Signature(scratch, model.Cells),
            ScoreDirectorTests.Signature(director.Matches(), model.Cells));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomChanges_IncrementalEqualsScratch(int seed)
    {
        var model = new RandomModel(seed);
        var random = new Random(seed * 7919);
        var director = model.NewDirector(random, assignAll: true);
        director.AssertConsistent();
        for (int step = 0; step < 2000; step++)
        {
            director.Change(model.RandomUnpinned(random), random.Next(model.Values.Length));
            director.AssertConsistent();
            if (step % 100 == 0)
            {
                AssertMatchesEqualScratch(model, director);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomAssignUnassign_IncrementalEqualsScratch(int seed)
    {
        var model = new RandomModel(seed);
        var random = new Random(seed * 104729);
        var director = model.NewDirector(random, assignAll: false);
        director.AssertConsistent();
        for (int step = 0; step < 2000; step++)
        {
            int i = model.RandomUnpinned(random);
            if (!director.IsAssigned(i))
            {
                director.Assign(i, random.Next(model.Values.Length));
            }
            else if (random.Next(2) == 0)
            {
                director.Unassign(i);
            }
            else
            {
                director.Change(i, random.Next(model.Values.Length));
            }

            director.AssertConsistent();
            if (step % 100 == 0)
            {
                AssertMatchesEqualScratch(model, director);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void MoveAndUndo_RestoresExactScore(int seed)
    {
        var model = new RandomModel(seed);
        var random = new Random(seed * 31337);
        var director = model.NewDirector(random, assignAll: true);
        for (int round = 0; round < 300; round++)
        {
            var scoreBefore = director.Score;
            string matchesBefore = ScoreDirectorTests.Signature(director.Matches(), model.Cells);
            var undo = new Stack<(int Entity, int Value)>();
            int size = random.Next(1, 6);
            for (int k = 0; k < size; k++)
            {
                int i = model.RandomUnpinned(random);
                undo.Push((i, director.ValueIndexOf(i)));
                director.Change(i, random.Next(model.Values.Length));
            }

            while (undo.Count > 0)
            {
                var (entity, value) = undo.Pop();
                director.Change(entity, value);
            }

            Assert.Equal(scoreBefore, director.Score);
            Assert.Equal(matchesBefore, ScoreDirectorTests.Signature(director.Matches(), model.Cells));
            director.AssertConsistent();

            // Keep one random change so that the next round starts elsewhere.
            director.Change(model.RandomUnpinned(random), random.Next(model.Values.Length));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TrialApplyAndRollback_IncrementalEqualsScratch(int seed)
    {
        var model = new RandomModel(seed);
        var random = new Random(seed * 4241);
        var director = model.NewDirector(random, assignAll: true);
        for (int round = 0; round < 400; round++)
        {
            var scoreBefore = director.Score;
            string matchesBefore = ScoreDirectorTests.Signature(director.Matches(), model.Cells);
            var undo = new Stack<(int Entity, int Value)>();
            director.BeginTrial();
            int size = random.Next(1, 6);
            for (int k = 0; k < size; k++)
            {
                int i = model.RandomUnpinned(random);
                undo.Push((i, director.ValueIndexOf(i)));
                director.ChangeDeferred(i, random.Next(model.Values.Length));
            }

            director.Flush();
            director.AssertConsistent();
            if (random.Next(3) == 0)
            {
                continue;                       // the move is kept
            }

            while (undo.Count > 0)
            {
                var (entity, value) = undo.Pop();
                director.ChangeDeferred(entity, value);
            }

            director.Rollback();
            Assert.Equal(scoreBefore, director.Score);
            director.AssertConsistent();
            Assert.Equal(matchesBefore, ScoreDirectorTests.Signature(director.Matches(), model.Cells));
        }
    }

    [Fact]
    public void Trial_RecomputesAGroupOncePerMove_AndNotAtAllOnRollback()
    {
        var values = new[] { new Val(0), new Val(1) };
        var cells = Enumerable.Range(0, 4).Select(d => new Cell { Row = 0, Day = d, Value = values[0] }).ToArray();
        int calls = 0;
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c => c.ForEachGroup("Load", key: x => x.Row).Penalize(g =>
            {
                calls++;
                return HardSoftScore.OfSoft(g.Members.Sum(m => m.Value.Id));
            }));
        var director = new ScoreDirector<Cell, Val>(model.Snapshot());
        for (int i = 0; i < cells.Length; i++)
        {
            director.Assign(i, 0);
        }

        calls = 0;
        director.BeginTrial();
        director.ChangeDeferred(0, 1);
        director.ChangeDeferred(2, 1);
        director.Flush();
        Assert.Equal(1, calls);
        Assert.Equal(HardSoftScore.OfSoft(-2), director.Score);

        director.ChangeDeferred(2, 0);
        director.ChangeDeferred(0, 0);
        director.Rollback();
        Assert.Equal(1, calls);
        Assert.Equal(HardSoftScore.Zero, director.Score);
        director.AssertConsistent();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void GroupOrderedByThePlanningVariable_IncrementalEqualsScratch(int seed)
    {
        // The order of the members changes with every move, and so does the key of the second constraint.
        var random = new Random(seed);
        var values = Enumerable.Range(0, 4).Select(i => new Val(i)).ToArray();
        var cells = Enumerable.Range(0, 18).Select(i => new Cell { Row = i % 3, Day = i, Value = values[0] }).ToArray();
        var model = PlanningModel.For<Cell, Val>(c => c.Value, cells, values)
            .Constraints(c =>
            {
                c.ForEachGroup("By value in row", key: x => x.Row, orderBy: x => x.Value.Id)
                    .Penalize(g => HardSoftScore.OfSoft(Enumerable.Range(0, g.Count).Sum(i => (i + 1) * g.Members[i].Day)));
                c.ForEachGroup("By day in value", key: x => x.Value.Id, orderBy: x => -x.Day)
                    .Penalize(g => HardSoftScore.OfSoft(Enumerable.Range(0, g.Count).Sum(i => (i + 1) * g.Members[i].Day)));
            });
        var director = new ScoreDirector<Cell, Val>(model.Snapshot());
        for (int i = 0; i < cells.Length; i++)
        {
            director.Assign(i, random.Next(values.Length));
        }

        director.AssertConsistent();
        for (int round = 0; round < 1500; round++)
        {
            var before = director.Score;
            var undo = new Stack<(int Entity, int Value)>();
            director.BeginTrial();
            for (int k = random.Next(1, 5); k > 0; k--)
            {
                int i = random.Next(cells.Length);
                undo.Push((i, director.ValueIndexOf(i)));
                director.ChangeDeferred(i, random.Next(values.Length));
            }

            director.Flush();
            director.AssertConsistent();
            if (random.Next(2) == 0)
            {
                while (undo.Count > 0)
                {
                    var (entity, value) = undo.Pop();
                    director.ChangeDeferred(entity, value);
                }

                director.Rollback();
                Assert.Equal(before, director.Score);
                director.AssertConsistent();
            }
        }
    }
}
