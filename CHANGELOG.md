# Changelog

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
