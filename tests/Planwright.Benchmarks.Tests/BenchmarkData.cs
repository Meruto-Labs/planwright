using Planwright.Benchmarks.Nrp;

namespace Planwright.Benchmarks.Tests;

/// <summary>Locates the downloaded benchmark files (benchmarks/data, not in the repository).</summary>
internal static class BenchmarkData
{
    public static string? Directory { get; } = Find();

    public static bool Has(int instance) => Directory is not null && File.Exists(PathOf(instance));

    public static NrpInstance Load(int instance)
    {
        using var reader = new StreamReader(PathOf(instance));
        return NrpParser.Parse(reader);
    }

    private static string PathOf(int instance) => Path.Combine(Directory!, $"Instance{instance}.txt");

    private static string? Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "benchmarks", "data");
            if (System.IO.Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>A fact that is skipped, not silently passed, when the benchmark file is not downloaded.</summary>
internal sealed class DataFactAttribute : FactAttribute
{
    public DataFactAttribute(int instance)
    {
        if (!BenchmarkData.Has(instance))
        {
            Skip = $"benchmarks/data/Instance{instance}.txt is not downloaded";
        }
    }
}
