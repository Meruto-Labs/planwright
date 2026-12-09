namespace Planwright;

/// <summary>Decides which moves the local search keeps. Create one with the static factory methods.</summary>
public abstract class Acceptor
{
    private protected Acceptor()
    {
    }

    /// <summary>
    /// Late Acceptance Hill Climbing: a move is kept when the new score is at least as good as the current
    /// score or as the score <paramref name="historySize"/> steps ago. The default acceptor.
    /// </summary>
    public static Acceptor LateAcceptance(int historySize = 400)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 1);
        return new LateAcceptanceAcceptor(historySize);
    }

    /// <summary>Creates fresh state for one solve.</summary>
    internal abstract AcceptorRun CreateRun(HardSoftScore initialScore);
}

/// <summary>State of an acceptor during one solve.</summary>
internal abstract class AcceptorRun
{
    /// <summary>Performs one search step. Returns false when no move is possible.</summary>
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

    /// <summary>Best score found so far in this solve.</summary>
    public HardSoftScore BestScore { get; set; }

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

internal sealed class LateAcceptanceAcceptor(int historySize) : Acceptor
{
    internal override AcceptorRun CreateRun(HardSoftScore initialScore) => new Run(historySize, initialScore);

    private sealed class Run : AcceptorRun
    {
        private readonly HardSoftScore[] _history;
        private long _step;

        public Run(int historySize, HardSoftScore initialScore)
        {
            _history = new HardSoftScore[historySize];
            Array.Fill(_history, initialScore);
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

            return true;
        }
    }
}
