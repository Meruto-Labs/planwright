using Planwright;
using Timetabling;

var school = School.Create();

var result = Solver.Create(school.Model)
    .WithSeed(1)
    .WithWorkers(4)                         // four searches at the same time, the best one wins
    .TerminateAfterSteps(300_000)           // for each worker; with a step limit every run prints the same timetable
    .Solve();

Console.WriteLine($"{result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s");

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
Console.WriteLine(result.Explanation);      // the score, every rule, and what is broken if anything is

Console.WriteLine();
var problems = TimetableCheck.FindProblems(school.Lessons);
Console.WriteLine(problems.Count == 0 ? "Independent check: the timetable is valid." : "Independent check FAILED:");
foreach (string problem in problems)
{
    Console.WriteLine($"  {problem}");
}

return problems.Count == 0 ? 0 : 1;
