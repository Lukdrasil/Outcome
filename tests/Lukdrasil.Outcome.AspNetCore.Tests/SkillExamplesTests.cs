using System.Text.RegularExpressions;

namespace Lukdrasil.Outcome.AspNetCore.Tests;

// The agent skill shows only code that compiles: each of its C# blocks is a region of SkillExamples.cs.
public sealed partial class SkillExamplesTests
{
    [Fact]
    public void Every_csharp_block_of_the_skill_is_a_region_of_the_examples()
    {
        string repository = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repository, "Lukdrasil.Outcome.slnx")))
        {
            repository = Path.GetDirectoryName(repository)!;
        }

        (string Name, string Code)[] regions = Regions(File.ReadAllText(Path.Combine(repository, "tests", "Lukdrasil.Outcome.AspNetCore.Tests", "SkillExamples.cs")));
        (string File, string Code)[] blocks = [.. Directory.GetFiles(Path.Combine(repository, "skills", "lukdrasil-outcome"), "*.md")
            .SelectMany(file => CsharpBlock().Matches(Normalized(File.ReadAllText(file))).Select(block => (Path.GetFileName(file), Dedented(block.Groups[1].Value))))];

        Assert.NotEmpty(blocks);
        Assert.All(blocks, block => Assert.True(
            regions.Any(region => region.Code == block.Code), $"This C# block of {block.File} is no region of SkillExamples.cs:\n{block.Code}"));
        Assert.All(regions, region => Assert.True(
            blocks.Any(block => block.Code == region.Code), $"The region {region.Name} of SkillExamples.cs is no C# block of the skill."));
    }

    private static (string Name, string Code)[] Regions(string source) =>
        [.. Region().Matches(Normalized(source)).Select(region => (region.Groups[1].Value, Dedented(region.Groups[2].Value)))];

    // Without the indentation that only the class or method around a region, or the list around a block, gives.
    private static string Dedented(string code)
    {
        string[] lines = code.Split('\n');
        int indent = lines.Where(line => line.Trim().Length > 0).Min(line => line.Length - line.TrimStart().Length);
        return string.Join('\n', lines.Select(line => line.Length < indent ? "" : line[indent..]));
    }

    private static string Normalized(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    [GeneratedRegex(@"^[ \t]*```csharp\n(.*?)\n[ \t]*```$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex CsharpBlock();

    [GeneratedRegex(@"^[ \t]*#region (\S+)\n(.*?)\n[ \t]*#endregion$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Region();
}
