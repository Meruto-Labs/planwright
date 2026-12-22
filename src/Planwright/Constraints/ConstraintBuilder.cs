namespace Planwright;

/// <summary>Defines the constraints of a model. Every constraint has a unique name.</summary>
public sealed class ConstraintBuilder<TEntity>
    where TEntity : class
{
    private readonly List<PendingConstraint<TEntity>> _pending = [];

    internal ConstraintBuilder()
    {
    }

    /// <summary>A constraint evaluated once per entity.</summary>
    public EachConstraint<TEntity> ForEach(string name) => Add(new EachConstraint<TEntity>(Checked(name)));

    /// <summary>
    /// A constraint evaluated once per unordered pair of distinct entities that share a key.
    /// The first argument is always the entity that comes first in the entity list.
    /// </summary>
    public PairConstraint<TEntity> ForEachPair<TKey>(string name, Func<TEntity, TKey> key)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return Add(new PairConstraint<TEntity, TKey>(Checked(name), key));
    }

    /// <summary>A constraint evaluated once per group of entities that share a key.</summary>
    public GroupConstraint<TEntity, TKey> ForEachGroup<TKey>(string name, Func<TEntity, TKey> key)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return Add(new GroupConstraint<TEntity, TKey>(Checked(name), key, null));
    }

    /// <summary>A group constraint whose members are ordered by <paramref name="orderBy"/>.</summary>
    public GroupConstraint<TEntity, TKey> ForEachGroup<TKey, TOrder>(
        string name, Func<TEntity, TKey> key, Func<TEntity, TOrder> orderBy)
        where TKey : notnull
        where TOrder : IComparable<TOrder>
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(orderBy);
        return Add(new GroupConstraint<TEntity, TKey>(Checked(name), key, (a, b) => orderBy(a).CompareTo(orderBy(b))));
    }

    internal IReadOnlyList<ConstraintDefinition<TEntity>> Build()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ConstraintDefinition<TEntity>>(_pending.Count);
        foreach (var pending in _pending)
        {
            if (!names.Add(pending.Name))
            {
                throw new InvalidOperationException($"Two constraints are named '{pending.Name}'.");
            }

            result.Add(pending.Definition ?? throw new InvalidOperationException(
                $"Constraint '{pending.Name}' has no Penalize or Reward call."));
        }

        return result;
    }

    private static string Checked(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A constraint name must not be empty.", nameof(name));
        }

        return name;
    }

    private T Add<T>(T constraint)
        where T : PendingConstraint<TEntity>
    {
        _pending.Add(constraint);
        return constraint;
    }
}

/// <summary>Base of the fluent constraint builders.</summary>
public abstract class PendingConstraint<TEntity>
    where TEntity : class
{
    private protected PendingConstraint(string name) => Name = name;

    internal string Name { get; }

    internal ConstraintDefinition<TEntity>? Definition { get; private set; }

    private protected void Complete(ConstraintDefinition<TEntity> definition)
    {
        if (Definition is not null)
        {
            throw new InvalidOperationException($"Constraint '{Name}' already has a Penalize or Reward call.");
        }

        Definition = definition;
    }

    private protected static HardSoftScore NonNegative(HardSoftScore weight)
    {
        if (weight.Hard < 0 || weight.Soft < 0)
        {
            throw new ArgumentException(
                "A constant weight must not be negative. Use Reward instead of a negative Penalize.", nameof(weight));
        }

        return weight;
    }
}

/// <summary>A per-entity constraint under construction.</summary>
public sealed class EachConstraint<TEntity> : PendingConstraint<TEntity>
    where TEntity : class
{
    private Func<TEntity, bool>? _filter;

    internal EachConstraint(string name)
        : base(name)
    {
    }

    /// <summary>Restricts the constraint. Several calls combine with AND.</summary>
    public EachConstraint<TEntity> Where(Func<TEntity, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var previous = _filter;
        _filter = previous is null ? predicate : e => previous(e) && predicate(e);
        return this;
    }

    /// <summary>Subtracts <paramref name="weight"/> for every entity the constraint applies to. The weight must not be negative.</summary>
    public void Penalize(HardSoftScore weight) => Finish(Constant(weight), -1);

    /// <summary>Subtracts what <paramref name="weight"/> returns for every entity the constraint applies to.</summary>
    public void Penalize(Func<TEntity, HardSoftScore> weight) => Finish(weight, -1);

    /// <summary>Adds <paramref name="weight"/> for every entity the constraint applies to. The weight must not be negative.</summary>
    public void Reward(HardSoftScore weight) => Finish(Constant(weight), 1);

    /// <summary>Adds what <paramref name="weight"/> returns for every entity the constraint applies to.</summary>
    public void Reward(Func<TEntity, HardSoftScore> weight) => Finish(weight, 1);

    private static Func<TEntity, HardSoftScore> Constant(HardSoftScore weight)
    {
        NonNegative(weight);
        return _ => weight;
    }

    private void Finish(Func<TEntity, HardSoftScore> weight, int sign)
    {
        ArgumentNullException.ThrowIfNull(weight);
        Complete(new EachDefinition<TEntity>(Name, _filter, weight, sign));
    }
}

/// <summary>A pair constraint under construction.</summary>
public abstract class PairConstraint<TEntity> : PendingConstraint<TEntity>
    where TEntity : class
{
    private protected PairConstraint(string name)
        : base(name)
    {
    }

    private protected Func<TEntity, TEntity, bool>? Filter { get; private set; }

    /// <summary>Restricts the constraint. Several calls combine with AND.</summary>
    public PairConstraint<TEntity> Where(Func<TEntity, TEntity, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var previous = Filter;
        Filter = previous is null ? predicate : (a, b) => previous(a, b) && predicate(a, b);
        return this;
    }

    /// <summary>Subtracts <paramref name="weight"/> for every pair the constraint applies to. The weight must not be negative.</summary>
    public void Penalize(HardSoftScore weight) => Finish(Constant(weight), -1);

    /// <summary>Subtracts what <paramref name="weight"/> returns for every pair the constraint applies to.</summary>
    public void Penalize(Func<TEntity, TEntity, HardSoftScore> weight) => Finish(weight, -1);

    /// <summary>Adds <paramref name="weight"/> for every pair the constraint applies to. The weight must not be negative.</summary>
    public void Reward(HardSoftScore weight) => Finish(Constant(weight), 1);

    /// <summary>Adds what <paramref name="weight"/> returns for every pair the constraint applies to.</summary>
    public void Reward(Func<TEntity, TEntity, HardSoftScore> weight) => Finish(weight, 1);

    private protected abstract void Finish(Func<TEntity, TEntity, HardSoftScore> weight, int sign);

    private static Func<TEntity, TEntity, HardSoftScore> Constant(HardSoftScore weight)
    {
        NonNegative(weight);
        return (_, _) => weight;
    }
}

internal sealed class PairConstraint<TEntity, TKey>(string name, Func<TEntity, TKey> key) : PairConstraint<TEntity>(name)
    where TEntity : class
    where TKey : notnull
{
    private protected override void Finish(Func<TEntity, TEntity, HardSoftScore> weight, int sign)
    {
        ArgumentNullException.ThrowIfNull(weight);
        Complete(new PairDefinition<TEntity, TKey>(Name, key, Filter, weight, sign));
    }
}

/// <summary>A group constraint under construction.</summary>
public sealed class GroupConstraint<TEntity, TKey> : PendingConstraint<TEntity>
    where TEntity : class
    where TKey : notnull
{
    private readonly Func<TEntity, TKey> _key;
    private readonly Comparison<TEntity>? _order;
    private readonly List<TKey> _includedKeys = [];

    internal GroupConstraint(string name, Func<TEntity, TKey> key, Comparison<TEntity>? order)
        : base(name)
    {
        _key = key;
        _order = order;
    }

    /// <summary>
    /// Evaluates a group for each of these keys even when no entity has the key.
    /// Without this, a group exists only while it has at least one member.
    /// </summary>
    public GroupConstraint<TEntity, TKey> IncludingKeys(IEnumerable<TKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys)
        {
            if (key is null)
            {
                throw new ArgumentException($"Constraint '{Name}': IncludingKeys contains a null key.", nameof(keys));
            }

            _includedKeys.Add(key);
        }

        return this;
    }

    /// <summary>Subtracts what <paramref name="weight"/> returns for every group; return <see cref="HardSoftScore.Zero"/> for a group that is fine.</summary>
    public void Penalize(Func<Group<TEntity, TKey>, HardSoftScore> weight) => Finish(weight, -1);

    /// <summary>Adds what <paramref name="weight"/> returns for every group.</summary>
    public void Reward(Func<Group<TEntity, TKey>, HardSoftScore> weight) => Finish(weight, 1);

    private void Finish(Func<Group<TEntity, TKey>, HardSoftScore> weight, int sign)
    {
        ArgumentNullException.ThrowIfNull(weight);
        Complete(new GroupDefinition<TEntity, TKey>(Name, _key, _includedKeys.Distinct().ToArray(), _order, weight, sign));
    }
}
