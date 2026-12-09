namespace Planwright;

internal abstract class ConstraintDefinition<TEntity>
    where TEntity : class
{
    private const string Marker = "Planwright.Constraint";

    protected ConstraintDefinition(string name) => Name = name;

    public string Name { get; }

    /// <summary>Adds every non-zero contribution of this constraint, computed without any cached state.</summary>
    internal abstract void EvaluateFromScratch(IReadOnlyList<TEntity> entities, bool[] assigned, List<ConstraintMatch> sink);

    /// <summary>Creates the incremental state for this constraint.</summary>
    internal abstract ConstraintState<TEntity> CreateState(IReadOnlyList<TEntity> entities);

    /// <summary>Wraps an exception from user code or score arithmetic so that it names this constraint.</summary>
    internal Exception Wrap(Exception exception)
    {
        if (exception.Data.Contains(Marker))
        {
            return exception;
        }

        Exception wrapped = exception is OverflowException
            ? new OverflowException($"Constraint '{Name}': score overflow.", exception)
            : new InvalidOperationException(
                $"Constraint '{Name}' threw {exception.GetType().Name}: {exception.Message}", exception);
        wrapped.Data[Marker] = Name;
        return wrapped;
    }

    internal InvalidOperationException NullKey()
    {
        var exception = new InvalidOperationException($"Constraint '{Name}': the key function returned null.");
        exception.Data[Marker] = Name;
        return exception;
    }
}

internal sealed class EachDefinition<TEntity>(
    string name, Func<TEntity, bool>? filter, Func<TEntity, HardSoftScore> weight, int sign)
    : ConstraintDefinition<TEntity>(name)
    where TEntity : class
{
    public HardSoftScore Contribution(TEntity entity) =>
        filter is null || filter(entity) ? weight(entity) * sign : HardSoftScore.Zero;

    internal override ConstraintState<TEntity> CreateState(IReadOnlyList<TEntity> entities) =>
        new EachState<TEntity>(this, entities);

    internal override void EvaluateFromScratch(IReadOnlyList<TEntity> entities, bool[] assigned, List<ConstraintMatch> sink)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            if (!assigned[i])
            {
                continue;
            }

            var score = Contribution(entities[i]);
            if (score != HardSoftScore.Zero)
            {
                sink.Add(new ConstraintMatch(Name, score, [entities[i]], null));
            }
        }
    }
}

internal sealed class PairDefinition<TEntity, TKey>(
    string name,
    Func<TEntity, TKey> key,
    Func<TEntity, TEntity, bool>? filter,
    Func<TEntity, TEntity, HardSoftScore> weight,
    int sign)
    : ConstraintDefinition<TEntity>(name)
    where TEntity : class
    where TKey : notnull
{
    public TKey KeyOf(TEntity entity) => key(entity) ?? throw NullKey();

    /// <summary><paramref name="first"/> must be the entity with the lower index.</summary>
    public HardSoftScore Contribution(TEntity first, TEntity second) =>
        filter is null || filter(first, second) ? weight(first, second) * sign : HardSoftScore.Zero;

    internal override ConstraintState<TEntity> CreateState(IReadOnlyList<TEntity> entities) =>
        new PairState<TEntity, TKey>(this, entities);

    internal override void EvaluateFromScratch(IReadOnlyList<TEntity> entities, bool[] assigned, List<ConstraintMatch> sink)
    {
        var comparer = EqualityComparer<TKey>.Default;
        for (int i = 0; i < entities.Count; i++)
        {
            if (!assigned[i])
            {
                continue;
            }

            var keyI = KeyOf(entities[i]);
            for (int j = i + 1; j < entities.Count; j++)
            {
                if (!assigned[j] || !comparer.Equals(keyI, KeyOf(entities[j])))
                {
                    continue;
                }

                var score = Contribution(entities[i], entities[j]);
                if (score != HardSoftScore.Zero)
                {
                    sink.Add(new ConstraintMatch(Name, score, [entities[i], entities[j]], null));
                }
            }
        }
    }
}

internal sealed class GroupDefinition<TEntity, TKey>(
    string name,
    Func<TEntity, TKey> key,
    IReadOnlyList<TKey> includedKeys,
    Comparison<TEntity>? order,
    Func<Group<TEntity, TKey>, HardSoftScore> weight,
    int sign)
    : ConstraintDefinition<TEntity>(name)
    where TEntity : class
    where TKey : notnull
{
    public IReadOnlyList<TKey> IncludedKeys => includedKeys;

    /// <summary>Order of members inside a group; null means entity-list order.</summary>
    public Comparison<TEntity>? Order => order;

    public TKey KeyOf(TEntity entity) => key(entity) ?? throw NullKey();

    public HardSoftScore Contribution(Group<TEntity, TKey> group) => weight(group) * sign;

    internal override ConstraintState<TEntity> CreateState(IReadOnlyList<TEntity> entities) =>
        new GroupState<TEntity, TKey>(this, entities);

    internal override void EvaluateFromScratch(IReadOnlyList<TEntity> entities, bool[] assigned, List<ConstraintMatch> sink)
    {
        var groups = new Dictionary<TKey, List<int>>();
        var keys = new List<TKey>();
        foreach (var included in includedKeys)
        {
            if (groups.TryAdd(included, []))
            {
                keys.Add(included);
            }
        }

        for (int i = 0; i < entities.Count; i++)
        {
            if (!assigned[i])
            {
                continue;
            }

            var k = KeyOf(entities[i]);
            if (!groups.TryGetValue(k, out var list))
            {
                list = [];
                groups.Add(k, list);
                keys.Add(k);
            }

            list.Add(i);
        }

        foreach (var k in keys)
        {
            var indexes = groups[k];
            if (order is not null)
            {
                indexes.Sort((a, b) =>
                {
                    int c = order(entities[a], entities[b]);
                    return c != 0 ? c : a.CompareTo(b);
                });
            }

            var members = indexes.Select(i => entities[i]).ToArray();
            var score = Contribution(new Group<TEntity, TKey>(k, members));
            if (score != HardSoftScore.Zero)
            {
                sink.Add(new ConstraintMatch(Name, score, members, k));
            }
        }
    }
}
