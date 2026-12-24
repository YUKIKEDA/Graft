using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

public sealed class McpHostSmokeTests
{
    /// <summary>
    /// Stdio MCP client can list graft_ping from the Graft.McpServer host.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output (project reference)
    ///
    /// Steps:
    /// - Start StdioClientTransport with dotnet exec on Graft.McpServer.dll
    /// - ListToolsAsync
    /// - CallToolAsync graft_ping
    ///
    /// Expected:
    /// - Tools include graft_ping
    /// - Result text contains "Graft.McpServer"
    /// </remarks>
    [Fact]
    public async Task ListTools_AndPing_Succeed()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
            }
        );

        await using var client = await McpClient.CreateAsync(transport);

        var tools = await client.ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "graft_ping");
        Assert.Contains(tools, t => t.Name == "graft_get_tree");
        Assert.Contains(tools, t => t.Name == "graft_run_scenario");
        Assert.Contains(tools, t => t.Name == "graft_activate_window");
        Assert.Contains(tools, t => t.Name == "graft_resize_window");
        Assert.Contains(tools, t => t.Name == "graft_move_window");
        Assert.Contains(tools, t => t.Name == "graft_set_window_state");
        Assert.Contains(tools, t => t.Name == "graft_get_dialog_arms");
        Assert.Contains(tools, t => t.Name == "graft_get_diagnostics");
        Assert.Contains(tools, t => t.Name == "graft_set_fixed_time");
        Assert.Contains(tools, t => t.Name == "graft_advance_time");
        Assert.Contains(tools, t => t.Name == "graft_get_cell_text");
        Assert.Contains(tools, t => t.Name == "graft_set_cell_value");
        Assert.Contains(tools, t => t.Name == "graft_select_cell");
        Assert.Contains(tools, t => t.Name == "graft_select_row");
        Assert.Contains(tools, t => t.Name == "graft_expect_cell_text");

        var invokeTool = tools.Single(t => t.Name == "graft_invoke");
        var invokeSchemaText = invokeTool.JsonSchema.GetRawText();
        Assert.Contains("\"hasText\"", invokeSchemaText, StringComparison.Ordinal);
        Assert.Contains("\"descendant\"", invokeSchemaText, StringComparison.Ordinal);

        var getCellTool = tools.Single(t => t.Name == "graft_get_cell_text");
        var getCellSchemaText = getCellTool.JsonSchema.GetRawText();
        Assert.Contains("\"rowWhere\"", getCellSchemaText, StringComparison.Ordinal);

        var selectRowTool = tools.Single(t => t.Name == "graft_select_row");
        var selectRowSchemaText = selectRowTool.JsonSchema.GetRawText();
        Assert.Contains("\"match\"", selectRowSchemaText, StringComparison.Ordinal);

        var result = await client.CallToolAsync("graft_ping", new Dictionary<string, object?>(), cancellationToken: CancellationToken.None);

        var text = string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.Contains("Graft.McpServer", text, StringComparison.Ordinal);
        Assert.Contains("\"ok\":true", text, StringComparison.Ordinal);
    }
}
