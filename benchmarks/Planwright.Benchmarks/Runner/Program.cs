using System.Globalization;
using Planwright.Benchmarks.Nrp;
using Planwright.Benchmarks.Runner;

// Usage: --data <dir> [--instances 1-10] [--seeds 5] [--limit 300] [--out docs/benchmarks.md]
//        [--commit <hash>] [--solvers planwright,cpsat-1,cpsat-all] [--acceptor auto|la:400|sa:50:0.5:200|tabu:7:64] [--note "text"]... [--resume]
// --resume keeps the records already in the .csv next to --out and runs only what is missing. It refuses when those
// records were taken with another time limit, acceptor or number of cores, or when the file does not say.
// Best known values: http://www.schedulingbenchmarks.org/nrp/ (read 2026-12-09).
long[] bestKnownTable =
[
    607, 828, 1001, 1716, 1143, 1950, 1056, 1300, 439, 4631, 3443, 4040,
    1348, 1278, 3828, 3225, 5746, 4459, 3149, 4769, 21133, 30241, 17285, 40439,
];

string? Option(string name)
{
    int at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

string? data = Option("--data");
if (data is null || !Directory.Exists(data))
{
    Console.Error.WriteLine("Missing or unknown --data directory (the benchmark's InstanceN.txt files).");
    return 2;
}

string[] range = (Option("--instances") ?? "1-10").Split('-');
int first = int.Parse(range[0], CultureInfo.InvariantCulture);
int last = int.Parse(range[^1], CultureInfo.InvariantCulture);
int seeds = int.Parse(Option("--seeds") ?? "5", CultureInfo.InvariantCulture);
int limitSeconds = int.Parse(Option("--limit") ?? "300", CultureInfo.InvariantCulture);
var limit = TimeSpan.FromSeconds(limitSeconds);
string outPath = Option("--out") ?? "benchmarks.md";
string[] solvers = (Option("--solvers") ?? "planwright,cpsat-1,cpsat-all").Split(',');
var notes = args.Select((a, i) => (a, i)).Where(x => x.a == "--note" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();

string acceptorText = Option("--acceptor") ?? "la";
BenchmarkRunner.ParseAcceptor(acceptorText);   // fail early on a bad option
notes.Insert(0, $"Planwright acceptor: `{acceptorText}` (auto = self-tuning annealing, la = Late Acceptance, sa = Simulated Annealing, tabu = Tabu; numbers are its parameters).");

var records = new List<RunRecord>();
var bestKnown = new Dictionary<int, long>();
string csvPath = Path.ChangeExtension(outPath, ".csv");
try
{
    records.AddRange(RunRecordCsv.Open(
        csvPath, args.Contains("--resume"), new RunSettings(limitSeconds, acceptorText, Environment.ProcessorCount)));
}
catch (InvalidOperationException refused)
{
    Console.Error.WriteLine(refused.Message);
    return 2;
}

Console.WriteLine($"{records.Count} records kept.");

bool Done(int instance, string solver, int seed) => records.Any(r => r.Instance == instance && r.Solver == solver && r.Seed == seed);

void Record(RunRecord r)
{
    records.Add(r);
    string line = RunRecordCsv.Format(r);
    File.AppendAllText(csvPath, line + "\n");
    Console.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
}

for (int number = first; number <= last; number++)
{
    NrpInstance instance;
    using (var reader = new StreamReader(Path.Combine(data, $"Instance{number}.txt")))
    {
        instance = NrpParser.Parse(reader);
    }

    bestKnown[number] = bestKnownTable[number - 1];
    for (int seed = 1; seed <= seeds; seed++)
    {
        if (solvers.Contains("planwright") && !Done(number, "planwright", seed))
        {
            Record(BenchmarkRunner.RunPlanwright(instance, number, seed, limit, bestKnown[number], BenchmarkRunner.ParseAcceptor(acceptorText)));
        }

        if (solvers.Contains("cpsat-1") && !Done(number, "cpsat-1", seed))
        {
            Record(BenchmarkRunner.RunCpSat(instance, number, 1, "cpsat-1", seed, limit));
        }
    }

    if (solvers.Contains("cpsat-all") && !Done(number, "cpsat-all", 1))
    {
        Record(BenchmarkRunner.RunCpSat(instance, number, Environment.ProcessorCount, "cpsat-all", 1, limit));
    }
}

string source = Path.Combine(AppContext.BaseDirectory, "ModelSources");
int planwrightLines = LineCounter.Count(File.ReadAllText(Path.Combine(source, "NrpPlanwrightModel.cs")));
int cpSatLines = LineCounter.Count(File.ReadAllText(Path.Combine(source, "NrpCpSatModel.cs")));
var goNoGo = GoNoGoEvaluator.Evaluate(records, GoNoGoEvaluator.DecisionSet(bestKnown), planwrightLines, cpSatLines, seeds);
File.WriteAllText(outPath, ReportWriter.Write(new ReportInput(
    records, bestKnown, goNoGo, planwrightLines, cpSatLines, limitSeconds, seeds,
    Option("--commit") ?? "unknown", DateOnly.FromDateTime(DateTime.Now), notes)));
Console.WriteLine($"Report: {outPath}  Result: {(goNoGo.Go ? "GO" : "NO-GO")}");
return 0;
