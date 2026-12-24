# Changelog

## Unreleased

- New sample: WeddingSeating.
- The package description mentions shift scheduling, so that a search on nuget.org finds it.

## 1.1.0

- New default search: with a time or step limit, `Solve` uses `Acceptor.SelfTuningAnnealing()`. It measures how much moves change the score and derives its temperatures from that. The API is unchanged, but the plan found for a given seed differs from 1.0. `WithAcceptor(Acceptor.LateAcceptance())` brings back the search of 1.0 for plans that are built from scratch.
- New: `WithWorkers(count)` runs several independent searches on threads of their own and returns the best plan. Without it nothing runs in parallel, as before.
- New: `model.WhatIf(entity, value)` explains what giving one entity another value would do to the plan: the difference, the rules that change and the places that would break.
- Unchanged: a search that `TerminateAfterUnimprovedSteps` or `TerminateWhenScoreReaches` can end still uses Late Acceptance.
- Fixed: repairing a plan with a broken hard rule could trade away the soft score and not win it back.
- Benchmark tool: `--acceptor auto` measures the new default. The published measurements are unchanged and were taken before it.

## 1.0.0

The API is stable from here on: no breaking changes before 2.0. Code written for 0.2.0 compiles unchanged; packing the library checks that.

- New: `PlanningModel.Allow((entity, value) => ...)` limits the values an entity may take. The search never tries the others. Pinned entities are exempt.
- Changed: `StartFromCurrentValues()` with the default acceptor no longer gets stuck in a plan that every single move makes worse. Solving from scratch and acceptors set with `WithAcceptor` behave as before.
- Changed: calling `Solve` on a solver that is already running throws an `InvalidOperationException`. Before, both runs wrote into the same entities.
- Fixed: `HardSoftScore.ToString()` no longer depends on the culture; some cultures use another minus sign.
- Fixed: `StartFromCurrentValues()` failed when the value list contained null.
- Specified and tested: during `OnBestSolutionChanged` the entities hold the reported plan.
- Every public member is documented; the package is marked as compatible with trimming and Native AOT and has an icon.
- New [modelling guide](https://github.com/Meruto-Labs/planwright/blob/main/docs/guide.md), whose code is compiled and run by the tests.
- Samples: Timetabling and LiveReplanning use `Allow`; LiveReplanning repairs with the default acceptor.

## 0.2.0

- New: `StartFromCurrentValues()` repairs an existing plan instead of building a new one. Entities without a value, or with one that is no longer in the value list, get one first.
- New: `ScoreExplanation.ToString()` returns a readable breakdown: the score, one line per constraint, and the places where a hard rule is broken.
- Fixed: tabu search checks the time limit and cancellation inside a step. Before, the clock was read only every 256 steps, each of which evaluates many moves, so slow rules could overrun the limit by far.
- Documentation: entities hold trial values while `Solve` runs; which acceptors to use when repairing a plan.
- Three new samples: Timetabling, RoomBooking and LiveReplanning (an ASP.NET minimal API). The quick start uses English names.
- Benchmark tool: the report shows the feasible seeds at every checkpoint; `--resume` refuses records that were taken with another time limit, acceptor or number of cores, or that do not say; resuming after a cut-off last line no longer damages the records file. The published measurements are unchanged.

## 0.1.2

- No code changes. The README opens with a quick start that can be pasted and run; two new samples (QuickStart, ServiceDispatch).

## 0.1.1

- Targets .NET 8, 9, 10 and 11; the tests run on all four.
- A time limit now also stops a slow construction phase; before, only the search that follows it was limited.
- If a rule throws before the first complete assignment exists, the entities get back the values they held when `Solve` was called.
- A null key passed to `IncludingKeys` is reported with the name of the constraint.
- Groups that become empty are forgotten, so rules whose keys take many different values no longer keep growing in memory.
- Documentation: `Pin` is evaluated when `Solver.Create` is called; a note on choosing an acceptor.
- Benchmark tool: never overwrites an existing records file without `--resume`, ignores a cut-off last line, and decides the go/no-go on instances 1 to 10 only.

## 0.1.0

- First release.
