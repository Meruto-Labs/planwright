# Changelog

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
