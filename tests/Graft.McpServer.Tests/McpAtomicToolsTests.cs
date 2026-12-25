using System.Text.Json;
using Graft.McpServer.Security;
using Graft.TestSupport;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

[Collection(McpUiCollection.Name)]
public sealed class McpAtomicToolsTests
{
    /// <summary>
    /// MCP atomic tools launch SampleWpfApp, click SampleButton, expect StatusText, then dispose.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    /// - SampleWpfApp.csproj can build with GraftTest
    ///
    /// Steps:
    /// - graft_launch → graft_invoke(SampleButton) → graft_expect_name(StatusText, Clicked 1) → graft_dispose
    ///
    /// Expected:
    /// - Each CallToolResult IsError is false and ok=true
    /// </remarks>
    [Fact]
    [Trait("Category", "UI")]
    public async Task Launch_Invoke_Expect_Dispose_Succeeds()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);

        var tools = await client.ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "graft_launch");
        Assert.Contains(tools, t => t.Name == "graft_invoke");
        Assert.Contains(tools, t => t.Name == "graft_right_click");
        Assert.Contains(tools, t => t.Name == "graft_set_value");
        Assert.Contains(tools, t => t.Name == "graft_toggle");
        Assert.Contains(tools, t => t.Name == "graft_send_keys");
        Assert.Contains(tools, t => t.Name == "graft_type_human");
        Assert.Contains(tools, t => t.Name == "graft_press_keys");
        Assert.Contains(tools, t => t.Name == "graft_paste");
        Assert.Contains(tools, t => t.Name == "graft_screenshot");
        Assert.Contains(tools, t => t.Name == "graft_expect_name");
        Assert.Contains(tools, t => t.Name == "graft_expect_checked");
        Assert.Contains(tools, t => t.Name == "graft_get_cell_text");
        Assert.Contains(tools, t => t.Name == "graft_set_cell_value");
        Assert.Contains(tools, t => t.Name == "graft_expect_cell_text");
        Assert.Contains(tools, t => t.Name == "graft_arm_open_file");
        Assert.Contains(tools, t => t.Name == "graft_arm_open_file_cancel");
        Assert.Contains(tools, t => t.Name == "graft_arm_save_file");
        Assert.Contains(tools, t => t.Name == "graft_arm_save_file_cancel");
        Assert.Contains(tools, t => t.Name == "graft_arm_open_folder");
        Assert.Contains(tools, t => t.Name == "graft_arm_open_folder_cancel");
        Assert.Contains(tools, t => t.Name == "graft_arm_message_box");
        Assert.Contains(tools, t => t.Name == "graft_dispose");

        var appPath = SampleWpfAppLocator.ResolveProjectPath();

        await AssertOkAsync(
            client,
            "graft_launch",
            new Dictionary<string, object?>
            {
                ["appPath"] = appPath,
                ["configuration"] = "GraftTest",
                ["timeoutSeconds"] = 60,
            }
        );

        await AssertOkAsync(client, "graft_invoke", new Dictionary<string, object?> { ["automationId"] = "AddRowButton" });

        await AssertOkAsync(
            client,
            "graft_expect_name",
            new Dictionary<string, object?> { ["automationId"] = "StatusText", ["name"] = "RowAdded:49" }
        );

        await AssertOkAsync(client, "graft_dispose", new Dictionary<string, object?>());
    }

    /// <summary>
    /// graft_invoke accepts a nested target name and control type.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    /// - SampleWpfApp.csproj can build with GraftTest
    /// - SampleButton exposes the accessible name SampleClickMe
    ///
    /// Steps:
    /// - graft_launch → graft_invoke(target name SampleClickMe) → graft_expect_name(StatusText, Clicked 1) → graft_dispose
    ///
    /// Expected:
    /// - Each CallToolResult IsError is false and ok=true
    /// </remarks>
    [Fact]
    [Trait("Category", "UI")]
    public async Task Launch_InvokeByName_Expect_Dispose_Succeeds()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var appPath = SampleWpfAppLocator.ResolveProjectPath();

        await AssertOkAsync(
            client,
            "graft_launch",
            new Dictionary<string, object?>
            {
                ["appPath"] = appPath,
                ["configuration"] = "GraftTest",
                ["timeoutSeconds"] = 60,
            }
        );

        await AssertOkAsync(
            client,
            "graft_invoke",
            new Dictionary<string, object?>
            {
                ["target"] = new Dictionary<string, object?> { ["name"] = "Add Row", ["controlType"] = "Button" },
            }
        );

        await AssertOkAsync(
            client,
            "graft_expect_name",
            new Dictionary<string, object?> { ["automationId"] = "StatusText", ["name"] = "RowAdded:49" }
        );

        await AssertOkAsync(client, "graft_dispose", new Dictionary<string, object?>());
    }

    /// <summary>
    /// graft_invoke without launch returns IsError.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh MCP server with no session
    ///
    /// Steps:
    /// - Call graft_invoke
    ///
    /// Expected:
    /// - IsError true; message mentions no open session
    /// </remarks>
    [Fact]
    public async Task Invoke_WithoutLaunch_ReturnsError()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var result = await client.CallToolAsync(
            "graft_invoke",
            new Dictionary<string, object?> { ["automationId"] = "SampleButton" },
            cancellationToken: CancellationToken.None
        );

        Assert.True(result.IsError);
        var text = GetText(result);
        Assert.Contains("No open session", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Verifies that all five human-paced mouse MCP tools are registered without launching a WPF app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport and call ListToolsAsync
    ///
    /// Expected:
    /// - graft_move_human, graft_click_human, graft_double_click_human, graft_drag_human, and graft_wheel_human are registered
    /// </remarks>
    [Fact]
    public async Task ListTools_RegistersHumanMouseTools()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        Assert.Contains(tools, t => t.Name == "graft_move_human");
        Assert.Contains(tools, t => t.Name == "graft_click_human");
        Assert.Contains(tools, t => t.Name == "graft_double_click_human");
        Assert.Contains(tools, t => t.Name == "graft_drag_human");
        Assert.Contains(tools, t => t.Name == "graft_wheel_human");
    }

    /// <summary>
    /// Verifies that graft_wait_for_stable is registered without launching a WPF app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport and call ListToolsAsync
    ///
    /// Expected:
    /// - graft_wait_for_stable is listed
    /// </remarks>
    [Fact]
    public async Task ListTools_RegistersWaitForStableTool()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        Assert.Contains(tools, t => t.Name == "graft_wait_for_stable");
    }

    /// <summary>
    /// Verifies that graft_highlight and graft_clear_highlight are registered without launching a WPF app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport and call ListToolsAsync
    ///
    /// Expected:
    /// - graft_highlight and graft_clear_highlight are listed
    /// </remarks>
    [Fact]
    public async Task ListTools_RegistersOverlayTools()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        Assert.Contains(tools, t => t.Name == "graft_highlight");
        Assert.Contains(tools, t => t.Name == "graft_clear_highlight");
    }

    /// <summary>
    /// Verifies that graft_drop_files is registered without launching a WPF app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport and call ListToolsAsync
    ///
    /// Expected:
    /// - graft_drop_files is listed
    /// </remarks>
    [Fact]
    public async Task ListTools_RegistersDropFilesTool()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        Assert.Contains(tools, t => t.Name == "graft_drop_files");
    }

    /// <summary>
    /// Verifies that graft_launch exposes optional gracefulShutdown and shutdownTimeoutSeconds schema parameters.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport, call ListToolsAsync, and inspect the graft_launch input schema
    ///
    /// Expected:
    /// - graft_launch schema includes gracefulShutdown and shutdownTimeoutSeconds properties and does not list them as required
    /// </remarks>
    [Fact]
    public async Task ListTools_LaunchExposesGracefulShutdownParameters()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();
        var launch = Assert.Single(tools, t => t.Name == "graft_launch");
        var properties = launch.JsonSchema.GetProperty("properties");

        Assert.True(properties.TryGetProperty("gracefulShutdown", out _));
        Assert.True(properties.TryGetProperty("shutdownTimeoutSeconds", out _));
        if (launch.JsonSchema.TryGetProperty("required", out var required))
        {
            var requiredNames = required.EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.DoesNotContain("gracefulShutdown", requiredNames);
            Assert.DoesNotContain("shutdownTimeoutSeconds", requiredNames);
        }
    }

    /// <summary>
    /// Verifies that graft_drag and graft_drag_human expose optional button, modifiers, origin, and offset schema parameters.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll is built next to the test output
    ///
    /// Steps:
    /// - Connect over stdio transport, call ListToolsAsync, and inspect graft_drag and graft_drag_human input schemas
    ///
    /// Expected:
    /// - Both schemas expose button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, and toOffsetY as optional properties
    /// </remarks>
    [Fact]
    public async Task ListTools_DragToolsExposeExtendedParameters()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    [McpPathPolicy.AllowedRootsEnvironmentVariable] = SampleWpfAppLocator.ResolveRepoRoot(),
                },
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();

        foreach (var toolName in new[] { "graft_drag", "graft_drag_human" })
        {
            var tool = Assert.Single(tools, t => t.Name == toolName);
            var properties = tool.JsonSchema.GetProperty("properties");
            var expectedOptional = new[]
            {
                "toAutomationId",
                "to",
                "button",
                "modifiers",
                "origin",
                "fromOffsetX",
                "fromOffsetY",
                "toOffsetX",
                "toOffsetY",
            };
            foreach (var name in expectedOptional)
            {
                Assert.True(properties.TryGetProperty(name, out _), $"{toolName} missing schema property '{name}'.");
            }

            if (tool.JsonSchema.TryGetProperty("required", out var required))
            {
                var requiredNames = required.EnumerateArray().Select(e => e.GetString()).ToArray();
                foreach (var name in expectedOptional)
                {
                    Assert.DoesNotContain(name, requiredNames);
                }
            }
        }
    }

    private static async Task AssertOkAsync(McpClient client, string toolName, IReadOnlyDictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(toolName, args, cancellationToken: CancellationToken.None);
        Assert.False(result.IsError, GetText(result));
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
