using System.ComponentModel;
using System.Text.Json.Nodes;
using Graft.Core;
using Graft.Core.Diagnostics;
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
    /// <param name="resultPath">Optional path under the allowed roots where the <c>v: 1</c> <see cref="ScenarioRunResult"/> JSON is written.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see cref="CallToolResult"/> with structured <c>v: 1</c> scenario result JSON plus top-level <c>name</c> and <c>operations</c>.
    /// Failures set <see cref="CallToolResult.IsError"/> and include <c>code</c>, <c>message</c>, and optional <c>report</c> (FailureReport).
    /// </returns>
    [McpServerTool(Name = "graft_run_scenario")]
    [Description(
        "Run a Graft Scenario JSON (launch/invoke/setValue/toggle/sendKeys/expectName). Provide either scenarioJson or scenarioPath. Optional appPath overrides launch.appPath. Optional resultPath exports the v:1 ScenarioRunResult JSON. "
            + "Fails if an atomic session is already open (call graft_dispose first). "
            + "All file paths (scenarioPath, app paths, resultPath, screenshot and dialog paths) must be under the server's allowed roots (see GRAFT_MCP_ALLOWED_ROOTS)."
    )]
    public Task<CallToolResult> RunScenario(
        [Description("Scenario JSON document text.")] string? scenarioJson = null,
        [Description("Path to a Scenario .json file.")] string? scenarioPath = null,
        [Description("Absolute app/csproj path overriding launch.appPath.")] string? appPath = null,
        [Description("Overrides launch.environment (no GRAFT_*, blank, or duplicate keys).")] Dictionary<string, string>? environment = null,
        [Description("Optional path under the allowed roots to write the v:1 ScenarioRunResult JSON.")] string? resultPath = null,
        CancellationToken cancellationToken = default
    ) => RunScenarioAsync(scenarioJson, scenarioPath, appPath, environment, resultPath, launcher: null, cancellationToken);

    internal Task<CallToolResult> RunScenarioAsync(
        string? scenarioJson,
        string? scenarioPath,
        string? appPath,
        Dictionary<string, string>? environment,
        string? resultPath,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>>? launcher,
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
                        ResultOutputPath = resultPath is null ? null : McpPathPolicy.EnsureAllowed(resultPath, "resultPath"),
                        Environment = validatedEnvironment,
                    };
                    document = McpPathPolicy.CanonicalizeScenario(document, options.AppPath);

                    var result = launcher is null
                        ? await ScenarioRunner.RunWithResultAsync(document, options, cancellationToken).ConfigureAwait(false)
                        : await ScenarioRunner.RunWithResultAsync(document, options, launcher, cancellationToken).ConfigureAwait(false);

                    var secrets = CollectRedactedSecrets(document.Operations);
                    var scrubbed = secrets.Count == 0 ? result : ScrubResult(result, secrets);
                    var payload = JsonNode.Parse(ScenarioRunResultJson.Serialize(scrubbed))!.AsObject();
                    payload["name"] = document.Name;
                    payload["operations"] = document.Operations.Count;

                    if (string.Equals(scrubbed.Status, ScenarioRunStatuses.Passed, StringComparison.Ordinal))
                    {
                        return ToolResults.Ok(payload);
                    }

                    payload["code"] = scrubbed.Error?.Code ?? GraftErrorCodes.ActionFailed;
                    payload["message"] = scrubbed.Error?.Message ?? "Scenario failed.";
                    if (scrubbed.Error?.Report is { } report)
                    {
                        payload["report"] = JsonNode.Parse(FailureReportJson.Serialize(report));
                    }

                    return ToolResults.Error(payload);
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

    private static List<string> CollectRedactedSecrets(IReadOnlyList<ScenarioOperation> operations)
    {
        var secrets = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Collect(IReadOnlyList<ScenarioOperation> items)
        {
            foreach (var operation in items)
            {
                string? secret = operation switch
                {
                    GroupOperation group => CollectGroup(group),
                    SetValueOperation { Redact: true } setValue => setValue.Value,
                    SendKeysOperation { Redact: true } sendKeys => sendKeys.Text,
                    TypeHumanOperation { Redact: true } typeHuman => typeHuman.Text,
                    PasteOperation { Redact: true } paste => paste.Text,
                    SetCellValueOperation { Redact: true } setCellValue => setCellValue.Value,
                    _ => null,
                };
                if (!string.IsNullOrEmpty(secret) && seen.Add(secret))
                {
                    secrets.Add(secret);
                }
            }
        }

        string? CollectGroup(GroupOperation group)
        {
            Collect(group.Steps);
            return null;
        }

        Collect(operations);
        return secrets;
    }

    private static ScenarioRunResult ScrubResult(ScenarioRunResult result, IReadOnlyList<string> secrets) =>
        new()
        {
            Version = result.Version,
            Name = result.Name,
            Description = result.Description,
            Status = result.Status,
            StartedAt = result.StartedAt,
            FinishedAt = result.FinishedAt,
            DurationMs = result.DurationMs,
            TotalSteps = result.TotalSteps,
            PassedSteps = result.PassedSteps,
            FailedSteps = result.FailedSteps,
            Steps = result.Steps.Select(step => ScrubStep(step, secrets)).ToArray(),
            Error = ScrubError(result.Error, secrets),
        };

    private static ScenarioStepResult ScrubStep(ScenarioStepResult step, IReadOnlyList<string> secrets) =>
        new()
        {
            Action = step.Action,
            Name = step.Name,
            Description = step.Description,
            GroupPath = step.GroupPath,
            Status = step.Status,
            DurationMs = step.DurationMs,
            Steps = step.Steps?.Select(child => ScrubStep(child, secrets)).ToArray(),
            Artifacts = step.Artifacts,
            Error = ScrubError(step.Error, secrets),
        };

    private static ScenarioRunError? ScrubError(ScenarioRunError? error, IReadOnlyList<string> secrets)
    {
        if (error is null)
        {
            return null;
        }

        var message = error.Message;
        var report = error.Report;
        foreach (var secret in secrets)
        {
            message = ElementQuery.ScrubSecret(message, secret);
            report = GraftAtomicTools.ScrubReport(report, secret);
        }

        return new ScenarioRunError
        {
            Code = error.Code,
            Message = message,
            Report = report,
        };
    }
}
