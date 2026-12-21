using Planwright;
using Timetabling;

var school = School.Create();

var result = Solver.Create(school.Model)
    .WithSeed(1)
    .TerminateAfterSteps(1_000_000)         // a step limit, so that every run prints the same timetable
    .Solve();

Console.WriteLine($"Score: {result.Score}  ({result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s)");

string[] days = ["Mon", "Tue", "Wed", "Thu", "Fri"];
foreach (var schoolClass in school.Classes)
{
    Console.WriteLine();
    Console.WriteLine($"{schoolClass.Name,-6}{string.Concat(days.Select(d => $"{d,-18}"))}".TrimEnd());
    for (int period = 0; period < School.Periods; period++)
    {
        var cells = days.Select((_, day) => school.Lessons.FirstOrDefault(
            l => l.Class == schoolClass && l.Place.Day == day && l.Place.Period == period));
        Console.WriteLine($"{period + 1,-6}{string.Concat(cells.Select(l => $"{(l is null ? "-" : $"{l.Subject}, {l.Place.Room}"),-18}"))}".TrimEnd());
    }
}

Console.WriteLine();
foreach (var rule in result.Explanation.Constraints)
{
    Console.WriteLine($"{rule.Name,-26} {rule.Score,-18} {rule.MatchCount} match(es)");
}

foreach (var match in result.Explanation.Matches.Where(m => m.Score.Hard < 0))
{
    Console.WriteLine($"BROKEN: {match.ConstraintName}: {string.Join(", ", match.Entities)}");
}

Console.WriteLine();
var problems = TimetableCheck.FindProblems(school.Lessons);
Console.WriteLine(problems.Count == 0 ? "Independent check: the timetable is valid." : "Independent check FAILED:");
foreach (string problem in problems)
{
    Console.WriteLine($"  {problem}");
}

return problems.Count == 0 ? 0 : 1;
