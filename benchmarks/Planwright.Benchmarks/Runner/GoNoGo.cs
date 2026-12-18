using System.Text.RegularExpressions;

namespace Planwright.Benchmarks.Runner;

/// <summary>One solver run on one instance. Penalties are null when no verified feasible roster existed at that time.</summary>
public sealed record RunRecord(
    int Instance,
    string Solver,                 // "planwright" | "cpsat-1" | "cpsat-all"
    int Seed,
    bool FeasibleAt300,
    long? PenaltyAt10,
    long? PenaltyAt60,
    long? PenaltyAt300,
    TimeSpan? TimeToFeasible);

public sealed record GoNoGo(bool Criterion1, bool Criterion2, bool Criterion3, IReadOnlyList<string> Notes)
{
    public bool Go => Criterion1 && Criterion2 && Criterion3;
}

/// <summary>The go/no-go rule of the design document (section 7), written before any measurement.</summary>
public static class GoNoGoEvaluator
{
    public const double MaxGapPointsBehind = 10.0;

    /// <summary>The verdict is decided on instances 1 to 10 only; larger instances are reported but do not count.</summary>
    public static IReadOnlyDictionary<int, long> DecisionSet(IReadOnlyDictionary<int, long> bestKnown) =>
        bestKnown.Where(b => b.Key is >= 1 and <= 10).ToDictionary(b => b.Key, b => b.Value);

    /// <param name="bestKnown">Best known penalty per instance of the decision set.</param>
    /// <param name="seeds">Number of Planwright seeds required per instance.</param>
    public static GoNoGo Evaluate(
        IReadOnlyList<RunRecord> records, IReadOnlyDictionary<int, long> bestKnown,
        int planwrightModelLines, int cpSatModelLines, int seeds = 5)
    {
        var notes = new List<string>();

        // 1. On every instance, every Planwright seed has a feasible roster at the full time limit.
        bool criterion1 = true;
        foreach (int instance in bestKnown.Keys.Order())
        {
            var runs = records.Where(r => r.Instance == instance && r.Solver == "planwright").ToList();
            int feasible = runs.Count(r => r.FeasibleAt300);
            if (runs.Count < seeds || feasible < runs.Count)
            {
                criterion1 = false;
                notes.Add($"Criterion 1: Instance {instance} has {feasible} feasible of {runs.Count} runs ({seeds} required).");
            }
        }

        // 2. On at least 80% of the instances (8 of 10), the median gap at 60 s is at most 10 points behind CP-SAT (one worker).
        int passed = 0;
        foreach (int instance in bestKnown.Keys.Order())
        {
            double ours = MedianGapAt60(records, instance, "planwright", bestKnown[instance]);
            double theirs = MedianGapAt60(records, instance, "cpsat-1", bestKnown[instance]);
            int theirRuns = records.Count(r => r.Instance == instance && r.Solver == "cpsat-1");
            if (theirRuns < seeds)
            {
                // Nothing (or too little) to compare with is not a pass.
                notes.Add($"Criterion 2: Instance {instance} has {theirRuns} of {seeds} cpsat-1 runs.");
                continue;
            }

            bool ok = !double.IsPositiveInfinity(ours)
                      && (double.IsPositiveInfinity(theirs) || ours - theirs <= MaxGapPointsBehind);
            passed += ok ? 1 : 0;
            if (!ok)
            {
                notes.Add($"Criterion 2: Instance {instance} median gap at 60 s is {Format(ours)} against {Format(theirs)} for CP-SAT.");
            }
        }

        int required = (int)Math.Ceiling(bestKnown.Count * 0.8);
        bool criterion2 = passed >= required;
        notes.Add($"Criterion 2: {passed} of {bestKnown.Count} instances pass ({required} required).");

        // 3. Our model is at most half as long as the CP-SAT model.
        bool criterion3 = planwrightModelLines * 2 <= cpSatModelLines;
        notes.Add($"Criterion 3: {planwrightModelLines} lines against {cpSatModelLines} lines for CP-SAT.");

        return new GoNoGo(criterion1, criterion2, criterion3, notes);
    }

    /// <summary>Gap to the best known value in percent; infinite when there is no feasible roster.</summary>
    public static double Gap(long? penalty, long bestKnown) =>
        penalty is { } p ? (p - bestKnown) * 100.0 / bestKnown : double.PositiveInfinity;

    public static double MedianGapAt60(IReadOnlyList<RunRecord> records, int instance, string solver, long bestKnown) =>
        Median(records.Where(r => r.Instance == instance && r.Solver == solver).Select(r => Gap(r.PenaltyAt60, bestKnown)));

    /// <summary>Median; the lower middle for an even count; infinite for no values.</summary>
    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? double.PositiveInfinity : sorted[(sorted.Length - 1) / 2];
    }

    public static string Format(double gap) =>
        double.IsPositiveInfinity(gap) ? "infeasible" : gap.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
}

/// <summary>Counts code lines: everything except blank lines, comment lines and using directives.</summary>
public static partial class LineCounter
{
    public static int Count(string source) =>
        source.Split('\n').Select(l => l.Trim()).Count(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)
                                                             && !UsingDirective().IsMatch(l));

    [GeneratedRegex(@"^using\s+(static\s+)?[\w.]+(\s*=\s*[\w.<>,\s]+)?;$")]
    private static partial Regex UsingDirective();
}
