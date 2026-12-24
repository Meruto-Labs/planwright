using WeddingSeating;

namespace Planwright.Tests.Samples;

public class WeddingSeatingSampleTests
{
    [Fact]
    public void Guests_AreAsDescribed()
    {
        var wedding = Wedding.Create();
        Assert.Equal(80, wedding.Guests.Count);
        Assert.Equal(32, wedding.Guests.Select(g => g.Household).Distinct().Count());
        Assert.Equal(80, wedding.Guests.Select(g => g.Name).Distinct().Count());
        Assert.Equal((6, 8), (wedding.Guests.Count(g => g.Avoids is not null), wedding.Guests.Count(g => g.Likes is not null)));
    }

    [Fact]
    public void Solve_GivesAPlanThatPassesTheIndependentCheck()
    {
        var wedding = Wedding.Create();

        var result = Solver.Create(wedding.Model).WithSeed(1).TerminateAfterSteps(50_000).Solve();

        Assert.True(result.Score.IsFeasible, result.Score.ToString());
        Assert.Empty(SeatingCheck.FindProblems(wedding.Guests));
        Assert.All(wedding.Guests.GroupBy(g => g.Household), h => Assert.Single(h.Select(g => g.Table).Distinct()));
    }

    [Fact]
    public void Check_ReportsEveryKindOfBrokenRule()
    {
        var (small, other) = (new Table(1, Seats: 2, NextToTheBand: false), new Table(2, Seats: 2, NextToTheBand: false));
        Guest At(string name, Table? table, string? avoids = null) => new(name, name, "work", Elderly: false) { Avoids = avoids, Table = table! };

        Assert.Empty(SeatingCheck.FindProblems([At("A", small, avoids: "B"), At("B", other), At("C", small)]));

        Assert.Single(SeatingCheck.FindProblems([At("A", small), At("B", small), At("C", small)]));
        Assert.Single(SeatingCheck.FindProblems([At("A", small, avoids: "B"), At("B", small)]));
        Assert.Single(SeatingCheck.FindProblems([At("A", small), At("B", small, avoids: "A")]));
        Assert.Single(SeatingCheck.FindProblems([At("A", null)]));
    }
}
