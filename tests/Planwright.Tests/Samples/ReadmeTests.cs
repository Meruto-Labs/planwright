namespace Planwright.Tests.Samples;

public class ReadmeTests
{
    [Fact]
    public void QuickStartInTheReadme_IsTheSampleProgram()
    {
        // The README promises a program that can be pasted and run; it must be the one that is compiled and run here.
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Planwright.slnx")))
        {
            root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Repository root not found.");
        }

        static string Normalize(string text) => text.Replace("\r\n", "\n").Trim();
        string program = Normalize(File.ReadAllText(Path.Combine(root, "samples", "QuickStart", "Program.cs")));
        string readme = Normalize(File.ReadAllText(Path.Combine(root, "README.md")));
        Assert.Contains("```csharp\n" + program + "\n```", readme);
    }
}
