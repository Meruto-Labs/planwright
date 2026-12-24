using Planwright;

namespace WeddingSeating;

public sealed record Table(int Number, int Seats, bool NextToTheBand)
{
    public override string ToString() => $"table {Number}";
}

/// <summary>A guest. People with the same household came on one invitation; a circle is where they know others from.</summary>
public sealed record Guest(string Name, string Household, string Circle, bool Elderly)      // planning entity
{
    /// <summary>The name of somebody this guest must not share a table with.</summary>
    public string? Avoids { get; init; }

    /// <summary>The name of somebody this guest would like to sit with.</summary>
    public string? Likes { get; init; }

    public Table Table { get; set; } = null!;       // planning variable

    public override string ToString() => Name;
}

public sealed record Wedding(IReadOnlyList<Guest> Guests, IReadOnlyList<Table> Tables, PlanningModel<Guest, Table> Model)
{
    /// <summary>80 guests from 32 households, eleven tables for eight.</summary>
    public static Wedding Create()
    {
        var tables = Enumerable.Range(1, 11).Select(n => new Table(n, Seats: 8, NextToTheBand: n <= 3)).ToList();

        string[] circles = ["bride's family", "groom's family", "university", "work"];
        string[] surnames =
        [
            "Adams", "Baker", "Clark", "Davis", "Evans", "Foster", "Green", "Harris", "Irwin", "Jones", "King", "Lewis", "Moore", "Nolan",
            "Owens", "Parker", "Quinn", "Reed", "Scott", "Turner", "Underwood", "Vance", "Walker", "Young", "Abbott", "Barnes", "Cole",
            "Dixon", "Ellis", "Ford", "Grant", "Hughes",
        ];
        string[] firstNames =
        [
            "Alice", "Ben", "Carol", "David", "Emma", "Frank", "Grace", "Henry", "Ivy", "Jack", "Kate", "Liam", "Mia", "Noah", "Olivia", "Paul",
            "Rose", "Sam", "Tina", "Will",
        ];
        int[] sizes = [2, 4, 1, 3];                 // the first household has two people, the next one four, ...

        var guests = new List<Guest>();
        for (int h = 0; h < surnames.Length; h++)
        {
            for (int i = 0; i < sizes[h % sizes.Length]; i++)
            {
                guests.Add(new Guest(
                    $"{firstNames[guests.Count % firstNames.Length]} {surnames[h]}", surnames[h], circles[h / 8],
                    Elderly: h % 8 == 0));          // the first household of every circle
            }
        }

        // Eight wishes, and six pairs that must not meet. Each of them concerns two different households.
        var random = new Random(3);
        for (int n = 0; n < 14; n++)
        {
            int one = random.Next(guests.Count);
            var other = guests[random.Next(guests.Count)];
            if (other.Household == guests[one].Household || guests[one].Avoids is not null || guests[one].Likes is not null)
            {
                n--;
                continue;
            }

            guests[one] = n < 6 ? guests[one] with { Avoids = other.Name } : guests[one] with { Likes = other.Name };
        }

        var model = PlanningModel.For<Guest, Table>(g => g.Table, guests, tables)
            .Constraints(c =>
            {
                c.ForEachGroup("Table too full", key: g => g.Table)
                    .Penalize(g => HardSoftScore.OfHard(Math.Max(0, g.Count - g.Key.Seats)));
                c.ForEachPair("Must not meet", key: g => g.Table)
                    .Where((a, b) => a.Avoids == b.Name || b.Avoids == a.Name)
                    .Penalize(HardSoftScore.OfHard(1));

                c.ForEachGroup("Household split up", key: g => g.Household)
                    .Penalize(g => HardSoftScore.OfSoft(50 * (g.Members.Select(m => m.Table).Distinct().Count() - 1)));
                c.ForEachGroup("Knows nobody at the table", key: g => (g.Table, g.Circle))
                    .Penalize(g => HardSoftScore.OfSoft(g.Count == 1 ? 20 : 0));
                c.ForEach("Elderly next to the band").Where(g => g.Elderly && g.Table.NextToTheBand).Penalize(HardSoftScore.OfSoft(10));
                c.ForEachPair("Wish granted", key: g => g.Table)
                    .Where((a, b) => a.Likes == b.Name || b.Likes == a.Name)
                    .Reward(HardSoftScore.OfSoft(5));
                c.ForEachGroup("Circles at one table", key: g => g.Table)
                    .Penalize(g => HardSoftScore.OfSoft(g.Members.Select(m => m.Circle).Distinct().Count() - 1));
            });

        return new Wedding(guests, tables, model);
    }
}

/// <summary>Checks a finished plan with plain loops. Uses neither the solver nor the rules above.</summary>
public static class SeatingCheck
{
    public static IReadOnlyList<string> FindProblems(IReadOnlyList<Guest> guests)
    {
        var problems = new List<string>();
        var seated = new Dictionary<int, List<string>>();
        foreach (var guest in guests)
        {
            if (guest.Table is not { } table)
            {
                problems.Add($"{guest} has no table");
                continue;
            }

            if (!seated.TryGetValue(table.Number, out var names))
            {
                seated[table.Number] = names = [];
            }

            names.Add(guest.Name);
            if (names.Count == table.Seats + 1)
            {
                problems.Add($"{table} has only {table.Seats} seats");
            }
        }

        foreach (var guest in guests)
        {
            if (guest.Avoids is { } avoided && seated.Values.Any(names => names.Contains(guest.Name) && names.Contains(avoided)))
            {
                problems.Add($"{guest} shares a table with {avoided}");
            }
        }

        return problems;
    }
}
