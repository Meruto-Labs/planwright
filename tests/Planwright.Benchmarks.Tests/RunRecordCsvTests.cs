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

    [Fact]
    public void Open_ExistingRecordsWithoutResume_Refuses()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
        try
        {
            Assert.Empty(RunRecordCsv.Open(path, resume: false));
            File.AppendAllText(path, "9,planwright,4,True,617,491,466,0.176\n");
            var exception = Assert.Throws<InvalidOperationException>(() => RunRecordCsv.Open(path, resume: false));
            Assert.Contains("--resume", exception.Message);
            Assert.Single(RunRecordCsv.Open(path, resume: true));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
