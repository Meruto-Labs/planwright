namespace Planwright;

/// <summary>
/// Holds the working assignment and keeps the score up to date incrementally.
/// Protocol for a change: retract the entity from every constraint, write the new value, insert it again.
/// </summary>
internal sealed class ScoreDirector<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly ModelSnapshot<TEntity, TValue> _model;
    private readonly IReadOnlyList<TEntity> _entities;
    private readonly ConstraintDefinition<TEntity>[] _definitions;
    private readonly ConstraintState<TEntity>[] _states;
    private readonly int[] _valueIndex;
    private readonly bool[] _assigned;
    private bool _trial;

    public ScoreDirector(ModelSnapshot<TEntity, TValue> model)
    {
        _model = model;
        _entities = model.Entities;
        _definitions = model.Constraints.ToArray();
        _states = _definitions.Select(d => d.CreateState(_entities)).ToArray();
        _valueIndex = new int[_entities.Count];
        _assigned = new bool[_entities.Count];
        Array.Fill(_valueIndex, -1);
        for (int i = 0; i < _entities.Count; i++)
        {
            if (model.Pinned[i])
            {
                _valueIndex[i] = model.PinnedValueIndex[i];
                _assigned[i] = true;
                InsertAll(i);
            }
        }

        FlushAll();
    }

    public int EntityCount => _entities.Count;

    public int ValueCount => _model.Values.Count;

    public HardSoftScore Score { get; private set; }

    public int GroupEntryCount => _states.Sum(s => s.GroupEntryCount);

    public bool IsAssigned(int entity) => _assigned[entity];

    /// <summary>The value index of the entity, or -1 when it is not assigned.</summary>
    public int ValueIndexOf(int entity) => _valueIndex[entity];

    public void Assign(int entity, int valueIndex)
    {
        if (_assigned[entity])
        {
            throw new InvalidOperationException("The entity is already assigned.");
        }

        EndTrial();

        _model.Variable.Set(_entities[entity], _model.Values[valueIndex]);
        _valueIndex[entity] = valueIndex;
        _assigned[entity] = true;
        InsertAll(entity);
        FlushAll();
    }

    public void Change(int entity, int valueIndex)
    {
        if (!_assigned[entity])
        {
            throw new InvalidOperationException("The entity is not assigned.");
        }

        EndTrial();
        ChangeDeferred(entity, valueIndex);
        FlushAll();
    }

    /// <summary>Marks the start of a move that <see cref="Rollback"/> may take back.</summary>
    public void BeginTrial()
    {
        foreach (var state in _states)
        {
            state.BeginTrial();
        }

        _trial = true;
    }

    /// <summary>Changes a value without bringing the score up to date; call <see cref="Flush"/> after the last change.</summary>
    public void ChangeDeferred(int entity, int valueIndex)
    {
        if (!_assigned[entity])
        {
            throw new InvalidOperationException("The entity is not assigned.");
        }

        RetractAll(entity);
        _model.Variable.Set(_entities[entity], _model.Values[valueIndex]);
        _valueIndex[entity] = valueIndex;
        InsertAll(entity);
    }

    public void Flush() => FlushAll();

    /// <summary>
    /// Brings the score up to date after every change since <see cref="BeginTrial"/> was reverted with
    /// <see cref="ChangeDeferred"/>. Constraints may restore what they had instead of computing it again.
    /// </summary>
    public void Rollback()
    {
        if (!_trial)
        {
            FlushAll();
            return;
        }

        _trial = false;
        var total = HardSoftScore.Zero;
        for (int c = 0; c < _states.Length; c++)
        {
            try
            {
                _states[c].Rollback();
            }
            catch (Exception exception)
            {
                throw _definitions[c].Wrap(exception);
            }

            total += _states[c].Score;
        }

        Score = total;
    }

    public void Unassign(int entity)
    {
        if (!_assigned[entity])
        {
            throw new InvalidOperationException("The entity is not assigned.");
        }

        EndTrial();
        RetractAll(entity);
        _valueIndex[entity] = -1;
        _assigned[entity] = false;
        FlushAll();
    }

    /// <summary>Discards all state and loads a whole assignment; -1 leaves an entity unassigned.</summary>
    public void LoadAssignment(ReadOnlySpan<int> valueIndexes)
    {
        if (valueIndexes.Length != _entities.Count)
        {
            throw new ArgumentException("One value index per entity is required.", nameof(valueIndexes));
        }

        _trial = false;
        foreach (var state in _states)
        {
            state.Reset();
        }

        for (int i = 0; i < _entities.Count; i++)
        {
            _valueIndex[i] = valueIndexes[i];
            _assigned[i] = valueIndexes[i] >= 0;
            if (_assigned[i] && !_model.Pinned[i])
            {
                // Pinned entities keep the exact object they hold.
                _model.Variable.Set(_entities[i], _model.Values[valueIndexes[i]]);
            }
        }

        for (int i = 0; i < _entities.Count; i++)
        {
            if (_assigned[i])
            {
                InsertAll(i);
            }
        }

        FlushAll();
    }

    /// <summary>Compares every constraint's incremental score with the score computed from scratch.</summary>
    public void AssertConsistent()
    {
        var fromScratch = ScratchEvaluator.PerConstraint(_model.Constraints, _entities, _assigned);
        for (int c = 0; c < _states.Length; c++)
        {
            var expected = fromScratch[_definitions[c].Name];
            if (_states[c].Score != expected)
            {
                throw new ScoreCorruptionException(_definitions[c].Name, _states[c].Score, expected);
            }
        }
    }

    public IReadOnlyList<ConstraintMatch> Matches()
    {
        var sink = new List<ConstraintMatch>();
        for (int c = 0; c < _states.Length; c++)
        {
            try
            {
                _states[c].CollectMatches(sink);
            }
            catch (Exception exception)
            {
                throw _definitions[c].Wrap(exception);
            }
        }

        return sink;
    }

    private void EndTrial()
    {
        if (_trial)
        {
            _trial = false;
            foreach (var state in _states)
            {
                state.EndTrial();
            }
        }
    }

    private void RetractAll(int entity)
    {
        for (int c = 0; c < _states.Length; c++)
        {
            try
            {
                _states[c].Retract(entity);
            }
            catch (Exception exception)
            {
                throw _definitions[c].Wrap(exception);
            }
        }
    }

    private void InsertAll(int entity)
    {
        for (int c = 0; c < _states.Length; c++)
        {
            try
            {
                _states[c].Insert(entity);
            }
            catch (Exception exception)
            {
                throw _definitions[c].Wrap(exception);
            }
        }
    }

    private void FlushAll()
    {
        var total = HardSoftScore.Zero;
        for (int c = 0; c < _states.Length; c++)
        {
            try
            {
                _states[c].Flush();
            }
            catch (Exception exception)
            {
                throw _definitions[c].Wrap(exception);
            }

            total += _states[c].Score;
        }

        Score = total;
    }
}
