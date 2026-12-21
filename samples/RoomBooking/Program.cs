using Planwright;
using RoomBooking;

var office = Office.Create();

var result = Solver.Create(office.Model)
    .WithSeed(1)
    .TerminateAfterSteps(500_000)           // a step limit, so that every run prints the same plan
    .Solve();

Console.WriteLine($"Score: {result.Score}  ({result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s)");

string[] days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
for (int day = 0; day < days.Length; day++)
{
    Console.WriteLine();
    Console.WriteLine(days[day]);
    foreach (var room in office.Rooms)
    {
        var booked = office.Meetings.Where(m => m.Day == day && m.Room == room).OrderBy(m => m.Start)
            .Select(m => $"{Time(m.Start)}-{Time(m.End)} {m.Title} ({m.People})");
        Console.WriteLine($"  {room.Name,-7}{room.Seats,3} seats: {string.Join(", ", booked)}".TrimEnd());
    }
}

Console.WriteLine();
foreach (var rule in result.Explanation.Constraints)
{
    Console.WriteLine($"{rule.Name,-20} {rule.Score,-18} {rule.MatchCount} match(es)");
}

foreach (var match in result.Explanation.Matches.Where(m => m.Score.Hard < 0))
{
    Console.WriteLine($"BROKEN: {match.ConstraintName}: {string.Join(", ", match.Entities)}");
}

Console.WriteLine();
var problems = BookingCheck.FindProblems(office.Meetings);
Console.WriteLine(problems.Count == 0 ? "Independent check: the plan is valid." : "Independent check FAILED:");
foreach (string problem in problems)
{
    Console.WriteLine($"  {problem}");
}

return problems.Count == 0 ? 0 : 1;

static string Time(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
