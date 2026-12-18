namespace Planwright;

/// <summary>Incremental state of one constraint. Entities are identified by their index.</summary>
internal abstract class ConstraintState<TEntity>
    where TEntity : class
{
    /// <summary>Sum of all contributions of this constraint for the inserted entities.</summary>
    public HardSoftScore Score { get; protected set; }

    /// <summary>Removes the entity's contributions. Called while the entity still holds its old value.</summary>
    public abstract void Retract(int entity);

    /// <summary>Adds the entity's contributions. Called after the entity received its value.</summary>
    public abstract void Insert(int entity);

    /// <summary>Finishes work deferred by Retract and Insert. Score is valid only after Flush.</summary>
    public virtual void Flush()
    {
    }

    /// <summary>Starts remembering what the next flushes replace, so that <see cref="Rollback"/> can restore it.</summary>
    public virtual void BeginTrial()
    {
    }

    /// <summary>Forgets the trial; the changes stay.</summary>
    public virtual void EndTrial()
    {
    }

    /// <summary>
    /// Flush for the case that every change since <see cref="BeginTrial"/> was reverted: the state may put back
    /// what it remembered instead of computing it again.
    /// </summary>
    public virtual void Rollback() => Flush();

    /// <summary>Number of group entries this state holds; zero for states without groups.</summary>
    public virtual int GroupEntryCount => 0;

    public abstract void Reset();

    public abstract void CollectMatches(List<ConstraintMatch> sink);
}

internal sealed class EachState<TEntity>(EachDefinition<TEntity> definition, IReadOnlyList<TEntity> entities)
    : ConstraintState<TEntity>
    where TEntity : class
{
    private readonly HardSoftScore[] _contribution = new HardSoftScore[entities.Count];

    public override void Retract(int entity)
    {
        Score -= _contribution[entity];
        _contribution[entity] = HardSoftScore.Zero;
    }

    public override void Insert(int entity)
    {
        var contribution = definition.Contribution(entities[entity]);
        Score += contribution;
        _contribution[entity] = contribution;
    }

    public override void Reset()
    {
        Array.Clear(_contribution);
        Score = HardSoftScore.Zero;
    }

    public override void CollectMatches(List<ConstraintMatch> sink)
    {
        for (int i = 0; i < _contribution.Length; i++)
        {
            if (_contribution[i] != HardSoftScore.Zero)
            {
                sink.Add(new ConstraintMatch(definition.Name, _contribution[i], [entities[i]], null));
            }
        }
    }
}
