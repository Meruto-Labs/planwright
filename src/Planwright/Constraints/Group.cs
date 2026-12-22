namespace Planwright;

/// <summary>The entities that share one key, as seen by a group constraint.</summary>
public sealed class Group<TEntity, TKey>
    where TEntity : class
    where TKey : notnull
{
    internal Group(TKey key, IReadOnlyList<TEntity> members)
    {
        Key = key;
        Members = members;
    }

    /// <summary>What the members have in common.</summary>
    public TKey Key { get; }

    /// <summary>Number of members; zero only for a key given to <c>IncludingKeys</c>.</summary>
    public int Count => Members.Count;

    /// <summary>
    /// Members ordered by <c>orderBy</c> when the constraint has one, otherwise in entity-list order.
    /// </summary>
    public IReadOnlyList<TEntity> Members { get; }

    /// <summary>Maximal runs of consecutive members for which <paramref name="predicate"/> is true.</summary>
    public IEnumerable<Run> Runs(Func<TEntity, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        int start = -1;
        for (int i = 0; i < Members.Count; i++)
        {
            if (predicate(Members[i]))
            {
                if (start < 0)
                {
                    start = i;
                }
            }
            else if (start >= 0)
            {
                yield return new Run(start, i - start);
                start = -1;
            }
        }

        if (start >= 0)
        {
            yield return new Run(start, Members.Count - start);
        }
    }
}

/// <summary>A run of consecutive group members: index of the first member and the number of members.</summary>
public readonly record struct Run(int Start, int Length)
{
    /// <summary>Index one past the last member of the run.</summary>
    public int End => Start + Length;
}
