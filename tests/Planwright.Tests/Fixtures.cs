namespace Planwright.Tests;

public sealed class Emp(string name)
{
    public string Name { get; } = name;
    public override string ToString() => Name;
}

public sealed class Shift
{
    public int Day { get; init; }
    public string Skill { get; init; } = "";
    public bool Locked { get; init; }
    public Emp Employee { get; set; } = null!;
    public Emp EmployeeField = null!;
    public Emp ReadOnlyEmployee { get; } = null!;
    public Emp GetEmployee() => Employee;
    public override string ToString() => $"S(day {Day})";
}

internal static class TestModels
{
    public static PlanningModel<Shift, Emp> WithAnyConstraint(this PlanningModel<Shift, Emp> model) =>
        model.Constraints(c => c.ForEach("Any").Penalize(HardSoftScore.OfSoft(1)));

    public static bool[] AllAssigned(int count) => Enumerable.Repeat(true, count).ToArray();
}

/// <summary>Four shifts on days [1,1,2,3], employees A and B, assignment S0=A,S1=A,S2=A,S3=B.</summary>
internal sealed class TinyRoster
{
    public Emp A { get; } = new("A");
    public Emp B { get; } = new("B");
    public Shift[] Shifts { get; }
    public PlanningModel<Shift, Emp> Model { get; }

    public TinyRoster()
    {
        Shifts = [new() { Day = 1 }, new() { Day = 1 }, new() { Day = 2 }, new() { Day = 3 }];
        Shifts[0].Employee = A;
        Shifts[1].Employee = A;
        Shifts[2].Employee = A;
        Shifts[3].Employee = B;
        Model = PlanningModel.For<Shift, Emp>(s => s.Employee, Shifts, [A, B])
            .Constraints(c =>
            {
                c.ForEach("Not B").Where(s => s.Employee == B).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Same day", key: s => s.Employee).Where((a, b) => a.Day == b.Day).Penalize(HardSoftScore.OfHard(1));
                c.ForEachGroup("Load squared", key: s => s.Employee).IncludingKeys([A, B])
                    .Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
            });
    }
}
