using Planwright.Benchmarks.Nrp;

namespace Planwright.Benchmarks.Tests;

/// <summary>
/// A hand-written instance in the benchmark's text format: 7 days (Monday to Sunday), shifts E and L
/// (E may not follow L), three employees. Not copied from the benchmark site.
/// </summary>
internal static class TestData
{
    public const int E = 0, L = 1, Off = -1;

    public const string MiniText = """
        # Hand-written test instance
        SECTION_HORIZON
        # days
        7

        SECTION_SHIFTS
        # ShiftID, Length in mins, Shifts which cannot follow this shift | separated
        E,480,
        L,480,E

        SECTION_STAFF
        # ID, MaxShifts, MaxTotalMinutes, MinTotalMinutes, MaxConsecutiveShifts, MinConsecutiveShifts, MinConsecutiveDaysOff, MaxWeekends
        A,E=5|L=5,2400,960,3,2,2,1
        B,E=5|L=2,2400,960,3,2,2,1
        C,E=5|L=5,2400,0,3,2,2,0

        SECTION_DAYS_OFF
        # EmployeeID, DayIndexes (start at zero)
        A,6
        B,0

        SECTION_SHIFT_ON_REQUESTS
        # EmployeeID, Day, ShiftID, Weight
        A,0,E,3
        B,2,L,2

        SECTION_SHIFT_OFF_REQUESTS
        # EmployeeID, Day, ShiftID, Weight
        C,1,E,4

        SECTION_COVER
        # Day, ShiftID, Requirement, Weight for under, Weight for over
        0,E,1,100,1
        0,L,1,100,1
        1,E,1,100,1
        1,L,1,100,1
        2,E,1,100,1
        2,L,1,100,1
        3,E,1,100,1
        3,L,1,100,1
        4,E,1,100,1
        4,L,1,100,1
        5,E,1,100,1
        5,L,0,100,5
        6,E,1,100,1
        6,L,0,100,5
        """;

    public static NrpInstance Mini() => NrpParser.Parse(new StringReader(MiniText));

    /// <summary>Feasible roster with soft penalty 300 (three uncovered shifts, all requests met).</summary>
    public static int[][] FeasibleRoster() =>
    [
        [E, E, E, Off, Off, Off, Off],       // A
        [Off, L, L, Off, Off, E, E],         // B
        [Off, Off, Off, L, L, Off, Off],     // C
    ];

    public static int[][] With(int employee, params int[] days)
    {
        var roster = FeasibleRoster();
        roster[employee] = days;
        return roster;
    }
}
