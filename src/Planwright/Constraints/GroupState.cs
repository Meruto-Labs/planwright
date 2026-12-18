namespace Planwright;

internal sealed class GroupState<TEntity, TKey> : ConstraintState<TEntity>
    where TEntity : class
    where TKey : notnull
{
    private readonly GroupDefinition<TEntity, TKey> _definition;
    private readonly IReadOnlyList<TEntity> _entities;
    private readonly Dictionary<TKey, Entry> _groups = [];
    private readonly Entry?[] _entryOf;                 // group the entity was inserted into
    private readonly int[]? _positionOf;                // ordered groups only: the entity's position in its group
    private readonly List<Entry> _dirty = [];
    private readonly List<(Entry Entry, HardSoftScore Before)> _trialLog = [];
    private bool _trial;
    private readonly List<Entry> _emptied = [];           // candidates to forget once no trial refers to them
    private readonly EqualityComparer<TKey> _keyComparer = EqualityComparer<TKey>.Default;
    private readonly bool _ordered;
    private int _pendingEntity = -1;                    // retracted, removal from its group not done yet
    private readonly Comparer<int> _memberComparer;

    public GroupState(GroupDefinition<TEntity, TKey> definition, IReadOnlyList<TEntity> entities)
    {
        _definition = definition;
        _entities = entities;
        _entryOf = new Entry?[entities.Count];
        var order = definition.Order;
        _ordered = order is not null;
        _positionOf = _ordered ? new int[entities.Count] : null;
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
        // The removal is deferred: most changes put the entity straight back into the same group (a key that
        // does not depend on the planning variable), and then the member lists need not be touched at all.
        CompletePendingRemoval();
        _pendingEntity = entity;
        MarkDirty(_entryOf[entity]!);
    }

    public override void Insert(int entity)
    {
        var key = _definition.KeyOf(_entities[entity]);
        if (_pendingEntity == entity)
        {
            var previous = _entryOf[entity]!;
            if (_keyComparer.Equals(previous.Key, key) && StillInOrder(previous, entity))
            {
                _pendingEntity = -1;
                return;                         // same group, same position: only the recompute in Flush is needed
            }
        }

        CompletePendingRemoval();
        if (!_groups.TryGetValue(key, out var entry))
        {
            entry = new Entry(key, included: false);
            _groups.Add(key, entry);
        }

        int position = Search(entry, entity);
        if (position < 0)
        {
            position = ~position;
        }

        entry.Indexes.Insert(position, entity);
        entry.Members.Insert(position, _entities[entity]);
        RenumberFrom(entry, position);
        _entryOf[entity] = entry;
        MarkDirty(entry);
    }

    public override void Flush()
    {
        // A change touches at most two groups; a fixed key touches one and is recomputed once.
        try
        {
            CompletePendingRemoval();
            foreach (var entry in _dirty)
            {
                if (_trial && !entry.Logged)
                {
                    entry.Logged = true;
                    _trialLog.Add((entry, entry.Contribution));
                }

                var score = Score - entry.Contribution;
                if (entry.Indexes.Count == 0 && !entry.Included)
                {
                    // An empty group that is not an included key does not exist. Its entry is forgotten later,
                    // when no trial can still put the member back.
                    entry.Contribution = HardSoftScore.Zero;
                    _emptied.Add(entry);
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

        if (!_trial)
        {
            ForgetEmptied();
        }
    }

    public override int GroupEntryCount => _groups.Count;

    public override void BeginTrial()
    {
        ClearTrialLog();
        ForgetEmptied();
        _trial = true;
    }

    public override void EndTrial()
    {
        ClearTrialLog();
        ForgetEmptied();
        _trial = false;
    }

    public override void Rollback()
    {
        // The members and their values are what they were at BeginTrial, so the old contributions are valid again.
        // A dirty group that was never flushed in the trial (not logged) is computed the normal way.
        _trial = false;
        CompletePendingRemoval();
        foreach (var (entry, before) in _trialLog)
        {
            Score = Score - entry.Contribution + before;
            entry.Contribution = before;
            if (entry.Indexes.Count == 0 && !entry.Included)
            {
                _emptied.Add(entry);            // a group the undone move had created
            }

            if (entry.Dirty)
            {
                entry.Dirty = false;
                _dirty.Remove(entry);
            }
        }

        ClearTrialLog();
        Flush();
    }

    private void ForgetEmptied()
    {
        foreach (var entry in _emptied)
        {
            if (entry.Indexes.Count == 0 && !entry.Dirty && !entry.Logged
                && _groups.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry))
            {
                _groups.Remove(entry.Key);
            }
        }

        _emptied.Clear();
    }

    private void ClearTrialLog()
    {
        foreach (var (entry, _) in _trialLog)
        {
            entry.Logged = false;
        }

        _trialLog.Clear();
    }

    public override void Reset()
    {
        ClearTrialLog();
        _trial = false;
        _groups.Clear();
        _emptied.Clear();
        _dirty.Clear();
        _pendingEntity = -1;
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

    private void CompletePendingRemoval()
    {
        if (_pendingEntity < 0)
        {
            return;
        }

        int entity = _pendingEntity;
        _pendingEntity = -1;
        var entry = _entryOf[entity]!;

        // In an ordered group the entity's new value may have changed where it sorts, so its position is remembered.
        int position = _positionOf is null ? entry.Indexes.BinarySearch(entity) : _positionOf[entity];
        entry.Indexes.RemoveAt(position);
        entry.Members.RemoveAt(position);
        RenumberFrom(entry, position);
        _entryOf[entity] = null;
    }

    private void RenumberFrom(Entry entry, int position)
    {
        if (_positionOf is null)
        {
            return;
        }

        var indexes = entry.Indexes;
        for (int i = position; i < indexes.Count; i++)
        {
            _positionOf[indexes[i]] = i;
        }
    }

    private int Search(Entry entry, int entity) =>
        _ordered ? entry.Indexes.BinarySearch(entity, _memberComparer) : entry.Indexes.BinarySearch(entity);

    /// <summary>True when the entity, with its new value, still sorts between its neighbours.</summary>
    private bool StillInOrder(Entry entry, int entity)
    {
        if (_positionOf is null)
        {
            return true;                        // entity-index order never changes
        }

        var indexes = entry.Indexes;
        int position = _positionOf[entity];
        return (position == 0 || _memberComparer.Compare(indexes[position - 1], entity) < 0)
               && (position == indexes.Count - 1 || _memberComparer.Compare(entity, indexes[position + 1]) < 0);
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

        public bool Logged { get; set; }
    }
}
