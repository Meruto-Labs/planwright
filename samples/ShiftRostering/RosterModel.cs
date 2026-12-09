using Planwright;

namespace ShiftRostering;

public sealed record Employee(string Name, IReadOnlySet<string> Skills)
{
    public override string ToString() => Name;
}

public sealed class Shift               // planning entity
{
    public required int Day { get; init; }
    public required string Type { get; init; }
    public required string RequiredSkill { get; init; }
    public bool IsLocked { get; init; }
    public Employee Employee { get; set; } = null!;   // planning variable

    public override string ToString() => $"day {Day} {Type}";
}

public sealed record Roster(
    IReadOnlyList<Shift> Shifts, IReadOnlyList<Employee> Employees, PlanningModel<Shift, Employee> Model);

public static class RosterModel
{
    /// <summary>Two weeks, three shifts a day, eight employees.</summary>
    public static Roster Create()
    {
        var employees = Enumerable.Range(0, 8).Select(i => new Employee(
            $"Employee {i + 1}",
            new HashSet<string>(new[] { "general", i % 2 == 0 ? "senior" : null, i % 3 == 0 ? "icu" : null }.OfType<string>())))
            .ToArray();

        string[] types = ["Early", "Late", "Night"];
        var shifts = (
            from day in Enumerable.Range(0, 14)
            from type in types
            select new Shift
            {
                Day = day,
                Type = type,
                RequiredSkill = type == "Night" ? "senior" : (day + Array.IndexOf(types, type)) % 4 == 0 ? "icu" : "general",
            }).ToArray();

        var model = PlanningModel.For<Shift, Employee>(
                variable: s => s.Employee,
                entities: shifts,
                values: employees)
            .Pin(s => s.IsLocked)
            .Constraints(c =>
            {
                // 1) One entity at a time
                c.ForEach("Skill mismatch")
                    .Where(s => !s.Employee.Skills.Contains(s.RequiredSkill))
                    .Penalize(HardSoftScore.OfHard(1));

                // 2) Pairs of entities that share a key
                c.ForEachPair("Two shifts on one day", key: s => s.Employee)
                    .Where((a, b) => a.Day == b.Day)
                    .Penalize(HardSoftScore.OfHard(1));

                // 3) Groups of entities that share a key
                c.ForEachGroup("Max 5 shifts per week", key: s => (s.Employee, Week: s.Day / 7))
                    .Penalize(g => HardSoftScore.OfHard(Math.Max(0, g.Count - 5)));

                c.ForEachGroup("Fair distribution", key: s => s.Employee)
                    .IncludingKeys(employees)                 // an employee with no shifts still counts
                    .Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
            });

        return new Roster(shifts, employees, model);
    }
}
