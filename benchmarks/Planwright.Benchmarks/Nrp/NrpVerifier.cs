namespace Planwright.Benchmarks.Nrp;

public sealed record NrpEvaluation(int HardViolations, long SoftPenalty, IReadOnlyList<string> Violations)
{
    public bool IsFeasible => HardViolations == 0;
}

/// <summary>
/// Evaluates a roster against the benchmark's problem definition. Written independently of both solver models
/// so that it can referee them. Plain loops, no solver types.
/// </summary>
public static class NrpVerifier
{
    /// <param name="roster">roster[employee][day] = shift index, or -1 for a day off.</param>
    public static NrpEvaluation Evaluate(NrpInstance instance, int[][] roster)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(roster);
        int days = instance.HorizonDays;
        if (roster.Length != instance.Employees.Count || roster.Any(r => r.Length != days))
        {
            throw new ArgumentException("The roster must have one row per employee and one cell per day.", nameof(roster));
        }

        if (roster.Any(r => r.Any(s => s < -1 || s >= instance.Shifts.Count)))
        {
            throw new ArgumentException("The roster contains an unknown shift index.", nameof(roster));
        }

        var violations = new List<string>();
        for (int e = 0; e < roster.Length; e++)
        {
            var employee = instance.Employees[e];
            int[] row = roster[e];

            // Shift rotation.
            for (int d = 0; d + 1 < days; d++)
            {
                if (row[d] >= 0 && row[d + 1] >= 0
                    && instance.Shifts[row[d]].CannotBeFollowedBy.Contains(instance.Shifts[row[d + 1]].Id))
                {
                    violations.Add($"{employee.Id} day {d + 1}: {instance.Shifts[row[d + 1]].Id} cannot follow {instance.Shifts[row[d]].Id}");
                }
            }

            // Maximum shifts per type and total minutes.
            int minutes = 0;
            for (int s = 0; s < instance.Shifts.Count; s++)
            {
                int count = row.Count(x => x == s);
                minutes += count * instance.Shifts[s].Minutes;
                int max = employee.MaxShifts.GetValueOrDefault(instance.Shifts[s].Id, 0);
                if (count > max)
                {
                    violations.Add($"{employee.Id}: max shifts of type {instance.Shifts[s].Id} is {max}, has {count}");
                }
            }

            if (minutes > employee.MaxTotalMinutes)
            {
                violations.Add($"{employee.Id}: max total minutes is {employee.MaxTotalMinutes}, has {minutes}");
            }

            if (minutes < employee.MinTotalMinutes)
            {
                violations.Add($"{employee.Id}: min total minutes is {employee.MinTotalMinutes}, has {minutes}");
            }

            // Runs of work and runs of days off.
            int start = 0;
            while (start < days)
            {
                int end = start;
                bool working = row[start] >= 0;
                while (end < days && (row[end] >= 0) == working)
                {
                    end++;
                }

                int length = end - start;
                bool interior = start > 0 && end < days;   // short runs at the edges continue outside the horizon
                if (working)
                {
                    if (length > employee.MaxConsecutiveShifts)
                    {
                        violations.Add($"{employee.Id} days {start}-{end - 1}: max consecutive shifts is {employee.MaxConsecutiveShifts}");
                    }

                    if (interior && length < employee.MinConsecutiveShifts)
                    {
                        violations.Add($"{employee.Id} days {start}-{end - 1}: min consecutive shifts is {employee.MinConsecutiveShifts}");
                    }
                }
                else if (interior && length < employee.MinConsecutiveDaysOff)
                {
                    violations.Add($"{employee.Id} days {start}-{end - 1}: min consecutive days off is {employee.MinConsecutiveDaysOff}");
                }

                start = end;
            }

            // Weekends: worked when there is a shift on the Saturday or the Sunday.
            int weekends = 0;
            for (int saturday = 5; saturday < days; saturday += 7)
            {
                if (row[saturday] >= 0 || (saturday + 1 < days && row[saturday + 1] >= 0))
                {
                    weekends++;
                }
            }

            if (weekends > employee.MaxWeekends)
            {
                violations.Add($"{employee.Id}: max weekends is {employee.MaxWeekends}, works {weekends}");
            }

            foreach (int day in employee.DaysOff)
            {
                if (row[day] >= 0)
                {
                    violations.Add($"{employee.Id} day {day}: shift on a fixed day off");
                }
            }
        }

        long penalty = 0;
        foreach (var request in instance.OnRequests)
        {
            if (roster[instance.EmployeeIndex(request.EmployeeId)][request.Day] != instance.ShiftIndex(request.ShiftId))
            {
                penalty += request.Weight;
            }
        }

        foreach (var request in instance.OffRequests)
        {
            if (roster[instance.EmployeeIndex(request.EmployeeId)][request.Day] == instance.ShiftIndex(request.ShiftId))
            {
                penalty += request.Weight;
            }
        }

        foreach (var cover in instance.Cover)
        {
            int shift = instance.ShiftIndex(cover.ShiftId);
            int assigned = roster.Count(r => r[cover.Day] == shift);
            penalty += assigned < cover.Requirement
                ? (long)(cover.Requirement - assigned) * cover.WeightUnder
                : (long)(assigned - cover.Requirement) * cover.WeightOver;
        }

        return new NrpEvaluation(violations.Count, penalty, violations);
    }
}
