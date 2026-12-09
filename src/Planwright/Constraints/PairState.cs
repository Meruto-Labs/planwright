namespace Planwright;

internal sealed class PairState<TEntity, TKey>(PairDefinition<TEntity, TKey> definition, IReadOnlyList<TEntity> entities)
    : ConstraintState<TEntity>
    where TEntity : class
    where TKey : notnull
{
    private readonly Dictionary<TKey, List<int>> _buckets = [];
    private readonly TKey[] _keyOf = new TKey[entities.Count];    // key at insertion time
    private readonly int[] _slot = new int[entities.Count];       // position inside the bucket

    public override void Retract(int entity)
    {
        var bucket = _buckets[_keyOf[entity]];
        int slot = _slot[entity];
        int last = bucket[^1];
        bucket[slot] = last;
        _slot[last] = slot;
        bucket.RemoveAt(bucket.Count - 1);
        if (bucket.Count == 0)
        {
            _buckets.Remove(_keyOf[entity]);
        }

        // The entity still holds its old value, so pair contributions are recomputed exactly as they were added.
        var score = Score;
        foreach (int other in bucket)
        {
            score -= Contribution(entity, other);
        }

        Score = score;
        _keyOf[entity] = default!;
    }

    public override void Insert(int entity)
    {
        var key = definition.KeyOf(entities[entity]);
        if (!_buckets.TryGetValue(key, out var bucket))
        {
            bucket = [];
            _buckets.Add(key, bucket);
        }

        var score = Score;
        foreach (int other in bucket)
        {
            score += Contribution(entity, other);
        }

        Score = score;
        _keyOf[entity] = key;
        _slot[entity] = bucket.Count;
        bucket.Add(entity);
    }

    public override void Reset()
    {
        _buckets.Clear();
        Array.Clear(_keyOf);
        Score = HardSoftScore.Zero;
    }

    public override void CollectMatches(List<ConstraintMatch> sink)
    {
        foreach (var bucket in _buckets.Values)
        {
            var sorted = bucket.ToArray();
            Array.Sort(sorted);
            for (int i = 0; i < sorted.Length; i++)
            {
                for (int j = i + 1; j < sorted.Length; j++)
                {
                    var score = definition.Contribution(entities[sorted[i]], entities[sorted[j]]);
                    if (score != HardSoftScore.Zero)
                    {
                        sink.Add(new ConstraintMatch(definition.Name, score, [entities[sorted[i]], entities[sorted[j]]], null));
                    }
                }
            }
        }
    }

    private HardSoftScore Contribution(int a, int b) =>
        a < b ? definition.Contribution(entities[a], entities[b]) : definition.Contribution(entities[b], entities[a]);
}
