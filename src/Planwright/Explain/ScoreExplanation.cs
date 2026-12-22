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
    private const int MaxBrokenLines = 20;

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

    /// <summary>The explained score: the sum of all matches.</summary>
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

    /// <summary>
    /// A readable breakdown for the console or a log: the score, one line per constraint, and the places where a hard
    /// rule is broken (at most 20). The format may change; read the properties instead of parsing it.
    /// </summary>
    public override string ToString()
    {
        int nameWidth = Constraints.Select(c => c.Name.Length).DefaultIfEmpty().Max();
        int scoreWidth = Constraints.Select(c => c.Score.ToString().Length).DefaultIfEmpty().Max();
        var lines = new List<string> { Score.ToString() };
        lines.AddRange(Constraints.Select(c =>
            $"  {c.Name.PadRight(nameWidth)}  {c.Score.ToString().PadRight(scoreWidth)}  {c.MatchCount} match(es)"));

        var broken = Matches.Where(m => m.Score.Hard < 0).ToList();
        lines.AddRange(broken.Take(MaxBrokenLines).Select(m => $"BROKEN: {m.ConstraintName}: {string.Join(", ", m.Entities)}"));
        if (broken.Count > MaxBrokenLines)
        {
            lines.Add($"... and {broken.Count - MaxBrokenLines} more broken");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
