using System.Globalization;

namespace Planwright.Benchmarks.Runner;

/// <summary>The raw records file: one line per run, written as the runs finish so that a stopped run can be resumed.</summary>
public static class RunRecordCsv
{
    public const string Header = "instance,solver,seed,feasible,penalty10,penalty60,penaltyLimit,secondsToFeasible";

    public static string Format(RunRecord r) => string.Create(CultureInfo.InvariantCulture,
        $"{r.Instance},{r.Solver},{r.Seed},{r.FeasibleAt300},{r.PenaltyAt10},{r.PenaltyAt60},{r.PenaltyAt300},{r.TimeToFeasible?.TotalSeconds:0.000}");

    public static RunRecord Parse(string line)
    {
        string[] p = line.Trim().Split(',');
        var inv = CultureInfo.InvariantCulture;
        long? Number(string s) => s.Length == 0 ? null : long.Parse(s, inv);
        return new RunRecord(
            int.Parse(p[0], inv), p[1], int.Parse(p[2], inv), bool.Parse(p[3]), Number(p[4]), Number(p[5]), Number(p[6]),
            p[7].Length == 0 ? null : TimeSpan.FromSeconds(double.Parse(p[7], inv)));
    }

    public static IReadOnlyList<RunRecord> ReadAll(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != Header).Select(Parse).ToList();
}
