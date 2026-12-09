namespace Planwright.Tests.Constraints;

public class ScratchEvaluatorTests
{
    private static HardSoftScore Total(PlanningModel<Shift, Emp> model, bool[]? assigned = null)
    {
        var snap = model.Snapshot();
        return ScratchEvaluator.Total(snap.Constraints, snap.Entities, assigned ?? TestModels.AllAssigned(snap.Entities.Count));
    }

    [Fact]
    public void Total_TinyRoster() =>
        Assert.Equal(HardSoftScore.Of(-2, -10), Total(new TinyRoster().Model));

    [Fact]
    public void PerConstraint_TinyRoster()
    {
        var snap = new TinyRoster().Model.Snapshot();
        var per = ScratchEvaluator.PerConstraint(snap.Constraints, snap.Entities, TestModels.AllAssigned(4));
        Assert.Equal(3, per.Count);
        Assert.Equal(HardSoftScore.Of(-1, 0), per["Not B"]);
        Assert.Equal(HardSoftScore.Of(-1, 0), per["Same day"]);
        Assert.Equal(HardSoftScore.Of(0, -10), per["Load squared"]);
    }

    [Fact]
    public void Matches_TinyRoster()
    {
        var t = new TinyRoster();
        var snap = t.Model.Snapshot();
        var matches = ScratchEvaluator.Matches(snap.Constraints, snap.Entities, TestModels.AllAssigned(4));

        Assert.Equal(4, matches.Count);
        var notB = Assert.Single(matches, m => m.ConstraintName == "Not B");
        Assert.Equal([t.Shifts[3]], notB.Entities);
        Assert.Null(notB.GroupKey);
        var sameDay = Assert.Single(matches, m => m.ConstraintName == "Same day");
        Assert.Equal([t.Shifts[0], t.Shifts[1]], sameDay.Entities);
        Assert.Equal(HardSoftScore.OfHard(-1), sameDay.Score);
        var groupA = Assert.Single(matches, m => m.ConstraintName == "Load squared" && ReferenceEquals(m.GroupKey, t.A));
        Assert.Equal(3, groupA.Entities.Count);
        Assert.Equal(HardSoftScore.OfSoft(-9), groupA.Score);
        var groupB = Assert.Single(matches, m => m.ConstraintName == "Load squared" && ReferenceEquals(m.GroupKey, t.B));
        Assert.Equal(HardSoftScore.OfSoft(-1), groupB.Score);
    }

    [Fact]
    public void Pair_CanonicalOrder()
    {
        var a = new Emp("A");
        Shift[] shifts = [new() { Employee = a }, new() { Employee = a }, new() { Employee = a }];
        int pairs = 0;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a])
            .Constraints(c => c.ForEachPair("P", key: s => s.Employee)
                .Where((x, y) =>
                {
                    pairs++;
                    Assert.True(Array.IndexOf(shifts, x) < Array.IndexOf(shifts, y));
                    return true;
                })
                .Penalize(HardSoftScore.OfSoft(1)));

        Assert.Equal(HardSoftScore.OfSoft(-3), Total(model));
        Assert.Equal(3, pairs);
    }

    [Fact]
    public void IncludingKeys_EmptyGroupEvaluated()
    {
        var t = new TinyRoster();
        t.Shifts[3].Employee = t.A;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEachGroup("Idle", key: s => s.Employee).IncludingKeys([t.A, t.B])
                .Penalize(g => HardSoftScore.OfSoft(g.Count == 0 ? 7 : 0)));
        Assert.Equal(HardSoftScore.OfSoft(-7), Total(model));
    }

    [Fact]
    public void Group_WithoutIncludingKeys_NoEmptyGroups()
    {
        var t = new TinyRoster();
        t.Shifts[3].Employee = t.A;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEachGroup("Idle", key: s => s.Employee)
                .Penalize(g => HardSoftScore.OfSoft(g.Count == 0 ? 7 : 0)));
        Assert.Equal(HardSoftScore.Zero, Total(model));
    }

    [Fact]
    public void UnassignedEntities_Excluded() =>
        Assert.Equal(HardSoftScore.Of(-1, -9), Total(new TinyRoster().Model, [true, true, true, false]));

    [Fact]
    public void Reward_AddsPositive()
    {
        var t = new TinyRoster();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c =>
            {
                c.ForEach("On A").Where(s => s.Employee == t.A).Where(s => s.Day > 1).Reward(HardSoftScore.OfSoft(5));
                c.ForEach("Day").Reward(s => HardSoftScore.OfSoft(s.Day));
                c.ForEachPair("Pair", key: s => s.Employee).Reward((x, y) => HardSoftScore.OfHard(y.Day - x.Day));
                c.ForEachGroup("Group", key: s => s.Employee).Reward(g => HardSoftScore.OfSoft(g.Count));
            });
        // On A: S2 only (+5). Day: 1+1+2+3 = +7. Pair (A: S0,S1,S2): 0+1+1 = +2 hard. Group: 3+1 = +4.
        Assert.Equal(HardSoftScore.Of(2, 16), Total(model));
    }

    [Fact]
    public void ConstraintThrows_WrappedWithConstraintName()
    {
        var t = new TinyRoster();
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, t.Shifts, [t.A, t.B])
            .Constraints(c => c.ForEach("Boom").Where(_ => throw new FormatException("x")).Penalize(HardSoftScore.OfSoft(1)));
        var ex = Assert.Throws<InvalidOperationException>(() => Total(model));
        Assert.Contains("Boom", ex.Message);
        Assert.IsType<FormatException>(ex.InnerException);
    }
}
