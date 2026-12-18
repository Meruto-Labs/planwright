using Planwright.Benchmarks.Runner;

namespace Planwright.Benchmarks.Tests;

public class GoNoGoTests
{
    private static readonly Dictionary<int, long> BestKnown = Enumerable.Range(1, 10).ToDictionary(i => i, _ => 1000L);

    /// <summary>Ten instances, five seeds; Planwright at <paramref name="planwrightAt60"/>, CP-SAT at 1000 (gap 0).</summary>
    private static List<RunRecord> Records(Func<int, int, long?> planwrightAt60, Func<int, int, bool>? feasibleAt300 = null)
    {
        var records = new List<RunRecord>();
        for (int instance = 1; instance <= 10; instance++)
        {
            for (int seed = 1; seed <= 5; seed++)
            {
                long? at60 = planwrightAt60(instance, seed);
                bool feasible = feasibleAt300?.Invoke(instance, seed) ?? true;
                records.Add(new RunRecord(instance, "planwright", seed, feasible, at60, at60, feasible ? at60 ?? 1000 : null, TimeSpan.FromSeconds(1)));
                records.Add(new RunRecord(instance, "cpsat-1", seed, true, 1000, 1000, 1000, TimeSpan.FromSeconds(1)));
            }

            records.Add(new RunRecord(instance, "cpsat-all", 1, true, 1000, 1000, 1000, TimeSpan.FromSeconds(1)));
        }

        return records;
    }

    [Fact]
    public void GoNoGo_AllPass()
    {
        var result = GoNoGoEvaluator.Evaluate(Records((_, _) => 1050), BestKnown, 100, 200);
        Assert.True(result.Criterion1);
        Assert.True(result.Criterion2);
        Assert.True(result.Criterion3);
        Assert.True(result.Go);
    }

    [Fact]
    public void GoNoGo_OneSeedInfeasible_FailsCriterion1()
    {
        var result = GoNoGoEvaluator.Evaluate(
            Records((_, _) => 1050, (instance, seed) => !(instance == 4 && seed == 2)), BestKnown, 100, 200);
        Assert.False(result.Criterion1);
        Assert.False(result.Go);
        Assert.Contains(result.Notes, n => n.Contains("Instance 4"));
    }

    [Fact]
    public void GoNoGo_MissingSeed_FailsCriterion1()
    {
        var records = Records((_, _) => 1050);
        records.RemoveAll(r => r is { Instance: 7, Solver: "planwright", Seed: 5 });
        Assert.False(GoNoGoEvaluator.Evaluate(records, BestKnown, 100, 200).Criterion1);
    }

    [Fact]
    public void GoNoGo_ThreeInstancesBehind_FailsCriterion2()
    {
        // Gap 10.1 points behind on three instances: 7 of 10 pass.
        var seven = GoNoGoEvaluator.Evaluate(Records((instance, _) => instance <= 3 ? 1101 : 1100), BestKnown, 100, 200);
        Assert.False(seven.Criterion2);
        // Exactly 10 points behind still passes; two instances behind: 8 of 10 pass.
        var eight = GoNoGoEvaluator.Evaluate(Records((instance, _) => instance <= 2 ? 1101 : 1100), BestKnown, 100, 200);
        Assert.True(eight.Criterion2);
    }

    [Fact]
    public void GoNoGo_MedianUsesInfinityForInfeasibleSeed()
    {
        // Two infeasible seeds at 60 s: the median (third of five) is still finite.
        var two = GoNoGoEvaluator.Evaluate(Records((_, seed) => seed <= 2 ? null : 1050), BestKnown, 100, 200);
        Assert.True(two.Criterion2);
        // Three infeasible seeds: the median is infinite and every instance fails.
        var three = GoNoGoEvaluator.Evaluate(Records((_, seed) => seed <= 3 ? null : 1050), BestKnown, 100, 200);
        Assert.False(three.Criterion2);
    }

    [Fact]
    public void GoNoGo_CpSatInfeasible_PlanwrightFeasible_Passes()
    {
        var records = Records((_, _) => 5000);          // far behind...
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i].Solver == "cpsat-1")
            {
                records[i] = records[i] with { PenaltyAt60 = null };   // ...but CP-SAT has nothing at 60 s
            }
        }

        Assert.True(GoNoGoEvaluator.Evaluate(records, BestKnown, 100, 200).Criterion2);
    }

    [Fact]
    public void GoNoGo_LineRatio()
    {
        var records = Records((_, _) => 1050);
        Assert.True(GoNoGoEvaluator.Evaluate(records, BestKnown, 100, 200).Criterion3);
        Assert.False(GoNoGoEvaluator.Evaluate(records, BestKnown, 101, 200).Criterion3);
    }

    [Fact]
    public void LineCounter_IgnoresBlankCommentUsing()
    {
        const string code = """
            using System;
            using static System.Math;

            // a comment
            namespace X;

            /// <summary>doc</summary>
            public static class C
            {
                public static int F() => 1;   // trailing comments still count as code

                using var x = new Y();
            }
            """;
        // namespace, class, {, F, "using var" statement, }  → 6
        Assert.Equal(6, LineCounter.Count(code));
    }

    [Fact]
    public void Criterion2_MissingCpSatRuns_IsNotMet()
    {
        // Without the other side's runs there is nothing to compare with; that must not count as a pass.
        var records = Enumerable.Range(1, 5).Select(seed => new RunRecord(1, "planwright", seed, true, 700, 650, 620, TimeSpan.FromSeconds(1))).ToList();
        var result = GoNoGoEvaluator.Evaluate(records, new Dictionary<int, long> { [1] = 607 }, 10, 100);
        Assert.True(result.Criterion1);
        Assert.False(result.Criterion2);
        Assert.Contains(result.Notes, n => n.Contains("Instance 1") && n.Contains("cpsat-1") && n.Contains("0 of 5"));
    }

    [Fact]
    public void DecisionSet_IsInstances1To10Only()
    {
        var all = Enumerable.Range(1, 24).ToDictionary(n => n, n => (long)n * 100);
        Assert.Equal(Enumerable.Range(1, 10), GoNoGoEvaluator.DecisionSet(all).Keys.Order());
    }
}
