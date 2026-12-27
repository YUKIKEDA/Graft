using System.Text.RegularExpressions;
using Graft.Core.Scenario;

namespace Graft.Guide.Tests;

/// <summary>
/// Compares Markdown code blocks against compiled sample sources and parses Scenario JSON blocks.
/// </summary>
internal static partial class GuideSamples
{
    /// <summary>
    /// Validates sample comments and Scenario JSON blocks across the given repository-relative Markdown pages.
    /// </summary>
    /// <param name="relativePages">Pages relative to the repository root.</param>
    /// <param name="requireSampleCommentOnCSharp">When <see langword="true"/>, every C# fenced block must carry a sample comment.</param>
    /// <returns>Count of compared blocks and list of problem messages.</returns>
    public static (int Compared, IReadOnlyList<string> Problems) ValidatePages(IEnumerable<string> relativePages, bool requireSampleCommentOnCSharp)
    {
        var problems = new List<string>();
        int compared = 0;

        foreach (string page in relativePages)
        {
            string[] lines = ReferencePages.ReadLines(ReferencePages.RepositoryFile(page));
            ValidateLines(page, lines, requireSampleCommentOnCSharp, problems, ref compared);
        }

        return (compared, problems);
    }

    /// <summary>
    /// Validates Markdown lines directly (used by unit tests and page checks).
    /// </summary>
    /// <param name="pageLabel">Logical page path used in diagnostics.</param>
    /// <param name="lines">LF-normalized Markdown lines.</param>
    /// <param name="requireSampleCommentOnCSharp">Whether C# blocks require sample comments.</param>
    /// <param name="problems">Accumulator for discovered issues.</param>
    /// <param name="compared">Running count of compared sample and scenario blocks.</param>
    internal static void ValidateLines(string pageLabel, string[] lines, bool requireSampleCommentOnCSharp, List<string> problems, ref int compared)
    {
        var usedCommentLines = new HashSet<int>();
        foreach (CodeBlock block in ParseBlocks(lines))
        {
            if (requireSampleCommentOnCSharp && block.Language is "csharp" or "cs" or "c#" && block.SampleComments.Count == 0)
            {
                problems.Add($"{pageLabel}:{block.FenceLine + 1}: C# block has no <!-- sample: <path>#<region> --> comment above it.");
            }

            foreach ((int lineIndex, Match match) in block.SampleComments)
            {
                usedCommentLines.Add(lineIndex);
                compared++;
                string where = $"{pageLabel}:{lineIndex + 1}";
                string? sample = LoadSample(match.Groups["path"].Value, match.Groups["name"].Value, where, problems);
                if (sample is not null)
                {
                    Compare(where, Normalize(block.Lines), sample, problems);
                }
            }

            foreach (int lineIndex in block.ScenarioCommentLines)
            {
                usedCommentLines.Add(lineIndex);
                compared++;
                string where = $"{pageLabel}:{lineIndex + 1}";
                if (block.Language != "json")
                {
                    problems.Add($"{where}: <!-- scenario-sample --> must sit immediately above a json code block.");
                    continue;
                }

                try
                {
                    _ = ScenarioJson.Parse(string.Join('\n', block.Lines));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    problems.Add($"{where}: Scenario JSON failed validation: {ex.Message}");
                }
            }
        }

        for (int i = 0; i < lines.Length; i++)
        {
            if (usedCommentLines.Contains(i))
            {
                continue;
            }

            if (lines[i].Contains("<!-- sample:", StringComparison.Ordinal))
            {
                problems.Add($"{pageLabel}:{i + 1}: sample comment must sit right above a fenced code block as <!-- sample: <path>#<region> -->.");
            }

            if (lines[i].Contains("<!-- scenario-sample", StringComparison.Ordinal))
            {
                problems.Add($"{pageLabel}:{i + 1}: scenario-sample comment must sit right above a fenced json code block.");
            }
        }
    }

    private static List<CodeBlock> ParseBlocks(string[] lines)
    {
        var blocks = new List<CodeBlock>();
        for (int i = 0; i < lines.Length; i++)
        {
            Match open = FenceOpen().Match(lines[i]);
            if (!open.Success)
            {
                continue;
            }

            string fence = open.Groups["fence"].Value;
            var samples = new List<(int, Match)>();
            var scenarios = new List<int>();
            for (int above = i - 1; above >= 0 && HtmlComment().IsMatch(lines[above]); above--)
            {
                Match sample = SampleComment().Match(lines[above]);
                if (sample.Success)
                {
                    samples.Add((above, sample));
                }

                if (ScenarioComment().IsMatch(lines[above]))
                {
                    scenarios.Add(above);
                }
            }

            int close = i + 1;
            while (close < lines.Length && !IsClosingFence(lines[close], fence))
            {
                close++;
            }

            blocks.Add(
                new CodeBlock(i, open.Groups["info"].Value.ToLowerInvariant(), samples, scenarios, lines[(i + 1)..Math.Min(close, lines.Length)])
            );
            i = close;
        }

        return blocks;
    }

    private static string? LoadSample(string relativePath, string regionName, string where, List<string> problems)
    {
        string root = Path.GetFullPath(ReferencePages.RepositoryRoot) + Path.DirectorySeparatorChar;
        string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
        {
            problems.Add($"{where}: sample file '{relativePath}' does not exist.");
            return null;
        }

        string[] lines = ReferencePages.ReadLines(fullPath);
        if (regionName.Length == 0)
        {
            return Normalize([.. lines.Where(line => !SnippetMarker().IsMatch(line))]);
        }

        int[] starts = [.. Enumerable.Range(0, lines.Length).Where(idx => lines[idx].Trim() == $"// <snippet:{regionName}>")];
        int[] ends = [.. Enumerable.Range(0, lines.Length).Where(idx => lines[idx].Trim() == $"// </snippet:{regionName}>")];
        if (starts.Length != 1 || ends.Length != 1 || ends[0] < starts[0])
        {
            problems.Add($"{where}: '{relativePath}' must contain exactly one region '{regionName}' opened before it is closed.");
            return null;
        }

        string[] region = lines[(starts[0] + 1)..ends[0]];
        if (region.Any(line => SnippetMarker().IsMatch(line)))
        {
            problems.Add($"{where}: region '{regionName}' in '{relativePath}' contains nested snippet markers.");
            return null;
        }

        return Normalize(region);
    }

    private static void Compare(string where, string actual, string expected, List<string> problems)
    {
        if (string.Equals(actual, expected, StringComparison.Ordinal))
        {
            return;
        }

        string[] actualLines = actual.Split('\n');
        string[] expectedLines = expected.Split('\n');
        int index = 0;
        while (index < actualLines.Length && index < expectedLines.Length && actualLines[index] == expectedLines[index])
        {
            index++;
        }

        string Show(string[] lines) => index < lines.Length ? $"'{lines[index]}'" : "(end)";
        problems.Add($"{where}: line {index + 1} is {Show(actualLines)}, expected {Show(expectedLines)}.");
    }

    private static string Normalize(string[] lines)
    {
        int first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        if (first < 0)
        {
            return string.Empty;
        }

        int last = Array.FindLastIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        string[] kept = lines[first..(last + 1)];
        int indent = kept.Where(line => !string.IsNullOrWhiteSpace(line)).Min(line => line.Length - line.TrimStart(' ', '\t').Length);
        return string.Join('\n', kept.Select(line => string.IsNullOrWhiteSpace(line) ? string.Empty : line[indent..]));
    }

    private static bool IsClosingFence(string line, string fence)
    {
        string trimmed = line.Trim();
        return trimmed.Length >= fence.Length && trimmed.All(c => c == fence[0]);
    }

    [GeneratedRegex(@"^\s*(?<fence>`{3,}|~{3,})\s*(?<info>[^\s`]*)")]
    private static partial Regex FenceOpen();

    [GeneratedRegex(@"^\s*<!--.*-->\s*$")]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"^\s*<!-- sample: (?<path>[^#\s]+)(#(?<name>[A-Za-z0-9_-]+))? -->\s*$")]
    private static partial Regex SampleComment();

    [GeneratedRegex(@"^\s*<!-- scenario-sample -->\s*$")]
    private static partial Regex ScenarioComment();

    [GeneratedRegex(@"^\s*// </?snippet:[A-Za-z0-9_-]+>\s*$")]
    private static partial Regex SnippetMarker();

    private sealed record CodeBlock(
        int FenceLine,
        string Language,
        IReadOnlyList<(int Line, Match Match)> SampleComments,
        IReadOnlyList<int> ScenarioCommentLines,
        string[] Lines
    );
}
