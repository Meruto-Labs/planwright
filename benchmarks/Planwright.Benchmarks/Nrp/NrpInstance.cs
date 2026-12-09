namespace Planwright.Benchmarks.Nrp;

// Data model of the "Nurse Rostering Benchmark Instances" text format
// (http://www.schedulingbenchmarks.org/nrp/). Day indexes start at zero; day 0 is a Monday.

public sealed record NrpShiftType(string Id, int Minutes, IReadOnlySet<string> CannotBeFollowedBy);

public sealed record NrpEmployee(
    string Id,
    IReadOnlyDictionary<string, int> MaxShifts,
    int MaxTotalMinutes,
    int MinTotalMinutes,
    int MaxConsecutiveShifts,
    int MinConsecutiveShifts,
    int MinConsecutiveDaysOff,
    int MaxWeekends,
    IReadOnlySet<int> DaysOff);

public sealed record NrpShiftRequest(string EmployeeId, int Day, string ShiftId, int Weight);

public sealed record NrpCover(int Day, string ShiftId, int Requirement, int WeightUnder, int WeightOver);

public sealed record NrpInstance(
    int HorizonDays,
    IReadOnlyList<NrpShiftType> Shifts,
    IReadOnlyList<NrpEmployee> Employees,
    IReadOnlyList<NrpShiftRequest> OnRequests,
    IReadOnlyList<NrpShiftRequest> OffRequests,
    IReadOnlyList<NrpCover> Cover)
{
    public int ShiftIndex(string id)
    {
        for (int i = 0; i < Shifts.Count; i++)
        {
            if (Shifts[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    public int EmployeeIndex(string id)
    {
        for (int i = 0; i < Employees.Count; i++)
        {
            if (Employees[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
