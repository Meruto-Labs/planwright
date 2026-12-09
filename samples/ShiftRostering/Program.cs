using Planwright;
using ShiftRostering;

var roster = RosterModel.Create();

var result = Solver.Create(roster.Model)
    .WithSeed(42)
    .TerminateAfter(TimeSpan.FromSeconds(2))
    .Solve();

Console.WriteLine($"Score: {result.Score}  ({result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s)");
Console.WriteLine();

foreach (var employee in roster.Employees)
{
    var days = roster.Shifts.Where(s => s.Employee == employee).Select(s => $"{s.Day + 1}{s.Type[0]}");
    Console.WriteLine($"{employee.Name,-11} {string.Join(' ', days)}");
}

Console.WriteLine();
foreach (var constraint in result.Explanation.Constraints)
{
    Console.WriteLine($"{constraint.Name,-24} {constraint.Score,-18} {constraint.MatchCount} match(es)");
}

foreach (var match in result.Explanation.Matches.Where(m => m.Score.Hard < 0))
{
    Console.WriteLine($"BROKEN: {match.ConstraintName}: {string.Join(", ", match.Entities)}");
}
