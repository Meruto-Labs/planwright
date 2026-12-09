namespace Planwright;

/// <summary>
/// Evaluates constraints from nothing, with no cached state. Deliberately simple and slow:
/// it is the reference the incremental engine is checked against.
/// </summary>
internal static class ScratchEvaluator
{
    public static IReadOnlyList<ConstraintMatch> Matches<TEntity>(
        IReadOnlyList<ConstraintDefinition<TEntity>> constraints, IReadOnlyList<TEntity> entities, bool[] assigned)
        where TEntity : class
    {
        var sink = new List<ConstraintMatch>();
        foreach (var constraint in constraints)
        {
            try
            {
                constraint.EvaluateFromScratch(entities, assigned, sink);
            }
            catch (Exception exception)
            {
                throw constraint.Wrap(exception);
            }
        }

        return sink;
    }

    public static IReadOnlyDictionary<string, HardSoftScore> PerConstraint<TEntity>(
        IReadOnlyList<ConstraintDefinition<TEntity>> constraints, IReadOnlyList<TEntity> entities, bool[] assigned)
        where TEntity : class
    {
        var result = new Dictionary<string, HardSoftScore>();
        foreach (var constraint in constraints)
        {
            var sink = new List<ConstraintMatch>();
            try
            {
                constraint.EvaluateFromScratch(entities, assigned, sink);
                var sum = HardSoftScore.Zero;
                foreach (var match in sink)
                {
                    sum += match.Score;
                }

                result.Add(constraint.Name, sum);
            }
            catch (Exception exception)
            {
                throw constraint.Wrap(exception);
            }
        }

        return result;
    }

    public static HardSoftScore Total<TEntity>(
        IReadOnlyList<ConstraintDefinition<TEntity>> constraints, IReadOnlyList<TEntity> entities, bool[] assigned)
        where TEntity : class
    {
        var total = HardSoftScore.Zero;
        foreach (var score in PerConstraint(constraints, entities, assigned).Values)
        {
            total += score;
        }

        return total;
    }
}
