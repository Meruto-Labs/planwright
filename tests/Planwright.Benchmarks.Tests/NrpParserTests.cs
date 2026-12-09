using Planwright.Benchmarks.Nrp;

namespace Planwright.Benchmarks.Tests;

public class NrpParserTests
{
    [Fact]
    public void Parse_MiniInstance_AllSections()
    {
        var i = TestData.Mini();
        Assert.Equal(7, i.HorizonDays);

        Assert.Equal(["E", "L"], i.Shifts.Select(s => s.Id));
        Assert.Equal(480, i.Shifts[1].Minutes);
        Assert.Empty(i.Shifts[0].CannotBeFollowedBy);
        Assert.Equal(["E"], i.Shifts[1].CannotBeFollowedBy);

        Assert.Equal(["A", "B", "C"], i.Employees.Select(e => e.Id));
        var b = i.Employees[1];
        Assert.Equal(5, b.MaxShifts["E"]);
        Assert.Equal(2, b.MaxShifts["L"]);
        Assert.Equal((2400, 960, 3, 2, 2, 1),
            (b.MaxTotalMinutes, b.MinTotalMinutes, b.MaxConsecutiveShifts, b.MinConsecutiveShifts, b.MinConsecutiveDaysOff, b.MaxWeekends));
        Assert.Equal([0], b.DaysOff);
        Assert.Equal([6], i.Employees[0].DaysOff);
        Assert.Empty(i.Employees[2].DaysOff);
        Assert.Equal(0, i.Employees[2].MaxWeekends);

        Assert.Equal([new NrpShiftRequest("A", 0, "E", 3), new NrpShiftRequest("B", 2, "L", 2)], i.OnRequests);
        Assert.Equal([new NrpShiftRequest("C", 1, "E", 4)], i.OffRequests);
        Assert.Equal(14, i.Cover.Count);
        Assert.Equal(new NrpCover(5, "L", 0, 100, 5), i.Cover[11]);
    }

    [Fact]
    public void Parse_IgnoresCommentsAndBlankLines()
    {
        var i = NrpParser.Parse(new StringReader(
            "# c\n\nSECTION_HORIZON\n# c\n\n3\nSECTION_SHIFTS\nD,60,\nSECTION_STAFF\nX,D=3,180,0,3,1,1,1\n" +
            "SECTION_DAYS_OFF\nX,0,2\nSECTION_SHIFT_ON_REQUESTS\nSECTION_SHIFT_OFF_REQUESTS\nSECTION_COVER\n# end\n"));
        Assert.Equal(3, i.HorizonDays);
        Assert.Equal([0, 2], i.Employees[0].DaysOff.Order());
        Assert.Empty(i.Cover);
    }

    [Fact]
    public void Parse_UnknownSection_Throws()
    {
        var ex = Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader("SECTION_HORIZON\n3\nSECTION_BOGUS\n1\n")));
        Assert.Contains("line 3", ex.Message);
        Assert.Contains("SECTION_BOGUS", ex.Message);
    }

    [Fact]
    public void Parse_MalformedLine_ThrowsWithLineNumber()
    {
        var ex = Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader("SECTION_HORIZON\nseven\n")));
        Assert.Contains("line 2", ex.Message);
        ex = Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader("7\n")));
        Assert.Contains("line 1", ex.Message);
    }

    [Fact]
    public void Parse_UnknownEmployeeOrShiftReference_Throws()
    {
        const string head = "SECTION_HORIZON\n3\nSECTION_SHIFTS\nD,60,\nSECTION_STAFF\nX,D=3,180,0,3,1,1,1\n";
        Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader(head + "SECTION_DAYS_OFF\nY,0\n")));
        Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader(head + "SECTION_COVER\n0,Z,1,1,1\n")));
        Assert.Throws<FormatException>(() => NrpParser.Parse(new StringReader(head + "SECTION_COVER\n3,D,1,1,1\n")));
    }

    [DataFact(1)]
    public void RealFiles_Instance1To10_HavePublishedSizes()
    {
        // weeks, employees, shift types as listed on the benchmark site
        (int Weeks, int Employees, int Shifts)[] expected =
            [(2, 8, 1), (2, 14, 2), (2, 20, 3), (4, 10, 2), (4, 16, 2), (4, 18, 3), (4, 20, 3), (4, 30, 4), (4, 36, 4), (4, 40, 5)];
        for (int n = 1; n <= 10; n++)
        {
            var instance = BenchmarkData.Load(n);
            Assert.Equal(expected[n - 1], (instance.HorizonDays / 7, instance.Employees.Count, instance.Shifts.Count));
            Assert.NotEmpty(instance.Cover);
        }
    }
}
