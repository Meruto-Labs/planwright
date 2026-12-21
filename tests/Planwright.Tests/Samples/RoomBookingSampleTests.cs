using RoomBooking;

namespace Planwright.Tests.Samples;

public class RoomBookingSampleTests
{
    [Fact]
    public void Solve_GivesAPlanThatPassesTheIndependentCheck()
    {
        var office = Office.Create();

        var result = Solver.Create(office.Model).WithSeed(1).TerminateAfterSteps(30_000).Solve();

        Assert.True(result.Score.IsFeasible, result.Score.ToString());
        Assert.Empty(BookingCheck.FindProblems(office.Meetings));
    }

    [Fact]
    public void Check_ReportsEveryKindOfBrokenRule()
    {
        var large = new Room("Large", Seats: 10, HasVideo: false);
        var tiny = new Room("Tiny", Seats: 2, HasVideo: false);
        Meeting At(int day, int start, int minutes, Room? room, bool video = false) =>
            new("Planning", day, start, minutes, People: 5, NeedsVideo: video) { Room = room! };

        // 15 minutes between two meetings are enough, on another day the time does not matter.
        Assert.Empty(BookingCheck.FindProblems([At(0, 540, 60, large), At(0, 615, 60, large), At(1, 540, 60, large)]));

        Assert.Single(BookingCheck.FindProblems([At(0, 540, 60, large), At(0, 570, 60, large)]));
        Assert.Single(BookingCheck.FindProblems([At(0, 540, 60, large), At(0, 610, 60, large)]));
        Assert.Single(BookingCheck.FindProblems([At(0, 540, 60, tiny)]));
        Assert.Single(BookingCheck.FindProblems([At(0, 540, 60, large, video: true)]));
        Assert.Single(BookingCheck.FindProblems([At(0, 540, 60, null)]));
    }
}
