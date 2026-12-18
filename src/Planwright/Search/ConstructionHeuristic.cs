namespace Planwright;

/// <summary>
/// Builds a first complete assignment: entities in list order, each takes the value that gives the best
/// score so far; ties keep the earlier value. Uses no randomness.
/// </summary>
internal static class ConstructionHeuristic
{
    public static bool Run<TEntity, TValue>(
        ScoreDirector<TEntity, TValue> director, bool[] pinned, CancellationToken cancellationToken)
        where TEntity : class
        where TValue : notnull =>
        Run(director, pinned, () => cancellationToken.IsCancellationRequested);

    /// <summary>
    /// Returns false when <paramref name="stop"/> asked it to stop (cancellation or the time limit). The assignment
    /// is complete either way: after a stop the remaining entities take the first value without evaluation.
    /// </summary>
    public static bool Run<TEntity, TValue>(
        ScoreDirector<TEntity, TValue> director, bool[] pinned, Func<bool> stop)
        where TEntity : class
        where TValue : notnull
    {
        bool stopped = false;
        for (int entity = 0; entity < director.EntityCount; entity++)
        {
            if (pinned[entity] || director.IsAssigned(entity))
            {
                continue;
            }

            stopped = stopped || stop();
            int best = 0;
            if (!stopped)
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

        return !stopped;
    }
}
