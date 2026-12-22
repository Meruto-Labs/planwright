using System.Globalization;
using LiveReplanning;

// A day of field service that changes while it runs. With --demo the program plays such a day against its own API and
// prints every plan; without it, it stays up and waits for requests:
//   GET    /plan                                                          the current plan, also while a search runs
//   POST   /jobs    { "start": "10:30", "minutes": 60, "skill": "heating" }  add a job and replan
//   POST   /clock   { "time": "10:00" }                                   move the clock; started jobs are pinned
//   POST   /search                                                        look for a better plan in the background
//   DELETE /search                                                        stop looking and keep the best plan found
bool demo = args.Contains("--demo");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--demo").ToArray());
if (demo)
{
    builder.WebHost.UseUrls("http://127.0.0.1:0");      // any free port
    builder.Logging.ClearProviders();
}

builder.Services.AddSingleton(new Dispatcher(quickSteps: 100_000));
var app = builder.Build();

app.MapGet("/plan", (Dispatcher dispatcher) => dispatcher.Plan);

// The request's own token is passed on: when the client hangs up, the search ends with the best plan found so far.
app.MapPost("/jobs", (NewJob job, Dispatcher dispatcher, CancellationToken aborted) =>
    PlanOrBadRequest(() => dispatcher.AddJobAsync(job, aborted)));

app.MapPost("/clock", (ClockTime clock, Dispatcher dispatcher, CancellationToken aborted) =>
    PlanOrBadRequest(() => dispatcher.MoveClockAsync((clock.Time.Hour * 60) + clock.Time.Minute, aborted)));

app.MapPost("/search", (Dispatcher dispatcher, IHostApplicationLifetime lifetime, ILogger<Dispatcher> logger) =>
{
    _ = SearchInBackground();
    return Results.Accepted("/plan");

    async Task SearchInBackground()
    {
        try
        {
            await dispatcher.SearchAsync(steps: 1_000_000_000, lifetime.ApplicationStopping);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The background search failed.");
        }
    }
});

app.MapDelete("/search", (Dispatcher dispatcher) => dispatcher.StopSearchAsync());

var morning = await app.Services.GetRequiredService<Dispatcher>().PlanMorningAsync();
PlanPrinter.Print("The plan in the morning", morning);
if (!demo)
{
    app.Run();
    return 0;
}

await app.StartAsync();
bool allValid = await DemoDay.PlayAsync(app.Urls.Single(), morning);
await app.StopAsync();
Console.WriteLine();
Console.WriteLine(allValid ? "Independent check: every plan of the day is valid." : "Independent check FAILED, see above.");
return allValid ? 0 : 1;

static async Task<IResult> PlanOrBadRequest(Func<Task<PlanView>> change)
{
    try
    {
        return Results.Ok(await change());
    }
    catch (ArgumentException refused)
    {
        return Results.BadRequest(new { error = refused.Message });
    }
}

internal sealed record ClockTime(TimeOnly Time);

/// <summary>Plays one day over HTTP, the way a client would.</summary>
internal static class DemoDay
{
    public static async Task<bool> PlayAsync(string url, PlanView morning)
    {
        using var client = new HttpClient { BaseAddress = new Uri(url) };
        var plans = new List<PlanView> { morning };

        async Task Step(string title, Task<HttpResponseMessage> request)
        {
            using var response = await request;
            response.EnsureSuccessStatusCode();
            var plan = (await response.Content.ReadFromJsonAsync<PlanView>())!;
            PlanPrinter.Print(title, plan, plans[^1]);
            plans.Add(plan);
        }

        await Step("10:00, the first jobs have started", client.PostAsJsonAsync("/clock", new { time = "10:00" }));
        await Step("New job at 10:30", client.PostAsJsonAsync("/jobs", new { start = "10:30", minutes = 60, skill = "heating" }));
        await Step("New job at 13:00, another job has to change hands", client.PostAsJsonAsync("/jobs", new { start = "13:00", minutes = 90, skill = "cooling" }));
        await Step("New job at 13:30, again a job changes hands", client.PostAsJsonAsync("/jobs", new { start = "13:30", minutes = 90, skill = "cooling" }));
        await Step("Another job at 13:30, a fifth one for four technicians", client.PostAsJsonAsync("/jobs", new { start = "13:30", minutes = 60, skill = "heating" }));

        using (var accepted = await client.PostAsync("/search", content: null))
        {
            accepted.EnsureSuccessStatusCode();
        }

        await Task.Delay(500);
        await Step("A long search, stopped after half a second", client.DeleteAsync("/search"));
        return plans.All(p => p.IsFeasible && p.Problems.Count == 0);
    }
}

internal static class PlanPrinter
{
    /// <summary>Prints a plan; jobs that are new or changed hands since <paramref name="before"/> are marked.</summary>
    public static void Print(string title, PlanView plan, PlanView? before = null)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
        Console.WriteLine($"Score: {plan.Score}  ({plan.Status.ToLowerInvariant()}, {plan.Steps.ToString("N0", CultureInfo.InvariantCulture)} steps)");
        foreach (var technician in plan.Jobs.GroupBy(j => j.Technician).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {technician.Key,-13}" + string.Join(", ", technician.Select(j =>
                $"{j.Start} job {j.Id}{(j.HasStarted ? " (started)" : "")}{Change(j, before)}")));
        }

        foreach (var rule in plan.Rules)
        {
            Console.WriteLine($"  {rule.Rule,-28} {rule.Score,-16} {rule.Matches} match(es)");
        }

        foreach (string problem in plan.Problems)
        {
            Console.WriteLine($"  CHECK FAILED: {problem}");
        }
    }

    private static string Change(PlannedJob job, PlanView? before) =>
        before is null ? ""
        : before.Jobs.FirstOrDefault(b => b.Id == job.Id) is not { } old ? " NEW"
        : old.Technician != job.Technician ? $" was {old.Technician}" : "";
}
