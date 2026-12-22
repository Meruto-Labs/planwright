using Planwright.Tests.Constraints;

namespace Planwright.Tests.Explain;

public class WhatIfTests
{
    private sealed class Tech(string name, params string[] skills)
    {
        public string[] Skills { get; } = skills;
        public override string ToString() => name;
    }

    private sealed class Job(string name, int hour, string skill)
    {
        public int Hour { get; } = hour;
        public string Skill { get; } = skill;
        public Tech Tech { get; set; } = null!;
        public override string ToString() => name;
    }

    private static readonly Tech Alice = new("Alice", "heating"), Ben = new("Ben", "cooling", "heating");

    private static (Job[] Jobs, PlanningModel<Job, Tech> Model) Day()
    {
        Job[] jobs = [new("J1", 9, "heating") { Tech = Alice }, new("J2", 9, "cooling") { Tech = Ben }, new("J3", 10, "cooling") { Tech = Ben }];
        return (jobs, PlanningModel.For<Job, Tech>(j => j.Tech, jobs, [Alice, Ben]).Constraints(c =>
        {
            c.ForEach("Missing skill").Where(j => !j.Tech.Skills.Contains(j.Skill)).Penalize(HardSoftScore.OfHard(1));
            c.ForEachPair("Two at once", key: j => j.Tech).Where((a, b) => a.Hour == b.Hour).Penalize(HardSoftScore.OfHard(1));
            c.ForEachGroup("Even workload", key: j => j.Tech).Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
            c.ForEach("Early").Where(j => j.Hour < 10).Penalize(HardSoftScore.OfSoft(3));
        }));
    }

    [Fact]
    public void NamesTheRulesThatChange_AndThePlacesThatBreak()
    {
        var (jobs, model) = Day();

        var change = model.WhatIf(jobs[1], Alice);

        Assert.Same(jobs[1], change.Entity);
        Assert.Same(Ben, change.From);
        Assert.Same(Alice, change.To);
        Assert.Equal(HardSoftScore.OfSoft(-11), change.Before);
        Assert.Equal(HardSoftScore.Of(-2, -11), change.After);
        Assert.Equal(HardSoftScore.OfHard(-2), change.Difference);
        Assert.Equal(
            [
                new ConstraintChange("Missing skill", HardSoftScore.Zero, HardSoftScore.OfHard(-1)),
                new ConstraintChange("Two at once", HardSoftScore.Zero, HardSoftScore.OfHard(-1)),
            ],
            change.Constraints);        // the workload stays 1 and 4, only the other way round
        Assert.Equal(["Missing skill", "Two at once"], change.NewMatches.Where(m => m.Score.Hard < 0).Select(m => m.ConstraintName));
        Assert.Equal([jobs[0], jobs[1]], change.NewMatches.Single(m => m.ConstraintName == "Two at once").Entities);
        Assert.Same(Ben, jobs[1].Tech);
    }

    [Fact]
    public void ToString_IsReadable()
    {
        var (jobs, model) = Day();
        string[] expected =
        [
            "J2 from Ben to Alice: -2hard/0soft (0hard/-11soft -> -2hard/-11soft)",
            "  Missing skill  -1hard/0soft",
            "  Two at once    -1hard/0soft",
            "BROKEN: Missing skill: J2",
            "BROKEN: Two at once: J1, J2",
        ];
        Assert.Equal(string.Join(Environment.NewLine, expected), model.WhatIf(jobs[1], Alice).ToString());
    }

    [Fact]
    public void AValueTheSolverCannotChoose_IsStillExplained_AndSaidSo()
    {
        var (jobs, model) = Day();
        model.Allow((j, t) => t.Skills.Contains(j.Skill)).Pin(j => j == jobs[2]);
        var outsider = new Tech("Zoe", "cooling");

        var excluded = model.WhatIf(jobs[1], Alice);
        Assert.False(excluded.IsAllowed);
        Assert.False(excluded.IsPinned);
        Assert.Equal(HardSoftScore.OfHard(-2), excluded.Difference);
        Assert.Contains("NOT ALLOWED", excluded.ToString());

        Assert.True(model.WhatIf(jobs[0], Ben).IsAllowed);
        Assert.False(model.WhatIf(jobs[1], outsider).IsAllowed);        // not in the value list

        var pinned = model.WhatIf(jobs[2], Ben);
        Assert.True(pinned.IsPinned);
        Assert.Contains("PINNED", pinned.ToString());
    }

    [Fact]
    public void TheValueItAlreadyHolds_ChangesNothing()
    {
        var (jobs, model) = Day();
        var change = model.WhatIf(jobs[0], Alice);
        Assert.Equal(HardSoftScore.Zero, change.Difference);
        Assert.Empty(change.Constraints);
        Assert.Empty(change.NewMatches);
        Assert.Empty(change.GoneMatches);
    }

    [Fact]
    public void AnEntityWithoutAValue_IsFilled_AndOthersWithoutOneAreLeftOut()
    {
        var (jobs, model) = Day();
        jobs[1].Tech = null!;
        jobs[2].Tech = null!;
        var change = model.WhatIf(jobs[1], Ben);
        Assert.Null(change.From);
        Assert.Equal(HardSoftScore.OfSoft(-4), change.Before);
        Assert.Equal(HardSoftScore.OfSoft(-8), change.After);
        Assert.StartsWith("J2 from nothing to Ben", change.ToString());
        Assert.Null(jobs[1].Tech);
    }

    [Fact]
    public void WrongInput_IsRefused()
    {
        var (jobs, model) = Day();
        Assert.Throws<ArgumentNullException>(() => model.WhatIf(null!, Alice));
        Assert.Throws<ArgumentNullException>(() => model.WhatIf(jobs[0], null!));
        Assert.Throws<ArgumentException>(() => model.WhatIf(new Job("other", 9, "heating"), Alice));
        Assert.Throws<InvalidOperationException>(() => PlanningModel.For<Job, Tech>(j => j.Tech, jobs, [Alice]).WhatIf(jobs[0], Alice));
    }

    [Fact]
    public void ARuleThatThrows_IsNamed_AndTheValueIsRestored()
    {
        var (jobs, model) = Day();
        model.Constraints(c => c.ForEach("Fails").Where(j => j.Hour == 10 && j.Tech == Alice ? throw new FormatException() : false)
            .Penalize(HardSoftScore.OfSoft(1)));
        var exception = Assert.Throws<InvalidOperationException>(() => model.WhatIf(jobs[2], Alice));
        Assert.Contains("Fails", exception.Message);
        Assert.Same(Ben, jobs[2].Tech);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void AgreesWithReallyMakingTheChange(int seed)
    {
        var random = new Random(seed);
        var model = new RandomModel(3_000 + seed);
        var constraints = model.Snapshot.Constraints;
        bool[] assigned = TestModels.AllAssigned(model.Cells.Length);
        for (int i = 0; i < assigned.Length; i++)
        {
            if (!model.Cells[i].Locked && random.Next(8) == 0)
            {
                assigned[i] = false;
                model.Cells[i].Value = null!;
            }
        }

        for (int n = 0; n < 15; n++)
        {
            int at = random.Next(model.Cells.Length);
            var cell = model.Cells[at];
            var (held, wasAssigned) = (cell.Value, assigned[at]);
            var value = model.Values[random.Next(model.Values.Length)];
            var before = ScratchEvaluator.Total(constraints, model.Cells, assigned);

            var change = model.Model.WhatIf(cell, value);

            Assert.Same(held, cell.Value);
            cell.Value = value;
            assigned[at] = true;
            var after = ScratchEvaluator.PerConstraint(constraints, model.Cells, assigned);
            Assert.Equal(before, change.Before);
            Assert.Equal(ScratchEvaluator.Total(constraints, model.Cells, assigned), change.After);
            Assert.Equal(change.Difference, change.After - change.Before);
            Assert.All(change.Constraints, c => Assert.Equal(after[c.Name], c.After));
            Assert.DoesNotContain(change.Constraints, c => c.Difference == HardSoftScore.Zero);
            Assert.Equal(change.Difference, change.Constraints.Aggregate(HardSoftScore.Zero, (sum, c) => sum + c.Difference));
            Assert.Equal(change.Difference,
                change.NewMatches.Aggregate(HardSoftScore.Zero, (sum, m) => sum + m.Score)
                - change.GoneMatches.Aggregate(HardSoftScore.Zero, (sum, m) => sum + m.Score));
            (cell.Value, assigned[at]) = (held, wasAssigned);
        }
    }

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(0, 20)];

    [Fact]
    public void AfterASolve_NoAllowedSingleChangeOfATinyPlanIsBetter()
    {
        var (jobs, model) = Day();
        Solver.Create(model).TerminateAfterSteps(500).Solve();
        Assert.All(jobs, job => Assert.All(new[] { Alice, Ben }, tech => Assert.True(model.WhatIf(job, tech).Difference <= HardSoftScore.Zero)));
    }
}
