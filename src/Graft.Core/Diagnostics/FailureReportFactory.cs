using Graft.Core.Diagnostics;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Builds a <see cref="FailureReport"/> for an element query or a session operation.
/// </summary>
/// <remarks>
/// The screenshot file is <c>%TEMP%\graft-fail-&lt;guid&gt;.png</c>. Graft does not delete it.
/// That path is separate from the timeline output directory.
/// </remarks>
internal sealed class FailureReportFactory
{
    internal static readonly TimeSpan DiagnosticTimeout = TimeSpan.FromSeconds(3);

    private readonly AgentConnection _connection;
    private readonly OperationLog _operationLog;
    private readonly TreeBaseline _treeBaseline;
    private readonly OperationTimeline? _timeline;
    private readonly StepTracker? _stepTracker;

    /// <summary>
    /// Initializes a new instance of the <see cref="FailureReportFactory"/> class.
    /// </summary>
    /// <param name="connection">Handshaken agent connection.</param>
    /// <param name="operationLog">Recent operations attached to the report.</param>
    /// <param name="treeBaseline">Last successful visual tree, used for tree diff.</param>
    /// <param name="timeline">Optional operation timeline. <see langword="null"/> when timeline capture is off.</param>
    /// <param name="stepTracker">Optional active step tracker for breadcrumb attachment.</param>
    internal FailureReportFactory(
        AgentConnection connection,
        OperationLog operationLog,
        TreeBaseline treeBaseline,
        OperationTimeline? timeline,
        StepTracker? stepTracker = null
    )
    {
        _connection = connection;
        _operationLog = operationLog;
        _treeBaseline = treeBaseline;
        _timeline = timeline;
        _stepTracker = stepTracker;
    }

    /// <summary>
    /// Gets or sets a value indicating whether failure reports fetch and attach buffered application diagnostics.
    /// </summary>
    internal bool IncludeAppDiagnostics { get; set; } = true;

    /// <summary>
    /// Marks the timeline failed and attaches a best-effort report to a new <see cref="GraftException"/>.
    /// </summary>
    /// <param name="code">Stable error code.</param>
    /// <param name="message">Human-readable message.</param>
    /// <param name="step">Failed step id.</param>
    /// <param name="selector">Selector snapshot. Empty when the operation has no element selector.</param>
    /// <param name="expected">Expected value description, when applicable.</param>
    /// <param name="actual">Actual value description, when applicable.</param>
    /// <param name="timedOut">Whether the failure was a timeout.</param>
    /// <param name="treeRoot">Tree already captured for this failure. When null, getTree is tried.</param>
    /// <param name="proposeHealingCandidates">Optional candidate lookup from the captured tree.</param>
    /// <param name="innerException">Optional inner exception.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="redactDiagnostics">When <see langword="true"/>, omit tree, tree diff, healing candidates, screenshot captures, and app diagnostics so partially typed or written secrets cannot leak.</param>
    /// <param name="appDiagnostics">Optional pre-captured app diagnostics to attach without issuing another RPC.</param>
    /// <returns>The exception to throw.</returns>
    internal async Task<GraftException> CreateAsync(
        string code,
        string message,
        string step,
        FailureReportSelector selector,
        string? expected = null,
        string? actual = null,
        bool timedOut = false,
        TreeNode? treeRoot = null,
        Func<TreeNode?, IReadOnlyList<HealingCandidate>?>? proposeHealingCandidates = null,
        Exception? innerException = null,
        CancellationToken cancellationToken = default,
        bool redactDiagnostics = false,
        IReadOnlyList<AppDiagnosticEntry>? appDiagnostics = null
    )
    {
        _timeline?.MarkFailed();
        var (_, stepPath, stepDescription) = _stepTracker?.GetCurrentContext() ?? (null, null, null);
        _stepTracker?.MarkActiveFailed();
        TreeNode? tree = null;
        string? screenshotPath = null;
        IReadOnlyList<HealingCandidate>? healingCandidates = null;
        TreeDiff? treeDiff = null;

        if (!redactDiagnostics)
        {
            tree = treeRoot;
            if (tree is null)
            {
                try
                {
                    using var treeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    treeCts.CancelAfter(DiagnosticTimeout);
                    tree = (await _connection.GetTreeAsync(treeCts.Token).ConfigureAwait(false)).Root;
                }
                catch (Exception)
                {
                    // Best-effort: GraftException, OperationCanceledException, IO, etc.
                    // Must not replace the original failure being reported.
                }
            }

            string? pendingPath = null;
            try
            {
                using var shotCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                shotCts.CancelAfter(DiagnosticTimeout);
                var (_, pngBytes) = await _connection.ScreenshotAsync(shotCts.Token).ConfigureAwait(false);
                if (pngBytes is { Length: > 0 })
                {
                    pendingPath = Path.Combine(Path.GetTempPath(), $"graft-fail-{Guid.NewGuid():N}.png");
                    await File.WriteAllBytesAsync(pendingPath, pngBytes, shotCts.Token).ConfigureAwait(false);
                    screenshotPath = pendingPath;
                }
            }
            catch (Exception)
            {
                if (pendingPath is not null)
                {
                    TryDeleteFile(pendingPath);
                }

                // Best-effort attachment; keep the original failure.
            }

            try
            {
                healingCandidates = proposeHealingCandidates?.Invoke(tree);
                if (healingCandidates is { Count: 0 })
                {
                    healingCandidates = null;
                }
            }
            catch (Exception)
            {
                // Best-effort attachment; keep the original failure.
                healingCandidates = null;
            }

            if (tree is not null)
            {
                try
                {
                    treeDiff = _treeBaseline.Diff(tree);
                }
                catch (Exception)
                {
                    // Best-effort attachment; keep the original failure.
                }
            }
        }

        var hasPreCaptured = appDiagnostics is not null;
        IReadOnlyList<AppDiagnosticEntry>? diagnostics = !redactDiagnostics && appDiagnostics is { Count: > 0 } ? appDiagnostics : null;
        if (!redactDiagnostics && !hasPreCaptured && IncludeAppDiagnostics)
        {
            try
            {
                using var diagCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                diagCts.CancelAfter(DiagnosticTimeout);
                var fetched = await _connection.GetDiagnosticsAsync(diagCts.Token).ConfigureAwait(false);
                if (fetched.Entries.Count > 0)
                {
                    diagnostics = fetched.Entries;
                }
            }
            catch (Exception)
            {
                // Best-effort attachment; keep the original failure.
            }
        }

        var recent = _operationLog.Snapshot();
        return new GraftException(
            code,
            message,
            new FailureReport
            {
                Step = step,
                StepPath = stepPath,
                StepDescription = stepDescription,
                Expected = expected,
                Actual = actual,
                TimedOut = timedOut,
                Selector = selector,
                RecentOperations = recent.Count == 0 ? null : recent,
                Tree = tree,
                ScreenshotPath = screenshotPath,
                HealingCandidates = healingCandidates,
                TreeDiff = treeDiff,
                AppDiagnostics = diagnostics,
            },
            innerException
        );
    }

    /// <summary>
    /// Strips rich diagnostics and replaces occurrences of <paramref name="secret"/> in a failure report while preserving step metadata.
    /// </summary>
    /// <param name="report">Report to scrub.</param>
    /// <param name="secret">Sensitive value to replace with <see cref="OperationLog.RedactedValue"/>.</param>
    /// <returns>The scrubbed report, or the original value when <paramref name="report"/> is <see langword="null"/> or <paramref name="secret"/> is empty.</returns>
    internal static FailureReport? Scrub(FailureReport? report, string secret)
    {
        if (report is null || string.IsNullOrEmpty(secret))
        {
            return report;
        }

        var expected = report.Expected is null ? null : ElementQuery.ScrubSecret(report.Expected, secret);
        var actual = report.Actual is null ? null : ElementQuery.ScrubSecret(report.Actual, secret);
        var recent = report
            .RecentOperations?.Select(entry =>
                entry.Detail is null
                    ? entry
                    : new OperationLogEntry
                    {
                        At = entry.At,
                        Action = entry.Action,
                        Detail = ElementQuery.ScrubSecret(entry.Detail, secret),
                    }
            )
            .ToArray();
        var failures = report.Failures?.Select(f => Scrub(f, secret)!).ToArray();

        return new FailureReport
        {
            Step = report.Step,
            StepPath = report.StepPath,
            StepDescription = report.StepDescription,
            Expected = expected,
            Actual = actual,
            TimedOut = report.TimedOut,
            Selector = report.Selector,
            RecentOperations = recent,
            Tree = null,
            ScreenshotPath = null,
            HealingCandidates = null,
            TreeDiff = null,
            AppDiagnostics = null,
            Failures = failures,
        };
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Best-effort temp cleanup.
        }
    }
}
