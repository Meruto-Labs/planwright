using Planwright;

// Field service dispatch: 40 jobs on one day, each with a fixed start, a length and a required skill.
// Run with a number to change the team size; with 8 technicians the day cannot be done without overlaps,
// and the result shows exactly how many are unavoidable.
int teamSize = args.Length > 0 ? int.Parse(args[0]) : 10;
string[] skills = ["cooling", "heating", "appliances"];
var random = new Random(7);
var technicians = Enumerable.Range(1, teamSize)
    .Select(i => new Technician($"T{i}", skills.Where((_, s) => s == i % 3 || s == (i + 1) % 3).ToHashSet()))
    .ToList();
var jobs = Enumerable.Range(1, 40)
    .Select(i => new Job(i, Start: (8 * 60) + (random.Next(0, 18) * 30), Minutes: 60 + (random.Next(0, 3) * 30), Skill: skills[random.Next(3)]))
    .ToList();

var model = PlanningModel.For<Job, Technician>(j => j.Technician, jobs, technicians)
    .Constraints(c =>
    {
        c.ForEach("Missing skill").Where(j => !j.Technician.Skills.Contains(j.Skill)).Penalize(HardSoftScore.OfHard(1));
        c.ForEachPair("Two jobs at once", key: j => j.Technician).Where((a, b) => a.Start < b.End && b.Start < a.End)
            .Penalize(HardSoftScore.OfHard(1));
        c.ForEachGroup("Even workload", key: j => j.Technician).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
        c.ForEachGroup("More than 6 hours of work", key: j => j.Technician)
            .Penalize(g => HardSoftScore.OfSoft(Math.Max(0, g.Members.Sum(j => j.Minutes) - 360)));
    });

var result = Solver.Create(model).WithSeed(1).TerminateAfter(TimeSpan.FromSeconds(3)).Solve();

Console.WriteLine($"Score: {result.Score}  ({result.Steps:N0} steps in {result.Elapsed.TotalSeconds:F1} s)");
Console.WriteLine();
foreach (var technician in technicians)
{
    var mine = jobs.Where(j => j.Technician == technician).OrderBy(j => j.Start).ToList();
    Console.WriteLine($"{technician.Name,-4} {mine.Count} jobs, {mine.Sum(j => j.Minutes),3} min: " +
                      string.Join(" ", mine.Select(j => $"{j.Start / 60:00}:{j.Start % 60:00}")));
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

// "Why did job 1 not go to somebody else?" Two of those who have the skill:
Console.WriteLine();
foreach (var technician in technicians.Where(t => t != jobs[0].Technician && t.Skills.Contains(jobs[0].Skill)).Take(2))
{
    Console.WriteLine(model.WhatIf(jobs[0], technician));
}

sealed class Technician(string name, HashSet<string> skills)
{
    public string Name { get; } = name;

    public HashSet<string> Skills { get; } = skills;

    public override string ToString() => Name;
}

sealed record Job(int Id, int Start, int Minutes, string Skill)
{
    public int End => Start + Minutes;

    public Technician Technician { get; set; } = null!;

    public override string ToString() => $"job {Id} ({Start / 60:00}:{Start % 60:00}, {Minutes} min, {Skill})";
}
