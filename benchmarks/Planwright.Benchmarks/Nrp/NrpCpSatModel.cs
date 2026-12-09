using Google.OrTools.Sat;

namespace Planwright.Benchmarks.Nrp;

public sealed record CpSatRun(
    bool Feasible,
    bool ProvenOptimal,
    long Objective,
    int[][]? Roster,
    IReadOnlyList<(TimeSpan At, long Objective)> Trajectory);

/// <summary>The benchmark problem as a CP-SAT model: one boolean per (employee, day, shift type).</summary>
public static class NrpCpSatModel
{
    public static CpSatRun Solve(NrpInstance instance, TimeSpan limit, int workers, int seed)
    {
        int days = instance.HorizonDays;
        int shiftCount = instance.Shifts.Count;
        var staff = instance.Employees;
        var model = new CpModel();

        // x[e][d][s]: employee e works shift s on day d.  works[e][d]: employee e works on day d.
        var x = new BoolVar[staff.Count][][];
        var works = new BoolVar[staff.Count][];
        for (int e = 0; e < staff.Count; e++)
        {
            x[e] = new BoolVar[days][];
            works[e] = new BoolVar[days];
            for (int d = 0; d < days; d++)
            {
                x[e][d] = new BoolVar[shiftCount];
                for (int s = 0; s < shiftCount; s++)
                {
                    x[e][d][s] = model.NewBoolVar($"x_{e}_{d}_{s}");
                }

                works[e][d] = model.NewBoolVar($"w_{e}_{d}");
                model.Add(LinearExpr.Sum(x[e][d]) == works[e][d]);      // at most one shift per day
            }
        }

        for (int e = 0; e < staff.Count; e++)
        {
            var employee = staff[e];
            foreach (int day in employee.DaysOff)
            {
                model.Add(works[e][day] == 0);
            }

            // Shift rotation.
            for (int s = 0; s < shiftCount; s++)
            {
                for (int t = 0; t < shiftCount; t++)
                {
                    if (!instance.Shifts[s].CannotBeFollowedBy.Contains(instance.Shifts[t].Id))
                    {
                        continue;
                    }

                    for (int d = 0; d + 1 < days; d++)
                    {
                        model.AddBoolOr([x[e][d][s].Not(), x[e][d + 1][t].Not()]);
                    }
                }
            }

            // Maximum shifts per type; total minutes.
            var minuteTerms = new List<LinearExpr>();
            for (int s = 0; s < shiftCount; s++)
            {
                var ofType = Enumerable.Range(0, days).Select(d => x[e][d][s]).ToArray();
                model.Add(LinearExpr.Sum(ofType) <= employee.MaxShifts.GetValueOrDefault(instance.Shifts[s].Id));
                minuteTerms.Add(LinearExpr.Sum(ofType) * instance.Shifts[s].Minutes);
            }

            model.AddLinearConstraint(LinearExpr.Sum(minuteTerms), employee.MinTotalMinutes, employee.MaxTotalMinutes);

            // Maximum consecutive shifts: no window of max + 1 days is all work.
            int max = employee.MaxConsecutiveShifts;
            for (int d = 0; d + max < days; d++)
            {
                model.Add(LinearExpr.Sum(works[e].Skip(d).Take(max + 1)) <= max);
            }

            // Minimum consecutive shifts: forbid "off, 1..min-1 work days, off" inside the horizon.
            for (int length = 1; length < employee.MinConsecutiveShifts; length++)
            {
                for (int d = 1; d + length < days; d++)
                {
                    var clause = new List<ILiteral> { works[e][d - 1], works[e][d + length] };
                    clause.AddRange(works[e].Skip(d).Take(length).Select(w => w.Not()));
                    model.AddBoolOr(clause);
                }
            }

            // Minimum consecutive days off: forbid "work, 1..min-1 days off, work".
            for (int length = 1; length < employee.MinConsecutiveDaysOff; length++)
            {
                for (int d = 1; d + length < days; d++)
                {
                    var clause = new List<ILiteral> { works[e][d - 1].Not(), works[e][d + length].Not() };
                    clause.AddRange(works[e].Skip(d).Take(length));
                    model.AddBoolOr(clause);
                }
            }

            // Maximum weekends worked.
            var weekends = new List<BoolVar>();
            for (int saturday = 5; saturday < days; saturday += 7)
            {
                var weekend = model.NewBoolVar($"k_{e}_{saturday}");
                model.AddImplication(works[e][saturday], weekend);
                if (saturday + 1 < days)
                {
                    model.AddImplication(works[e][saturday + 1], weekend);
                }

                weekends.Add(weekend);
            }

            model.Add(LinearExpr.Sum(weekends) <= employee.MaxWeekends);
        }

        // Objective: unmet on-requests, granted-against off-requests, cover shortage and excess.
        var cost = new List<LinearExpr>();
        foreach (var r in instance.OnRequests)
        {
            cost.Add((1 - x[instance.EmployeeIndex(r.EmployeeId)][r.Day][instance.ShiftIndex(r.ShiftId)]) * r.Weight);
        }

        foreach (var r in instance.OffRequests)
        {
            cost.Add(x[instance.EmployeeIndex(r.EmployeeId)][r.Day][instance.ShiftIndex(r.ShiftId)] * r.Weight);
        }

        foreach (var c in instance.Cover)
        {
            int s = instance.ShiftIndex(c.ShiftId);
            var under = model.NewIntVar(0, c.Requirement, $"under_{c.Day}_{s}");
            var over = model.NewIntVar(0, staff.Count, $"over_{c.Day}_{s}");
            model.Add(LinearExpr.Sum(Enumerable.Range(0, staff.Count).Select(e => x[e][c.Day][s])) + under - over == c.Requirement);
            cost.Add(under * c.WeightUnder);
            cost.Add(over * c.WeightOver);
        }

        model.Minimize(LinearExpr.Sum(cost));

        var solver = new CpSolver
        {
            StringParameters = FormattableString.Invariant(
                $"max_time_in_seconds:{limit.TotalSeconds},num_workers:{workers},random_seed:{seed}"),
        };
        var recorder = new Recorder();
        var status = solver.Solve(model, recorder);
        if (status is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible))
        {
            return new CpSatRun(false, false, 0, null, []);
        }

        var roster = new int[staff.Count][];
        for (int e = 0; e < staff.Count; e++)
        {
            roster[e] = new int[days];
            for (int d = 0; d < days; d++)
            {
                roster[e][d] = Array.FindIndex(x[e][d], solver.BooleanValue);
            }
        }

        return new CpSatRun(true, status == CpSolverStatus.Optimal, (long)Math.Round(solver.ObjectiveValue), roster, recorder.Trajectory);
    }

    /// <summary>Records the time and objective of every improving solution.</summary>
    private sealed class Recorder : CpSolverSolutionCallback
    {
        public List<(TimeSpan At, long Objective)> Trajectory { get; } = [];

        public override void OnSolutionCallback() =>
            Trajectory.Add((TimeSpan.FromSeconds(WallTime()), (long)Math.Round(ObjectiveValue())));
    }
}
