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
