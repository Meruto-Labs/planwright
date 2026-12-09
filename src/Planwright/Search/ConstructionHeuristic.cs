namespace Planwright;

/// <summary>
/// Builds a first complete assignment: entities in list order, each takes the value that gives the best
/// score so far; ties keep the earlier value. Uses no randomness.
/// </summary>
internal static class ConstructionHeuristic
{
    /// <summary>
    /// Returns false when cancelled. The assignment is complete either way: after cancellation the
    /// remaining entities take the first value without evaluation.
    /// </summary>
    public static bool Run<TEntity, TValue>(
        ScoreDirector<TEntity, TValue> director, bool[] pinned, CancellationToken cancellationToken)
        where TEntity : class
        where TValue : notnull
    {
        bool cancelled = false;
        for (int entity = 0; entity < director.EntityCount; entity++)
        {
            if (pinned[entity] || director.IsAssigned(entity))
            {
                continue;
            }

            cancelled = cancelled || cancellationToken.IsCancellationRequested;
            int best = 0;
            if (!cancelled)
            {
                HardSoftScore bestScore = default;
                for (int value = 0; value < director.ValueCount; value++)
                {
                    director.Assign(entity, value);
                    if (value == 0 || director.Score > bestScore)
                    {
                        bestScore = director.Score;
                        best = value;
                    }

                    director.Unassign(entity);
                }
            }

            director.Assign(entity, best);
        }

        return !cancelled;
    }
}
