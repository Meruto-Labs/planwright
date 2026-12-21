using Planwright;

// Six service jobs, three technicians. A job needs a skill and takes one hour of the day.
var techs = new[]
{
    new Tech("Alice", ["heating", "cooling"]), new Tech("Ben", ["cooling"]), new Tech("Carol", ["heating", "appliances"]),
};
var jobs = new[]
{
    new Job("J1", 9, "heating"), new Job("J2", 9, "cooling"), new Job("J3", 10, "appliances"),
    new Job("J4", 10, "cooling"), new Job("J5", 11, "heating"), new Job("J6", 11, "heating"),
};

var model = PlanningModel.For<Job, Tech>(j => j.Tech, jobs, techs)
    .Constraints(c =>
    {
        c.ForEach("Missing skill").Where(j => !j.Tech.Skills.Contains(j.Skill)).Penalize(HardSoftScore.OfHard(1));
        c.ForEachPair("Two jobs at once", key: j => j.Tech).Where((a, b) => a.Hour == b.Hour).Penalize(HardSoftScore.OfHard(1));
        c.ForEachGroup("Even workload", key: j => j.Tech).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
    });

var result = Solver.Create(model).WithSeed(1).TerminateAfter(TimeSpan.FromSeconds(1)).Solve();

Console.WriteLine(result.Score);                                    // 0hard/-12soft
foreach (var job in jobs)
{
    Console.WriteLine($"{job.Id} at {job.Hour}:00 -> {job.Tech.Name}");
}

foreach (var rule in result.Explanation.Constraints)
{
    Console.WriteLine($"{rule.Name}: {rule.Score}");
}

record Tech(string Name, string[] Skills);

record Job(string Id, int Hour, string Skill)
{
    public Tech Tech { get; set; } = null!;                         // the solver fills this in
}
