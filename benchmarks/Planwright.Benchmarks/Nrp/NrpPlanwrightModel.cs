namespace Planwright.Benchmarks.Nrp;

/// <summary>A value of the planning variable: a shift type, or the explicit "day off" value.</summary>
public sealed class NrpShiftValue(int index, int slot, int minutes, bool[] cannotBeFollowedBy)
{
    public int Index { get; } = index;                       // -1 = day off
    public int Slot { get; } = slot;                         // position in the value list
    public int Minutes { get; } = minutes;
    public bool[] CannotBeFollowedBy { get; } = cannotBeFollowedBy;   // by slot
    public bool IsWork => Index >= 0;
}

/// <summary>The planning entity: one employee on one day.</summary>
public sealed class NrpCell(int employee, int day, int slots)
{
    public int Employee { get; } = employee;
    public int Day { get; } = day;
    public long[] OnRequestPenalty { get; } = new long[slots];     // by slot of the assigned value
    public long[] OffRequestPenalty { get; } = new long[slots];
    public NrpShiftValue Shift { get; set; } = null!;              // planning variable
}

public static class NrpPlanwrightModel
{
    private static IReadOnlyList<NrpShiftValue> Values(NrpInstance instance)
    {
        int slots = instance.Shifts.Count + 1;
        var values = instance.Shifts.Select((s, i) => new NrpShiftValue(
            i, i, s.Minutes, Enumerable.Range(0, slots).Select(n => n < slots - 1 && s.CannotBeFollowedBy.Contains(instance.Shifts[n].Id)).ToArray()))
            .ToList();
        values.Add(new NrpShiftValue(-1, slots - 1, 0, new bool[slots]));
        return values;
    }

    public static (PlanningModel<NrpCell, NrpShiftValue> Model, IReadOnlyList<NrpCell> Cells, IReadOnlyList<NrpShiftValue> Values) Build(
        NrpInstance instance)
    {
        var values = Values(instance);
        var off = values[^1];
        var staff = instance.Employees;
        int days = instance.HorizonDays;

        var cells = (from e in Enumerable.Range(0, staff.Count)
                     from d in Enumerable.Range(0, days)
                     select new NrpCell(e, d, values.Count) { Shift = off }).ToArray();
        foreach (var r in instance.OnRequests)
        {
            var cell = cells[(instance.EmployeeIndex(r.EmployeeId) * days) + r.Day];
            for (int slot = 0; slot < values.Count; slot++)
            {
                cell.OnRequestPenalty[slot] += slot == instance.ShiftIndex(r.ShiftId) ? 0 : r.Weight;
            }
        }

        foreach (var r in instance.OffRequests)
        {
            cells[(instance.EmployeeIndex(r.EmployeeId) * days) + r.Day].OffRequestPenalty[instance.ShiftIndex(r.ShiftId)] += r.Weight;
        }

        var cover = instance.Cover.ToDictionary(c => (c.Day, Slot: instance.ShiftIndex(c.ShiftId)));
        var maxShifts = staff.Select(e => instance.Shifts.Select(s => e.MaxShifts.GetValueOrDefault(s.Id)).ToArray()).ToArray();

        var model = PlanningModel.For<NrpCell, NrpShiftValue>(c => c.Shift, cells, values)
            .Pin(c => staff[c.Employee].DaysOff.Contains(c.Day))
            .Sequence(row: c => c.Employee, order: c => c.Day)
            .Constraints(c =>
            {
                c.ForEachGroup("Shift rotation", key: x => x.Employee, orderBy: x => x.Day)
                    .Penalize(g =>
                    {
                        int broken = 0;
                        for (int d = 1; d < g.Count; d++)
                        {
                            broken += g.Members[d - 1].Shift.CannotBeFollowedBy[g.Members[d].Shift.Slot] ? 1 : 0;
                        }

                        return HardSoftScore.OfHard(broken);
                    });

                c.ForEachGroup("Max shifts per type", key: x => (x.Employee, x.Shift.Slot))
                    .Penalize(g => HardSoftScore.OfHard(
                        g.Key.Slot == off.Slot ? 0 : Math.Max(0, g.Count - maxShifts[g.Key.Employee][g.Key.Slot])));

                c.ForEachGroup("Max total minutes", key: x => x.Employee)
                    .Penalize(g => HardSoftScore.OfHard(Hours(Minutes(g) - staff[g.Key].MaxTotalMinutes)));

                c.ForEachGroup("Min total minutes", key: x => x.Employee)
                    .Penalize(g => HardSoftScore.OfHard(Hours(staff[g.Key].MinTotalMinutes - Minutes(g))));

                c.ForEachGroup("Max consecutive shifts", key: x => x.Employee, orderBy: x => x.Day)
                    .Penalize(g => HardSoftScore.OfHard(
                        g.Runs(x => x.Shift.IsWork).Sum(r => Math.Max(0, r.Length - staff[g.Key].MaxConsecutiveShifts))));

                // Short runs that touch the first or the last day continue outside the horizon and are allowed.
                c.ForEachGroup("Min consecutive shifts", key: x => x.Employee, orderBy: x => x.Day)
                    .Penalize(g => HardSoftScore.OfHard(
                        g.Runs(x => x.Shift.IsWork).Where(r => r.Start > 0 && r.End < g.Count)
                            .Sum(r => Math.Max(0, staff[g.Key].MinConsecutiveShifts - r.Length))));

                c.ForEachGroup("Min consecutive days off", key: x => x.Employee, orderBy: x => x.Day)
                    .Penalize(g => HardSoftScore.OfHard(
                        g.Runs(x => !x.Shift.IsWork).Where(r => r.Start > 0 && r.End < g.Count)
                            .Sum(r => Math.Max(0, staff[g.Key].MinConsecutiveDaysOff - r.Length))));

                c.ForEachGroup("Max weekends", key: x => x.Employee, orderBy: x => x.Day)
                    .Penalize(g =>
                    {
                        int worked = 0;
                        for (int saturday = 5; saturday < g.Count; saturday += 7)
                        {
                            worked += g.Members[saturday].Shift.IsWork
                                      || (saturday + 1 < g.Count && g.Members[saturday + 1].Shift.IsWork) ? 1 : 0;
                        }

                        return HardSoftScore.OfHard(Math.Max(0, worked - staff[g.Key].MaxWeekends));
                    });

                c.ForEach("Shift on requests").Penalize(x => HardSoftScore.OfSoft(x.OnRequestPenalty[x.Shift.Slot]));

                c.ForEach("Shift off requests").Penalize(x => HardSoftScore.OfSoft(x.OffRequestPenalty[x.Shift.Slot]));

                c.ForEachGroup("Cover", key: x => (x.Day, x.Shift.Slot))
                    .IncludingKeys(cover.Keys)
                    .Penalize(g => !cover.TryGetValue(g.Key, out var need) ? HardSoftScore.Zero : HardSoftScore.OfSoft(
                        g.Count < need.Requirement
                            ? (long)(need.Requirement - g.Count) * need.WeightUnder
                            : (long)(g.Count - need.Requirement) * need.WeightOver));
            });

        return (model, cells, values);
    }

    public static int[][] ToRoster(NrpInstance instance, IReadOnlyList<NrpCell> cells)
    {
        var roster = instance.Employees.Select(_ => new int[instance.HorizonDays]).ToArray();
        foreach (var cell in cells)
        {
            roster[cell.Employee][cell.Day] = cell.Shift.Index;
        }

        return roster;
    }

    private static int Minutes(Group<NrpCell, int> group)
    {
        int minutes = 0;
        foreach (var cell in group.Members)
        {
            minutes += cell.Shift.Minutes;
        }

        return minutes;
    }

    /// <summary>Minutes over a limit, counted in started hours so that the hard score stays small.</summary>
    private static int Hours(int excessMinutes) => excessMinutes <= 0 ? 0 : (excessMinutes + 59) / 60;
}
