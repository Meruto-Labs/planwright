using Planwright;

namespace Timetabling;

public sealed record Room(string Name, int Seats, bool IsLab)
{
    public override string ToString() => Name;
}

public sealed record SchoolClass(string Name, int Students)
{
    public override string ToString() => Name;
}

/// <summary>
/// Where and when a lesson takes place. A lesson needs two decisions, a time and a room, but the solver assigns one
/// value per entity; so the value is the pair, and the value list holds every combination.
/// </summary>
public sealed record Place(int Day, int Period, Room Room);

public sealed class Lesson(SchoolClass schoolClass, string subject, string teacher, bool needsLab)      // planning entity
{
    public SchoolClass Class { get; } = schoolClass;

    public string Subject { get; } = subject;

    public string Teacher { get; } = teacher;

    public bool NeedsLab { get; } = needsLab;

    public Place Place { get; set; } = null!;       // planning variable

    public override string ToString() => $"{Class} {Subject}";
}

public sealed record School(IReadOnlyList<Lesson> Lessons, IReadOnlyList<SchoolClass> Classes, PlanningModel<Lesson, Place> Model)
{
    public const int Days = 5;
    public const int Periods = 6;

    /// <summary>Four classes with 20 lessons a week each, seven teachers, five rooms, five days of six periods.</summary>
    public static School Create()
    {
        Room[] rooms =
        [
            new("Room 1", Seats: 24, IsLab: false), new("Room 2", Seats: 24, IsLab: false), new("Room 3", Seats: 30, IsLab: false),
            new("Room 4", Seats: 30, IsLab: false), new("Lab", Seats: 30, IsLab: true),
        ];
        SchoolClass[] classes = [new("7A", 22), new("7B", 27), new("8A", 23), new("8B", 29)];

        // Subject, lessons a week, needs the lab, teacher of the 7th and of the 8th grade.
        (string Subject, int PerWeek, bool Lab, string Grade7, string Grade8)[] subjects =
        [
            ("Maths", 5, false, "Harris", "Morgan"), ("English", 4, false, "Bennett", "Bennett"),
            ("Science", 3, true, "Clark", "Clark"), ("History", 3, false, "Foster", "Foster"),
            ("Art", 2, false, "Reed", "Reed"), ("Music", 3, false, "Reed", "Walsh"),
        ];
        var lessons = (
            from c in classes
            from s in subjects
            from _ in Enumerable.Range(0, s.PerWeek)
            select new Lesson(c, s.Subject, c.Name[0] == '7' ? s.Grade7 : s.Grade8, s.Lab)).ToArray();

        // Every (time, room) pair is one value: 5 days x 6 periods x 5 rooms = 150.
        var places =
            from day in Enumerable.Range(0, Days)
            from period in Enumerable.Range(0, Periods)
            from room in rooms
            select new Place(day, period, room);

        var model = PlanningModel.For<Lesson, Place>(l => l.Place, lessons, places)
            .Constraints(c =>
            {
                // The key says what must be unique, so these rules need no Where.
                c.ForEachPair("Room used twice", key: l => l.Place).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Class in two lessons", key: l => (l.Class, l.Place.Day, l.Place.Period)).Penalize(HardSoftScore.OfHard(1));
                c.ForEachPair("Teacher in two lessons", key: l => (l.Teacher, l.Place.Day, l.Place.Period)).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("Room too small").Where(l => l.Place.Room.Seats < l.Class.Students).Penalize(HardSoftScore.OfHard(1));
                c.ForEach("Lab needed").Where(l => l.NeedsLab && !l.Place.Room.IsLab).Penalize(HardSoftScore.OfHard(1));

                c.ForEachGroup("Free period in between", key: l => (l.Class, l.Place.Day), orderBy: l => l.Place.Period)
                    .Penalize(g => HardSoftScore.OfSoft(5 * FreePeriods(g.Members)));
                c.ForEachPair("Subject twice a day", key: l => (l.Class, l.Subject, l.Place.Day)).Penalize(HardSoftScore.OfSoft(3));
                c.ForEachGroup("Over 4 lessons a day", key: l => (l.Class, l.Place.Day))
                    .Penalize(g => HardSoftScore.OfSoft(2 * Math.Max(0, g.Count - 4)));
                c.ForEachGroup("Class changes room", key: l => (l.Class, l.Place.Day), orderBy: l => l.Place.Period)
                    .Penalize(g => HardSoftScore.OfSoft(RoomChanges(g.Members)));
                c.ForEach("Lab used without need").Where(l => l.Place.Room.IsLab && !l.NeedsLab).Penalize(HardSoftScore.OfSoft(2));
                c.ForEach("Last period").Where(l => l.Place.Period == Periods - 1).Penalize(HardSoftScore.OfSoft(1));
            });

        return new School(lessons, classes, model);
    }

    /// <summary>Empty periods between the first and the last lesson; the lessons are ordered by period.</summary>
    private static int FreePeriods(IReadOnlyList<Lesson> day)
    {
        int free = 0;
        for (int i = 1; i < day.Count; i++)
        {
            free += Math.Max(0, day[i].Place.Period - day[i - 1].Place.Period - 1);
        }

        return free;
    }

    private static int RoomChanges(IReadOnlyList<Lesson> day)
    {
        int changes = 0;
        for (int i = 1; i < day.Count; i++)
        {
            changes += day[i].Place.Room != day[i - 1].Place.Room ? 1 : 0;
        }

        return changes;
    }
}

/// <summary>Checks a finished timetable with plain loops. Uses neither the solver nor the rules above.</summary>
public static class TimetableCheck
{
    public static IReadOnlyList<string> FindProblems(IReadOnlyList<Lesson> lessons)
    {
        var problems = new List<string>();
        var taken = new Dictionary<string, Lesson>();
        foreach (var lesson in lessons)
        {
            if (lesson.Place is not { } place)
            {
                problems.Add($"{lesson} has no place");
                continue;
            }

            if (place.Room.Seats < lesson.Class.Students)
            {
                problems.Add($"{lesson}: {lesson.Class.Students} students in {place.Room} with {place.Room.Seats} seats");
            }

            if (lesson.NeedsLab && !place.Room.IsLab)
            {
                problems.Add($"{lesson} needs the lab but is in {place.Room}");
            }

            foreach (string who in new[] { $"room {place.Room}", $"class {lesson.Class}", $"teacher {lesson.Teacher}" })
            {
                if (!taken.TryAdd($"{who}, day {place.Day + 1}, period {place.Period + 1}", lesson))
                {
                    problems.Add($"{who} is taken twice on day {place.Day + 1}, period {place.Period + 1}");
                }
            }
        }

        return problems;
    }
}
