# Modelling guide

How to turn a planning problem into a Planwright model. Every code block on this page is compiled and run by the tests of this repository.

- [Entities, values and the variable](#entities-values-and-the-variable)
- [Rules](#rules)
- [Hard, soft and weights](#hard-soft-and-weights)
- [Forbidden values: `Allow` or a hard rule](#forbidden-values-allow-or-a-hard-rule)
- ["Nobody" and "day off"](#nobody-and-day-off)
- [Two decisions, one variable](#two-decisions-one-variable)
- [Rosters: declare the rows](#rosters-declare-the-rows)
- [Repairing a plan](#repairing-a-plan)
- [Why not Alice?](#why-not-alice)
- [In a web application](#in-a-web-application)
- [Using several cores](#using-several-cores)
- [Testing a model](#testing-a-model)
- [When the result is not good enough](#when-the-result-is-not-good-enough)

## Entities, values and the variable

An **entity** is a thing that needs a decision: a shift, a job, a lesson. The **values** are the possible decisions: the
employees, the technicians, the rooms. The **planning variable** is the property that receives the decision.

```csharp
public sealed record Worker(string Name, bool Senior);

public sealed class Duty
{
    public required int Day { get; init; }
    public required int Start { get; init; }                // hour of the day
    public required int End { get; init; }
    public bool NeedsSenior { get; init; }
    public bool Locked { get; init; }
    public Worker? Before { get; init; }                    // who had it in the last published plan
    public Worker Worker { get; set; } = null!;             // the planning variable
}
```

Entities are compared by reference, values with `Equals`. Everything the rules read, except the planning variable, must stay the same while solving.

```csharp
var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers);
```

## Rules

There are three shapes. Pick the narrowest one that fits.

**One entity at a time**, for wishes and requirements of a single decision:

```csharp
c.ForEach("Senior needed").Where(d => d.NeedsSenior && !d.Worker.Senior).Penalize(HardSoftScore.OfHard(1));
```

**Pairs that share a key**, for things that must not happen together. Put as much as possible into the key: only entities with an equal key are compared.

```csharp
c.ForEachPair("Overlap", key: d => (d.Worker, d.Day))
    .Where((a, b) => a.Start < b.End && b.Start < a.End)
    .Penalize(HardSoftScore.OfHard(1));
```

**Groups that share a key**, for counts, sums and sequences:

```csharp
c.ForEachGroup("At most 40 hours a week", key: d => (d.Worker, Week: d.Day / 7))
    .Penalize(g => HardSoftScore.OfHard(Math.Max(0, g.Members.Sum(d => d.End - d.Start) - 40)));
```

A group exists only while it has members. When an empty group matters as well, for example "everybody works at least three days", list the keys:

```csharp
c.ForEachGroup("At least three duties", key: d => d.Worker)
    .IncludingKeys(workers)
    .Penalize(g => HardSoftScore.OfSoft(10 * Math.Max(0, 3 - g.Count)));
```

Squares spread work evenly, because the tenth duty of one worker costs more than the first of another:

```csharp
c.ForEachGroup("Even workload", key: d => d.Worker).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
```

With `orderBy` the members are sorted, so a rule can look at neighbours:

```csharp
c.ForEachGroup("11 hours of rest", key: d => d.Worker, orderBy: d => (d.Day * 24) + d.Start)
    .Penalize(g =>
    {
        int broken = 0;
        for (int i = 1; i < g.Count; i++)
        {
            var (earlier, later) = (g.Members[i - 1], g.Members[i]);
            int rest = ((later.Day - earlier.Day) * 24) + later.Start - earlier.End;
            broken += rest < 11 ? 1 : 0;
        }

        return HardSoftScore.OfHard(broken);
    });
```

A rule returns how badly it is broken, not only that it is broken. The search can then see that 42 hours are better than 50.

## Hard, soft and weights

Hard points are for plans that cannot be used, soft points for plans that are less nice. Any hard point outweighs all soft points.
Give soft rules weights in one currency: decide what one duty too many costs, and express the other wishes relative to it.

## Forbidden values: `Allow` or a hard rule

`Allow` removes values before the search starts. They are never tried, and the result cannot contain them:

```csharp
model.Allow((duty, worker) => worker.Senior || !duty.NeedsSenior);
```

It can only look at one entity and one value, and it is evaluated when `Solver.Create` is called. Use a hard rule instead
when a plan that breaks it is still better than none: the result then shows which duty could not be filled properly.

## "Nobody" and "day off"

The variable always has a value. Make "nobody" a value of your own, give it a price, and leave it out of the rules that do not apply to it:

```csharp
var nobody = new Worker("nobody", Senior: true);
var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, [nobody, .. workers])
    .Constraints(c =>
    {
        c.ForEach("Open duty").Where(d => d.Worker == nobody).Penalize(HardSoftScore.OfSoft(1_000));
        c.ForEachPair("Same day", key: d => (d.Worker, d.Day)).Where((a, _) => a.Worker != nobody).Penalize(HardSoftScore.OfHard(1));
    });
```

The [LiveReplanning](https://github.com/Meruto-Labs/planwright/tree/main/samples/LiveReplanning) sample does this with a waiting list.

## Two decisions, one variable

When an entity needs two decisions, such as a time and a room, make the pair the value and list every combination. The
[Timetabling](https://github.com/Meruto-Labs/planwright/tree/main/samples/Timetabling) sample shows it with 150 (time, room) pairs. The number of values is
the product of both lists, so this suits lists of moderate length.

## Rosters: declare the rows

When there is one entity per employee and day, and the value is the kind of shift, tell the solver about the rows. It then also moves whole blocks of days:

```csharp
model.Sequence(row: cell => cell.Employee, order: cell => cell.Day);
```

## Repairing a plan

Start from the values the entities hold, fix what must stay, and price every change:

```csharp
var model = PlanningModel.For<Duty, Worker>(d => d.Worker, duties, workers)
    .Pin(d => d.Locked)
    .Constraints(c =>
    {
        c.ForEachPair("Same day", key: d => (d.Worker, d.Day)).Penalize(HardSoftScore.OfHard(1));
        c.ForEach("Changed").Where(d => d.Before is not null && d.Worker != d.Before).Penalize(HardSoftScore.OfSoft(5));
    });
var result = Solver.Create(model)
    .StartFromCurrentValues()
    .TerminateAfter(TimeSpan.FromMilliseconds(200))
    .Solve();
```

Entities without a value, or with one that is no longer in the list, get one first. So a worker who called in sick only has to be left out of `workers`.

## Why not Alice?

Somebody looks at the plan and asks why a duty did not go to Alice. `WhatIf` gives the answer without changing the plan:

```csharp
var change = model.WhatIf(duty, alice);
Console.WriteLine(change);                          // the difference, the rules that change, the places that break
bool possible = change.IsAllowed && !change.IsPinned && change.After.IsFeasible;
```

Only this one entity changes, everybody else keeps their duties. To see what the plan would look like if it were built around
the wish, make the change, pin it and solve again:

```csharp
duty.Worker = alice;
model.Pin(d => d == duty);
var around = Solver.Create(model)
    .StartFromCurrentValues()
    .TerminateAfterSteps(20_000)
    .Solve();
```

`WhatIf` sets the value on the entity for a moment, so do not call it while a search runs on the same entities.

## In a web application

`Solve` blocks its thread and writes trial values into the entities. Give it copies, run it with `Task.Run`, and pass a cancellation token.
During `OnBestSolutionChanged` the entities hold the reported plan, so that is the place to publish an intermediate one:

```csharp
IReadOnlyDictionary<int, string> published = new Dictionary<int, string>();
var result = await Task.Run(() => Solver.Create(model)
    .TerminateAfter(TimeSpan.FromMilliseconds(200))
    .OnBestSolutionChanged((_, _) => Volatile.Write(ref published, duties.ToDictionary(d => d.Day, d => d.Worker.Name)))
    .Solve(cancellationToken));
```

A cancelled solve does not throw. It returns the best plan found, with `Status` set to `Cancelled`.

## Using several cores

`WithWorkers` runs several independent searches at the same time and keeps the best plan:

```csharp
var result = Solver.Create(model)
    .WithWorkers(4)
    .TerminateAfterSteps(20_000)            // for each worker
    .Solve();
```

The workers search on copies of the entities. A rule that uses an entity as a dictionary key, or compares it with one
particular object, does not recognise the copy; use an id instead. In a web application, remember that the
workers of all requests share the same cores.

## Testing a model

Rules must be pure: the same entities with the same values always give the same score. `WithFullAssert` checks that after every move. It is slow, so use it in a test with few steps:

```csharp
var result = Solver.Create(model).WithSeed(1).WithFullAssert().TerminateAfterSteps(500).Solve();
```

Also check a finished plan with a few plain loops that do not use your rules. A rule with a mistake in it reports a
perfect score for a wrong plan, and the solver will find that plan.

## When the result is not good enough

1. Print `result.Explanation`. It names the rules that cost most and, for hard rules, the entities involved.
2. A hard rule stays broken: check by hand whether the plan is possible at all. Three large meetings at once do not fit into two large rooms.
3. Give it more time and see whether the score still improves.
4. Do not end the search with `TerminateAfterUnimprovedSteps` when quality matters more than time: a time or step limit selects the stronger default search.
5. Return graded penalties. A rule that only says "broken" gives the search nothing to follow.
