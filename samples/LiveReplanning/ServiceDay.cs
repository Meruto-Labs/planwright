namespace LiveReplanning;

public sealed class Technician(string name, params string[] skills)
{
    public string Name { get; } = name;

    public IReadOnlyList<string> Skills { get; } = skills;

    public override string ToString() => Name;
}

public sealed record Job(int Id, int Start, int Minutes, string Skill)          // planning entity
{
    public int End => Start + Minutes;

    public Technician Technician { get; set; } = null!;                         // planning variable

    /// <summary>The technician of the last published plan; the customer has already been told this name.</summary>
    public Technician? Promised { get; init; }

    public override string ToString() => $"job {Id} ({ServiceDay.Clock(Start)}, {Minutes} min, {Skill})";
}

/// <summary>The data of the example: four technicians and the jobs known in the morning.</summary>
public static class ServiceDay
{
    /// <summary>
    /// A planning variable always has a value, so "nobody yet" is a value of its own. The rules treat it as a list
    /// that can hold any number of jobs, at a high price for each.
    /// </summary>
    public static Technician WaitingList { get; } = new("waiting list");

    public static IReadOnlyList<Technician> Technicians { get; } =
    [
        new("Alice", "heating", "cooling"), new("Ben", "cooling", "appliances"),
        new("Carol", "heating", "appliances"), new("David", "heating", "cooling", "appliances"),
    ];

    public static IReadOnlyList<Job> MorningJobs { get; } =
    [
        new(1, 8 * 60, 90, "heating"), new(2, 8 * 60, 120, "cooling"), new(3, (8 * 60) + 30, 60, "appliances"),
        new(4, 9 * 60, 90, "heating"), new(5, 10 * 60, 60, "cooling"), new(6, 10 * 60, 120, "appliances"),
        new(7, 11 * 60, 90, "heating"), new(8, 12 * 60, 60, "cooling"), new(9, 13 * 60, 120, "appliances"),
        new(10, 13 * 60, 60, "heating"), new(11, 14 * 60, 90, "cooling"), new(12, 15 * 60, 60, "heating"),
    ];

    public static string Clock(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
}

/// <summary>Checks a finished plan with plain loops. Uses neither the solver nor its rules.</summary>
public static class PlanCheck
{
    public static IReadOnlyList<string> FindProblems(IReadOnlyList<Job> before, IReadOnlyList<Job> after, int now)
    {
        var problems = new List<string>();
        foreach (var job in after)
        {
            if (job.Technician is null)
            {
                problems.Add($"{job} has no technician and is not on the waiting list");
                continue;
            }

            if (job.Start <= now && before.FirstOrDefault(b => b.Id == job.Id) is { } old && old.Technician != job.Technician)
            {
                problems.Add($"{job} had started with {old.Technician} but was moved to {job.Technician}");
            }

            if (job.Technician == ServiceDay.WaitingList)
            {
                continue;
            }

            if (!job.Technician.Skills.Contains(job.Skill))
            {
                problems.Add($"{job.Technician} cannot do {job}");
            }

            foreach (var other in after)
            {
                if (other.Id > job.Id && other.Technician == job.Technician && other.Start < job.End && job.Start < other.End)
                {
                    problems.Add($"{job.Technician} has {job} and {other} at the same time");
                }
            }
        }

        return problems;
    }
}
