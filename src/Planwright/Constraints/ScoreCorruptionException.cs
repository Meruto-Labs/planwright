namespace Planwright;

/// <summary>
/// Thrown in full-assert mode when the incrementally maintained score of a constraint differs from the score
/// computed from scratch. The usual cause is a constraint function that is not pure.
/// </summary>
public sealed class ScoreCorruptionException : Exception
{
    internal ScoreCorruptionException(string constraintName, HardSoftScore incremental, HardSoftScore fromScratch)
        : base($"Score corruption in constraint '{constraintName}': incremental score is {incremental} " +
               $"but the score computed from scratch is {fromScratch}. Constraint functions must be pure: " +
               "they may read only the entities they are given and data that does not change while solving.")
    {
        ConstraintName = constraintName;
    }

    /// <summary>The constraint whose incremental score was wrong.</summary>
    public string ConstraintName { get; }
}
