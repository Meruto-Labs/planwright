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
