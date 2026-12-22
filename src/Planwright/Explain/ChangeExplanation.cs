namespace Planwright;

/// <summary>How one constraint reacts to a change; see <see cref="ChangeExplanation"/>.</summary>
/// <param name="Name">The name given to the constraint.</param>
/// <param name="Before">Its total before the change.</param>
/// <param name="After">Its total after the change.</param>
public sealed record ConstraintChange(string Name, HardSoftScore Before, HardSoftScore After)
{
    /// <summary>What the change adds to the score; negative when the constraint gets worse.</summary>
    public HardSoftScore Difference => After - Before;
}

/// <summary>What giving one entity another value would do to the score. Created by <c>PlanningModel.WhatIf</c>.</summary>
public sealed class ChangeExplanation
{
    private const int MaxBrokenLines = 20;

    internal ChangeExplanation(
        object entity,
        object? from,
        object to,
        bool isAllowed,
        bool isPinned,
        IReadOnlyList<ConstraintChange> constraints,
        HardSoftScore before,
        HardSoftScore after,
        IReadOnlyList<ConstraintMatch> newMatches,
        IReadOnlyList<ConstraintMatch> goneMatches)
    {
        Entity = entity;
        From = from;
        To = to;
        IsAllowed = isAllowed;
        IsPinned = isPinned;
        Constraints = constraints;
        Before = before;
        After = after;
        NewMatches = newMatches;
        GoneMatches = goneMatches;
    }

    /// <summary>The entity that would change.</summary>
    public object Entity { get; }

    /// <summary>The value it holds; null when it holds none.</summary>
    public object? From { get; }

    /// <summary>The value it would get.</summary>
    public object To { get; }

    /// <summary>Whether the solver could choose this value: it is in the value list and <c>Allow</c> does not exclude it.</summary>
    public bool IsAllowed { get; }

    /// <summary>Whether <c>Pin</c> keeps the solver from changing the entity at all.</summary>
    public bool IsPinned { get; }

    /// <summary>The score of the plan as it is.</summary>
    public HardSoftScore Before { get; }

    /// <summary>The score with the change and everything else as it is.</summary>
    public HardSoftScore After { get; }

    /// <summary>What the change adds to the score; negative when the plan gets worse.</summary>
    public HardSoftScore Difference => After - Before;

    /// <summary>The constraints whose total changes, in definition order.</summary>
    public IReadOnlyList<ConstraintChange> Constraints { get; }

    /// <summary>Contributions that exist only with the change. A group whose score changes is in both lists.</summary>
    public IReadOnlyList<ConstraintMatch> NewMatches { get; }

    /// <summary>Contributions that exist only without the change.</summary>
    public IReadOnlyList<ConstraintMatch> GoneMatches { get; }

    /// <summary>
    /// A readable breakdown: the difference, one line per constraint that changes, and the places where a hard rule
    /// would be broken (at most 20). The format may change; read the properties instead of parsing it.
    /// </summary>
    public override string ToString()
    {
        int nameWidth = Constraints.Select(c => c.Name.Length).DefaultIfEmpty().Max();
        var lines = new List<string> { $"{Entity} from {From ?? "nothing"} to {To}: {Difference} ({Before} -> {After})" };
        if (IsPinned)
        {
            lines.Add("PINNED: the solver does not change this entity");
        }

        if (!IsAllowed)
        {
            lines.Add("NOT ALLOWED: the solver does not try this value");
        }

        lines.AddRange(Constraints.Select(c => $"  {c.Name.PadRight(nameWidth)}  {c.Difference}"));
        var broken = NewMatches.Where(m => m.Score.Hard < 0).ToList();
        lines.AddRange(broken.Take(MaxBrokenLines).Select(m => $"BROKEN: {m.ConstraintName}: {string.Join(", ", m.Entities)}"));
        if (broken.Count > MaxBrokenLines)
        {
            lines.Add($"... and {broken.Count - MaxBrokenLines} more broken");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
