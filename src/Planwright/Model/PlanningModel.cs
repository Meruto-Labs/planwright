using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Planwright;

/// <summary>Entry point for describing a planning problem.</summary>
public static class PlanningModel
{
    /// <summary>
    /// Describes a problem with one entity class and one planning variable per entity.
    /// </summary>
    /// <param name="variable">The planning variable, for example <c>s =&gt; s.Employee</c>.</param>
    /// <param name="entities">The entities to plan. Enumerated once.</param>
    /// <param name="values">The values a variable may take. Enumerated once.</param>
    public static PlanningModel<TEntity, TValue> For<TEntity, TValue>(
        Expression<Func<TEntity, TValue>> variable,
        IEnumerable<TEntity> entities,
        IEnumerable<TValue> values)
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(values);
        return new PlanningModel<TEntity, TValue>(
            VariableAccessor<TEntity, TValue>.From(variable), entities.ToArray(), values.ToArray());
    }
}

/// <summary>A planning problem: entities, the value range, pins and constraints.</summary>
public sealed class PlanningModel<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly VariableAccessor<TEntity, TValue> _variable;
    private readonly TEntity[] _entities;
    private readonly TValue[] _values;
    private readonly List<Func<TEntity, bool>> _pins = [];
    private readonly List<Func<TEntity, TValue, bool>> _allowed = [];
    private readonly ConstraintBuilder<TEntity> _constraints = new();
    private Func<TEntity[], RowLayout>? _rowBuilder;

    internal PlanningModel(VariableAccessor<TEntity, TValue> variable, TEntity[] entities, TValue[] values)
    {
        _variable = variable;
        _entities = entities;
        _values = values;
    }

    /// <summary>
    /// Entities for which <paramref name="isPinned"/> is true keep their current value.
    /// Evaluated once, when <c>Solver.Create</c> is called; the value an entity holds at that moment is the pinned value.
    /// </summary>
    public PlanningModel<TEntity, TValue> Pin(Func<TEntity, bool> isPinned)
    {
        ArgumentNullException.ThrowIfNull(isPinned);
        _pins.Add(isPinned);
        return this;
    }

    /// <summary>
    /// Limits the values an entity may take, for example to technicians who have the skill. The search then never tries
    /// the others, so the result cannot contain them. Several calls combine with AND.
    /// Evaluated once for every entity and value when <c>Solver.Create</c> is called; every entity needs at least one
    /// allowed value. Pinned entities keep their value whether it is allowed or not.
    /// Use a hard rule instead when a plan that breaks it is still better than none, or when the explanation should show it.
    /// </summary>
    public PlanningModel<TEntity, TValue> Allow(Func<TEntity, TValue, bool> isAllowed)
    {
        ArgumentNullException.ThrowIfNull(isAllowed);
        _allowed.Add(isAllowed);
        return this;
    }

    /// <summary>
    /// Declares that entities form rows of ordered cells (for example one row per employee, ordered by day).
    /// This enables block moves. <paramref name="row"/> and <paramref name="order"/> must not depend on the planning variable.
    /// </summary>
    public PlanningModel<TEntity, TValue> Sequence<TRow, TOrder>(Func<TEntity, TRow> row, Func<TEntity, TOrder> order)
        where TRow : notnull
        where TOrder : IComparable<TOrder>
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(order);
        _rowBuilder = entities => BuildRows(entities, row, order);
        return this;
    }

    /// <summary>
    /// Adds constraints. Constraint functions must be pure: they may read only the entities they are given
    /// and data that does not change while solving.
    /// </summary>
    public PlanningModel<TEntity, TValue> Constraints(Action<ConstraintBuilder<TEntity>> define)
    {
        ArgumentNullException.ThrowIfNull(define);
        define(_constraints);
        return this;
    }

    /// <summary>
    /// Explains what giving <paramref name="entity"/> another value would do to the plan the entities hold now, for
    /// example why a job did not go to a certain person. Everything else stays as it is, so the solver may
    /// know a better way to make room for the change: to see that, pin the change and solve again.
    /// </summary>
    /// <remarks>
    /// The value is set on the entity for a moment and then put back, so do not call this while a search runs on another
    /// thread. Entities without a value do not count. The value may be one that the solver could not choose.
    /// </remarks>
    public ChangeExplanation WhatIf(TEntity entity, TValue value)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(value);
        var constraints = BuildConstraints();
        int index = Array.FindIndex(_entities, e => ReferenceEquals(e, entity));
        if (index < 0)
        {
            throw new ArgumentException($"The entity '{entity}' is not in the entity list.", nameof(entity));
        }

        bool isAllowed = Array.Exists(_values, v => EqualityComparer<TValue>.Default.Equals(v, value))
            && _allowed.TrueForAll(a => a(entity, value));
        bool isPinned = _pins.Exists(p => p(entity));
        var held = _variable.Get(entity);
        var states = constraints.Select(c => c.CreateState(_entities)).ToArray();
        var before = new List<ConstraintMatch>();
        var after = new List<ConstraintMatch>();
        var changes = new List<ConstraintChange>();
        var (scoreBefore, scoreAfter) = (HardSoftScore.Zero, HardSoftScore.Zero);
        try
        {
            for (int c = 0; c < states.Length; c++)
            {
                try
                {
                    for (int i = 0; i < _entities.Length; i++)
                    {
                        if (_variable.Get(_entities[i]) is not null)
                        {
                            states[c].Insert(i);
                        }
                    }

                    states[c].Flush();
                    states[c].CollectMatches(before);
                    var total = states[c].Score;
                    if (held is not null)
                    {
                        states[c].Retract(index);
                    }

                    _variable.Set(entity, value);
                    states[c].Insert(index);
                    states[c].Flush();
                    states[c].CollectMatches(after);
                    _variable.Set(entity, held!);
                    if (states[c].Score != total)
                    {
                        changes.Add(new ConstraintChange(constraints[c].Name, total, states[c].Score));
                    }

                    scoreBefore += total;
                    scoreAfter += states[c].Score;
                }
                catch (Exception exception)
                {
                    throw constraints[c].Wrap(exception);
                }
            }
        }
        finally
        {
            _variable.Set(entity, held!);
        }

        return new ChangeExplanation(
            entity, held, value, isAllowed, isPinned, changes, scoreBefore, scoreAfter, Without(after, before), Without(before, after));
    }

    /// <summary>The matches of <paramref name="matches"/> that <paramref name="others"/> does not have.</summary>
    private List<ConstraintMatch> Without(List<ConstraintMatch> matches, List<ConstraintMatch> others)
    {
        var indexOf = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < _entities.Length; i++)
        {
            indexOf[_entities[i]] = i;
        }

        // The members of a group come in no particular order.
        (string, HardSoftScore, object?, string) Identity(ConstraintMatch match) =>
            (match.ConstraintName, match.Score, match.GroupKey, string.Join(',', match.Entities.Select(e => indexOf[e]).Order()));

        var known = others.Select(Identity).ToHashSet();
        return matches.Where(m => !known.Contains(Identity(m))).ToList();
    }

    private IReadOnlyList<ConstraintDefinition<TEntity>> BuildConstraints()
    {
        var constraints = _constraints.Build();
        return constraints.Count > 0
            ? constraints
            : throw new InvalidOperationException("The model has no constraints. Call Constraints(...) first.");
    }

    internal ModelSnapshot<TEntity, TValue> Snapshot()
    {
        var constraints = BuildConstraints();
        var seen = new HashSet<TEntity>(ReferenceEqualityComparer.Instance);
        foreach (var entity in _entities)
        {
            if (entity is null)
            {
                throw new ArgumentException("The entity list contains null.");
            }

            if (!seen.Add(entity))
            {
                throw new ArgumentException($"The entity '{entity}' appears more than once in the entity list.");
            }
        }

        var pinned = new bool[_entities.Length];
        var pinnedValueIndex = new int[_entities.Length];
        var comparer = EqualityComparer<TValue>.Default;
        bool anyUnpinned = false;
        for (int i = 0; i < _entities.Length; i++)
        {
            var entity = _entities[i];
            pinned[i] = _pins.Any(p => p(entity));
            pinnedValueIndex[i] = -1;
            if (!pinned[i])
            {
                anyUnpinned = true;
                continue;
            }

            var current = _variable.Get(entity);
            int index = current is null ? -1 : Array.FindIndex(_values, v => comparer.Equals(v, current));
            if (index < 0)
            {
                throw new ArgumentException(
                    $"The pinned entity '{entity}' holds a value that is not in the value list.");
            }

            pinnedValueIndex[i] = index;
        }

        if (anyUnpinned && _values.Length == 0)
        {
            throw new ArgumentException("The value list is empty but there are entities to plan.");
        }

        RowLayout? rows = _rowBuilder?.Invoke(_entities);
        return new ModelSnapshot<TEntity, TValue>(_entities, _values, _variable, pinned, pinnedValueIndex, rows, constraints)
        {
            AllowedValues = AllowedValues(pinned),
        };
    }

    /// <summary>Per entity the allowed value indexes in ascending order; null when nothing is excluded.</summary>
    private int[][]? AllowedValues(bool[] pinned)
    {
        if (_allowed.Count == 0)
        {
            return null;
        }

        bool anyExcluded = false;
        var all = Enumerable.Range(0, _values.Length).ToArray();
        var result = new int[_entities.Length][];
        for (int i = 0; i < result.Length; i++)
        {
            var entity = _entities[i];
            result[i] = pinned[i] ? all : Array.FindAll(all, v => _allowed.TrueForAll(a => a(entity, _values[v])));
            if (result[i].Length == 0)
            {
                throw new ArgumentException($"Allow excludes every value for the entity '{entity}'.");
            }

            if (result[i].Length == all.Length)
            {
                result[i] = all;                // one shared array for all entities without a restriction
            }
            else
            {
                anyExcluded = true;
            }
        }

        return anyExcluded ? result : null;
    }

    private static RowLayout BuildRows<TRow, TOrder>(TEntity[] entities, Func<TEntity, TRow> row, Func<TEntity, TOrder> order)
        where TRow : notnull
        where TOrder : IComparable<TOrder>
    {
        var rowIndex = new Dictionary<TRow, int>();
        var rows = new List<List<(TOrder Order, int Entity)>>();
        for (int i = 0; i < entities.Length; i++)
        {
            var key = row(entities[i]);
            if (!rowIndex.TryGetValue(key, out int r))
            {
                r = rows.Count;
                rowIndex.Add(key, r);
                rows.Add([]);
            }

            rows[r].Add((order(entities[i]), i));
        }

        var result = new int[rows.Count][];
        for (int r = 0; r < rows.Count; r++)
        {
            var cells = rows[r];
            cells.Sort((a, b) => a.Order.CompareTo(b.Order));
            for (int k = 1; k < cells.Count; k++)
            {
                if (cells[k].Order.CompareTo(cells[k - 1].Order) == 0)
                {
                    throw new ArgumentException(
                        $"Sequence: two entities in the same row share the order value '{cells[k].Order}'.");
                }
            }

            result[r] = cells.Select(c => c.Entity).ToArray();
        }

        // Rank of each distinct order value across all rows, so that the same range can be addressed in two rows.
        var distinct = rows.SelectMany(cells => cells.Select(c => c.Order)).ToList();
        distinct.Sort((a, b) => a.CompareTo(b));
        var ranks = new List<TOrder>();
        foreach (var value in distinct)
        {
            if (ranks.Count == 0 || ranks[^1].CompareTo(value) != 0)
            {
                ranks.Add(value);
            }
        }

        var comparer = Comparer<TOrder>.Create((a, b) => a.CompareTo(b));
        var cellAtRank = new int[rows.Count][];
        for (int r = 0; r < rows.Count; r++)
        {
            cellAtRank[r] = new int[ranks.Count];
            Array.Fill(cellAtRank[r], -1);
            foreach (var (cellOrder, entity) in rows[r])
            {
                cellAtRank[r][ranks.BinarySearch(cellOrder, comparer)] = entity;
            }
        }

        return new RowLayout(result, cellAtRank);
    }
}

/// <summary>A validated, frozen view of a model used by one solve.</summary>
internal sealed class ModelSnapshot<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    public ModelSnapshot(
        IReadOnlyList<TEntity> entities,
        IReadOnlyList<TValue> values,
        VariableAccessor<TEntity, TValue> variable,
        bool[] pinned,
        int[] pinnedValueIndex,
        RowLayout? layout,
        IReadOnlyList<ConstraintDefinition<TEntity>> constraints)
    {
        Constraints = constraints;
        Entities = entities;
        Values = values;
        Variable = variable;
        Pinned = pinned;
        PinnedValueIndex = pinnedValueIndex;
        Rows = layout?.Rows;
        CellAtRank = layout?.CellAtRank;
        if (layout?.Rows is { } rows)
        {
            RowOf = new int[entities.Count];
            PositionInRow = new int[entities.Count];
            for (int r = 0; r < rows.Length; r++)
            {
                for (int k = 0; k < rows[r].Length; k++)
                {
                    RowOf[rows[r][k]] = r;
                    PositionInRow[rows[r][k]] = k;
                }
            }
        }
    }

    public IReadOnlyList<TEntity> Entities { get; private set; }

    public IReadOnlyList<TValue> Values { get; }

    public VariableAccessor<TEntity, TValue> Variable { get; }

    /// <summary>Computed once when the snapshot is taken.</summary>
    public bool[] Pinned { get; }

    /// <summary>Value index of a pinned entity, otherwise -1.</summary>
    public int[] PinnedValueIndex { get; }

    /// <summary>Per entity the allowed value indexes in ascending order; null when every entity may take every value.</summary>
    public int[][]? AllowedValues { get; init; }

    /// <summary>Per row, entity indexes ordered by the sequence order; null without Sequence.</summary>
    public int[][]? Rows { get; }

    /// <summary>Per row and per rank of the order value: the entity index, or -1 when the row has no such cell.</summary>
    public int[][]? CellAtRank { get; }

    public int[]? RowOf { get; }

    public int[]? PositionInRow { get; }

    /// <summary>The same model about other entity objects, in the same order.</summary>
    public ModelSnapshot<TEntity, TValue> WithEntities(IReadOnlyList<TEntity> entities)
    {
        var copy = (ModelSnapshot<TEntity, TValue>)MemberwiseClone();
        copy.Entities = entities;
        return copy;
    }

    public bool IsAllowed(int entity, int valueIndex) =>
        AllowedValues is null || Array.BinarySearch(AllowedValues[entity], valueIndex) >= 0;

    public IReadOnlyList<ConstraintDefinition<TEntity>> Constraints { get; }
}

internal sealed record RowLayout(int[][] Rows, int[][] CellAtRank);
