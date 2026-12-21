using System.Globalization;

namespace Planwright.Benchmarks.Runner;

/// <summary>The settings that decide what a record means; records taken with different ones must not be mixed.</summary>
public sealed record RunSettings(int LimitSeconds, string Acceptor, int Cores)
{
    /// <summary>The first line of a records file.</summary>
    public string ToLine() => "# " + string.Join(' ', Parts());

    /// <summary>What differs from the settings in <paramref name="line"/>, for example "limit=60 instead of limit=300".</summary>
    public IReadOnlyList<string> DifferencesFrom(string line)
    {
        string[] recorded = line.TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Parts().Except(recorded).Select(part =>
        {
            string name = part[..(part.IndexOf('=') + 1)];
            string? other = recorded.FirstOrDefault(r => r.StartsWith(name, StringComparison.Ordinal));
            return $"{part} instead of {other ?? name + "(not recorded)"}";
        }).ToList();
    }

    private string[] Parts() =>
    [
        string.Create(CultureInfo.InvariantCulture, $"limit={LimitSeconds}"), $"acceptor={Acceptor}",
        string.Create(CultureInfo.InvariantCulture, $"cores={Cores}"),
    ];
}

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
    /// never overwritten; with it the records are returned and new ones are appended, provided that the file says they
    /// were taken with the same <paramref name="settings"/>.
    /// </summary>
    public static IReadOnlyList<RunRecord> Open(string path, bool resume, RunSettings settings)
    {
        string text = File.Exists(path) ? File.ReadAllText(path) : "";
        var existing = ReadAll(text);
        if (existing.Count > 0 && !resume)
        {
            throw new InvalidOperationException(
                $"{path} already holds {existing.Count} records. Pass --resume to continue that run, or choose another --out.");
        }

        if (existing.Count == 0)
        {
            File.WriteAllText(path, settings.ToLine() + "\n" + Header + "\n");
            return existing;
        }

        string? recorded = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith('#'));
        if (recorded is null)
        {
            throw new InvalidOperationException(
                $"{path} does not say with which settings its records were taken, so they may not match this run. " +
                $"If you know that they do, add this as the first line and try again: {settings.ToLine()}");
        }

        var differences = settings.DifferencesFrom(recorded);
        if (differences.Count > 0)
        {
            throw new InvalidOperationException(
                $"The records in {path} were taken with other settings: this run has {string.Join(", ", differences)}. " +
                "Use the same settings, or choose another --out.");
        }

        DropCutOffLine(path, text);
        return existing;
    }

    /// <summary>Makes sure the next record starts on a line of its own after a run that was stopped while writing.</summary>
    private static void DropCutOffLine(string path, string text)
    {
        if (text.EndsWith('\n'))
        {
            return;
        }

        int start = text.LastIndexOf('\n') + 1;
        bool complete = ReadAll(text[start..]).Count == 1;
        File.WriteAllText(path, complete ? text + "\n" : text[..start]);
    }

    /// <summary>Reads every record. A last line that is cut off (the run was stopped while writing it) is ignored.</summary>
    public static IReadOnlyList<RunRecord> ReadAll(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != Header && l[0] != '#').ToList();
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
