using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Graft.McpServer.Tools;

/// <summary>
/// MCP tool that runs a Graft Scenario JSON document via <see cref="ScenarioRunner"/>.
/// </summary>
[McpServerToolType]
public sealed class GraftRunScenarioTool
{
    private readonly GraftSessionHub _hub;
    private readonly DocsScenarioAnnotationWriter _annotationWriter;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraftRunScenarioTool"/> class.
    /// </summary>
    /// <param name="hub">Process-wide session hub used to serialize scenario runs with atomic sessions.</param>
    /// <param name="annotationRenderer">Optional baked PNG annotation renderer (for example <c>Graft.Docs.Skia.SkiaAnnotationRenderer</c>).</param>
    public GraftRunScenarioTool(GraftSessionHub hub, IAnnotationRenderer? annotationRenderer = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        _hub = hub;
        _annotationWriter = new DocsScenarioAnnotationWriter(annotationRenderer);
    }

    /// <summary>
    /// Parses and runs a Scenario (JSON text or file path).
    /// </summary>
    /// <param name="scenarioJson">Scenario JSON text (exclusive with <paramref name="scenarioPath"/>).</param>
    /// <param name="scenarioPath">Path to a Scenario JSON file (exclusive with <paramref name="scenarioJson"/>).</param>
    /// <param name="appPath">Optional absolute app/csproj path overriding <c>launch.appPath</c>.</param>
    /// <param name="environment">Optional extra environment variables overriding <c>launch.environment</c> case-insensitively. Values are never emitted in logs, failure reports, or tool output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see cref="CallToolResult"/> with JSON text. Failures set <see cref="CallToolResult.IsError"/>
    /// and include <c>code</c> / <c>message</c> / optional <c>report</c> (FailureReport).
    /// </returns>
    [McpServerTool(Name = "graft_run_scenario")]
    [Description(
        "Run a Graft Scenario JSON (launch/invoke/setValue/toggle/sendKeys/expectName). Provide either scenarioJson or scenarioPath. Optional appPath overrides launch.appPath. "
            + "Fails if an atomic session is already open (call graft_dispose first). "
            + "All file paths (scenarioPath, app paths, screenshot and dialog paths) must be under the server's allowed roots (see GRAFT_MCP_ALLOWED_ROOTS)."
    )]
    public Task<CallToolResult> RunScenario(
        [Description("Scenario JSON document text.")] string? scenarioJson = null,
        [Description("Path to a Scenario .json file.")] string? scenarioPath = null,
        [Description("Absolute app/csproj path overriding launch.appPath.")] string? appPath = null,
        [Description("Overrides launch.environment (no GRAFT_*, blank, or duplicate keys).")] Dictionary<string, string>? environment = null,
        CancellationToken cancellationToken = default
    )
    {
        var hasJson = !string.IsNullOrWhiteSpace(scenarioJson);
        var hasPath = !string.IsNullOrWhiteSpace(scenarioPath);
        if (hasJson == hasPath)
        {
            return Task.FromResult(ToolResults.Error(GraftErrorCodes.ActionFailed, "Provide exactly one of scenarioJson or scenarioPath."));
        }

        return _hub.RunAsync(
            async session =>
            {
                if (session is not null)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, "A session is already open. Call graft_dispose first.");
                }

                try
                {
                    var document = hasPath
                        ? ScenarioJson.ParseFile(McpPathPolicy.EnsureAllowed(scenarioPath, "scenarioPath"))
                        : ScenarioJson.Parse(scenarioJson!);

                    var validatedEnvironment = LaunchEnvironment.ValidateAndCopy(environment, "environment");
                    var options = new ScenarioRunOptions
                    {
                        AppPath = string.IsNullOrWhiteSpace(appPath) ? null : McpPathPolicy.EnsureAllowed(appPath, "appPath"),
                        AnnotationWriter = _annotationWriter,
                        Environment = validatedEnvironment,
                    };
                    document = McpPathPolicy.CanonicalizeScenario(document, options.AppPath);

                    await ScenarioRunner.RunAsync(document, options, cancellationToken).ConfigureAwait(false);

                    return ToolResults.Ok(new JsonObject { ["name"] = document.Name, ["operations"] = document.Operations.Count });
                }
                catch (GraftException ex)
                {
                    return ToolResults.FromException(ex);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return ToolResults.Error(GraftErrorCodes.ActionFailed, ex.Message);
                }
            },
            cancellationToken
        );
    }
}
