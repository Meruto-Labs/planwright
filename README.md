# Planwright

A planning and scheduling solver for .NET. You describe the rules of your problem in plain C#;
the solver searches for the best assignment and tells you which rules the result breaks, and where.

**Status: 1.0, a stable API.** Versions follow [semantic versioning](https://semver.org): code that compiles against 1.0 keeps compiling with every 1.x.
The plan found for a given seed may differ between versions, because the search may improve.

```
dotnet add package Planwright
```

Works on .NET 8, 9, 10 and 11. Free to use, also commercially, under the MIT license.

## Quick start

Create a console project, add the package, and replace `Program.cs` with this:

```csharp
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
```

It prints the score, who does which job, and how much each rule costs:

```
0hard/-12soft
J1 at 9:00 -> Alice
J2 at 9:00 -> Ben
...
Missing skill: 0hard/0soft
Two jobs at once: 0hard/0soft
Even workload: 0hard/-12soft
```

`0hard` means no hard rule is broken. The soft part is what is left to pay: here two jobs each, 3 × 2² = 12.

## A larger example

Assign an employee to every shift, with pinned shifts, weekly limits and a fairness rule:

```csharp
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

var result = Solver.Create(model)
    .WithSeed(42)
    .TerminateAfter(TimeSpan.FromSeconds(2))
    .Solve();

Console.WriteLine(result.Score);                       // for example 0hard/-222soft
foreach (var match in result.Explanation.Matches.Where(m => m.Score.Hard < 0))
{
    Console.WriteLine($"{match.ConstraintName}: {string.Join(", ", match.Entities)}");
}
```

The samples in this repository, each run with `dotnet run -c Release --project samples/<name>`:

- [QuickStart](https://github.com/Meruto-Labs/planwright/tree/main/samples/QuickStart): the program above.
- [ShiftRostering](https://github.com/Meruto-Labs/planwright/tree/main/samples/ShiftRostering): the larger example, 8 employees over two weeks.
- [ServiceDispatch](https://github.com/Meruto-Labs/planwright/tree/main/samples/ServiceDispatch): 40 service jobs with fixed times and skills; run it with `-- 8` to see an
  overbooked day and the explanation of which jobs must overlap. It also explains why a job did not go to somebody else.
- [Timetabling](https://github.com/Meruto-Labs/planwright/tree/main/samples/Timetabling): 80 lessons of four school classes get a time and a room;
  two decisions made with one variable, whose values are the (time, room) pairs.
- [RoomBooking](https://github.com/Meruto-Labs/planwright/tree/main/samples/RoomBooking): a week of 65 meetings in seven rooms, with seats, video equipment
  and a break between two meetings.
- [WeddingSeating](https://github.com/Meruto-Labs/planwright/tree/main/samples/WeddingSeating): 80 wedding guests at eleven tables: households
  stay together, some guests must not meet, others would like to.
- [LiveReplanning](https://github.com/Meruto-Labs/planwright/tree/main/samples/LiveReplanning): an ASP.NET minimal API that replans a running day: new jobs arrive,
  started jobs are pinned, a search can be cancelled. Run it with `-- --demo` to play a day against its own API.

The last four check their result with plain loops that use neither the solver nor its rules.

How to express your own problem, from rest times and "nobody" to web applications, is in the
[modelling guide](https://github.com/Meruto-Labs/planwright/blob/main/docs/guide.md).

Questions and ideas are welcome in [Discussions](https://github.com/Meruto-Labs/planwright/discussions); bugs in [Issues](https://github.com/Meruto-Labs/planwright/issues).

## How it works

- **Score.** A `HardSoftScore` has a hard and a soft part. Hard is compared first. A solution is feasible when hard is zero.
- **Constraints** come in three shapes: per entity, per pair of entities that share a key, and per group of
  entities that share a key. Groups can be ordered (`orderBy`) and offer `Runs(...)` for rules about consecutive members.
- **Allowed values.** `model.Allow((job, tech) => ...)` limits the values per entity. The others are never tried, so the result cannot contain them.
- **Incremental scoring.** When a move changes one entity, only the pairs and groups that entity belongs to are recomputed.
- **Search.** A greedy construction step, then local search. The default is an annealing search that tunes itself; Late Acceptance, Tabu and Simulated Annealing can be chosen instead.
- **Explanation.** `result.Explanation` lists every constraint's total and every place a constraint contributed.
  `Console.WriteLine(result.Explanation)` prints a readable breakdown.

### Rules for constraint functions

Constraint functions must be **pure**: they may read only the entities they are given and data that does not change
while solving. To check a model, run it once with `.WithFullAssert()`: after every move the score is recomputed from
scratch and compared with the incremental score. It is slow and meant for tests.

### Reproducibility

The same model, seed and **step limit** (`TerminateAfterSteps`) give the same result on every machine and .NET version.
With only a time limit the search stops wherever the clock says, so results can differ between runs. Annealing, the
default, also cools by the clock in that case and takes a different path each run; set a step limit when you need identical results.

### Changing an existing plan

By default `Solve` builds a new plan and ignores the values the entities hold. To repair a plan after a change, start from it:

```csharp
var result = Solver.Create(model)
    .StartFromCurrentValues()              // entities without a (valid) value get one first
    .TerminateAfter(TimeSpan.FromSeconds(1))
    .Solve(cancellationToken);
```

The result is never worse than the completed starting plan, also when the search is cancelled. Two things to know:

- A finished plan is often one that every single move makes worse. The default search leaves such a plan and keeps the best one it
  has seen. An acceptor you set yourself is used as it is, and `Acceptor.LateAcceptance()` can then stay where it started.
- To keep changes small, add a rule that penalizes every entity whose value differs from the old one. `Pin` fixes what must not change at all.

While `Solve` runs, the entities hold values that are being tried out. A program that shows the current plan meanwhile
should solve on copies, as the LiveReplanning sample does. Inside `OnBestSolutionChanged` they hold the plan that is being reported.

### Why not somebody else?

`model.WhatIf(job, technician)` tells what giving one entity another value would do to the plan, without changing it. From the ServiceDispatch sample:

```
job 1 (11:00, 120 min, heating) from T3 to T10: -1hard/-32soft (0hard/-160soft -> -1hard/-192soft)
  Two jobs at once           -1hard/0soft
  Even workload              0hard/-2soft
  More than 6 hours of work  0hard/-30soft
BROKEN: Two jobs at once: job 1 (11:00, 120 min, heating), job 31 (11:00, 90 min, heating)
```

The same is available as properties for a planning screen. Everything else stays as it is; the
[guide](https://github.com/Meruto-Labs/planwright/blob/main/docs/guide.md#why-not-alice) shows how to solve again around such a change.

### Using several cores

```csharp
var result = Solver.Create(model)
    .WithWorkers(8)
    .TerminateAfter(TimeSpan.FromSeconds(5))
    .Solve();
```

Every worker runs its own search with its own random moves, and the best plan of them is the result. With a step limit the
result is the same every time and never worse than that of one worker. Three things to know:

- The workers search on shallow copies of your entities. Rules must look at the properties of an entity, not at which object it is,
  and the planning variable must be stored in the entity itself. `Solve` throws when it notices that this does not hold.
- The rules are called from several threads at once, so they must not change shared data, not even a cache.
- Use at most one worker per physical core. On a machine with 8 cores and 16 threads, 8 workers made 4.5 to 6 times as many steps in
  total as one, on four different problems; 16 workers made hardly more.

More workers help most when one search already has enough time. With a 3 second limit on 12 problems with 3 seeds each, 8 workers gave a better
plan than one in 23 of 36 runs, an equal one in 5 and a worse one in 8, most of those on large rosters: each worker is slower
than a search that has the machine to itself.

### Choosing an acceptor

Most models need none. With a time or step limit the default is `Acceptor.SelfTuningAnnealing()`: it measures how much moves change
your score and sets its temperatures from that, so the size of your weights does not matter. It works in rounds that become
longer, so a search that is cancelled early still returns a finished round.

When `TerminateAfterUnimprovedSteps` or `TerminateWhenScoreReaches` can end the search, the default is Late Acceptance, which goes
downhill directly. Annealing improves nothing for long stretches and would be stopped too soon.

`Acceptor.SimulatedAnnealing(start, end, hardWeight)` lets you set the temperatures yourself, in units of your soft score.

## Limits

- One entity class with one planning variable. Two decisions can be combined into one value, as in the Timetabling sample.
- The variable always has a value. Model "unassigned" or "day off" as an explicit value, like the waiting list in the LiveReplanning sample.
- One thread unless you ask for more with `WithWorkers`; the workers search independently and do not split one search between them.
- No routing or other list-shaped variables.

## Benchmarks

Measured on the Nurse Rostering Benchmark Instances 1 to 10 (5 seeds, 300 s limit, one machine); the full table and method are in [docs/benchmarks.md](https://github.com/Meruto-Labs/planwright/blob/main/docs/benchmarks.md).

- Planwright (one thread, simulated annealing) found a verified feasible roster on every instance with every seed, and ended a median 0% to 7.7% above the best known penalty.
- OR-Tools CP-SAT with one worker ended behind Planwright on 8 of the 10 instances and found no feasible roster on the largest one. One worker is CP-SAT's weaker configuration: its parallel helper strategies need more workers.
- OR-Tools CP-SAT with all 16 cores reached the best known value on 7 of the 10 instances and ended ahead of Planwright on 8 (level on one, behind on one). If you need proven optima and have the cores, use CP-SAT.
- The model written for Planwright is not much shorter than the CP-SAT one (127 against 145 lines), so the project's own go/no-go rule, which asked for half, was not met.
- The acceptor was tuned on these same instances; the default acceptor of that version (Late Acceptance) did clearly worse on this problem. The self-tuning default of 1.1 is not part of these measurements.

## Building

```
dotnet test -c Release
```

Building requires the .NET SDK 11 or later. The package targets `net8.0`, `net9.0`, `net10.0` and `net11.0`, is tested on all four, and has no runtime dependencies.
It is marked as compatible with trimming and Native AOT.

## License

[MIT](https://github.com/Meruto-Labs/planwright/blob/main/LICENSE). The library is free and stays free: the MIT license cannot be withdrawn for a version that
has been published. If paid offerings ever appear, they will be separate add-ons or services, not a change to this package.
