using Planwright.Benchmarks.Nrp;

namespace Planwright.Benchmarks.Runner;

public static class BenchmarkRunner
{
    private static readonly int[] Checkpoints = [10, 60, 300];

    public static RunRecord RunPlanwright(
        NrpInstance instance, int number, int seed, TimeSpan limit, long bestKnown, Acceptor? acceptor = null)
    {
        var (model, cells, _) = NrpPlanwrightModel.Build(instance);
        var trajectory = new List<(TimeSpan At, long? Penalty)>();
        var solver = Solver.Create(model)
            .WithSeed((ulong)seed)
            .TerminateAfter(limit)
            .TerminateWhenScoreReaches(HardSoftScore.Of(0, -bestKnown))
            .OnBestSolutionChanged((score, at) => trajectory.Add((at, score.Hard == 0 ? -score.Soft : null)));
        if (acceptor is not null)
        {
            solver.WithAcceptor(acceptor);
        }

        var result = solver.Solve();

        var evaluation = NrpVerifier.Evaluate(instance, NrpPlanwrightModel.ToRoster(instance, cells));
        bool verified = evaluation.IsFeasible == (result.Score.Hard == 0) && evaluation.SoftPenalty == -result.Score.Soft;
        return ToRecord(number, "planwright", seed, verified ? trajectory : [], limit);
    }

    public static RunRecord RunCpSat(NrpInstance instance, int number, int workers, string name, int seed, TimeSpan limit)
    {
        var run = NrpCpSatModel.Solve(instance, limit, workers, seed);
        bool verified = false;
        if (run.Roster is not null)
        {
            var evaluation = NrpVerifier.Evaluate(instance, run.Roster);
            verified = evaluation.IsFeasible && evaluation.SoftPenalty == run.Objective;
        }

        return ToRecord(number, name, seed, verified ? run.Trajectory.Select(t => (t.At, (long?)t.Objective)).ToList() : [], limit);
    }

    /// <summary>Best verified penalty known at <paramref name="seconds"/>, or null when there was none yet.</summary>
    public static long? PenaltyAt(IReadOnlyList<(TimeSpan At, long? Penalty)> trajectory, double seconds)
    {
        long? best = null;
        foreach (var (at, penalty) in trajectory)
        {
            if (at.TotalSeconds <= seconds && penalty is { } p && (best is null || p < best))
            {
                best = p;
            }
        }

        return best;
    }

    /// <summary>Parses "la:400", "sa:50:0.5:200" (start temperature, end temperature, hard weight) or "tabu:7:64"; missing numbers take the library defaults.</summary>
    public static Acceptor ParseAcceptor(string text)
    {
        string[] p = text.Split(':');
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return p[0] switch
        {
            "la" => p.Length > 1 ? Acceptor.LateAcceptance(int.Parse(p[1], inv)) : Acceptor.LateAcceptance(),
            "sa" => p.Length > 3
                ? Acceptor.SimulatedAnnealing(double.Parse(p[1], inv), double.Parse(p[2], inv), long.Parse(p[3], inv))
                : Acceptor.SimulatedAnnealing(),
            "tabu" => p.Length > 2 ? Acceptor.Tabu(int.Parse(p[1], inv), int.Parse(p[2], inv)) : Acceptor.Tabu(),
            _ => throw new ArgumentException($"Unknown acceptor '{text}'. Use la[:history], sa[:startTemperature:endTemperature:hardWeight] or tabu[:tenure:candidates]."),
        };
    }

    private static RunRecord ToRecord(
        int number, string solver, int seed, IReadOnlyList<(TimeSpan At, long? Penalty)> trajectory, TimeSpan limit)
    {
        // A run shorter than a checkpoint (early stop or a short smoke limit) keeps its final value for later checkpoints.
        long? atEnd = PenaltyAt(trajectory, double.MaxValue);
        long? At(int checkpoint) => checkpoint >= limit.TotalSeconds ? atEnd : PenaltyAt(trajectory, checkpoint);
        TimeSpan? firstFeasible = trajectory.Where(t => t.Penalty is not null).Select(t => (TimeSpan?)t.At).FirstOrDefault();
        return new RunRecord(number, solver, seed, atEnd is not null, At(Checkpoints[0]), At(Checkpoints[1]), atEnd, firstFeasible);
    }
}
