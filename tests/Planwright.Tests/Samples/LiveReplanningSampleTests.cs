using LiveReplanning;

namespace Planwright.Tests.Samples;

public class LiveReplanningSampleTests
{
    private const long QuickSteps = 20_000;
    private const long EndlessSteps = long.MaxValue;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task MorningPlan_IsValid_AndNobodyWaits()
    {
        var plan = await new Dispatcher(QuickSteps).PlanMorningAsync();

        Assert.True(plan.IsFeasible, plan.Score);
        Assert.Empty(plan.Problems);
        Assert.DoesNotContain(plan.Jobs, j => j.Technician == ServiceDay.WaitingList.Name);
    }

    [Fact]
    public async Task NewJob_IsPlanned_AndStartedJobsStayWhereTheyAre()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        var morning = await dispatcher.PlanMorningAsync();
        await dispatcher.MoveClockAsync(10 * 60);

        var plan = await dispatcher.AddJobAsync(new NewJob(new TimeOnly(10, 30), 60, "heating"));

        Assert.Empty(plan.Problems);
        Assert.Equal(morning.Jobs.Count + 1, plan.Jobs.Count);
        Assert.NotEqual(ServiceDay.WaitingList.Name, plan.Jobs.Single(j => j.Start == "10:30" && j.Id > morning.Jobs.Count).Technician);
        var started = plan.Jobs.Where(j => j.HasStarted).ToList();
        Assert.NotEmpty(started);
        Assert.All(started, j => Assert.Equal(morning.Jobs.Single(m => m.Id == j.Id).Technician, j.Technician));
    }

    [Fact]
    public async Task NewJob_IsPlanned_EvenWhenAnotherJobHasToChangeHands()
    {
        // At 13:00 everybody who can do cooling is busy or soon will be; it fits only when a planned job moves as well.
        var dispatcher = new Dispatcher(QuickSteps);
        await dispatcher.PlanMorningAsync();
        await dispatcher.MoveClockAsync(10 * 60);
        await dispatcher.AddJobAsync(new NewJob(new TimeOnly(10, 30), 60, "heating"));

        var plan = await dispatcher.AddJobAsync(new NewJob(new TimeOnly(13, 0), 90, "cooling"));

        Assert.DoesNotContain(plan.Jobs, j => j.Technician == ServiceDay.WaitingList.Name);
        Assert.Empty(plan.Problems);
        Assert.Equal(1, plan.Rules.Single(r => r.Rule == "Not the technician promised").Matches);
    }

    [Fact]
    public async Task JobsThatDoNotFit_GoToTheWaitingList_AndThePlanStaysValid()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        await dispatcher.PlanMorningAsync();

        PlanView plan = null!;
        for (int i = 0; i < ServiceDay.Technicians.Count + 1; i++)
        {
            plan = await dispatcher.AddJobAsync(new NewJob(new TimeOnly(12, 0), 60, "heating"));
        }

        Assert.True(plan.IsFeasible, plan.Score);
        Assert.Empty(plan.Problems);
        Assert.Contains(plan.Jobs, j => j.Technician == ServiceDay.WaitingList.Name);
    }

    [Fact]
    public async Task NewJob_StopsALongSearch()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        await dispatcher.PlanMorningAsync();
        var search = dispatcher.SearchAsync(EndlessSteps);

        var plan = await dispatcher.AddJobAsync(new NewJob(new TimeOnly(12, 0), 60, "heating")).WaitAsync(Patience);

        Assert.Equal("Cancelled", (await search.WaitAsync(Patience)).Status);
        Assert.Equal("Completed", plan.Status);
        Assert.Empty(plan.Problems);
    }

    [Fact]
    public async Task StopSearch_ReturnsTheValidPlanTheSearchLeft()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        var morning = await dispatcher.PlanMorningAsync();
        var search = dispatcher.SearchAsync(EndlessSteps);

        var plan = await dispatcher.StopSearchAsync().WaitAsync(Patience);

        Assert.Same(plan, await search.WaitAsync(Patience));
        Assert.Equal("Cancelled", plan.Status);
        Assert.Empty(plan.Problems);
        Assert.Equal(morning.Jobs.Count, plan.Jobs.Count);
        Assert.True(plan.IsFeasible);
    }

    [Fact]
    public async Task CancelledRequest_StillAddsTheJob()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        var morning = await dispatcher.PlanMorningAsync();

        var plan = await dispatcher.AddJobAsync(new NewJob(new TimeOnly(12, 0), 60, "heating"), new CancellationToken(canceled: true));

        Assert.Equal("Cancelled", plan.Status);
        Assert.Equal(morning.Jobs.Count + 1, plan.Jobs.Count);
        Assert.Empty(plan.Problems);
    }

    [Fact]
    public async Task ImpossibleRequests_AreRefused()
    {
        var dispatcher = new Dispatcher(QuickSteps);
        await dispatcher.PlanMorningAsync();
        await dispatcher.MoveClockAsync(10 * 60);

        await Assert.ThrowsAsync<ArgumentException>(() => dispatcher.AddJobAsync(new NewJob(new TimeOnly(9, 0), 60, "heating")));
        await Assert.ThrowsAsync<ArgumentException>(() => dispatcher.AddJobAsync(new NewJob(new TimeOnly(12, 0), 0, "heating")));
        await Assert.ThrowsAsync<ArgumentException>(() => dispatcher.AddJobAsync(new NewJob(new TimeOnly(12, 0), 60, "plumbing")));
        await Assert.ThrowsAsync<ArgumentException>(() => dispatcher.MoveClockAsync(9 * 60));
        Assert.Equal("10:00", dispatcher.Plan!.Time);
    }

    [Fact]
    public void Check_ReportsEveryKindOfBrokenRule()
    {
        var heating = new Technician("Heating", "heating");
        var other = new Technician("Other", "heating");
        Job At(int id, int start, Technician? technician, string skill = "heating") => new(id, start, 60, skill) { Technician = technician! };
        IReadOnlyList<string> Problems(params Job[] jobs) => PlanCheck.FindProblems([], jobs, now: 0);

        Assert.Empty(Problems(At(1, 540, heating), At(2, 600, heating)));
        Assert.Empty(Problems(At(1, 540, ServiceDay.WaitingList), At(2, 540, ServiceDay.WaitingList)));
        Assert.Single(Problems(At(1, 540, heating), At(2, 570, heating)));
        Assert.Single(Problems(At(1, 540, heating, "cooling")));
        Assert.Single(Problems(At(1, 540, null)));
        Assert.Single(PlanCheck.FindProblems([At(1, 540, heating)], [At(1, 540, other)], now: 600));
        Assert.Empty(PlanCheck.FindProblems([At(1, 540, heating)], [At(1, 540, other)], now: 500));
    }
}
