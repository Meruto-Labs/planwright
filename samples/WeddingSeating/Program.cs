using Planwright;
using WeddingSeating;

var wedding = Wedding.Create();

var result = Solver.Create(wedding.Model)
    .WithSeed(1)
    .TerminateAfterSteps(500_000)           // a step limit, so that every run prints the same plan
    .Solve();

Console.WriteLine($"{result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s");
Console.WriteLine();
foreach (var table in wedding.Tables)
{
    var households = wedding.Guests.Where(g => g.Table == table).GroupBy(g => (g.Circle, g.Household)).OrderBy(h => h.Key.Circle)
        .Select(h => $"{string.Join(" & ", h.Select(g => g.Name.Split(' ')[0]))} {h.Key.Household}");
    Console.WriteLine($"Table {table.Number,2}{(table.NextToTheBand ? " (band)" : "       ")}  {string.Join(", ", households)}");
}

Console.WriteLine();
Console.WriteLine(result.Explanation);      // the score, every rule, and what is broken if anything is

// "Could they not sit together?" asked for the first pair that must not meet
var guest = wedding.Guests.First(g => g.Avoids is not null);
var avoided = wedding.Guests.First(g => g.Name == guest.Avoids);
Console.WriteLine();
Console.WriteLine(wedding.Model.WhatIf(guest, avoided.Table));

Console.WriteLine();
var problems = SeatingCheck.FindProblems(wedding.Guests);
Console.WriteLine(problems.Count == 0 ? "Independent check: the seating plan is valid." : "Independent check FAILED:");
foreach (string problem in problems)
{
    Console.WriteLine($"  {problem}");
}

return problems.Count == 0 ? 0 : 1;
