namespace Planwright.Tests.Model;

public class PlanningModelTests
{
    private static readonly Emp A = new("A"), B = new("B");

    [Fact]
    public void For_PropertyVariable_GetSetRoundTrip()
    {
        var s = new Shift();
        var snap = PlanningModel.For<Shift, Emp>(x => x.Employee, [s], [A, B]).WithAnyConstraint().Snapshot();
        snap.Variable.Set(s, B);
        Assert.Same(B, s.Employee);
        Assert.Same(B, snap.Variable.Get(s));
    }

    [Fact]
    public void For_FieldVariable_GetSetRoundTrip()
    {
        var s = new Shift();
        var snap = PlanningModel.For<Shift, Emp>(x => x.EmployeeField, [s], [A, B]).WithAnyConstraint().Snapshot();
        snap.Variable.Set(s, A);
        Assert.Same(A, s.EmployeeField);
        Assert.Same(A, snap.Variable.Get(s));
    }

    [Fact]
    public void For_ReadOnlyProperty_Throws() =>
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Shift, Emp>(x => x.ReadOnlyEmployee, [], [A]));

    [Fact]
    public void For_MethodCallExpression_Throws() =>
        Assert.Throws<ArgumentException>(() => PlanningModel.For<Shift, Emp>(x => x.GetEmployee(), [], [A]));

    [Fact]
    public void Snapshot_EnumeratesInputsOnce()
    {
        int entityRuns = 0, valueRuns = 0;
        IEnumerable<Shift> Entities() { entityRuns++; yield return new Shift(); }
        IEnumerable<Emp> Values() { valueRuns++; yield return A; }

        var model = PlanningModel.For<Shift, Emp>(x => x.Employee, Entities(), Values()).WithAnyConstraint();
        model.Snapshot();
        model.Snapshot();

        Assert.Equal(1, entityRuns);
        Assert.Equal(1, valueRuns);
    }

    [Fact]
    public void Snapshot_EmptyValuesWithUnpinnedEntity_Throws() =>
        Assert.Throws<ArgumentException>(() =>
            PlanningModel.For<Shift, Emp>(x => x.Employee, [new Shift()], []).WithAnyConstraint().Snapshot());

    [Fact]
    public void Snapshot_EmptyEntities_IsValid()
    {
        var snap = PlanningModel.For<Shift, Emp>(x => x.Employee, [], []).WithAnyConstraint().Snapshot();
        Assert.Empty(snap.Entities);
    }

    [Fact]
    public void Create_DuplicateEntityReference_Throws()
    {
        var s = new Shift();
        Assert.Throws<ArgumentException>(() =>
            PlanningModel.For<Shift, Emp>(x => x.Employee, [s, s], [A]).WithAnyConstraint().Snapshot());
    }

    [Fact]
    public void Snapshot_PinnedEntities_RecordValueIndex()
    {
        var pinned = new Shift { Locked = true, Employee = B };
        var free = new Shift();
        var snap = PlanningModel.For<Shift, Emp>(x => x.Employee, [pinned, free], [A, B])
            .Pin(s => s.Locked).WithAnyConstraint().Snapshot();
        Assert.Equal([true, false], snap.Pinned);
        Assert.Equal([1, -1], snap.PinnedValueIndex);
    }

    [Fact]
    public void Snapshot_PinnedEntityValueNotInRange_Throws()
    {
        var pinned = new Shift { Locked = true, Employee = new Emp("X") };
        Assert.Throws<ArgumentException>(() =>
            PlanningModel.For<Shift, Emp>(x => x.Employee, [pinned], [A, B]).Pin(s => s.Locked).WithAnyConstraint().Snapshot());
    }

    [Fact]
    public void Snapshot_Sequence_BuildsRowsOrdered()
    {
        // row = Skill, order = Day; entities given in mixed order
        Shift[] e =
        [
            new() { Skill = "r1", Day = 3 }, new() { Skill = "r2", Day = 1 }, new() { Skill = "r1", Day = 1 },
            new() { Skill = "r2", Day = 3 }, new() { Skill = "r1", Day = 2 }, new() { Skill = "r2", Day = 2 },
        ];
        var snap = PlanningModel.For<Shift, Emp>(x => x.Employee, e, [A, B])
            .Sequence(s => s.Skill, s => s.Day).WithAnyConstraint().Snapshot();

        Assert.NotNull(snap.Rows);
        Assert.Equal(2, snap.Rows!.Length);
        Assert.Equal([2, 4, 0], snap.Rows[0]);   // r1 appears first (entity 0), ordered by day
        Assert.Equal([1, 5, 3], snap.Rows[1]);
        Assert.Equal([0, 1, 0, 1, 0, 1], snap.RowOf!);
        Assert.Equal([2, 0, 0, 2, 1, 1], snap.PositionInRow!);
    }

    [Fact]
    public void Snapshot_NoSequence_RowsNull() =>
        Assert.Null(PlanningModel.For<Shift, Emp>(x => x.Employee, [new Shift()], [A]).WithAnyConstraint().Snapshot().Rows);

    [Fact]
    public void Snapshot_Sequence_DuplicateOrderInRow_Throws()
    {
        Shift[] e = [new() { Skill = "r1", Day = 1 }, new() { Skill = "r1", Day = 1 }];
        Assert.Throws<ArgumentException>(() =>
            PlanningModel.For<Shift, Emp>(x => x.Employee, e, [A]).Sequence(s => s.Skill, s => s.Day).WithAnyConstraint().Snapshot());
    }
}
