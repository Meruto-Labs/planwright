using Planwright.Benchmarks.Runner;

namespace Planwright.Benchmarks.Tests;

public class ReportWriterTests
{
    [Fact]
    public void Report_ContainsMachineInfoAndAllThreeSolvers()
    {
        var bestKnown = new Dictionary<int, long> { [1] = 607 };
        var records = new List<RunRecord>
        {
            new(1, "planwright", 1, true, 700, 650, 607, TimeSpan.FromSeconds(0.5)),
            new(1, "planwright", 2, false, null, null, null, null),
            new(1, "cpsat-1", 1, true, 620, 607, 607, TimeSpan.FromSeconds(2)),
            new(1, "cpsat-all", 1, true, 607, 607, 607, TimeSpan.FromSeconds(1)),
        };
        var goNoGo = GoNoGoEvaluator.Evaluate(records, bestKnown, 120, 150, seeds: 2);
        string report = ReportWriter.Write(new ReportInput(
            records, bestKnown, goNoGo, PlanwrightModelLines: 120, CpSatModelLines: 150, LimitSeconds: 300, Seeds: 2,
            Commit: "abc1234", Date: new DateOnly(2026, 12, 9), Notes: ["Tuned: history size 400."]));

        Assert.Contains("| planwright |", report);
        Assert.Contains("| cpsat-1 |", report);
        Assert.Contains("| cpsat-all |", report);
        Assert.Contains(Environment.ProcessorCount.ToString(), report);
        Assert.Contains(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, report);
        Assert.Contains("abc1234", report);
        Assert.Contains("2026-12-09", report);
        Assert.Contains("607", report);
        Assert.Contains("Criterion 1", report);
        Assert.Contains("NOT MET", report);          // one infeasible seed
        Assert.Contains("120", report);
        Assert.Contains("Tuned: history size 400.", report);
        Assert.Contains("Burke", report);            // data source is credited
        Assert.Contains("1/2", report);              // feasible seeds for planwright
        Assert.Contains("infeasible", report);
    }

    [Fact]
    public void Report_SaysWhatOneWorkerMeansForCpSat()
    {
        string report = ReportWriter.Write(new ReportInput(
            [], new Dictionary<int, long>(), new GoNoGo(false, false, false, []), 1, 2, 300, 5, "abc", new DateOnly(2026, 12, 18), []));
        Assert.Contains("With one worker CP-SAT", report);
        Assert.Contains("weaker", report);
    }
}
