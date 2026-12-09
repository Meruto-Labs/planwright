namespace Planwright;

/// <summary>One place where a constraint contributed a non-zero score.</summary>
/// <param name="ConstraintName">The name given to the constraint.</param>
/// <param name="Score">The signed contribution: negative for a penalty, positive for a reward.</param>
/// <param name="Entities">The entity, the pair, or the members of the group.</param>
/// <param name="GroupKey">The group key for group constraints, otherwise null.</param>
public sealed record ConstraintMatch(
    string ConstraintName,
    HardSoftScore Score,
    IReadOnlyList<object> Entities,
    object? GroupKey);

/// <summary>Total contribution of one constraint.</summary>
public sealed record ConstraintSummary(string Name, HardSoftScore Score, int MatchCount);

/// <summary>Explains a score: which constraint contributed what, and where.</summary>
public sealed class ScoreExplanation
{
    private Dictionary<object, HardSoftScore>? _perEntity;

    internal ScoreExplanation(HardSoftScore score, IReadOnlyList<string> constraintNames, IReadOnlyList<ConstraintMatch> matches)
    {
        Score = score;
        Matches = matches;
        var totals = constraintNames.ToDictionary(n => n, _ => (Score: HardSoftScore.Zero, Count: 0), StringComparer.Ordinal);
        foreach (var match in matches)
        {
            var (sum, count) = totals[match.ConstraintName];
            totals[match.ConstraintName] = (sum + match.Score, count + 1);
        }

        Constraints = constraintNames.Select(n => new ConstraintSummary(n, totals[n].Score, totals[n].Count)).ToArray();
    }

    public HardSoftScore Score { get; }

    /// <summary>One entry per constraint in definition order, including constraints that contributed nothing.</summary>
    public IReadOnlyList<ConstraintSummary> Constraints { get; }

    /// <summary>Every non-zero contribution.</summary>
    public IReadOnlyList<ConstraintMatch> Matches { get; }

    /// <summary>
    /// Sum of the matches the entity takes part in. A pair or group match counts in full for each of its entities,
    /// so these sums do not add up to <see cref="Score"/>. Returns zero for an object that is in no match.
    /// </summary>
    public HardSoftScore ScoreOf(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (_perEntity is null)
        {
            var perEntity = new Dictionary<object, HardSoftScore>(ReferenceEqualityComparer.Instance);
            foreach (var match in Matches)
            {
                foreach (var member in match.Entities)
                {
                    perEntity[member] = perEntity.GetValueOrDefault(member) + match.Score;
                }
            }

            _perEntity = perEntity;
        }

        return _perEntity.GetValueOrDefault(entity);
    }
}
