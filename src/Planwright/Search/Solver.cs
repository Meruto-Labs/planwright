using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Planwright;

/// <summary>Entry point for solving a <see cref="PlanningModel{TEntity,TValue}"/>.</summary>
public static class Solver
{
    /// <summary>Validates the model and creates a solver for it.</summary>
    public static Solver<TEntity, TValue> Create<TEntity, TValue>(PlanningModel<TEntity, TValue> model)
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(model);
        return new Solver<TEntity, TValue>(model.Snapshot());
    }

    /// <summary>
    /// Share of the run that is over, as acceptors see it. A step limit decides whenever one is set, so that the
    /// clock never steers a step-limited run; the elapsed share of the time limit is used only without one.
    /// </summary>
    internal static double? SearchProgress(double? timeShare, double? stepShare) => stepShare ?? timeShare;

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(MemberwiseClone))]
    internal static extern object ShallowCopy(object entity);
}

/// <summary>
/// Searches for the best assignment, on one thread unless <see cref="WithWorkers"/> says otherwise. The same model, seed and step limit give the same result.
/// With only a time limit the search stops at a machine-dependent point, and simulated annealing (the default), which
/// cools by the clock in that case, also takes a different path from run to run.
/// </summary>
public sealed class Solver<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private const int ClockCheckInterval = 256;

    private readonly ModelSnapshot<TEntity, TValue> _model;
    private ulong _seed;
    private Acceptor? _acceptor;
    private bool _fullAssert;
    private bool _startFromCurrentValues;
    private int _workers = 1;
    private TimeSpan? _timeLimit;
    private long? _stepLimit;
    private long? _unimprovedStepLimit;
    private HardSoftScore? _targetScore;
    private Action<HardSoftScore, TimeSpan>? _onBest;
    private int _running;

    internal Solver(ModelSnapshot<TEntity, TValue> model) => _model = model;

    /// <summary>Sets the seed of the random moves; 0 without this call. See the class about reproducible results.</summary>
    public Solver<TEntity, TValue> WithSeed(ulong seed)
    {
        _seed = seed;
        return this;
    }

    /// <summary>Replaces the default way of deciding which moves are kept. The default is <see cref="Acceptor.SelfTuningAnnealing"/>,
    /// or <see cref="Acceptor.LateAcceptance"/> when a target score or a number of unimproved steps can end the search.</summary>
    public Solver<TEntity, TValue> WithAcceptor(Acceptor acceptor)
    {
        ArgumentNullException.ThrowIfNull(acceptor);
        _acceptor = acceptor;
        return this;
    }

    /// <summary>
    /// After every move, recomputes the score from scratch and compares it with the incremental score.
    /// Very slow; meant for tests of a model. Throws <see cref="ScoreCorruptionException"/> on a difference.
    /// </summary>
    public Solver<TEntity, TValue> WithFullAssert()
    {
        _fullAssert = true;
        return this;
    }

    /// <summary>Stops after this much time, construction included. Several terminations can be combined; the first one met stops the search.</summary>
    public Solver<TEntity, TValue> TerminateAfter(TimeSpan limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, TimeSpan.Zero);
        _timeLimit = limit;
        return this;
    }

    /// <summary>Stops after this many search steps. A step is one evaluated move.</summary>
    public Solver<TEntity, TValue> TerminateAfterSteps(long steps)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(steps);
        _stepLimit = steps;
        return this;
    }

    /// <summary>Stops after this many steps in a row without a better solution.</summary>
    public Solver<TEntity, TValue> TerminateAfterUnimprovedSteps(long steps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        _unimprovedStepLimit = steps;
        return this;
    }

    /// <summary>Stops as soon as the best score is at least <paramref name="target"/>.</summary>
    public Solver<TEntity, TValue> TerminateWhenScoreReaches(HardSoftScore target)
    {
        _targetScore = target;
        return this;
    }

    /// <summary>
    /// Called on the solving thread each time a better solution is found, with its score and the elapsed time.
    /// During the call the entities hold that solution, so this is the place to copy a plan that others may read while
    /// the search goes on. The search waits for the callback. One callback at a time: a second call replaces the first.
    /// </summary>
    public Solver<TEntity, TValue> OnBestSolutionChanged(Action<HardSoftScore, TimeSpan> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _onBest = callback;
        return this;
    }

    /// <summary>
    /// Starts from the values the entities hold when <c>Solve</c> is called, for example to repair yesterday's plan
    /// after a change. An entity that holds null, or a value that is not in the value list or not allowed, gets one from the
    /// construction step; the others keep theirs until the search finds something better, so the result is never worse
    /// than the completed starting plan. For a value type, the default value counts as held when it is in the list.
    /// </summary>
    /// <remarks>
    /// A finished plan often is one that every single move makes worse. Unless <see cref="WithAcceptor"/> says otherwise,
    /// the search leaves such a plan and keeps the best one it has seen.
    /// An acceptor set with <see cref="WithAcceptor"/> is used as it is, and <see cref="Acceptor.LateAcceptance"/> can
    /// then stay where it started.
    /// </remarks>
    public Solver<TEntity, TValue> StartFromCurrentValues()
    {
        _startFromCurrentValues = true;
        return this;
    }

    /// <summary>
    /// Runs this many independent searches at the same time, each on its own thread, and returns the best plan of them;
    /// 1 without this call. More workers than physical processor cores bring little.
    /// </summary>
    /// <remarks>
    /// <para>The rules are called from several threads at once, so they must not change shared data, not even a cache.</para>
    /// <para>
    /// Every worker searches on shallow copies of the entities; the entities of the model are touched only by the thread
    /// that called <c>Solve</c>. A rule must therefore look at the properties of an entity, not at which object it is,
    /// and the planning variable must be stored in the entity itself. <c>Solve</c> throws an
    /// <see cref="InvalidOperationException"/> when it notices that one of these does not hold.
    /// </para>
    /// <para>
    /// Limits on steps count for each worker, and <see cref="SolveResult.Steps"/> is the total. With a step limit the
    /// result is the same every time and never worse than that of one worker with the same seed. A target score that one worker
    /// reaches ends the search of all.
    /// </para>
    /// </remarks>
    public Solver<TEntity, TValue> WithWorkers(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _workers = count;
        return this;
    }

    /// <summary>
    /// Runs the search. On return the entities hold the best assignment found.
    /// At least one termination must be set.
    /// The search tries values out on the entities themselves, so do not read them from another thread while it runs;
    /// a program that must show the current plan meanwhile should solve on copies. Two solvers must not run at the same
    /// time on the same entities.
    /// </summary>
    public SolveResult Solve(CancellationToken cancellationToken = default)
    {
        if (_timeLimit is null && _stepLimit is null && _unimprovedStepLimit is null && _targetScore is null)
        {
            throw new InvalidOperationException(
                "No termination is set. Call TerminateAfter, TerminateAfterSteps, TerminateAfterUnimprovedSteps " +
                "or TerminateWhenScoreReaches before Solve.");
        }

        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException(
                "This solver is already running. It works on the entities themselves; solve copies of them to run several searches at once.");
        }

        try
        {
            return Run(cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private SolveResult Run(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var before = _model.Entities.Select(_model.Variable.Get).ToArray();
        int[]? best = null;
        var bestScore = HardSoftScore.Zero;
        long steps = 0;
        var status = SolveStatus.Completed;
        bool StopRequested() => cancellationToken.IsCancellationRequested || watch.Elapsed >= _timeLimit;
        try
        {
            var director = new ScoreDirector<TEntity, TValue>(_model);
            if (_startFromCurrentValues)
            {
                director.LoadAssignment(CurrentAssignment());
            }

            // Only entities without a value are constructed.
            if (!ConstructionHeuristic.Run(director, _model.Pinned, StopRequested, _model.AllowedValues) && cancellationToken.IsCancellationRequested)
            {
                status = SolveStatus.Cancelled;
            }

            if (_fullAssert)
            {
                director.AssertConsistent();
            }

            best = new int[director.EntityCount];
            SaveBest(director, best);
            bestScore = director.Score;
            _onBest?.Invoke(bestScore, watch.Elapsed);

            if (status == SolveStatus.Completed && !TargetReached(bestScore) && new MoveSelector<TEntity, TValue>(_model, director).HasAnyMove)
            {
                var outcome = _workers == 1
                    ? Search(_model, director, _seed, best, bestScore, watch, static () => false,
                        score => _onBest?.Invoke(score, watch.Elapsed), cancellationToken)
                    : SearchInParallel(best, bestScore, watch, cancellationToken);
                (bestScore, steps, status) = outcome;
            }
        }
        catch
        {
            // Leave the entities in the last consistent state: the best assignment found, or, when the failure came
            // before there was one, the values they held when Solve was called.
            if (best is not null)
            {
                WriteToEntities(best);
            }
            else
            {
                for (int i = 0; i < before.Length; i++)
                {
                    if (!_model.Pinned[i])
                    {
                        _model.Variable.Set(_model.Entities[i], before[i]);
                    }
                }
            }

            throw;
        }

        WriteToEntities(best);

        // Rebuild the engine state for the best assignment; the explanation comes from that state.
        var final = new ScoreDirector<TEntity, TValue>(_model);
        final.LoadAssignment(best);
        if (final.Score != bestScore && _workers > 1)
        {
            throw RulesDependOnTheObject();
        }

        var explanation = new ScoreExplanation(
            final.Score, _model.Constraints.Select(c => c.Name).ToArray(), final.Matches());
        return new SolveResult(bestScore, status, steps, watch.Elapsed, explanation);
    }

    /// <summary>
    /// The local search from the assignment <paramref name="director"/> holds. <paramref name="best"/> always holds the
    /// best assignment so far, also when this throws; <paramref name="improved"/> is called after it was updated.
    /// </summary>
    private (HardSoftScore Score, long Steps, SolveStatus Status) Search(
        ModelSnapshot<TEntity, TValue> model,
        ScoreDirector<TEntity, TValue> director,
        ulong seed,
        int[] best,
        HardSoftScore bestScore,
        Stopwatch watch,
        Func<bool> halted,
        Action<HardSoftScore> improved,
        CancellationToken cancellationToken)
    {
        var context = new SearchContext<TEntity, TValue>(
            director, new MoveSelector<TEntity, TValue>(model, director), new Xoshiro256(seed), _fullAssert)
        {
            BestScore = bestScore,
            StopRequested = () => cancellationToken.IsCancellationRequested || watch.Elapsed >= _timeLimit || halted(),
        };
        var run = (_acceptor ?? DefaultAcceptor()).CreateRun(bestScore);
        long steps = 0;
        long unimproved = 0;
        double? timeProgress = null;
        while (!(steps >= _stepLimit || unimproved >= _unimprovedStepLimit))
        {
            if (steps % ClockCheckInterval == 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return (bestScore, steps, SolveStatus.Cancelled);
                }

                if (watch.Elapsed >= _timeLimit || halted())
                {
                    break;
                }

                timeProgress = _timeLimit is { } limit && limit > TimeSpan.Zero ? watch.Elapsed / limit : null;
            }

            double? stepProgress = _stepLimit is > 0 ? (double)steps / _stepLimit.Value : null;
            context.Progress = Solver.SearchProgress(timeProgress, stepProgress);

            if (!run.Step(context))
            {
                return (bestScore, steps, cancellationToken.IsCancellationRequested ? SolveStatus.Cancelled : SolveStatus.Completed);
            }

            steps++;
            if (director.Score > bestScore)
            {
                bestScore = director.Score;
                context.BestScore = bestScore;
                SaveBest(director, best);
                unimproved = 0;
                improved(bestScore);
                if (TargetReached(bestScore))
                {
                    break;
                }
            }
            else
            {
                unimproved++;
            }
        }

        return (bestScore, steps, SolveStatus.Completed);
    }

    /// <summary>
    /// One independent search per worker, each on copies of the entities. This thread only passes on improvements, so
    /// that it alone touches the entities of the model and calls the callback.
    /// </summary>
    private (HardSoftScore Score, long Steps, SolveStatus Status) SearchInParallel(
        int[] best, HardSoftScore bestScore, Stopwatch watch, CancellationToken cancellationToken)
    {
        var start = (int[])best.Clone();
        var startScore = bestScore;
        var models = Enumerable.Range(0, _workers).Select(_ => _model.WithEntities(CopyEntities())).ToArray();
        var outcomes = new (HardSoftScore Score, long Steps, SolveStatus Status)[_workers];
        var plans = new int[_workers][];

        var gate = new object();                // guards the variables up to "failure"
        var shared = (int[])best.Clone();
        var sharedScore = bestScore;
        var sharedAt = TimeSpan.Zero;
        int running = _workers;
        ExceptionDispatchInfo? failure = null;
        bool halt = false;

        void Work(int worker)
        {
            try
            {
                var director = new ScoreDirector<TEntity, TValue>(models[worker]);
                director.LoadAssignment(start);
                if (director.Score != startScore)
                {
                    throw RulesDependOnTheObject();
                }

                var plan = plans[worker] = (int[])start.Clone();
                outcomes[worker] = Search(
                    models[worker], director, WorkerSeed(worker), plan, startScore, watch, () => Volatile.Read(ref halt),
                    score => Publish(score, plan), cancellationToken);
                if (TargetReached(outcomes[worker].Score))
                {
                    Volatile.Write(ref halt, true);
                }
            }
            catch (Exception exception)
            {
                Volatile.Write(ref halt, true);
                lock (gate)
                {
                    failure ??= ExceptionDispatchInfo.Capture(exception);
                }
            }
            finally
            {
                lock (gate)
                {
                    running--;
                    Monitor.Pulse(gate);
                }
            }
        }

        void Publish(HardSoftScore score, int[] plan)
        {
            lock (gate)
            {
                if (score > sharedScore)
                {
                    sharedScore = score;
                    sharedAt = watch.Elapsed;
                    plan.CopyTo(shared, 0);
                    Monitor.Pulse(gate);
                }
            }
        }

        var threads = new List<Thread>();
        try
        {
            for (int i = 0; i < _workers; i++)
            {
                int worker = i;
                var thread = new Thread(() => Work(worker)) { IsBackground = true, Name = $"Planwright worker {worker}" };
                thread.Start();
                threads.Add(thread);
            }

            while (true)
            {
                TimeSpan at;
                lock (gate)
                {
                    while (running > 0 && failure is null && sharedScore <= bestScore)
                    {
                        Monitor.Wait(gate);
                    }

                    if (failure is not null || sharedScore <= bestScore)
                    {
                        break;
                    }

                    bestScore = sharedScore;
                    at = sharedAt;
                    shared.CopyTo(best, 0);
                }

                if (_onBest is not null)
                {
                    WriteToEntities(best);
                    _onBest(bestScore, at);
                }
            }
        }
        finally
        {
            // After a normal end the workers are done already; otherwise a rule or the callback failed.
            Volatile.Write(ref halt, true);
            threads.ForEach(t => t.Join());
        }

        if (failure is not null)
        {
            shared.CopyTo(best, 0);
            failure.Throw();
        }

        // Of equally good plans the one of the first worker, so that timing does not decide.
        int winner = 0;
        for (int i = 1; i < _workers; i++)
        {
            winner = outcomes[i].Score > outcomes[winner].Score ? i : winner;
        }

        plans[winner].CopyTo(best, 0);
        return (outcomes[winner].Score, outcomes.Sum(o => o.Steps),
            outcomes.Any(o => o.Status == SolveStatus.Cancelled) ? SolveStatus.Cancelled : SolveStatus.Completed);
    }

    /// <summary>The first worker searches exactly like a solver with one worker.</summary>
    private ulong WorkerSeed(int worker) => _seed ^ unchecked((ulong)worker * 0xD1342543DE82EF95UL);

    /// <summary>Shallow copies of the entities, after checking that a copy has its own planning variable.</summary>
    private TEntity[] CopyEntities()
    {
        var copies = new TEntity[_model.Entities.Count];
        for (int i = 0; i < copies.Length; i++)
        {
            var original = _model.Entities[i];
            copies[i] = (TEntity)Solver.ShallowCopy(original);
            var held = _model.Variable.Get(original);
            var other = _model.Values.FirstOrDefault(v => !EqualityComparer<TValue>.Default.Equals(v, held), held);
            _model.Variable.Set(copies[i], other);
            if (!EqualityComparer<TValue>.Default.Equals(_model.Variable.Get(original), held))
            {
                _model.Variable.Set(original, held);
                throw new InvalidOperationException(
                    $"WithWorkers needs entities that store the planning variable themselves. Setting it on a copy of '{original}' changed the original.");
            }

            _model.Variable.Set(copies[i], held);
        }

        return copies;
    }

    private static InvalidOperationException RulesDependOnTheObject() => new(
        "The rules give copies of the entities another score than the entities themselves, so WithWorkers cannot be used with them. " +
        "Rules must look at the properties of an entity, not at which object it is; for example, do not use entities as dictionary keys.");

    /// <summary>
    /// Annealing finds its best plans at the end of a round and improves nothing for long stretches before that. A search
    /// that ends after a streak without improvement, or at a target, is better served by one that goes straight downhill.
    /// </summary>
    private Acceptor DefaultAcceptor() =>
        (_stepLimit is not null || _timeLimit is not null) && _unimprovedStepLimit is null && _targetScore is null
            ? Acceptor.SelfTuningAnnealing()
            : new LateAcceptanceAcceptor(LateAcceptanceAcceptor.DefaultHistorySize, restarts: _startFromCurrentValues);

    private static void SaveBest(ScoreDirector<TEntity, TValue> director, int[] best)
    {
        for (int i = 0; i < best.Length; i++)
        {
            best[i] = director.ValueIndexOf(i);
        }
    }

    private bool TargetReached(HardSoftScore score) => _targetScore is { } target && score >= target;

    private void WriteToEntities(int[] assignment)
    {
        for (int i = 0; i < assignment.Length; i++)
        {
            if (!_model.Pinned[i])
            {
                _model.Variable.Set(_model.Entities[i], _model.Values[assignment[i]]);
            }
        }
    }

    /// <summary>The index of the value each entity holds; -1 for null and for a value that is not in the list or not allowed.</summary>
    private int[] CurrentAssignment()
    {
        var indexOf = new Dictionary<TValue, int>();
        for (int v = 0; v < _model.Values.Count; v++)
        {
            if (_model.Values[v] is { } value)
            {
                indexOf.TryAdd(value, v);
            }
        }

        var result = new int[_model.Entities.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = _model.Pinned[i] ? _model.PinnedValueIndex[i]
                : _model.Variable.Get(_model.Entities[i]) is { } current && indexOf.TryGetValue(current, out int v)
                  && _model.IsAllowed(i, v) ? v
                : -1;
        }

        return result;
    }
}

/// <summary>The outcome of a solve.</summary>
public sealed class SolveResult
{
    internal SolveResult(HardSoftScore score, SolveStatus status, long steps, TimeSpan elapsed, ScoreExplanation explanation)
    {
        Explanation = explanation;
        Score = score;
        Status = status;
        Steps = steps;
        Elapsed = elapsed;
    }

    /// <summary>Score of the best assignment found; the entities hold that assignment.</summary>
    public HardSoftScore Score { get; }

    /// <summary>Whether the search ran to a termination or was cancelled. Says nothing about the quality of the plan.</summary>
    public SolveStatus Status { get; }

    /// <summary>Number of local search steps performed.</summary>
    public long Steps { get; }

    /// <summary>Time spent in <c>Solve</c>.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Which constraints the best assignment breaks or satisfies, and where.</summary>
    public ScoreExplanation Explanation { get; }
}

/// <summary>How a solve ended.</summary>
public enum SolveStatus
{
    /// <summary>A termination condition was met.</summary>
    Completed,

    /// <summary>The cancellation token was signalled; the result is the best assignment found until then.</summary>
    Cancelled,
}
