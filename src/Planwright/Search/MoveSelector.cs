namespace Planwright;

/// <summary>Draws random moves that never touch pinned entities and always change at least one assignment.</summary>
internal sealed class MoveSelector<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private const int MaxAttempts = 32;
    private const int MaxBlockLength = 7;

    private readonly ScoreDirector<TEntity, TValue> _director;
    private readonly bool[] _pinned;
    private readonly int[] _unpinned;
    private readonly int[] _changeable;             // unpinned entities with at least two allowed values
    private readonly int[][]? _allowed;
    private readonly int[][]? _rows;
    private readonly int[][]? _cellAtRank;
    private readonly int _rankCount;

    public MoveSelector(ModelSnapshot<TEntity, TValue> model, ScoreDirector<TEntity, TValue> director)
    {
        _director = director;
        _pinned = model.Pinned;
        _unpinned = Enumerable.Range(0, model.Entities.Count).Where(i => !model.Pinned[i]).ToArray();
        _allowed = model.AllowedValues;
        _changeable = _allowed is { } allowed ? _unpinned.Where(i => allowed[i].Length >= 2).ToArray()
            : director.ValueCount >= 2 ? _unpinned
            : [];
        _rows = model.Rows;
        _cellAtRank = model.CellAtRank;
        _rankCount = _cellAtRank is { Length: > 0 } ? _cellAtRank[0].Length : 0;
    }

    /// <summary>Percent chance of a change move; the rest up to <see cref="SwapUpTo"/> are swaps.</summary>
    public int ChangeUpTo { get; init; } = 25;

    public int SwapUpTo { get; init; } = 45;

    /// <summary>Up to here: swaps of two cells of one row, which keep the row's totals.</summary>
    public int RowSwapUpTo { get; init; } = 70;

    public int BlockSwapUpTo { get; init; } = 90;

    public bool HasAnyMove => _changeable.Length > 0;

    /// <summary>Fills <paramref name="move"/>. Returns false when no effective move was found.</summary>
    public bool TryNext(Xoshiro256 rng, Move move)
    {
        if (!HasAnyMove)
        {
            return false;
        }

        bool blocks = _rankCount >= 2;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            int roll = rng.NextInt(100);
            bool built = blocks
                ? roll < ChangeUpTo ? Change(rng, move)
                    : roll < SwapUpTo ? Swap(rng, move)
                    : roll < RowSwapUpTo ? RowSwap(rng, move)
                    : roll < BlockSwapUpTo ? BlockSwap(rng, move)
                    : BlockChange(rng, move)
                : roll < 50 ? Change(rng, move) : Swap(rng, move);
            if (built)
            {
                return true;
            }
        }

        // Swaps and blocks can fail (for example when every entity holds the same value); a change always works.
        return Change(rng, move);
    }

    private bool Change(Xoshiro256 rng, Move move)
    {
        int entity = _changeable[rng.NextInt(_changeable.Length)];
        int current = _director.ValueIndexOf(entity);
        if (_allowed?[entity] is { } allowed)
        {
            // Same draw as below, on the positions in the entity's own list.
            int position = rng.NextInt(allowed.Length - 1);
            move.Start(MoveKind.Change);
            move.Add(entity, allowed[position >= Array.BinarySearch(allowed, current) ? position + 1 : position]);
            return true;
        }

        int value = rng.NextInt(_director.ValueCount - 1);
        if (value >= current)
        {
            value++;
        }

        move.Start(MoveKind.Change);
        move.Add(entity, value);
        return true;
    }

    private bool Swap(Xoshiro256 rng, Move move)
    {
        int a = _unpinned[rng.NextInt(_unpinned.Length)];
        int b = _unpinned[rng.NextInt(_unpinned.Length)];
        int valueA = _director.ValueIndexOf(a);
        int valueB = _director.ValueIndexOf(b);
        if (valueA == valueB || !CanSwap(a, valueA, b, valueB))
        {
            return false;
        }

        move.Start(MoveKind.Swap);
        move.Add(a, valueB);
        move.Add(b, valueA);
        return true;
    }

    private bool RowSwap(Xoshiro256 rng, Move move)
    {
        var row = _rows![rng.NextInt(_rows.Length)];
        if (row.Length < 2)
        {
            return false;
        }

        int a = row[rng.NextInt(row.Length)];
        int b = row[rng.NextInt(row.Length)];
        int valueA = _director.ValueIndexOf(a);
        int valueB = _director.ValueIndexOf(b);
        if (valueA == valueB || _pinned[a] || _pinned[b] || !CanSwap(a, valueA, b, valueB))
        {
            return false;
        }

        move.Start(MoveKind.RowSwap);
        move.Add(a, valueB);
        move.Add(b, valueA);
        return true;
    }

    private bool BlockSwap(Xoshiro256 rng, Move move)
    {
        var rows = _cellAtRank!;
        if (rows.Length < 2)
        {
            return false;
        }

        int first = rng.NextInt(rows.Length);
        int second = rng.NextInt(rows.Length - 1);
        if (second >= first)
        {
            second++;
        }

        var (start, end) = Range(rng);
        move.Start(MoveKind.BlockSwap);
        for (int rank = start; rank < end; rank++)
        {
            int a = rows[first][rank];
            int b = rows[second][rank];
            if (a < 0 || b < 0 || _pinned[a] || _pinned[b])
            {
                continue;
            }

            int valueA = _director.ValueIndexOf(a);
            int valueB = _director.ValueIndexOf(b);
            if (valueA != valueB && CanSwap(a, valueA, b, valueB))
            {
                move.Add(a, valueB);
                move.Add(b, valueA);
            }
        }

        return move.Count > 0;
    }

    private bool BlockChange(Xoshiro256 rng, Move move)
    {
        var rows = _cellAtRank!;
        int row = rng.NextInt(rows.Length);
        int value = rng.NextInt(_director.ValueCount);
        var (start, end) = Range(rng);
        move.Start(MoveKind.BlockChange);
        for (int rank = start; rank < end; rank++)
        {
            int cell = rows[row][rank];
            if (cell >= 0 && !_pinned[cell] && _director.ValueIndexOf(cell) != value && IsAllowed(cell, value))
            {
                move.Add(cell, value);
            }
        }

        return move.Count > 0;
    }

    private bool CanSwap(int a, int valueA, int b, int valueB) => IsAllowed(a, valueB) && IsAllowed(b, valueA);

    private bool IsAllowed(int entity, int value) => _allowed is null || Array.BinarySearch(_allowed[entity], value) >= 0;

    /// <summary>A range of 2 to 7 consecutive ranks.</summary>
    private (int Start, int End) Range(Xoshiro256 rng)
    {
        int length = 2 + rng.NextInt(Math.Min(MaxBlockLength, _rankCount) - 1);
        int start = rng.NextInt(_rankCount - length + 1);
        return (start, start + length);
    }
}
