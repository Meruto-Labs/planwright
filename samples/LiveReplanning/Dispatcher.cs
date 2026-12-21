using Planwright;

namespace LiveReplanning;

public sealed record NewJob(TimeOnly Start, int Minutes, string Skill);

public sealed record PlannedJob(int Id, string Start, int Minutes, string Skill, string Technician, bool HasStarted);

public sealed record RuleTotal(string Rule, string Score, int Matches);

/// <summary>A published plan. Never changes, so it can be read while the next search runs.</summary>
public sealed record PlanView(
    string Time, string Score, bool IsFeasible, string Status, long Steps,
    IReadOnlyList<PlannedJob> Jobs, IReadOnlyList<RuleTotal> Rules, IReadOnlyList<string> Problems);

/// <summary>
/// Keeps the plan of the day. Every change goes the same way: the newest request cancels the search of the one before
/// it, waits until that search has published the best plan it found, applies its change and searches again.
/// </summary>
public sealed class Dispatcher(long quickSteps)
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _turn = new(1);      // held while the fields below change or a search runs
    private CancellationTokenSource? _newest;
    private IReadOnlyList<Job> _jobs = ServiceDay.MorningJobs;
    private int _now = 7 * 60;
    private volatile PlanView? _plan;

    /// <summary>The last published plan; null before the first one.</summary>
    public PlanView? Plan => _plan;

    public Task<PlanView> PlanMorningAsync() => ChangeAndSearchAsync(() => { }, quickSteps, default);

    /// <summary>Adds a job and plans it. When the token is cancelled the job is still added; only the search ends early.</summary>
    public Task<PlanView> AddJobAsync(NewJob job, CancellationToken cancellationToken = default) => ChangeAndSearchAsync(
        () =>
        {
            int start = (job.Start.Hour * 60) + job.Start.Minute;
            Require(start > _now, $"The job must start after {ServiceDay.Clock(_now)}.");
            Require(job.Minutes is > 0 and <= 8 * 60, "A job takes 1 to 480 minutes.");
            Require(ServiceDay.Technicians.Any(t => t.Skills.Contains(job.Skill)), $"Nobody has the skill '{job.Skill}'.");
            _jobs = [.. _jobs, new Job(_jobs.Count + 1, start, job.Minutes, job.Skill)];
        },
        quickSteps, cancellationToken);

    /// <summary>Moves the clock of the example; jobs that have started by then no longer change hands.</summary>
    public Task<PlanView> MoveClockAsync(int minutes, CancellationToken cancellationToken = default) => ChangeAndSearchAsync(
        () =>
        {
            Require(minutes >= _now, $"It is already {ServiceDay.Clock(_now)}.");
            _now = minutes;
        },
        quickSteps, cancellationToken);

    /// <summary>Looks for a better plan for as long as it is given; meant to run in the background.</summary>
    public Task<PlanView> SearchAsync(long steps, CancellationToken cancellationToken = default) =>
        ChangeAndSearchAsync(() => { }, steps, cancellationToken);

    /// <summary>Stops the running search, if any, and returns the best plan it found.</summary>
    public async Task<PlanView> StopSearchAsync()
    {
        lock (_sync)
        {
            _newest?.Cancel();
        }

        await _turn.WaitAsync();
        try
        {
            return _plan ?? throw new InvalidOperationException("There is no plan yet.");
        }
        finally
        {
            _turn.Release();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }

    private async Task<PlanView> ChangeAndSearchAsync(Action change, long steps, CancellationToken cancellationToken)
    {
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_sync)
        {
            _newest?.Cancel();
            _newest = mine;
        }

        await _turn.WaitAsync(CancellationToken.None);
        try
        {
            change();
            return _plan = await Task.Run(() => Search(steps, mine.Token), CancellationToken.None);
        }
        finally
        {
            _turn.Release();
            lock (_sync)
            {
                _newest = _newest == mine ? null : _newest;
            }
        }
    }

    private PlanView Search(long steps, CancellationToken cancellationToken)
    {
        // The solver tries values out on the entities themselves, so it works on copies.
        var before = _jobs;
        int now = _now;
        var waiting = ServiceDay.WaitingList;
        var jobs = before.Select(j => j with { Promised = j.Technician == waiting ? null : j.Technician }).ToArray();

        // The waiting list comes first: a search that is cancelled at once gives new jobs the first value.
        var model = PlanningModel.For<Job, Technician>(j => j.Technician, jobs, [waiting, .. ServiceDay.Technicians])
            .Pin(j => j.Start <= now)
            .Constraints(c =>
            {
                c.ForEach("Missing skill").Where(j => j.Technician != waiting && !j.Technician.Skills.Contains(j.Skill))
                    .Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Two jobs at once", key: j => j.Technician)
                    .Where((a, b) => a.Technician != waiting && a.Start < b.End && b.Start < a.End)
                    .Penalize(HardSoftScore.OfHard(1));
                c.ForEach("On the waiting list").Where(j => j.Technician == waiting).Penalize(HardSoftScore.OfSoft(100));
                c.ForEach("Not the technician promised").Where(j => j.Promised is not null && j.Technician != j.Promised)
                    .Penalize(HardSoftScore.OfSoft(10));
                c.ForEachGroup("Even workload", key: j => j.Technician)
                    .Penalize(g => HardSoftScore.OfSoft(g.Key == waiting ? 0 : g.Count * g.Count));
            });

        // Tabu search, because the current plan usually is one that no single move improves. The default acceptor stays
        // in such a plan; tabu search also makes room for a new job by first moving another one.
        var result = Solver.Create(model)
            .WithSeed(1)
            .WithAcceptor(Acceptor.Tabu())
            .StartFromCurrentValues()
            .TerminateAfterSteps(steps)
            .Solve(cancellationToken);

        _jobs = jobs;
        return new PlanView(
            ServiceDay.Clock(now), result.Score.ToString(), result.Score.IsFeasible, result.Status.ToString(), result.Steps,
            jobs.OrderBy(j => j.Start).ThenBy(j => j.Id).Select(j => new PlannedJob(
                j.Id, ServiceDay.Clock(j.Start), j.Minutes, j.Skill, j.Technician.Name, j.Start <= now)).ToArray(),
            result.Explanation.Constraints.Select(r => new RuleTotal(r.Name, r.Score.ToString(), r.MatchCount)).ToArray(),
            PlanCheck.FindProblems(before, jobs, now));
    }
}
