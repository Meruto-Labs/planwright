namespace Planwright;

internal sealed class GroupState<TEntity, TKey> : ConstraintState<TEntity>
    where TEntity : class
    where TKey : notnull
{
    private readonly GroupDefinition<TEntity, TKey> _definition;
    private readonly IReadOnlyList<TEntity> _entities;
    private readonly Dictionary<TKey, Entry> _groups = [];
    private readonly Entry?[] _entryOf;                 // group the entity was inserted into
    private readonly List<Entry> _dirty = [];
    private readonly Comparer<int> _memberComparer;

    public GroupState(GroupDefinition<TEntity, TKey> definition, IReadOnlyList<TEntity> entities)
    {
        _definition = definition;
        _entities = entities;
        _entryOf = new Entry?[entities.Count];
        var order = definition.Order;
        Comparison<int> memberOrder = order is null
            ? (a, b) => a.CompareTo(b)
            : (a, b) =>
            {
                int c = order(entities[a], entities[b]);
                return c != 0 ? c : a.CompareTo(b);
            };
        _memberComparer = Comparer<int>.Create(memberOrder);
        AddIncludedGroups();
    }

    public override void Retract(int entity)
    {
        var entry = _entryOf[entity]!;
        int position = Find(entry, entity);
        entry.Indexes.RemoveAt(position);
        entry.Members.RemoveAt(position);
        _entryOf[entity] = null;
        MarkDirty(entry);
    }

    public override void Insert(int entity)
    {
        var key = _definition.KeyOf(_entities[entity]);
        if (!_groups.TryGetValue(key, out var entry))
        {
            entry = new Entry(key, included: false);
            _groups.Add(key, entry);
        }

        int position = entry.Indexes.BinarySearch(entity, _memberComparer);
        if (position < 0)
        {
            position = ~position;
        }

        entry.Indexes.Insert(position, entity);
        entry.Members.Insert(position, _entities[entity]);
        _entryOf[entity] = entry;
        MarkDirty(entry);
    }

    public override void Flush()
    {
        // A change touches at most two groups; a fixed key touches one and is recomputed once.
        try
        {
            foreach (var entry in _dirty)
            {
                var score = Score - entry.Contribution;
                if (entry.Indexes.Count == 0 && !entry.Included)
                {
                    entry.Contribution = HardSoftScore.Zero;
                    _groups.Remove(entry.Key);
                }
                else
                {
                    entry.Contribution = _definition.Contribution(entry.Group);
                    score += entry.Contribution;
                }

                Score = score;
            }
        }
        finally
        {
            foreach (var entry in _dirty)
            {
                entry.Dirty = false;
            }

            _dirty.Clear();
        }
    }

    public override void Reset()
    {
        _groups.Clear();
        _dirty.Clear();
        Array.Clear(_entryOf);
        Score = HardSoftScore.Zero;
        AddIncludedGroups();
    }

    public override void CollectMatches(List<ConstraintMatch> sink)
    {
        foreach (var entry in _groups.Values)
        {
            if (entry.Contribution != HardSoftScore.Zero)
            {
                sink.Add(new ConstraintMatch(_definition.Name, entry.Contribution, entry.Members.ToArray(), entry.Key));
            }
        }
    }

    private void AddIncludedGroups()
    {
        foreach (var key in _definition.IncludedKeys)
        {
            var entry = new Entry(key, included: true);
            _groups.Add(key, entry);
            MarkDirty(entry);
        }
    }

    private int Find(Entry entry, int entity)
    {
        int position = entry.Indexes.BinarySearch(entity, _memberComparer);
        // The order may have been disturbed if orderBy reads the planning variable; fall back to a scan.
        return position >= 0 && entry.Indexes[position] == entity ? position : entry.Indexes.IndexOf(entity);
    }

    private void MarkDirty(Entry entry)
    {
        if (!entry.Dirty)
        {
            entry.Dirty = true;
            _dirty.Add(entry);
        }
    }

    private sealed class Entry
    {
        public Entry(TKey key, bool included)
        {
            Key = key;
            Included = included;
            Group = new Group<TEntity, TKey>(key, Members);
        }

        public TKey Key { get; }

        public bool Included { get; }

        public List<int> Indexes { get; } = [];

        public List<TEntity> Members { get; } = [];

        public Group<TEntity, TKey> Group { get; }

        public HardSoftScore Contribution { get; set; }

        public bool Dirty { get; set; }
    }
}
