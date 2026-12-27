using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Graft.Guide.Tests;

/// <summary>
/// Detects internal repository identifiers, box-drawing diagrams, internal doc links, and broken static image assets.
/// </summary>
internal static partial class InternalReferences
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly string[] InternalDocTargets =
    [
        "docs/design.md",
        "design.md",
        "docs/roadmap.md",
        "roadmap.md",
        "docs/conventions.md",
        "conventions.md",
        "docs/competitive-gap.md",
        "competitive-gap.md",
        "docs/language.md",
        "language.md",
        "docs/graft-core.md",
        "graft-core.md",
        "docs/graft-msbuild.md",
        "graft-msbuild.md",
        ".agents/",
    ];

    /// <summary>
    /// Returns every internal identifier found in <paramref name="text"/>.
    /// </summary>
    /// <param name="text">Text intended for users.</param>
    /// <returns>Pairs of pattern name and matched substring.</returns>
    public static IReadOnlyList<(string Pattern, string Text)> Find(string text)
    {
        (string Name, Regex Pattern)[] patterns =
        [
            ("section", Section()),
            ("design", DesignReference()),
            ("decision", DecisionId()),
            ("phase", PhaseLabel()),
            ("gap", GapId()),
            ("issue", IssueNumber()),
            ("test-name", TestName()),
        ];

        return [.. patterns.SelectMany(entry => entry.Pattern.Matches(text).Select(match => (entry.Name, match.Value)))];
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="id"/> matches the competitive-gap matrix ID pattern in full.
    /// </summary>
    /// <param name="id">Matrix ID such as <c>F08</c> or <c>W12</c>.</param>
    /// <returns><see langword="true"/> for a full match.</returns>
    public static bool IsGapId(string id)
    {
        Match match = GapId().Match(id);
        return match.Success && match.Length == id.Length;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> matches the xUnit test naming pattern in full.
    /// </summary>
    /// <param name="name">Test method name.</param>
    /// <returns><see langword="true"/> for a full match.</returns>
    public static bool IsTestName(string name)
    {
        Match match = TestName().Match(name);
        return match.Success && match.Length == name.Length;
    }

    /// <summary>
    /// Reads XML documentation members from a shipped assembly XML file in the test output directory.
    /// </summary>
    /// <param name="assemblyName">Assembly base name, such as <c>Graft.Core</c>.</param>
    /// <returns>Pairs of member ID and collapsed inner text.</returns>
    public static IReadOnlyList<(string Name, string Text)> DocumentedMembers(string assemblyName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, assemblyName + ".xml");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Expected XML documentation file at '{path}'.", path);
        }

        return
        [
            .. XDocument
                .Load(path)
                .Descendants("member")
                .Select(member => ((string?)member.Attribute("name") ?? string.Empty, WhiteSpace().Replace(member.Value, " ").Trim())),
        ];
    }

    /// <summary>
    /// Returns diagnostic lines for any internal identifier present in XML documentation members.
    /// </summary>
    /// <param name="members">Members returned by <see cref="DocumentedMembers"/>.</param>
    /// <returns>Formatted violation messages.</returns>
    public static IReadOnlyList<string> FindInMembers(IReadOnlyList<(string Name, string Text)> members) =>
        [.. members.SelectMany(member => Find(member.Text).Select(hit => $"{member.Name}: {hit.Pattern} '{hit.Text}'"))];

    /// <summary>
    /// Returns line numbers containing Unicode box-drawing characters (<c>U+2500</c> through <c>U+257F</c>).
    /// </summary>
    /// <param name="lines">LF-normalized lines.</param>
    /// <returns>One-based line numbers containing box-drawing art.</returns>
    public static IReadOnlyList<int> FindBoxDrawingLines(string[] lines)
    {
        var found = new List<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Any(c => c is >= '\u2500' and <= '\u257F'))
            {
                found.Add(i + 1);
            }
        }

        return found;
    }

    /// <summary>
    /// Returns Markdown links that target internal repository documents rather than user documentation.
    /// </summary>
    /// <param name="lines">LF-normalized lines.</param>
    /// <returns>Matched link target strings with line numbers.</returns>
    public static IReadOnlyList<string> FindInternalDocLinks(string[] lines)
    {
        var found = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            foreach (Match match in MarkdownLink().Matches(lines[i]))
            {
                string target = match.Groups["target"].Value.Trim();
                if (InternalDocTargets.Any(forbidden => target.Contains(forbidden, StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add($"line {i + 1}: {target}");
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Validates every local Markdown image link on a page and verifies PNG or SVG file headers.
    /// </summary>
    /// <param name="relativePage">Page path relative to the repository root.</param>
    /// <returns>Diagnostic messages for missing files, out-of-assets paths, or invalid headers.</returns>
    public static IReadOnlyList<string> ValidateImageLinks(string relativePage)
    {
        string pagePath = ReferencePages.RepositoryFile(relativePage);
        string pageDir = Path.GetDirectoryName(pagePath)!;
        string assetsRoot = Path.GetFullPath(ReferencePages.RepositoryFile("docs/guide/assets")) + Path.DirectorySeparatorChar;
        string[] lines = ReferencePages.ReadLines(pagePath);
        var problems = new List<string>();

        for (int i = 0; i < lines.Length; i++)
        {
            foreach (Match match in MarkdownImage().Matches(lines[i]))
            {
                string rawTarget = match.Groups["target"].Value.Trim();
                if (
                    rawTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || rawTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                )
                {
                    continue;
                }

                string cleanTarget = rawTarget.Split('#', '?')[0];
                string resolved = Path.GetFullPath(Path.Combine(pageDir, cleanTarget));
                if (!resolved.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add($"{relativePage}:{i + 1}: local image '{rawTarget}' must live under docs/guide/assets/.");
                    continue;
                }

                if (!File.Exists(resolved))
                {
                    problems.Add($"{relativePage}:{i + 1}: image '{rawTarget}' does not exist.");
                    continue;
                }

                string ext = Path.GetExtension(resolved).ToLowerInvariant();
                if (ext == ".png")
                {
                    byte[] header = new byte[PngSignature.Length];
                    using FileStream stream = File.OpenRead(resolved);
                    if (stream.Read(header, 0, header.Length) != PngSignature.Length || !header.SequenceEqual(PngSignature))
                    {
                        problems.Add($"{relativePage}:{i + 1}: '{rawTarget}' does not have a valid PNG header.");
                    }
                }
                else if (ext == ".svg")
                {
                    string content = File.ReadAllText(resolved, Encoding.UTF8);
                    if (!content.Contains("<svg", StringComparison.OrdinalIgnoreCase))
                    {
                        problems.Add($"{relativePage}:{i + 1}: '{rawTarget}' does not contain an <svg> root element.");
                    }
                }
                else
                {
                    problems.Add($"{relativePage}:{i + 1}: unsupported image extension '{ext}' on '{rawTarget}'.");
                }
            }
        }

        return problems;
    }

    [GeneratedRegex(@"(?<!\bRFC \d+ )§", RegexOptions.CultureInvariant)]
    private static partial Regex Section();

    [GeneratedRegex(
        @"\b(?:design\s+\d+|project\.md|docs/design\.md|docs/roadmap\.md|docs/conventions\.md|docs/competitive-gap\.md|docs/language\.md)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
    )]
    private static partial Regex DesignReference();

    [GeneratedRegex(@"\bQ\d{1,3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex DecisionId();

    [GeneratedRegex(@"\bPhase\s+\d+[a-z]?\b", RegexOptions.CultureInvariant)]
    private static partial Regex PhaseLabel();

    [GeneratedRegex(
        @"\b(?:A0[1-8]|C0[1-7]|D0[1-6]|E0[1-4]|F0[1-8]|G(?:0[1-9]|10)|H0[1-3]|K0[1-5]|L0[1-7]|M0[1-8]|P0[1-5]|S0[1-5]|T0[1-4]|U0[1-4]|V0[1-6]|W(?:0[1-9]|1[0-2])|X0[1-4]|Z0[1-3])\b",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex GapId();

    [GeneratedRegex(@"(?<!(?:background|color|solid|fill|stroke)\s*:?\s*)(?<!\w)#[1-9]\d{0,4}(?!\w)", RegexOptions.CultureInvariant)]
    private static partial Regex IssueNumber();

    [GeneratedRegex(@"(?<!\w)(?!PART_[A-Z])(?=[A-Za-z0-9_]*[a-z])[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)+(?!\w)", RegexOptions.CultureInvariant)]
    private static partial Regex TestName();

    [GeneratedRegex(@"!\[[^\]]*\]\((?<target>[^)\s]+)(?:\s+""[^""]*"")?\)")]
    private static partial Regex MarkdownImage();

    [GeneratedRegex(@"(?<!!)\[[^\]]*\]\((?<target>[^)\s]+)(?:\s+""[^""]*"")?\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();
}
