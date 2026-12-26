using System.Reflection;
using Graft.McpServer.Tools;

namespace Graft.Guide.Tests;

/// <summary>
/// Verifies helper behavior in <see cref="ReferencePages"/>.
/// </summary>
public sealed class ReferencePagesHelperTests
{
    /// <summary>
    /// Verifies that <see cref="ReferencePages.FindMissing"/> detects names absent from code spans and fenced blocks.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>docs/guide/README.md</c> exists in the repository.
    ///
    /// Steps:
    /// - Query <see cref="ReferencePages.FindMissing"/> with one present token (<c>Graft.Core</c>) and one fabricated token.
    ///
    /// Expected:
    /// - Only the fabricated token is reported as missing.
    /// </remarks>
    [Fact]
    public void FindMissing_KnownAndUnknownToken_ReportsOnlyUnknown()
    {
        IReadOnlyList<string> missing = ReferencePages.FindMissing("docs/guide/README.md", ["Graft.Core", "NonExistentToken_XYZ"]);

        Assert.Single(missing);
        Assert.Contains("NonExistentToken_XYZ", missing[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that <see cref="ReferencePages.McpToolNames"/> discovers registered MCP tools from <c>Graft.McpServer</c>.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - <c>Graft.McpServer</c> assembly is referenced by this test project.
    ///
    /// Steps:
    /// - Reflect tool names via <see cref="ReferencePages.McpToolNames"/>.
    ///
    /// Expected:
    /// - The returned list is non-empty and includes <c>graft_launch</c>, <c>graft_get_tree</c>, and <c>graft_run_scenario</c>.
    /// </remarks>
    [Fact]
    public void McpToolNames_GraftMcpServer_FindsCoreTools()
    {
        IReadOnlyList<string> tools = ReferencePages.McpToolNames(typeof(GraftAtomicTools).Assembly);

        Assert.NotEmpty(tools);
        Assert.Contains("graft_launch", tools);
        Assert.Contains("graft_get_tree", tools);
        Assert.Contains("graft_run_scenario", tools);
    }
}
