using Planwright.Benchmarks.Runner;

namespace Planwright.Benchmarks.Tests;

public class RunRecordCsvTests
{
    [Fact]
    public void FormatThenParse_GivesTheSameRecord()
    {
        RunRecord[] records =
        [
            new(8, "planwright", 3, true, null, 1784, 1394, TimeSpan.FromSeconds(1.561)),
            new(10, "cpsat-1", 5, false, null, null, null, null),
        ];
        foreach (var record in records)
        {
            Assert.Equal(record, RunRecordCsv.Parse(RunRecordCsv.Format(record)));
        }
    }

    [Fact]
    public void Format_MatchesTheLinesOfAnEarlierRun()
    {
        Assert.Equal("8,planwright,3,True,,1784,1394,1.561",
            RunRecordCsv.Format(new RunRecord(8, "planwright", 3, true, null, 1784, 1394, TimeSpan.FromSeconds(1.561))));
    }

    [Fact]
    public void ReadAll_SkipsTheHeaderAndBlankLines()
    {
        string text = RunRecordCsv.Header + "\n9,planwright,4,True,617,491,466,0.176\n\n";
        var records = RunRecordCsv.ReadAll(text);
        Assert.Single(records);
        Assert.Equal(466, records[0].PenaltyAt300);
    }

    [Fact]
    public void ReadAll_IgnoresAHalfWrittenLastLine()
    {
        var records = RunRecordCsv.ReadAll(RunRecordCsv.Header + "\n9,planwright,4,True,617,491,466,0.176\n9,cpsat-1,4,Tr");
        Assert.Single(records);
    }

    private static readonly RunSettings Settings = new(LimitSeconds: 300, Acceptor: "sa:50:0.2:1000", Cores: 16);

    private const string Line = "9,planwright,4,True,617,491,466,0.176";

    [Fact]
    public void Open_ExistingRecordsWithoutResume_Refuses() => WithFile(path =>
    {
        Assert.Empty(RunRecordCsv.Open(path, resume: false, Settings));
        File.AppendAllText(path, Line + "\n");
        var exception = Assert.Throws<InvalidOperationException>(() => RunRecordCsv.Open(path, resume: false, Settings));
        Assert.Contains("--resume", exception.Message);
        Assert.Single(RunRecordCsv.Open(path, resume: true, Settings));
    });

    [Theory]
    [InlineData(60, "sa:50:0.2:1000", 16, "limit")]
    [InlineData(300, "la", 16, "acceptor")]
    [InlineData(300, "sa:50:0.2:1000", 8, "cores")]
    public void Open_ResumeWithOtherSettings_RefusesAndNamesTheDifference(int limit, string acceptor, int cores, string named) => WithFile(path =>
    {
        RunRecordCsv.Open(path, resume: false, Settings);
        File.AppendAllText(path, Line + "\n");
        string before = File.ReadAllText(path);

        var exception = Assert.Throws<InvalidOperationException>(
            () => RunRecordCsv.Open(path, resume: true, new RunSettings(limit, acceptor, cores)));

        Assert.Contains(named, exception.Message);
        Assert.Equal(before, File.ReadAllText(path));
    });

    [Fact]
    public void Open_ResumeOfAFileThatDoesNotSayItsSettings_Refuses() => WithFile(path =>
    {
        // Files written before 0.2.0 have no settings line.
        File.WriteAllText(path, RunRecordCsv.Header + "\n" + Line + "\n");

        var exception = Assert.Throws<InvalidOperationException>(() => RunRecordCsv.Open(path, resume: true, Settings));
        Assert.Contains(Settings.ToLine(), exception.Message);       // the line to add when the settings are known to match

        File.WriteAllText(path, Settings.ToLine() + "\n" + RunRecordCsv.Header + "\n" + Line + "\n");
        Assert.Single(RunRecordCsv.Open(path, resume: true, Settings));
    });

    [Fact]
    public void Open_ResumeAfterACutOffLine_RemovesItSoThatTheNextRecordIsReadable() => WithFile(path =>
    {
        RunRecordCsv.Open(path, resume: false, Settings);
        File.AppendAllText(path, Line + "\n9,cpsat-1,4,Tr");

        Assert.Single(RunRecordCsv.Open(path, resume: true, Settings));
        File.AppendAllText(path, "9,cpsat-1,4,True,,3350,2026,36.300\n");

        Assert.Equal(2, RunRecordCsv.Open(path, resume: true, Settings).Count);
    });

    private static void WithFile(Action<string> test)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
        try
        {
            test(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
