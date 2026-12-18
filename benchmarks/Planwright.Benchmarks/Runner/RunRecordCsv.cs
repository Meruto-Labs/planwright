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

    /// <summary>
    /// Opens the records file for a run. Without <paramref name="resume"/> a file that already holds records is
    /// never overwritten; with it the records are returned and new ones are appended.
    /// </summary>
    public static IReadOnlyList<RunRecord> Open(string path, bool resume)
    {
        var existing = File.Exists(path) ? ReadAll(File.ReadAllText(path)) : [];
        if (existing.Count > 0 && !resume)
        {
            throw new InvalidOperationException(
                $"{path} already holds {existing.Count} records. Pass --resume to continue that run, or choose another --out.");
        }

        if (existing.Count == 0)
        {
            File.WriteAllText(path, Header + "\n");
        }

        return existing;
    }

    /// <summary>Reads every record. A last line that is cut off (the run was stopped while writing it) is ignored.</summary>
    public static IReadOnlyList<RunRecord> ReadAll(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != Header).ToList();
        var records = new List<RunRecord>();
        for (int i = 0; i < lines.Count; i++)
        {
            try
            {
                records.Add(Parse(lines[i]));
            }
            catch (Exception e) when (i == lines.Count - 1 && e is FormatException or IndexOutOfRangeException)
            {
            }
        }

        return records;
    }
}
