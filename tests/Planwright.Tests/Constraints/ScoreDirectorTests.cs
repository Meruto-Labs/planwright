namespace Planwright.Tests.Constraints;

public class ScoreDirectorTests
{
    internal static string Signature(IEnumerable<ConstraintMatch> matches, IReadOnlyList<object> entities) =>
        string.Join("\n", matches
            .Select(m => $"{m.ConstraintName}|{m.Score}|{string.Join(",", m.Entities.Select(e => IndexOf(entities, e)))}|{m.GroupKey}")
            .OrderBy(s => s, StringComparer.Ordinal));

    private static int IndexOf(IReadOnlyList<object> entities, object entity)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            if (ReferenceEquals(entities[i], entity))
            {
                return i;
            }
        }

        return -1;
    }

    private static ScoreDirector<Shift, Emp> Director(PlanningModel<Shift, Emp> model) => new(model.Snapshot());

    [Fact]
    public void LoadAssignment_MatchesScratch()
    {
        var d = Director(new TinyRoster().Model);
        Assert.Equal(HardSoftScore.Zero, d.Score);
        d.LoadAssignment([0, 0, 0, 1]);
        Assert.Equal(HardSoftScore.Of(-2, -10), d.Score);
        d.AssertConsistent();
    }

    [Fact]
    public void LoadAssignment_WritesEntities_AndResetsPreviousState()
    {
        var t = new TinyRoster();
        var d = Director(t.Model);
        d.LoadAssignment([0, 0, 0, 1]);
        d.LoadAssignment([1, 1, 1, -1]);
        Assert.Same(t.B, t.Shifts[0].Employee);
        Assert.False(d.IsAssigned(3));
        Assert.Equal(-1, d.ValueIndexOf(3));
        Assert.Equal(1, d.ValueIndexOf(0));
        // Not B: 3 hard. Same day: S0,S1 → 1 hard. Load: A=0, B=9.
        Assert.Equal(HardSoftScore.Of(-4, -9), d.Score);
        d.AssertConsistent();
    }

    [Fact]
    public void Change_UpdatesScore()
    {
        var t = new TinyRoster();
        var d = Director(t.Model);
        d.LoadAssignment([0, 0, 0, 1]);
        d.Change(1, 1);
        Assert.Same(t.B, t.Shifts[1].Employee);
        Assert.Equal(HardSoftScore.Of(-2, -8), d.Score);
        d.AssertConsistent();
    }

    [Fact]
    public void Change_ThenChangeBack_RestoresScoreAndMatches()
    {
        var t = new TinyRoster();
        var d = Director(t.Model);
        d.LoadAssignment([0, 0, 0, 1]);
        string before = Signature(d.Matches(), t.Shifts);
        d.Change(1, 1);
        Assert.NotEqual(before, Signature(d.Matches(), t.Shifts));
        d.Change(1, 0);
        Assert.Equal(HardSoftScore.Of(-2, -10), d.Score);
        Assert.Equal(before, Signature(d.Matches(), t.Shifts));
    }

    [Fact]
    public void Assign_Unassign_RoundTrip()
    {
        var t = new TinyRoster();
        var d = Director(t.Model);
        d.LoadAssignment([0, 0, 0, -1]);
        Assert.Equal(HardSoftScore.Of(-1, -9), d.Score);
        d.Assign(3, 1);
        Assert.Equal(HardSoftScore.Of(-2, -10), d.Score);
        d.Unassign(3);
        Assert.Equal(HardSoftScore.Of(-1, -9), d.Score);
        d.AssertConsistent();
        Assert.Throws<InvalidOperationException>(() => d.Unassign(3));
        Assert.Throws<InvalidOperationException>(() => d.Change(3, 0));
        Assert.Throws<InvalidOperationException>(() => d.Assign(0, 0));
    }

    [Fact]
    public void FixedKeyGroup_RecomputedOnMemberChange()
    {
        var t = new TinyRoster();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEachGroup("A per day", key: s => s.Day)
                .Penalize(g => HardSoftScore.OfSoft(g.Members.Count(m => m.Employee == t.A))));
        var d = Director(model);
        d.LoadAssignment([0, 0, 0, 1]);
        Assert.Equal(HardSoftScore.OfSoft(-3), d.Score);
        d.Change(0, 1);
        Assert.Equal(HardSoftScore.OfSoft(-2), d.Score);
        d.AssertConsistent();
    }

    [Fact]
    public void IncludingKeys_GroupSurvivesEmpty_OtherGroupsRemoved()
    {
        var t = new TinyRoster();
        var c2 = new Emp("C");
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B, c2])
            .Constraints(c => c.ForEachGroup("Idle or busy", key: s => s.Employee).IncludingKeys([t.B])
                .Penalize(g => HardSoftScore.OfSoft(g.Count == 0 ? 100 : 1)));
        var d = Director(model);
        d.LoadAssignment([0, 0, 2, 1]);                    // groups A, B, C each cost 1
        Assert.Equal(HardSoftScore.OfSoft(-3), d.Score);
        d.Change(3, 0);                                    // B empty but included: 100; A 1; C 1
        Assert.Equal(HardSoftScore.OfSoft(-102), d.Score);
        d.Change(2, 0);                                    // C empty and not included: gone
        Assert.Equal(HardSoftScore.OfSoft(-101), d.Score);
        Assert.Equal(2, d.Matches().Count);
        d.AssertConsistent();
    }

    [Fact]
    public void PinnedEntities_AssignedAtConstruction()
    {
        var a = new Emp("A");
        var b = new Emp("B");
        Shift[] shifts = [new() { Locked = true, Employee = b }, new()];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a, b]).Pin(s => s.Locked)
            .Constraints(c => c.ForEach("Not B").Where(s => s.Employee == b).Penalize(HardSoftScore.OfHard(1)));
        var d = Director(model);
        Assert.True(d.IsAssigned(0));
        Assert.Equal(1, d.ValueIndexOf(0));
        Assert.False(d.IsAssigned(1));
        Assert.Equal(HardSoftScore.OfHard(-1), d.Score);
        Assert.Equal(2, d.EntityCount);
        Assert.Equal(2, d.ValueCount);
    }

    [Fact]
    public void NullKey_ThrowsNamingConstraint()
    {
        var t = new TinyRoster();
        var pair = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEachPair("Null pair key", key: s => s.Day == 3 ? null! : s.Employee).Penalize(HardSoftScore.OfSoft(1)));
        var ex = Assert.Throws<InvalidOperationException>(() => Director(pair).LoadAssignment([0, 0, 0, 1]));
        Assert.Contains("Null pair key", ex.Message);

        var group = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEachGroup("Null group key", key: s => s.Day == 3 ? null! : s.Employee).Penalize(_ => HardSoftScore.OfSoft(1)));
        ex = Assert.Throws<InvalidOperationException>(() => Director(group).LoadAssignment([0, 0, 0, 1]));
        Assert.Contains("Null group key", ex.Message);
    }

    [Fact]
    public void ConstraintThrows_WrappedWithConstraintName()
    {
        var t = new TinyRoster();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEach("Boom").Where(s => s.Employee == t.B ? throw new FormatException("x") : false)
                .Penalize(HardSoftScore.OfSoft(1)));
        var d = Director(model);
        d.LoadAssignment([0, 0, 0, 0]);
        var ex = Assert.Throws<InvalidOperationException>(() => d.Change(0, 1));
        Assert.Contains("Boom", ex.Message);
        Assert.IsType<FormatException>(ex.InnerException);
    }

    [Fact]
    public void ScoreOverflow_ThrowsOverflowNamingConstraint()
    {
        var t = new TinyRoster();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEach("Huge").Penalize(HardSoftScore.OfSoft((long.MaxValue / 2) + 2)));
        var d = Director(model);
        d.Assign(0, 0);
        var ex = Assert.Throws<OverflowException>(() => d.Assign(1, 0));
        Assert.Contains("Huge", ex.Message);
    }

    [Fact]
    public void ImpureConstraint_FullAssert_DetectsCorruption()
    {
        var t = new TinyRoster();
        long outside = 1;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c =>
            {
                c.ForEach("Pure").Penalize(HardSoftScore.OfSoft(1));
                c.ForEach("Impure").Penalize(_ => HardSoftScore.OfSoft(outside));
            });
        var d = Director(model);
        d.LoadAssignment([0, 0, 0, 1]);
        d.AssertConsistent();
        outside = 5;
        d.Change(0, 1);
        var ex = Assert.Throws<ScoreCorruptionException>(() => d.AssertConsistent());
        Assert.Equal("Impure", ex.ConstraintName);
        Assert.Contains("Impure", ex.Message);
    }

    [Fact]
    public void Matches_EqualScratchMatches()
    {
        var t = new TinyRoster();
        var snap = t.Model.Snapshot();
        var d = new ScoreDirector<Shift, Emp>(snap);
        d.LoadAssignment([0, 1, 0, 1]);
        d.Change(2, 1);
        var scratch = ScratchEvaluator.Matches(snap.Constraints, snap.Entities, TestModels.AllAssigned(4));
        Assert.Equal(Signature(scratch, t.Shifts), Signature(d.Matches(), t.Shifts));
    }
}
