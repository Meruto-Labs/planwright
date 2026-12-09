namespace Planwright.Tests.Constraints;

public class GroupTests
{
    private static List<Run> RunsOf(params bool[] flags)
    {
        var a = new Emp("A");
        var shifts = flags.Select((f, i) => new Shift { Day = i, Locked = f, Employee = a }).ToArray();
        List<Run> runs = [];
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a])
            .Constraints(c => c.ForEachGroup("Runs", key: s => s.Employee, orderBy: s => s.Day).IncludingKeys([a])
                .Penalize(g =>
                {
                    runs.AddRange(g.Runs(s => s.Locked));
                    return HardSoftScore.Zero;
                }));
        var snap = model.Snapshot();
        ScratchEvaluator.Total(snap.Constraints, snap.Entities, TestModels.AllAssigned(shifts.Length));
        return runs;
    }

    [Fact]
    public void Runs_FindsConsecutiveRuns() =>
        Assert.Equal([new Run(0, 2), new Run(3, 1), new Run(6, 1)], RunsOf(true, true, false, true, false, false, true));

    [Fact]
    public void Runs_Empty_And_AllTrue()
    {
        Assert.Empty(RunsOf());
        Assert.Empty(RunsOf(false, false));
        Assert.Equal([new Run(0, 3)], RunsOf(true, true, true));
    }

    [Fact]
    public void OrderedGroup_MembersSortedByOrderBy()
    {
        var a = new Emp("A");
        Shift[] shifts = [new() { Day = 3, Employee = a }, new() { Day = 1, Employee = a }, new() { Day = 2, Employee = a }];
        int[]? days = null;
        Emp? key = null;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a])
            .Constraints(c => c.ForEachGroup("Ordered", key: s => s.Employee, orderBy: s => s.Day)
                .Penalize(g =>
                {
                    days = g.Members.Select(m => m.Day).ToArray();
                    key = g.Key;
                    return HardSoftScore.Zero;
                }));
        var snap = model.Snapshot();
        ScratchEvaluator.Total(snap.Constraints, snap.Entities, TestModels.AllAssigned(3));
        Assert.Equal([1, 2, 3], days!);
        Assert.Same(a, key);
    }

    [Fact]
    public void UnorderedGroup_MembersInEntityOrder()
    {
        var a = new Emp("A");
        Shift[] shifts = [new() { Day = 3, Employee = a }, new() { Day = 1, Employee = a }, new() { Day = 2, Employee = a }];
        int[]? days = null;
        var model = PlanningModel.For<Shift, Emp>(s => s.Employee, shifts, [a])
            .Constraints(c => c.ForEachGroup("Plain", key: s => s.Employee)
                .Penalize(g =>
                {
                    days = g.Members.Select(m => m.Day).ToArray();
                    return HardSoftScore.Zero;
                }));
        var snap = model.Snapshot();
        ScratchEvaluator.Total(snap.Constraints, snap.Entities, TestModels.AllAssigned(3));
        Assert.Equal([3, 1, 2], days!);
    }
}
