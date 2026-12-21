using Planwright;

namespace RoomBooking;

public sealed record Room(string Name, int Seats, bool HasVideo)
{
    public override string ToString() => Name;
}

/// <summary>A meeting with a fixed time; only the room is open. Meetings with the same title form a weekly series.</summary>
public sealed record Meeting(string Title, int Day, int Start, int Minutes, int People, bool NeedsVideo)    // planning entity
{
    public int End => Start + Minutes;

    public Room Room { get; set; } = null!;         // planning variable

    public override string ToString() => $"{Title} (day {Day + 1}, {Start / 60:00}:{Start % 60:00}, {People} people)";
}

public sealed record Office(IReadOnlyList<Meeting> Meetings, IReadOnlyList<Room> Rooms, PlanningModel<Meeting, Room> Model)
{
    /// <summary>Minutes a room stays empty between two meetings.</summary>
    public const int Turnaround = 15;

    /// <summary>One week: five series that meet every day and 40 single meetings, for seven rooms.</summary>
    public static Office Create()
    {
        Room[] rooms =
        [
            new("Birch", Seats: 4, HasVideo: false), new("Cedar", Seats: 4, HasVideo: true), new("Maple", Seats: 8, HasVideo: true),
            new("Oak", Seats: 8, HasVideo: false), new("Pine", Seats: 12, HasVideo: true), new("Aspen", Seats: 14, HasVideo: false),
            new("Willow", Seats: 20, HasVideo: true),
        ];

        (string Title, int Start, int People, bool Video)[] series =
        [
            ("Support stand-up", 9 * 60, 7, false), ("Sales stand-up", 9 * 60, 4, true), ("Design review", 11 * 60, 6, true),
            ("Hiring sync", 13 * 60, 3, false), ("Release check", 16 * 60, 10, true),
        ];
        var meetings = (
            from day in Enumerable.Range(0, 5)
            from s in series
            select new Meeting(s.Title, day, s.Start, 30, s.People, s.Video)).ToList();

        // This week can be planned without breaking a hard rule. With another seed it may not be: three large
        // meetings at once and two large rooms, for example. The result then names the meeting that does not fit.
        var random = new Random(5);
        for (int i = 1; i <= 40; i++)
        {
            meetings.Add(new Meeting(
                $"Meeting {i}", Day: random.Next(5), Start: (9 * 60) + (30 * random.Next(14)), Minutes: 30 * random.Next(1, 5),
                People: random.Next(5) == 0 ? random.Next(9, 19) : random.Next(2, 9), NeedsVideo: random.Next(3) == 0));
        }

        var model = PlanningModel.For<Meeting, Room>(m => m.Room, meetings, rooms)
            .Constraints(c =>
            {
                c.ForEach("Not enough seats").Where(m => m.Room.Seats < m.People).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("No video").Where(m => m.NeedsVideo && !m.Room.HasVideo).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Room taken", key: m => (m.Room, m.Day))
                    .Where((a, b) => a.Start < b.End + Turnaround && b.Start < a.End + Turnaround)
                    .Penalize(HardSoftScore.OfHard(1));

                c.ForEachGroup("Series changes room", key: m => m.Title)
                    .Penalize(g => HardSoftScore.OfSoft(10 * (g.Members.Select(m => m.Room).Distinct().Count() - 1)));
                c.ForEach("Empty seats").Penalize(m => HardSoftScore.OfSoft(Math.Max(0, m.Room.Seats - m.People)));
            });

        return new Office(meetings, rooms, model);
    }
}

/// <summary>Checks a finished plan with plain loops. Uses neither the solver nor the rules above.</summary>
public static class BookingCheck
{
    public static IReadOnlyList<string> FindProblems(IReadOnlyList<Meeting> meetings)
    {
        var problems = new List<string>();
        foreach (var meeting in meetings)
        {
            if (meeting.Room is not { } room)
            {
                problems.Add($"{meeting} has no room");
                continue;
            }

            if (meeting.People > room.Seats)
            {
                problems.Add($"{meeting} does not fit into {room} with {room.Seats} seats");
            }

            if (meeting.NeedsVideo && !room.HasVideo)
            {
                problems.Add($"{meeting} needs video, {room} has none");
            }
        }

        // Walk through each room's day in order of time and look at the gap to the meeting before.
        foreach (var day in meetings.Where(m => m.Room is not null).GroupBy(m => (m.Room.Name, m.Day)))
        {
            Meeting? previous = null;
            foreach (var meeting in day.OrderBy(m => m.Start))
            {
                if (previous is not null && meeting.Start - previous.End < Office.Turnaround)
                {
                    problems.Add($"{meeting} starts less than {Office.Turnaround} minutes after {previous} in {day.Key.Name}");
                }

                previous = previous is null || meeting.End > previous.End ? meeting : previous;
            }
        }

        return problems;
    }
}
