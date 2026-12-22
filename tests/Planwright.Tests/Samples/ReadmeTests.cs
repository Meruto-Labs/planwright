namespace Planwright.Tests.Samples;

/// <summary>The code people copy from the documentation must be code that is compiled and run here.</summary>
public class ReadmeTests
{
    private static string Root { get; } = FindRoot();

    [Fact]
    public void QuickStartInTheReadme_IsTheSampleProgram() =>
        Assert.Contains("```csharp\n" + Read("samples", "QuickStart", "Program.cs") + "\n```", Read("README.md"));

    [Fact]
    public void EveryCodeBlockInTheGuide_IsInTheTestedSnippets()
    {
        string tested = WithoutIndentation(Read("tests", "Planwright.Tests", "Guide", "GuideSnippets.cs"));
        var blocks = Read("docs", "guide.md").Split("```csharp\n").Skip(1).Select(b => b[..b.IndexOf("```", StringComparison.Ordinal)]).ToList();
        Assert.True(blocks.Count >= 10);
        Assert.All(blocks, block => Assert.Contains(WithoutIndentation(block), tested));
    }

    private static string WithoutIndentation(string code) => string.Join('\n', code.Trim().Split('\n').Select(l => l.Trim()));

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([Root, .. path])).Replace("\r\n", "\n").Trim();

    private static string FindRoot()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Planwright.slnx")))
        {
            root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Repository root not found.");
        }

        return root;
    }
}
