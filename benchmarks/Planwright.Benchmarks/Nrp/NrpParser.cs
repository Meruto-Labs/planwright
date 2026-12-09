using System.Globalization;

namespace Planwright.Benchmarks.Nrp;

public static class NrpParser
{
    public static NrpInstance Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        int horizon = -1;
        var shifts = new List<NrpShiftType>();
        var staff = new List<(NrpEmployee Employee, int Line)>();
        var daysOff = new Dictionary<string, HashSet<int>>();
        var onRequests = new List<NrpShiftRequest>();
        var offRequests = new List<NrpShiftRequest>();
        var cover = new List<NrpCover>();
        var checks = new List<Action>();

        string? section = null;
        int lineNumber = 0;
        while (reader.ReadLine() is { } raw)
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            int at = lineNumber;
            if (line.StartsWith("SECTION_", StringComparison.Ordinal))
            {
                section = line switch
                {
                    "SECTION_HORIZON" or "SECTION_SHIFTS" or "SECTION_STAFF" or "SECTION_DAYS_OFF"
                        or "SECTION_SHIFT_ON_REQUESTS" or "SECTION_SHIFT_OFF_REQUESTS" or "SECTION_COVER" => line,
                    _ => throw Error(at, $"unknown section '{line}'"),
                };
                continue;
            }

            string[] f = line.Split(',').Select(x => x.Trim()).ToArray();
            try
            {
                switch (section)
                {
                    case "SECTION_HORIZON":
                        horizon = Int(f[0]);
                        break;
                    case "SECTION_SHIFTS":
                        shifts.Add(new NrpShiftType(f[0], Int(f[1]), List(f.Length > 2 ? f[2] : "").ToHashSet()));
                        break;
                    case "SECTION_STAFF":
                        var maxShifts = List(f[1]).Select(p => p.Split('=')).ToDictionary(p => p[0].Trim(), p => Int(p[1]));
                        staff.Add((new NrpEmployee(f[0], maxShifts, Int(f[2]), Int(f[3]), Int(f[4]), Int(f[5]), Int(f[6]), Int(f[7]),
                            new HashSet<int>()), at));
                        break;
                    case "SECTION_DAYS_OFF":
                        var days = f.Skip(1).Where(x => x.Length > 0).Select(Int).ToHashSet();
                        if (!daysOff.TryAdd(f[0], days))
                        {
                            daysOff[f[0]].UnionWith(days);
                        }

                        checks.Add(() => RequireEmployee(f[0], at));
                        checks.Add(() => RequireDays(days, at));
                        break;
                    case "SECTION_SHIFT_ON_REQUESTS":
                    case "SECTION_SHIFT_OFF_REQUESTS":
                        var request = new NrpShiftRequest(f[0], Int(f[1]), f[2], Int(f[3]));
                        (section == "SECTION_SHIFT_ON_REQUESTS" ? onRequests : offRequests).Add(request);
                        checks.Add(() => RequireEmployee(request.EmployeeId, at));
                        checks.Add(() => RequireShift(request.ShiftId, at));
                        checks.Add(() => RequireDays([request.Day], at));
                        break;
                    case "SECTION_COVER":
                        var c = new NrpCover(Int(f[0]), f[1], Int(f[2]), Int(f[3]), Int(f[4]));
                        cover.Add(c);
                        checks.Add(() => RequireShift(c.ShiftId, at));
                        checks.Add(() => RequireDays([c.Day], at));
                        break;
                    default:
                        throw Error(at, "data before the first SECTION_ line");
                }
            }
            catch (Exception exception) when (exception is IndexOutOfRangeException or FormatException or OverflowException
                                                  && !exception.Message.StartsWith("NRP file, line", StringComparison.Ordinal))
            {
                throw Error(at, $"malformed line in {section}: '{line}'");
            }
        }

        if (horizon <= 0)
        {
            throw Error(lineNumber, "SECTION_HORIZON is missing or not positive");
        }

        foreach (var (employee, at) in staff)
        {
            foreach (string shiftId in employee.MaxShifts.Keys)
            {
                RequireShift(shiftId, at);
            }
        }

        foreach (var shift in shifts)
        {
            foreach (string next in shift.CannotBeFollowedBy)
            {
                RequireShift(next, lineNumber);
            }
        }

        foreach (var check in checks)
        {
            check();
        }

        var employees = staff
            .Select(s => s.Employee with { DaysOff = daysOff.GetValueOrDefault(s.Employee.Id) ?? [] })
            .ToArray();
        return new NrpInstance(horizon, shifts, employees, onRequests, offRequests, cover);

        void RequireEmployee(string id, int at)
        {
            if (!staff.Any(s => s.Employee.Id == id))
            {
                throw Error(at, $"unknown employee '{id}'");
            }
        }

        void RequireShift(string id, int at)
        {
            if (!shifts.Any(s => s.Id == id))
            {
                throw Error(at, $"unknown shift '{id}'");
            }
        }

        void RequireDays(IEnumerable<int> days, int at)
        {
            foreach (int day in days)
            {
                if (day < 0 || day >= horizon)
                {
                    throw Error(at, $"day {day} is outside the horizon");
                }
            }
        }
    }

    private static int Int(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static IEnumerable<string> List(string text) =>
        text.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0);

    private static FormatException Error(int line, string message) => new($"NRP file, line {line}: {message}.");
}
