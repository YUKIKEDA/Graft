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
    /// Verifies that every annotated sample block and Scenario JSON block in hand-authored English and Japanese user documentation matches its source.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Root <c>README.md</c>, English pages under <c>docs/guide/</c>, and translated Japanese pages under <c>website/i18n/ja/docusaurus-plugin-content-docs/current/</c>.
    ///
    /// Steps:
    /// - Exclude the four auto-generated C# API reference pages (which contain generated C# declaration blocks rather than tutorial samples).
    /// - Validate all C# sample comments and Scenario JSON blocks in root <c>README.md</c>, all hand-authored English guide folders, and all Japanese guide pages.
    ///
    /// Expected:
    /// - Exactly 3 hand-authored reference pages are checked, each folder contains pages, and zero mismatches, missing sample files, missing regions, or invalid Scenario JSON blocks occur.
    /// </remarks>
    [Fact]
    public void GuidePages_SampleAndScenarioBlocks_MatchSources()
    {
        IReadOnlyList<string> tutorials = ReferencePages.PagesUnder("docs/guide/tutorials");
        IReadOnlyList<string> howTo = ReferencePages.PagesUnder("docs/guide/how-to");
        var generated = Graft.ApiDocGenerator.ApiDocGenerator.GeneratedRelativePaths.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> handAuthoredReference = [.. ReferencePages.PagesUnder("docs/guide/reference").Where(page => !generated.Contains(page))];
        IReadOnlyList<string> explanation = ReferencePages.PagesUnder("docs/guide/explanation");
        IReadOnlyList<string> jaPages = ReferencePages.PagesUnder("website/i18n/ja/docusaurus-plugin-content-docs/current");

        Assert.NotEmpty(tutorials);
        Assert.NotEmpty(howTo);
        Assert.Equal(3, handAuthoredReference.Count);
        Assert.NotEmpty(explanation);
        Assert.NotEmpty(jaPages);

        string[] pages = ["README.md", .. tutorials, .. howTo, .. handAuthoredReference, .. explanation, .. jaPages];
        (int compared, IReadOnlyList<string> problems) = GuideSamples.ValidatePages(pages, requireSampleCommentOnCSharp: true);
        Assert.True(compared > 0, "Expected at least one compiled sample or Scenario JSON block.");
        Assert.True(problems.Count == 0, problems.Count + " sample problems:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }
}
