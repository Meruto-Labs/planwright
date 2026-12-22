namespace Planwright;

/// <summary>Decides which moves the local search keeps. Create one with the static factory methods.</summary>
public abstract class Acceptor
{
    private protected Acceptor()
    {
    }

    /// <summary>
    /// Late Acceptance Hill Climbing: a move is kept when the new score is at least as good as the current
    /// score or as the score <paramref name="historySize"/> steps ago. It needs no limit to work towards, so it is the
    /// default when the end of the search is not known in advance.
    /// </summary>
    public static Acceptor LateAcceptance(int historySize = LateAcceptanceAcceptor.DefaultHistorySize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 1);
        return new LateAcceptanceAcceptor(historySize);
    }

    /// <summary>
    /// Tabu search: each step samples <paramref name="candidates"/> moves and takes the best one that touches no
    /// recently changed entity, even when it makes the score worse. Changed entities stay tabu for
    /// <paramref name="tenure"/> steps; a move that beats the best score is always allowed.
    /// A step evaluates up to <paramref name="candidates"/> moves, so steps are slower than with the other acceptors.
    /// </summary>
    public static Acceptor Tabu(int tenure = 7, int candidates = 64)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tenure, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidates, 1);
        return new TabuAcceptor(tenure, candidates);
    }

    /// <summary>
    /// Simulated annealing: a worse move is kept with probability exp(delta / temperature), where delta is
    /// hard difference × <paramref name="hardWeight"/> + soft difference. The temperature falls geometrically
    /// from <paramref name="startTemperature"/> to <paramref name="endTemperature"/> over the run: it follows the
    /// share of the step limit that is used up, or, without a step limit, the elapsed share of the time limit.
    /// Cooling by the clock is not reproducible; set a step limit for identical results. Without either limit
    /// the schedule repeats every million steps.
    /// </summary>
    public static Acceptor SimulatedAnnealing(double startTemperature = 100.0, double endTemperature = 0.1, long hardWeight = 1000)
    {
        if (!(startTemperature > 0) || double.IsInfinity(startTemperature))
        {
            throw new ArgumentOutOfRangeException(nameof(startTemperature), "Must be a positive number.");
        }

        if (!(endTemperature > 0 && endTemperature <= startTemperature))
        {
            throw new ArgumentOutOfRangeException(nameof(endTemperature), "Must be positive and not above the start temperature.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(hardWeight, 1);
        return new SimulatedAnnealingAcceptor(startTemperature, endTemperature, hardWeight);
    }

    /// <summary>
    /// Simulated annealing that measures its own temperatures: the first steps go downhill only and record how much
    /// moves change the score. The search then cools in rounds that become longer, the last one up to the step or time
    /// limit, so it also has a good result when it is cancelled early or has no limit. Multiplying all weights by the
    /// same number changes nothing. This is the default when the search is ended by a step or time limit alone.
    /// </summary>
    public static Acceptor SelfTuningAnnealing() => new SelfTuningAnnealingAcceptor();

    /// <summary>Creates fresh state for one solve.</summary>
    internal abstract AcceptorRun CreateRun(HardSoftScore initialScore);
}

/// <summary>State of an acceptor during one solve.</summary>
internal abstract class AcceptorRun
{
    /// <summary>
    /// Performs one search step. Returns false when no move is possible or when the step was given up because
    /// <see cref="SearchContext{TEntity,TValue}.StopRequested"/> said so; nothing is applied then.
    /// </summary>
    public abstract bool Step<TEntity, TValue>(SearchContext<TEntity, TValue> context)
        where TEntity : class
        where TValue : notnull;
}

/// <summary>What an acceptor needs to perform a step.</summary>
internal sealed class SearchContext<TEntity, TValue>(
    ScoreDirector<TEntity, TValue> director, MoveSelector<TEntity, TValue> selector, Xoshiro256 rng, bool fullAssert)
    where TEntity : class
    where TValue : notnull
{
    public ScoreDirector<TEntity, TValue> Director { get; } = director;

    public MoveSelector<TEntity, TValue> Selector { get; } = selector;

    public Xoshiro256 Rng { get; } = rng;

    public Move Move { get; } = new();

    /// <summary>
    /// Share of the run that is over, in [0, 1]: by the step limit when one is set, otherwise by the time limit.
    /// Null when neither limit is set. With a time limit it is refreshed only at clock checks.
    /// </summary>
    public double? Progress { get; set; }

    /// <summary>Best score found so far in this solve.</summary>
    public HardSoftScore BestScore { get; set; }

    /// <summary>
    /// True once the search was cancelled or its time is up. The solver asks between steps; an acceptor whose
    /// single step evaluates many moves must ask during the step as well.
    /// </summary>
    public Func<bool> StopRequested { get; init; } = static () => false;

    public void Apply(Move move)
    {
        move.Apply(Director);
        if (fullAssert)
        {
            Director.AssertConsistent();
        }
    }

    public void Undo(Move move)
    {
        move.Undo(Director);
        if (fullAssert)
        {
            Director.AssertConsistent();
        }
    }
}

/// <param name="historySize">How many steps back a score is compared with.</param>
/// <param name="restarts">
/// Whether a search that is stuck goes on from a few random moves away. Without it, a start that every move makes
/// worse is never left, because the whole history holds the score of the start.
/// </param>
internal sealed class LateAcceptanceAcceptor(int historySize, bool restarts = false) : Acceptor
{
    public const int DefaultHistorySize = 400;

    internal override AcceptorRun CreateRun(HardSoftScore initialScore) => new Run(historySize, restarts, initialScore);

    private sealed class Run : AcceptorRun
    {
        private const int MaxPatience = 20_000;
        private const int MaxKicks = 3;

        private readonly HardSoftScore[] _history;
        private readonly bool _restarts;
        private long _step;
        private HardSoftScore _lastScore;
        private int _idle;              // steps since the score last changed
        private int _kicks;             // moves still to be applied whatever they cost

        public Run(int historySize, bool restarts, HardSoftScore initialScore)
        {
            _history = new HardSoftScore[historySize];
            Array.Fill(_history, initialScore);
            _restarts = restarts;
            _lastScore = initialScore;
        }

        public override bool Step<TEntity, TValue>(SearchContext<TEntity, TValue> context)
        {
            if (!context.Selector.TryNext(context.Rng, context.Move))
            {
                return false;
            }

            var current = context.Director.Score;
            context.Apply(context.Move);
            var candidate = context.Director.Score;
            if (_kicks > 0)
            {
                if (--_kicks == 0)
                {
                    Array.Fill(_history, candidate);
                    _lastScore = candidate;
                    _idle = 0;
                }

                return true;
            }

            int slot = (int)(_step++ % _history.Length);
            if (candidate >= current || candidate >= _history[slot])
            {
                _history[slot] = candidate;
            }
            else
            {
                context.Undo(context.Move);
                _history[slot] = current;
            }

            if (_restarts)
            {
                WatchForStandstill(context);
            }

            return true;
        }

        /// <summary>
        /// Plans a few unconditional moves once the score has not changed for so long that nearly every single move
        /// was probably tried. The solver keeps the best assignment, so nothing is lost.
        /// </summary>
        private void WatchForStandstill<TEntity, TValue>(SearchContext<TEntity, TValue> context)
            where TEntity : class
            where TValue : notnull
        {
            var score = context.Director.Score;
            if (score != _lastScore)
            {
                _lastScore = score;
                _idle = 0;
            }
            else if (++_idle >= Patience(context.Director.EntityCount, context.Director.ValueCount))
            {
                _kicks = 1 + context.Rng.NextInt(MaxKicks);
            }
        }

        private int Patience(int entities, int values) =>
            (int)Math.Clamp(2L * entities * values, 2L * _history.Length, Math.Max(MaxPatience, 2L * _history.Length));
    }
}

internal sealed class TabuAcceptor(int tenure, int candidates) : Acceptor
{
    internal override AcceptorRun CreateRun(HardSoftScore initialScore) => new Run(tenure, candidates);

    private sealed class Run(int tenure, int candidates) : AcceptorRun
    {
        private const int StopCheckInterval = 16;

        private readonly Move _best = new();
        private long[]? _tabuUntil;
        private long _step;
        private long _evaluations;

        public override bool Step<TEntity, TValue>(SearchContext<TEntity, TValue> context)
        {
            _tabuUntil ??= new long[context.Director.EntityCount];
            _step++;
            bool found = false;
            HardSoftScore bestCandidate = default;
            for (int i = 0; i < candidates; i++)
            {
                if (_evaluations++ % StopCheckInterval == 0 && context.StopRequested())
                {
                    return false;
                }

                if (!context.Selector.TryNext(context.Rng, context.Move))
                {
                    return false;
                }

                context.Apply(context.Move);
                var score = context.Director.Score;
                context.Undo(context.Move);
                if ((!found || score > bestCandidate) && (score > context.BestScore || !IsTabu(context.Move)))
                {
                    found = true;
                    bestCandidate = score;
                    _best.CopyFrom(context.Move);
                }
            }

            // When every sampled move is tabu nothing is applied; the step still counts, so tabus expire.
            if (found)
            {
                context.Apply(_best);
                for (int i = 0; i < _best.Count; i++)
                {
                    _tabuUntil[_best[i].Entity] = _step + tenure;
                }
            }

            return true;
        }

        private bool IsTabu(Move move)
        {
            for (int i = 0; i < move.Count; i++)
            {
                if (_tabuUntil![move[i].Entity] >= _step)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

internal sealed class SimulatedAnnealingAcceptor(double startTemperature, double endTemperature, long hardWeight) : Acceptor
{
    private const long CycleSteps = 1_000_000;
    private const int RefreshInterval = 64;

    /// <summary>Geometric interpolation between the start and end temperature; progress is clamped to [0, 1].</summary>
    public static double Temperature(double start, double end, double progress) =>
        start * Math.Pow(end / start, Math.Clamp(progress, 0.0, 1.0));

    internal override AcceptorRun CreateRun(HardSoftScore initialScore) => new Run(startTemperature, endTemperature, hardWeight);

    private sealed class Run(double start, double end, long hardWeight) : AcceptorRun
    {
        private double _temperature;
        private long _step;

        public override bool Step<TEntity, TValue>(SearchContext<TEntity, TValue> context)
        {
            if (!context.Selector.TryNext(context.Rng, context.Move))
            {
                return false;
            }

            if (_step++ % RefreshInterval == 0)
            {
                double progress = context.Progress ?? (double)(_step % CycleSteps) / CycleSteps;
                _temperature = Temperature(start, end, progress);
            }

            var current = context.Director.Score;
            context.Apply(context.Move);
            var candidate = context.Director.Score;
            double delta = ((double)(candidate.Hard - current.Hard) * hardWeight) + (candidate.Soft - current.Soft);
            if (delta < 0 && context.Rng.NextDouble() >= Math.Exp(delta / _temperature))
            {
                context.Undo(context.Move);
            }

            return true;
        }
    }
}

/// <summary>
/// Annealing with one temperature for hard and one for soft differences, both derived from a sample of moves. The
/// factors were chosen on problems of different kinds and sizes and then checked on eight others.
/// </summary>
internal sealed class SelfTuningAnnealingAcceptor : Acceptor
{
    internal override AcceptorRun CreateRun(HardSoftScore initialScore) => new Run();

    private sealed class Run : AcceptorRun
    {
        private const int SampleSteps = 1_000;
        private const double SampleShare = 0.02;            // of the run, when that is less than SampleSteps
        private const long FirstRound = 20_000;             // steps; every round is twice as long as the one before
        private const int RefreshInterval = 64;

        private const double SoftStart = 0.2;               // times the mean soft loss
        private const double SoftEnd = 0.05;                // times a small soft loss
        private const double HardStart = 0.1;               // times a small hard loss
        private const double HardEnd = 0.05;

        // While a hard rule is broken the search stays warmer, because a plan that cannot be used is worth little however
        // cheap it is. The last part of the round cools the soft side after all, for problems without a feasible plan.
        private const double InfeasibleSoftStart = 1.0;
        private const double InfeasibleSoftHold = 0.8;      // share of the round before the soft side cools
        private const double InfeasibleHardStart = 0.3;
        private const double InfeasibleHardEnd = 0.1;

        private readonly List<double> _softLosses = [];     // of moves that leave the hard part as it is
        private readonly List<double> _mixedLosses = [];    // soft losses of the other moves
        private readonly List<double> _hardLosses = [];
        private long _step;
        private bool _tuned;
        private long _roundStart, _roundLength = FirstRound;
        private double _finalFrom;                          // progress at which the final round started
        private bool _final;
        private double _meanSoftLoss, _smallSoftLoss, _smallHardLoss;
        private double _soft, _hard, _infeasibleSoft, _infeasibleHard;      // current temperatures

        public override bool Step<TEntity, TValue>(SearchContext<TEntity, TValue> context)
        {
            if (!context.Selector.TryNext(context.Rng, context.Move))
            {
                return false;
            }

            double progress = context.Progress ?? 0;
            if (!_tuned && (_step >= SampleSteps || progress > SampleShare))
            {
                Tune();
                StartRound(progress);
            }
            else if (_tuned && !_final && _step - _roundStart >= _roundLength)
            {
                _roundLength *= 2;
                StartRound(progress);
            }
            else if (_tuned && _step % RefreshInterval == 0)
            {
                Cool(_final ? (progress - _finalFrom) / (1 - _finalFrom) : (double)(_step - _roundStart) / _roundLength);
            }

            _step++;
            var current = context.Director.Score;
            context.Apply(context.Move);
            var candidate = context.Director.Score;
            double hard = (double)candidate.Hard - current.Hard;
            double soft = (double)candidate.Soft - current.Soft;
            if (!_tuned)
            {
                Record(hard, soft);
            }

            if (candidate < current && !(_tuned && Accepts(hard, soft, current.IsFeasible, context.Rng)))
            {
                context.Undo(context.Move);
            }

            return true;
        }

        private bool Accepts(double hard, double soft, bool feasible, Xoshiro256 rng) =>
            rng.NextDouble() < Math.Exp(feasible
                ? (hard / _hard) + (Math.Min(soft, 0) / _soft)
                : (hard / _infeasibleHard) + (Math.Min(soft, 0) / _infeasibleSoft));

        private void Record(double hard, double soft)
        {
            if (hard < 0)
            {
                _hardLosses.Add(-hard);
            }

            if (soft < 0)
            {
                (hard == 0 ? _softLosses : _mixedLosses).Add(-soft);
            }
        }

        /// <summary>
        /// The run is cut into rounds that cool completely, so that a search that is cancelled, or whose limit is far
        /// away, has a finished round to show. The final round lasts until the limit; it is at least half of the run.
        /// </summary>
        private void StartRound(double progress)
        {
            double remainingSteps = progress > 0 ? _step / progress * (1 - progress) : double.PositiveInfinity;
            _final = remainingSteps < 3.0 * _roundLength;   // no room for this round and one of twice the length
            _finalFrom = progress;
            _roundStart = _step;
            Cool(0);
        }

        private void Tune()
        {
            _tuned = true;
            var softLosses = _softLosses.Count > 0 ? _softLosses : _mixedLosses;
            _meanSoftLoss = softLosses.Count > 0 ? softLosses.Average() : 1;
            _smallSoftLoss = Small(softLosses);
            _smallHardLoss = Small(_hardLosses);
        }

        /// <summary>The 5% quantile: a small loss, but not one odd value.</summary>
        private static double Small(List<double> losses)
        {
            losses.Sort();
            return losses.Count > 0 ? losses[losses.Count / 20] : 1;
        }

        /// <summary>Sets the temperatures for the given share of the round.</summary>
        private void Cool(double share)
        {
            double softEnd = Math.Min(SoftEnd * _smallSoftLoss, SoftStart * _meanSoftLoss);
            _soft = SimulatedAnnealingAcceptor.Temperature(SoftStart * _meanSoftLoss, softEnd, share);
            _hard = SimulatedAnnealingAcceptor.Temperature(HardStart, HardEnd, share) * _smallHardLoss;
            _infeasibleSoft = SimulatedAnnealingAcceptor.Temperature(
                InfeasibleSoftStart * _meanSoftLoss, softEnd, (share - InfeasibleSoftHold) / (1 - InfeasibleSoftHold));
            _infeasibleHard = SimulatedAnnealingAcceptor.Temperature(InfeasibleHardStart, InfeasibleHardEnd, share) * _smallHardLoss;
        }
    }
}
