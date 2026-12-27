using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Graft.Guide.Tests;

/// <summary>
/// Ensures user-facing documentation, shipped XML documentation, and source string literals contain no internal identifiers.
/// </summary>
public sealed partial class InternalReferencesTests
{
    private static readonly string[] ShippedAssemblies =
    [
        "Graft.Protocol",
        "Graft.Core",
        "Graft.Docs",
        "Graft.Docs.Skia",
        "Graft.TestUtilities",
        "Graft.Instrumentation.Analyzer",
        "Graft.Instrumentation",
        "Graft.Instrumentation.Wpf",
    ];

    /// <summary>
    /// Verifies that each internal identifier pattern matches its own category.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Representative strings containing each internal identifier format.
    ///
    /// Steps:
    /// - Call <see cref="InternalReferences.Find"/> on each sample text.
    ///
    /// Expected:
    /// - Each sample produces exactly the expected pattern name and matched text.
    /// </remarks>
    /// <param name="text">Input text to inspect.</param>
    /// <param name="pattern">Expected pattern identifier.</param>
    /// <param name="matched">Expected matched substring.</param>
    [Theory]
    [InlineData("See §11 for details.", "section", "§")]
    [InlineData("Matches design 12.", "design", "design 12")]
    [InlineData("Tracked in project.md.", "design", "project.md")]
    [InlineData("Decided in Q145.", "decision", "Q145")]
    [InlineData("Added in Phase 27.", "phase", "Phase 27")]
    [InlineData("Covers gap F08.", "gap", "F08")]
    [InlineData("Fixed in #439.", "issue", "#439")]
    [InlineData("Covered by Launch_ValidApp_Connects.", "test-name", "Launch_ValidApp_Connects")]
    public void Find_InternalIdentifier_MatchesExpectedPattern(string text, string pattern, string matched)
    {
        IReadOnlyList<(string Pattern, string Text)> hits = InternalReferences.Find(text);

        Assert.Single(hits);
        Assert.Equal((pattern, matched), hits[0]);
    }

    /// <summary>
    /// Verifies that public technical strings do not trigger internal identifier false positives.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Representative strings containing CSS colors, environment constants, WPF template parts, and RFC references.
    ///
    /// Steps:
    /// - Call <see cref="InternalReferences.Find"/> on each string.
    ///
    /// Expected:
    /// - No internal identifiers are reported.
    /// </remarks>
    /// <param name="text">Benign input text.</param>
    [Theory]
    [InlineData("RFC 7515 §2")]
    [InlineData("background: #111; color: #333;")]
    [InlineData("GRAFT_CONNECT_TOKEN")]
    [InlineData("PART_EditableTextBox")]
    [InlineData("C# and #include")]
    [InlineData("v0.1.0 on net8.0-windows")]
    public void Find_PublicText_ReturnsEmpty(string text)
    {
        Assert.Empty(InternalReferences.Find(text));
    }

    /// <summary>
    /// Verifies that every matrix ID in <c>docs/competitive-gap.md</c> is covered by the gap pattern.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/competitive-gap.md</c> exists under the repository root.
    ///
    /// Steps:
    /// - Extract all matrix IDs from Markdown table rows and test each with <see cref="InternalReferences.IsGapId"/>.
    ///
    /// Expected:
    /// - At least one ID is extracted and every ID matches in full.
    /// </remarks>
    [Fact]
    public void GapPattern_EveryIdInCompetitiveGap_MatchesInFull()
    {
        string[] ids =
        [
            .. File.ReadAllLines(ReferencePages.RepositoryFile("docs/competitive-gap.md"))
                .Select(line => GapRow().Match(line))
                .Where(match => match.Success)
                .Select(match => match.Groups["id"].Value)
                .Distinct(StringComparer.Ordinal),
        ];

        Assert.NotEmpty(ids);
        string[] unmatched = [.. ids.Where(id => !InternalReferences.IsGapId(id))];
        Assert.True(unmatched.Length == 0, "Unmatched gap IDs: " + string.Join(", ", unmatched));
    }

    /// <summary>
    /// Verifies that string literals under <c>src/</c> contain no internal identifiers in both standard and <c>GRAFT_TEST</c> builds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All <c>.cs</c> files under <c>src/</c> excluding <c>bin/</c> and <c>obj/</c>.
    ///
    /// Steps:
    /// - Parse each file with Roslyn using both <see cref="CSharpParseOptions.Default"/> and <c>GRAFT_TEST</c>.
    /// - Scan all string literal and interpolated text tokens with <see cref="InternalReferences.Find"/>.
    ///
    /// Expected:
    /// - Zero syntax errors and zero internal identifiers in either parse configuration.
    /// </remarks>
    [Fact]
    public void SourceStrings_WithAndWithoutGraftTest_HoldNoInternalIdentifier()
    {
        CSharpParseOptions[] modes = [CSharpParseOptions.Default, CSharpParseOptions.Default.WithPreprocessorSymbols("GRAFT_TEST")];
        var violations = new HashSet<string>(StringComparer.Ordinal);
        int tokenCount = 0;

        foreach ((string relative, string fullPath) in SourceFiles("src"))
        {
            string source = File.ReadAllText(fullPath);
            foreach (CSharpParseOptions options in modes)
            {
                SyntaxTree tree = CSharpSyntaxTree.ParseText(source, options);
                Assert.False(tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), $"Syntax error in {relative}.");

                SyntaxNode root = tree.GetRoot();
                foreach (SyntaxToken token in root.DescendantTokens())
                {
                    if (!IsStringText(token) || token.Parent is InterpolationFormatClauseSyntax)
                    {
                        continue;
                    }

                    tokenCount++;
                    int line = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    foreach ((string pattern, string matched) in InternalReferences.Find(token.ValueText))
                    {
                        violations.Add($"{relative}:{line}: {pattern} '{matched}'");
                    }
                }
            }
        }

        Assert.True(tokenCount > 0, "No string tokens were found under src/.");
        Assert.True(
            violations.Count == 0,
            violations.Count + " internal identifiers in src/ strings:" + Environment.NewLine + string.Join(Environment.NewLine, violations)
        );
    }

    /// <summary>
    /// Verifies that XML documentation files for all shipped libraries contain no internal identifiers.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Library XML documentation files are copied to the test output directory.
    ///
    /// Steps:
    /// - Load each assembly XML file and scan every <c>member</c> entry with <see cref="InternalReferences.FindInMembers"/>.
    ///
    /// Expected:
    /// - Each XML file contains documented members and zero internal identifiers.
    /// </remarks>
    [Fact]
    public void XmlDocumentation_AllShippedAssemblies_HoldNoInternalIdentifier()
    {
        var violations = new List<string>();
        foreach (string assembly in ShippedAssemblies)
        {
            IReadOnlyList<(string Name, string Text)> members = InternalReferences.DocumentedMembers(assembly);
            Assert.NotEmpty(members);
            violations.AddRange(InternalReferences.FindInMembers(members).Select(hit => $"{assembly}.xml: {hit}"));
        }

        Assert.True(
            violations.Count == 0,
            violations.Count + " internal identifiers in XML docs:" + Environment.NewLine + string.Join(Environment.NewLine, violations)
        );
    }

    /// <summary>
    /// Verifies that root <c>README.md</c> and English/Japanese guide pages contain no internal identifiers, box-drawing diagrams, internal doc links, or broken images.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Root <c>README.md</c>, English pages under <c>docs/guide/</c>, and Japanese pages under <c>website/i18n/ja/docusaurus-plugin-content-docs/current/</c> exist.
    ///
    /// Steps:
    /// - Read each page and scan for internal IDs, box-drawing characters, internal doc links, and local image assets.
    ///
    /// Expected:
    /// - Zero violations across root <c>README.md</c>, <c>docs/guide/</c>, and <c>website/i18n/ja/docusaurus-plugin-content-docs/current/</c>.
    /// </remarks>
    [Fact]
    public void GuidePages_ContentAndAssets_AreClean()
    {
        IReadOnlyList<string> guidePages = ReferencePages.PagesUnder("docs/guide");
        IReadOnlyList<string> jaPages = ReferencePages.PagesUnder("website/i18n/ja/docusaurus-plugin-content-docs/current");
        Assert.NotEmpty(guidePages);
        Assert.NotEmpty(jaPages);
        string[] pages = ["README.md", .. guidePages, .. jaPages];

        var violations = new List<string>();
        foreach (string page in pages)
        {
            string[] lines = ReferencePages.ReadLines(ReferencePages.RepositoryFile(page));
            for (int i = 0; i < lines.Length; i++)
            {
                foreach ((string pattern, string matched) in InternalReferences.Find(lines[i]))
                {
                    violations.Add($"{page}:{i + 1}: {pattern} '{matched}'");
                }
            }

            foreach (int lineNo in InternalReferences.FindBoxDrawingLines(lines))
            {
                violations.Add($"{page}:{lineNo}: contains box-drawing characters (use Mermaid instead).");
            }

            foreach (string link in InternalReferences.FindInternalDocLinks(lines))
            {
                violations.Add($"{page}: internal doc link ({link}).");
            }

            violations.AddRange(InternalReferences.ValidateImageLinks(page));
        }

        Assert.True(
            violations.Count == 0,
            violations.Count + " guide hygiene issues:" + Environment.NewLine + string.Join(Environment.NewLine, violations)
        );
    }

    /// <summary>
    /// Verifies that all four Explanation pages exist and legacy caller notes are retired.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Documentation migration has completed under <c>docs/guide/</c>.
    ///
    /// Steps:
    /// - Count Markdown files under <c>docs/guide/explanation</c> and check that <c>docs/graft-core.md</c> and <c>docs/graft-msbuild.md</c> do not exist.
    ///
    /// Expected:
    /// - Exactly 4 Explanation pages exist and neither legacy file remains on disk.
    /// </remarks>
    [Fact]
    public void DocumentationLayout_ExplanationPagesAndLegacyRetirement_MatchContract()
    {
        IReadOnlyList<string> explanationPages = ReferencePages.PagesUnder("docs/guide/explanation");
        Assert.Equal(4, explanationPages.Count);
        Assert.False(File.Exists(ReferencePages.RepositoryFile("docs/graft-core.md")));
        Assert.False(File.Exists(ReferencePages.RepositoryFile("docs/graft-msbuild.md")));
    }

    /// <summary>
    /// Verifies that Japanese translations match the hand-authored English user guide pages 1-to-1 and exclude auto-generated C# API pages.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - English pages exist under <c>docs/guide/</c> and Japanese pages exist under <c>website/i18n/ja/docusaurus-plugin-content-docs/current/</c>.
    ///
    /// Steps:
    /// - Strip each folder prefix from the enumerated Markdown paths.
    /// - Exclude <see cref="Graft.ApiDocGenerator.ApiDocGenerator.GeneratedRelativePaths"/> from the expected Japanese set and compare the two sets.
    ///
    /// Expected:
    /// - 26 English pages exist, exactly 22 hand-authored Japanese pages exist, zero translations are missing, and none of the 4 auto-generated C# API pages have Japanese overrides.
    /// </remarks>
    [Fact]
    public void JapaneseLocale_PageSet_MatchesEnglishGuide()
    {
        const string enPrefix = "docs/guide/";
        const string jaPrefix = "website/i18n/ja/docusaurus-plugin-content-docs/current/";

        var generatedRelative = Graft
            .ApiDocGenerator.ApiDocGenerator.GeneratedRelativePaths.Select(path => path[enPrefix.Length..])
            .ToHashSet(StringComparer.Ordinal);
        var enRelative = ReferencePages.PagesUnder("docs/guide").Select(path => path[enPrefix.Length..]).ToHashSet(StringComparer.Ordinal);
        var expectedJa = enRelative.Except(generatedRelative, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var jaRelative = ReferencePages
            .PagesUnder("website/i18n/ja/docusaurus-plugin-content-docs/current")
            .Select(path => path[jaPrefix.Length..])
            .ToHashSet(StringComparer.Ordinal);

        string[] missingInJa = [.. expectedJa.Except(jaRelative, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string[] extraInJa = [.. jaRelative.Except(expectedJa, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        Assert.Equal(26, enRelative.Count);
        Assert.Equal(22, expectedJa.Count);
        Assert.True(missingInJa.Length == 0, "Missing Japanese translations: " + string.Join(", ", missingInJa));
        Assert.True(extraInJa.Length == 0, "Extra Japanese pages (including auto-generated API overrides): " + string.Join(", ", extraInJa));
    }

    private static IEnumerable<(string Relative, string FullPath)> SourceFiles(string folder)
    {
        string root = ReferencePages.RepositoryFile(folder);
        return Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => (Relative: folder + "/" + Path.GetRelativePath(root, file).Replace('\\', '/'), FullPath: file))
            .Where(item => !item.Relative.Split('/').Any(part => part is "bin" or "obj"));
    }

    private static bool IsStringText(SyntaxToken token) =>
        token.Kind()
            is SyntaxKind.StringLiteralToken
                or SyntaxKind.Utf8StringLiteralToken
                or SyntaxKind.SingleLineRawStringLiteralToken
                or SyntaxKind.MultiLineRawStringLiteralToken
                or SyntaxKind.Utf8SingleLineRawStringLiteralToken
                or SyntaxKind.Utf8MultiLineRawStringLiteralToken
                or SyntaxKind.InterpolatedStringTextToken;

    [GeneratedRegex(@"^\|\s*(?<id>[A-Z]\d{2})\s*\|")]
    private static partial Regex GapRow();
}
