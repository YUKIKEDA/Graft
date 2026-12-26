namespace Graft.Guide.Tests;

/// <summary>
/// Checks that code blocks in user documentation stay synchronized with compiled sample files and valid Scenario JSON.
/// </summary>
public sealed class GuideSamplesTests
{
    /// <summary>
    /// Verifies that <see cref="GuideSamples.ValidateLines"/> reports missing sample comments, mismatches, and invalid Scenario JSON.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Synthetic Markdown lines in memory.
    ///
    /// Steps:
    /// - Run <see cref="GuideSamples.ValidateLines"/> against an unannotated C# block and an invalid Scenario JSON block.
    ///
    /// Expected:
    /// - Two problems are reported: the missing sample comment and the Scenario JSON validation error.
    /// </remarks>
    [Fact]
    public void ValidateLines_MissingCommentAndInvalidScenario_ReportsBothProblems()
    {
        string[] lines = ["```csharp", "var x = 1;", "```", "<!-- scenario-sample -->", "```json", "{ \"v\": 99, \"steps\": [] }", "```"];

        var problems = new List<string>();
        int compared = 0;
        GuideSamples.ValidateLines("synthetic.md", lines, requireSampleCommentOnCSharp: true, problems, ref compared);

        Assert.Equal(1, compared);
        Assert.Equal(2, problems.Count);
        Assert.Contains("no <!-- sample:", problems[0], StringComparison.Ordinal);
        Assert.Contains("Scenario JSON failed validation", problems[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that every annotated sample block and Scenario JSON block in user documentation matches its source.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Root <c>README.md</c> and Markdown pages under <c>docs/guide/tutorials</c>, <c>docs/guide/how-to</c>, <c>docs/guide/reference</c>, and <c>docs/guide/explanation</c>.
    ///
    /// Steps:
    /// - Validate all C# sample comments and Scenario JSON blocks in root <c>README.md</c> and those folders.
    ///
    /// Expected:
    /// - Each folder contains pages and zero mismatches, missing sample files, missing regions, or invalid Scenario JSON blocks occur.
    /// </remarks>
    [Fact]
    public void GuidePages_SampleAndScenarioBlocks_MatchSources()
    {
        IReadOnlyList<string> tutorials = ReferencePages.PagesUnder("docs/guide/tutorials");
        IReadOnlyList<string> howTo = ReferencePages.PagesUnder("docs/guide/how-to");
        IReadOnlyList<string> reference = ReferencePages.PagesUnder("docs/guide/reference");
        IReadOnlyList<string> explanation = ReferencePages.PagesUnder("docs/guide/explanation");

        Assert.NotEmpty(tutorials);
        Assert.NotEmpty(howTo);
        Assert.NotEmpty(reference);
        Assert.NotEmpty(explanation);

        string[] pages = ["README.md", .. tutorials, .. howTo, .. reference, .. explanation];
        (int compared, IReadOnlyList<string> problems) = GuideSamples.ValidatePages(pages, requireSampleCommentOnCSharp: true);
        Assert.True(compared > 0, "Expected at least one compiled sample or Scenario JSON block.");
        Assert.True(problems.Count == 0, problems.Count + " sample problems:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }
}
