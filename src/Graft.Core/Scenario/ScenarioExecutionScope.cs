using Graft.Core.Diagnostics;

namespace Graft.Core.Scenario;

/// <summary>
/// Tracks per-run redacted secrets and per-step artifact paths within an active <see cref="ScenarioRunner"/> execution.
/// </summary>
internal sealed class ScenarioExecutionScope
{
    private static readonly AsyncLocal<ScenarioExecutionScope?> CurrentScope = new();

    private readonly List<string> _redactedSecrets = [];
    private readonly HashSet<string> _seenSecrets = new(StringComparer.Ordinal);
    private readonly List<string> _environmentSecrets = [];
    private readonly HashSet<string> _seenEnvironmentSecrets = new(StringComparer.Ordinal);
    private ScenarioStepArtifactRecorder? _currentArtifacts;

    internal static ScenarioExecutionScope? Current => CurrentScope.Value;

    internal ScenarioStepArtifactRecorder? CurrentArtifacts => _currentArtifacts;

    internal static IDisposable Enter(ScenarioExecutionScope scope)
    {
        var previous = CurrentScope.Value;
        CurrentScope.Value = scope;
        return new ScopeHandle(previous);
    }

    internal IDisposable EnterStep(ScenarioStepArtifactRecorder recorder)
    {
        var previous = _currentArtifacts;
        _currentArtifacts = recorder;
        return new StepHandle(this, previous);
    }

    internal void RecordRedactedSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return;
        }

        if (_seenSecrets.Add(secret))
        {
            _redactedSecrets.Add(secret);
        }
    }

    internal void CollectRedactedSecrets(IReadOnlyList<ScenarioOperation> operations)
    {
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case GroupOperation group:
                    CollectRedactedSecrets(group.Steps);
                    break;
                case SetValueOperation { Redact: true } setValue:
                    RecordRedactedSecret(setValue.Value);
                    break;
                case SendKeysOperation { Redact: true } sendKeys:
                    RecordRedactedSecret(sendKeys.Text);
                    break;
                case TypeHumanOperation { Redact: true } typeHuman:
                    RecordRedactedSecret(typeHuman.Text);
                    break;
                case PasteOperation { Redact: true } paste:
                    RecordRedactedSecret(paste.Text);
                    break;
                case SetCellValueOperation { Redact: true } setCellValue:
                    RecordRedactedSecret(setCellValue.Value);
                    break;
            }
        }
    }

    internal void CollectEnvironmentSecrets(IReadOnlyList<ScenarioOperation> operations, IReadOnlyDictionary<string, string>? optionsEnvironment)
    {
        if (optionsEnvironment is not null)
        {
            foreach (var value in optionsEnvironment.Values)
            {
                RecordEnvironmentSecret(value);
            }
        }

        CollectLaunchEnvironmentSecrets(operations);
    }

    internal string ScrubUnexpectedText(string text) => ScrubWithSecrets(text, _redactedSecrets, _environmentSecrets);

    internal ScenarioRunResult ScrubResult(ScenarioRunResult result)
    {
        if (_redactedSecrets.Count == 0)
        {
            return result;
        }

        var ordered = OrderLongestFirst(_redactedSecrets);
        return new ScenarioRunResult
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
            Steps = result.Steps.Select(step => ScrubStep(step, ordered)).ToArray(),
            Error = ScrubRunError(result.Error, ordered),
        };
    }

    internal (ScenarioRunError Error, bool WasScrubbed) ScrubError(GraftException ex)
    {
        var message = ex.Message;
        var report = ex.Report;
        var scrubbed = false;

        foreach (var secret in OrderLongestFirst(_redactedSecrets))
        {
            var nextMessage = ElementQuery.ScrubSecret(message, secret);
            if (!ReferenceEquals(nextMessage, message))
            {
                message = nextMessage;
                scrubbed = true;
            }

            if (report is not null)
            {
                report = FailureReportFactory.Scrub(report, secret);
                scrubbed = true;
            }
        }

        return (
            new ScenarioRunError
            {
                Code = ex.Code,
                Message = message,
                Report = report,
            },
            scrubbed
        );
    }

    private void RecordEnvironmentSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return;
        }

        if (_seenEnvironmentSecrets.Add(secret))
        {
            _environmentSecrets.Add(secret);
        }
    }

    private void CollectLaunchEnvironmentSecrets(IReadOnlyList<ScenarioOperation> operations)
    {
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case GroupOperation group:
                    CollectLaunchEnvironmentSecrets(group.Steps);
                    break;
                case LaunchOperation { Environment: { } env }:
                    foreach (var value in env.Values)
                    {
                        RecordEnvironmentSecret(value);
                    }

                    break;
            }
        }
    }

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
            Error = ScrubRunError(step.Error, secrets),
        };

    private static ScenarioRunError? ScrubRunError(ScenarioRunError? error, IReadOnlyList<string> secrets)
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
            report = FailureReportFactory.Scrub(report, secret);
        }

        return new ScenarioRunError
        {
            Code = error.Code,
            Message = message,
            Report = report,
        };
    }

    private static List<string> OrderLongestFirst(IReadOnlyList<string> primarySecrets, IReadOnlyList<string>? extraSecrets = null)
    {
        var ordered = new List<string>(primarySecrets.Count + (extraSecrets?.Count ?? 0));
        ordered.AddRange(primarySecrets);
        if (extraSecrets is not null)
        {
            ordered.AddRange(extraSecrets);
        }

        ordered.Sort((a, b) => b.Length.CompareTo(a.Length));
        return ordered;
    }

    private static string ScrubWithSecrets(string text, IReadOnlyList<string> primarySecrets, IReadOnlyList<string>? extraSecrets = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (primarySecrets.Count == 0 && (extraSecrets is null || extraSecrets.Count == 0))
        {
            return text;
        }

        var scrubbed = text;
        foreach (var secret in OrderLongestFirst(primarySecrets, extraSecrets))
        {
            scrubbed = ElementQuery.ScrubSecret(scrubbed, secret);
        }

        return scrubbed;
    }

    internal sealed class ScenarioStepArtifactRecorder
    {
        private string? _screenshotPath;
        private string? _sidecarPath;
        private string? _baselinePath;
        private string? _actualPath;
        private string? _diffPath;

        public void RecordScreenshot(string path) => _screenshotPath = path;

        public void RecordSidecar(string path) => _sidecarPath = path;

        public void RecordBaseline(string path) => _baselinePath = path;

        public void RecordActual(string path) => _actualPath = path;

        public void RecordDiff(string path) => _diffPath = path;

        public ScenarioStepArtifacts? ToArtifacts()
        {
            if (_screenshotPath is null && _sidecarPath is null && _baselinePath is null && _actualPath is null && _diffPath is null)
            {
                return null;
            }

            return new ScenarioStepArtifacts
            {
                ScreenshotPath = _screenshotPath,
                SidecarPath = _sidecarPath,
                BaselinePath = _baselinePath,
                ActualPath = _actualPath,
                DiffPath = _diffPath,
            };
        }
    }

    private sealed class ScopeHandle(ScenarioExecutionScope? previous) : IDisposable
    {
        public void Dispose() => CurrentScope.Value = previous;
    }

    private sealed class StepHandle(ScenarioExecutionScope scope, ScenarioStepArtifactRecorder? previous) : IDisposable
    {
        public void Dispose() => scope._currentArtifacts = previous;
    }
}
