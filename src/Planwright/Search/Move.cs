namespace Planwright;

internal enum MoveKind
{
    Change,
    Swap,
    RowSwap,
    BlockSwap,
    BlockChange,
}

internal readonly record struct Assignment(int Entity, int ValueIndex);

/// <summary>
/// A reusable list of (entity, new value) assignments. Applied in order, undone in reverse order.
/// Undo must directly follow the Apply it takes back, with no other change to the director in between.
/// </summary>
internal sealed class Move
{
    private Assignment[] _assignments = new Assignment[16];
    private int[] _previous = new int[16];

    public MoveKind Kind { get; private set; }

    public int Count { get; private set; }

    public Assignment this[int index] => _assignments[index];

    public void Start(MoveKind kind)
    {
        Kind = kind;
        Count = 0;
    }

    public void Add(int entity, int valueIndex)
    {
        if (Count == _assignments.Length)
        {
            Array.Resize(ref _assignments, Count * 2);
            Array.Resize(ref _previous, Count * 2);
        }

        _assignments[Count++] = new Assignment(entity, valueIndex);
    }

    public void CopyFrom(Move other)
    {
        Start(other.Kind);
        for (int i = 0; i < other.Count; i++)
        {
            Add(other[i].Entity, other[i].ValueIndex);
        }
    }

    public void Apply<TEntity, TValue>(ScoreDirector<TEntity, TValue> director)
        where TEntity : class
        where TValue : notnull
    {
        director.BeginTrial();
        for (int i = 0; i < Count; i++)
        {
            _previous[i] = director.ValueIndexOf(_assignments[i].Entity);
            director.ChangeDeferred(_assignments[i].Entity, _assignments[i].ValueIndex);
        }

        director.Flush();
    }

    public void Undo<TEntity, TValue>(ScoreDirector<TEntity, TValue> director)
        where TEntity : class
        where TValue : notnull
    {
        for (int i = Count - 1; i >= 0; i--)
        {
            director.ChangeDeferred(_assignments[i].Entity, _previous[i]);
        }

        director.Rollback();
    }
}
