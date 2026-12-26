using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace Graft.Guide.Tests;

/// <summary>
/// Reads user documentation pages and inspects public assembly metadata so tests can verify reference coverage.
/// </summary>
internal static partial class ReferencePages
{
    private static readonly Lazy<string> Root = new(FindRepositoryRoot);

    /// <summary>
    /// Gets the full path of the repository root directory containing <c>Graft.slnx</c>.
    /// </summary>
    public static string RepositoryRoot => Root.Value;

    /// <summary>
    /// Resolves a repository-relative path against <see cref="RepositoryRoot"/>.
    /// </summary>
    /// <param name="relativePath">Path relative to the repository root.</param>
    /// <returns>The full filesystem path.</returns>
    public static string RepositoryFile(string relativePath) => Path.Combine(Root.Value, relativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Returns all Markdown files under a repository-relative folder in ordinal order.
    /// </summary>
    /// <param name="relativeFolder">Folder relative to the repository root.</param>
    /// <returns>Repository-relative paths using forward slashes.</returns>
    public static IReadOnlyList<string> PagesUnder(string relativeFolder)
    {
        string folder = RepositoryFile(relativeFolder);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        string normalized = relativeFolder.TrimEnd('/').Replace('\\', '/');
        return
        [
            .. Directory
                .EnumerateFiles(folder, "*.md", SearchOption.AllDirectories)
                .Select(file => normalized + "/" + Path.GetRelativePath(folder, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Returns names that do not appear as whole words in inline code spans or fenced code blocks of a Markdown page.
    /// </summary>
    /// <param name="relativePage">Page path relative to the repository root.</param>
    /// <param name="names">Names to look for.</param>
    /// <returns>One diagnostic line per missing name.</returns>
    public static IReadOnlyList<string> FindMissing(string relativePage, IEnumerable<string> names)
    {
        string[] wanted = [.. names.Distinct(StringComparer.Ordinal)];
        string path = RepositoryFile(relativePage);
        if (!File.Exists(path))
        {
            return [$"{relativePage}: the page does not exist", .. wanted.Select(name => $"{relativePage}: {name}")];
        }

        IReadOnlyList<string> code = CodeOf(ReadLines(path));
        return [.. wanted.Where(name => !code.Any(text => HoldsWord(text, name))).Select(name => $"{relativePage}: {name}")];
    }

    /// <summary>
    /// Returns names that do not appear as an entire inline code span on a Markdown page.
    /// </summary>
    /// <param name="relativePage">Page path relative to the repository root.</param>
    /// <param name="names">Exact inline code span values to look for.</param>
    /// <returns>One diagnostic line per missing name.</returns>
    public static IReadOnlyList<string> FindMissingOnPage(string relativePage, IEnumerable<string> names)
    {
        string[] wanted = [.. names.Distinct(StringComparer.Ordinal)];
        string path = RepositoryFile(relativePage);
        if (!File.Exists(path))
        {
            return [$"{relativePage}: the page does not exist", .. wanted.Select(name => $"{relativePage}: {name}")];
        }

        HashSet<string> spans = SectionSpans(ReadLines(path), 0, section: null);
        return [.. wanted.Where(name => !spans.Contains(name)).Select(name => $"{relativePage}: {name}")];
    }

    /// <summary>
    /// Returns names that do not appear inside their matching heading section of a Markdown page.
    /// </summary>
    /// <param name="relativePage">Page path relative to the repository root.</param>
    /// <param name="level">Heading level to match.</param>
    /// <param name="namesBySection">Expected inline code spans keyed by the section heading code span.</param>
    /// <returns>One diagnostic line per missing name or missing section.</returns>
    public static IReadOnlyList<string> FindMissingInSections(
        string relativePage,
        int level,
        IReadOnlyDictionary<string, IReadOnlyList<string>> namesBySection
    )
    {
        string path = RepositoryFile(relativePage);
        if (!File.Exists(path))
        {
            return
            [
                $"{relativePage}: the page does not exist",
                .. namesBySection.SelectMany(kv => kv.Value.Select(name => $"{relativePage}: {kv.Key}: {name}")),
            ];
        }

        string[] lines = ReadLines(path);
        var missing = new List<string>();
        foreach ((string section, IReadOnlyList<string> names) in namesBySection)
        {
            HashSet<string> spans = SectionSpans(lines, level, section);
            if (spans.Count == 0)
            {
                missing.Add($"{relativePage}: no level-{level} heading holds `{section}`, or its section has no code spans");
            }

            missing.AddRange(names.Where(name => !spans.Contains(name)).Select(name => $"{relativePage}: {section}: {name}"));
        }

        return missing;
    }

    /// <summary>
    /// Returns exported top-level type names from an assembly, stripping generic arity suffixes.
    /// </summary>
    /// <param name="assembly">Assembly to inspect.</param>
    /// <param name="filter">Optional predicate to restrict types.</param>
    /// <returns>Distinct sorted type names.</returns>
    public static IReadOnlyList<string> ExportedTypeNames(Assembly assembly, Func<Type, bool>? filter = null) =>
        [
            .. assembly
                .GetExportedTypes()
                .Where(type => type.DeclaringType is null && (filter is null || filter(type)))
                .Select(type => type.Name.Split('`')[0])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>
    /// Returns public non-special-name methods declared directly by <paramref name="type"/>.
    /// </summary>
    /// <param name="type">Type to inspect.</param>
    /// <returns>Distinct sorted method names.</returns>
    public static IReadOnlyList<string> DeclaredMethodNames(Type type) =>
        [
            .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method =>
                    !method.IsSpecialName
                    && !method.IsDefined(typeof(CompilerGeneratedAttribute))
                    && method.GetBaseDefinition().DeclaringType != typeof(object)
                )
                .Select(method => method.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>
    /// Returns public properties declared directly by <paramref name="type"/>.
    /// </summary>
    /// <param name="type">Type to inspect.</param>
    /// <returns>Distinct sorted property names.</returns>
    public static IReadOnlyList<string> DeclaredPropertyNames(Type type) =>
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(property => !property.IsSpecialName && !property.IsDefined(typeof(CompilerGeneratedAttribute)))
                .Select(property => property.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>
    /// Returns all public literal string constants declared on <paramref name="type"/>.
    /// </summary>
    /// <param name="type">Static or class type holding constants.</param>
    /// <returns>Pairs of field name and constant string value sorted by name.</returns>
    public static IReadOnlyList<(string Name, string Value)> PublicStringConstants(Type type) =>
        [
            .. type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(field => field.IsLiteral && !field.IsInitOnly && field.FieldType == typeof(string))
                .Select(field => (field.Name, (string)field.GetRawConstantValue()!))
                .OrderBy(pair => pair.Name, StringComparer.Ordinal),
        ];

    /// <summary>
    /// Returns all MCP tool names declared with <see cref="McpServerToolAttribute"/> in an assembly.
    /// </summary>
    /// <param name="mcpAssembly">The <c>Graft.McpServer</c> assembly.</param>
    /// <returns>Distinct sorted MCP tool names.</returns>
    public static IReadOnlyList<string> McpToolNames(Assembly mcpAssembly) =>
        [
            .. mcpAssembly
                .GetExportedTypes()
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .SelectMany(method => method.GetCustomAttributes<McpServerToolAttribute>())
                .Where(attr => !string.IsNullOrWhiteSpace(attr.Name))
                .Select(attr => attr.Name!)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>
    /// Reads a file's contents normalized to LF line endings.
    /// </summary>
    /// <param name="fullPath">Absolute path to read.</param>
    /// <returns>Array of lines.</returns>
    internal static string[] ReadLines(string fullPath) => File.ReadAllText(fullPath).ReplaceLineEndings("\n").Split('\n');

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Graft.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' contains Graft.slnx.");
    }

    private static List<string> CodeOf(string[] lines)
    {
        var code = new List<string>();
        string? fence = null;
        foreach (string line in lines)
        {
            string trimmed = line.TrimStart();
            if (fence is not null)
            {
                if (IsClosingFence(trimmed, fence))
                {
                    fence = null;
                }
                else
                {
                    code.Add(line);
                }

                continue;
            }

            Match open = FenceOpen().Match(trimmed);
            if (open.Success)
            {
                fence = open.Groups["fence"].Value;
                continue;
            }

            code.AddRange(CodeSpan().Matches(line).Select(match => match.Groups["code"].Value));
        }

        return code;
    }

    private static HashSet<string> SectionSpans(string[] lines, int level, string? section)
    {
        var spans = new HashSet<string>(StringComparer.Ordinal);
        bool inSection = section is null;
        string? fence = null;
        foreach (string line in lines)
        {
            string trimmed = line.TrimStart();
            if (fence is not null)
            {
                if (IsClosingFence(trimmed, fence))
                {
                    fence = null;
                }

                continue;
            }

            Match open = FenceOpen().Match(trimmed);
            if (open.Success)
            {
                fence = open.Groups["fence"].Value;
                continue;
            }

            int heading = line.TakeWhile(c => c == '#').Count();
            if (section is not null && heading > 0 && heading <= level && line.Length > heading && line[heading] == ' ')
            {
                inSection = heading == level && CodeSpan().Matches(line).Any(match => match.Groups["code"].Value == section);
                continue;
            }

            if (inSection)
            {
                spans.UnionWith(CodeSpan().Matches(line).Select(match => match.Groups["code"].Value));
            }
        }

        return spans;
    }

    private static bool IsClosingFence(string trimmedLine, string fence) => trimmedLine.Length >= fence.Length && trimmedLine.All(c => c == fence[0]);

    private static bool HoldsWord(string text, string name)
    {
        for (int at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            int end = at + name.Length;
            if ((at == 0 || !IsNameCharacter(text[at - 1])) && (end == text.Length || !IsNameCharacter(text[end])))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.';

    [GeneratedRegex("^(?<fence>`{3,}|~{3,})")]
    private static partial Regex FenceOpen();

    [GeneratedRegex("(?<!`)(?<ticks>`+)(?!`)(?<code>.+?)(?<!`)\\k<ticks>(?!`)")]
    private static partial Regex CodeSpan();
}
