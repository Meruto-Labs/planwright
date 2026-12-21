using Timetabling;

namespace Planwright.Tests.Samples;

public class TimetablingSampleTests
{
    [Fact]
    public void Solve_GivesATimetableThatPassesTheIndependentCheck()
    {
        var school = School.Create();

        var result = Solver.Create(school.Model).WithSeed(1).TerminateAfterSteps(30_000).Solve();

        Assert.True(result.Score.IsFeasible, result.Score.ToString());
        Assert.Empty(TimetableCheck.FindProblems(school.Lessons));
    }

    [Fact]
    public void Check_ReportsEveryKindOfBrokenRule()
    {
        var hall = new Room("Hall", Seats: 30, IsLab: false);
        var closet = new Room("Closet", Seats: 5, IsLab: false);
        var small = new SchoolClass("7A", Students: 20);
        var other = new SchoolClass("7B", Students: 20);
        Lesson At(SchoolClass c, string subject, string teacher, bool lab, int day, int period, Room room) =>
            new(c, subject, teacher, lab) { Place = new Place(day, period, room) };

        Assert.Empty(TimetableCheck.FindProblems([At(small, "Art", "Kim", false, 0, 0, hall), At(small, "Art", "Kim", false, 0, 1, hall)]));

        // Same class, same teacher and same room at the same time.
        Assert.Equal(3, TimetableCheck.FindProblems(
            [At(small, "Art", "Kim", false, 0, 0, hall), At(small, "Maths", "Kim", false, 0, 0, hall)]).Count);
        Assert.Single(TimetableCheck.FindProblems(
            [At(small, "Art", "Kim", false, 0, 0, hall), At(other, "Maths", "Lee", false, 0, 0, hall)]));
        Assert.Single(TimetableCheck.FindProblems([At(small, "Art", "Kim", false, 0, 0, closet)]));
        Assert.Single(TimetableCheck.FindProblems([At(small, "Physics", "Kim", true, 0, 0, hall)]));
        Assert.Single(TimetableCheck.FindProblems([new Lesson(small, "Art", "Kim", false)]));
    }
}
