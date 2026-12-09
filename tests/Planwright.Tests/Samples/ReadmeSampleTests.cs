using ShiftRostering;

namespace Planwright.Tests.Samples;

public class ReadmeSampleTests
{
    [Fact]
    public void ReadmeModel_CompilesAndSolvesFeasibly()
    {
        var roster = RosterModel.Create();
        Assert.Equal(42, roster.Shifts.Count);
        Assert.Equal(8, roster.Employees.Count);

        var result = Solver.Create(roster.Model).WithSeed(42).TerminateAfterSteps(50_000).Solve();

        Assert.True(result.Score.IsFeasible, result.Score.ToString());
        Assert.DoesNotContain(result.Explanation.Matches, m => m.Score.Hard < 0);
        // Every shift got an employee with the required skill.
        Assert.All(roster.Shifts, s => Assert.Contains(s.RequiredSkill, s.Employee.Skills));
    }
}
