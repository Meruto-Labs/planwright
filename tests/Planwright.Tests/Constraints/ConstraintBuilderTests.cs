namespace Planwright.Tests.Constraints;

public class ConstraintBuilderTests
{
    private static readonly Emp A = new("A");

    private static PlanningModel<Shift, Emp> Model() =>
        PlanningModel.For<Shift, Emp>(s => s.Employee, [new Shift()], [A]);

    [Fact]
    public void Penalize_NegativeConstant_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Model().Constraints(c => c.ForEach("N").Penalize(HardSoftScore.OfSoft(-1))).Snapshot());
        Assert.Throws<ArgumentException>(() =>
            Model().Constraints(c => c.ForEachPair("N", s => s.Employee).Reward(HardSoftScore.OfHard(-1))).Snapshot());
    }

    [Fact]
    public void Snapshot_ConstraintWithoutTerminal_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Model().Constraints(c => c.ForEach("Dangling").Where(_ => true)).Snapshot());
        Assert.Contains("Dangling", ex.Message);
    }

    [Fact]
    public void Snapshot_DuplicateConstraintName_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Model().Constraints(c =>
        {
            c.ForEach("Twice").Penalize(HardSoftScore.OfSoft(1));
            c.ForEachGroup("Twice", s => s.Employee).Penalize(_ => HardSoftScore.OfSoft(1));
        }).Snapshot());
        Assert.Contains("Twice", ex.Message);
    }

    [Fact]
    public void Snapshot_EmptyConstraintName_Throws() =>
        Assert.Throws<ArgumentException>(() =>
            Model().Constraints(c => c.ForEach(" ").Penalize(HardSoftScore.OfSoft(1))).Snapshot());

    [Fact]
    public void Snapshot_NoConstraints_Throws() =>
        Assert.Throws<InvalidOperationException>(() => Model().Snapshot());

    [Fact]
    public void Snapshot_ConstraintsKeepDefinitionOrder()
    {
        var snap = Model().Constraints(c =>
        {
            c.ForEach("One").Penalize(HardSoftScore.OfSoft(1));
            c.ForEachPair("Two", s => s.Employee).Penalize(HardSoftScore.OfSoft(1));
        }).Constraints(c => c.ForEachGroup("Three", s => s.Employee).Penalize(_ => HardSoftScore.Zero)).Snapshot();
        Assert.Equal(["One", "Two", "Three"], snap.Constraints.Select(d => d.Name));
    }
}
