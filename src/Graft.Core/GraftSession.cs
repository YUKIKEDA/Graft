using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Graft.Core.Diagnostics;
using Graft.Core.Imaging;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// A launched application session: pipe connection plus owned child process.
/// </summary>
/// <remarks>
/// Disposing the session requests graceful shutdown when enabled, closes the pipe, and terminates
/// the child process if it does not exit within the shutdown timeout.
/// </remarks>
public sealed class GraftSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly AgentConnection _connection;
    private readonly bool _gracefulShutdown;
    private readonly TimeSpan _shutdownTimeout;
    private readonly Action<Process>? _closeMainWindow;
    private readonly OperationLog _operationLog = new();
    private readonly TreeBaseline _treeBaseline = new();
    private readonly StepTracker _stepTracker = new();
    private readonly OperationTimeline? _timeline;
    private readonly FailureReportFactory _reports;
    private int _disposed;

    // Preserve the 3-parameter internal signature reflected by tests; test doubles pair unrelated placeholder processes, so graceful shutdown stays off unless configured via the shutdown-options overload.
    internal GraftSession(Process process, AgentConnection connection, TimelineOptions? timeline = null)
        : this(process, connection, timeline, gracefulShutdown: false, shutdownTimeout: TimeSpan.Zero) { }

    internal GraftSession(
        Process process,
        AgentConnection connection,
        TimelineOptions? timeline,
        bool gracefulShutdown,
        TimeSpan shutdownTimeout,
        Action<Process>? closeMainWindow = null
    )
    {
        if (timeline is { HighlightDurationMs: < 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(timeline), timeline.HighlightDurationMs, "HighlightDurationMs must be zero or positive.");
        }

        if (shutdownTimeout < TimeSpan.Zero || shutdownTimeout > AgentConnection.MaxTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(shutdownTimeout),
                shutdownTimeout,
                "ShutdownTimeout must be zero or positive and at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }

        _process = process;
        _connection = connection;
        _gracefulShutdown = gracefulShutdown;
        _shutdownTimeout = shutdownTimeout;
        _closeMainWindow = closeMainWindow;
        if (timeline is not null)
        {
            TimelineOptions = timeline;
            _timeline = new OperationTimeline(
                timeline,
                async ct =>
                {
                    var (_, pngBytes) = await _connection.ScreenshotAsync(ct).ConfigureAwait(false);
                    return pngBytes;
                },
                _stepTracker
            );
        }

        _reports = new FailureReportFactory(_connection, _operationLog, _treeBaseline, _timeline, _stepTracker);
    }

    /// <summary>
    /// Gets the handshaken agent connection for this session.
    /// </summary>
    public AgentConnection Connection => _connection;

    /// <summary>
    /// Gets or sets wait / expect timeouts used by <see cref="GetBy"/>.
    /// </summary>
    public WaitOptions WaitOptions { get; set; } = new();

    /// <summary>
    /// Gets the path to the timeline <c>index.html</c> after save/dispose finalize, when kept.
    /// </summary>
    public string? TimelineIndexPath => _timeline?.IndexPath;

    /// <summary>
    /// Gets or sets a value indicating whether failure reports include <c>treeDiff</c>
    /// against the last successful getTree.
    /// </summary>
    /// <remarks>
    /// Default is <see langword="true"/>. The agent still returns a full tree; Core computes the diff.
    /// Switching the target window drops the baseline. There is no diff until a success has stored one.
    /// </remarks>
    public bool IncludeTreeDiff
    {
        get => _treeBaseline.Enabled;
        set
        {
            _treeBaseline.Enabled = value;
            if (!value)
            {
                _treeBaseline.Clear();
            }
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether failure reports attach buffered application diagnostics
    /// (<c>appDiagnostics</c>). Default is <see langword="true"/>.
    /// </summary>
    public bool IncludeAppDiagnostics
    {
        get => _reports.IncludeAppDiagnostics;
        set => _reports.IncludeAppDiagnostics = value;
    }

    internal TimelineOptions? TimelineOptions { get; }

    /// <summary>
    /// Starts a scope that collects <see cref="GraftException"/> failures from <see cref="SoftAssertScope.Check"/>.
    /// </summary>
    /// <returns>A scope that throws one aggregate <see cref="GraftException"/> on dispose when any check failed.</returns>
    /// <remarks>
    /// Expect and actions outside <see cref="SoftAssertScope.Check"/> still fail immediately.
    /// </remarks>
    public SoftAssertScope SoftAssert() => new();

    /// <summary>
    /// Starts a named logical test step (supporting nesting) for timeline grouping and failure report breadcrumbs.
    /// </summary>
    /// <param name="name">Non-empty step label.</param>
    /// <returns>A <see cref="StepScope"/> that closes the step when disposed and exposes <see cref="StepScope.MarkFailed"/>.</returns>
    public StepScope BeginStep(string name) => BeginStep(name, description: null);

    /// <summary>
    /// Starts a named logical test step with an optional description (supporting nesting) for timeline grouping and failure report breadcrumbs.
    /// </summary>
    /// <param name="name">Non-empty step label.</param>
    /// <param name="description">Optional non-empty step description. When non-null, empty or whitespace-only values are rejected.</param>
    /// <returns>A <see cref="StepScope"/> that closes the step when disposed and exposes <see cref="StepScope.MarkFailed"/>.</returns>
    public StepScope BeginStep(string name, string? description) => _stepTracker.Begin(name, description);

    /// <summary>
    /// Runs <paramref name="action"/> inside a named logical test step (supporting nesting), recording timing and pass/fail status.
    /// </summary>
    /// <param name="name">Non-empty step label.</param>
    /// <param name="action">Asynchronous body to execute within the step.</param>
    /// <returns>A task that completes when <paramref name="action"/> finishes.</returns>
    public Task StepAsync(string name, Func<Task> action) => StepAsync(name, description: null, action);

    /// <summary>
    /// Runs <paramref name="action"/> inside a named logical test step with an optional description (supporting nesting), recording timing and pass/fail status.
    /// </summary>
    /// <param name="name">Non-empty step label.</param>
    /// <param name="description">Optional non-empty step description. When non-null, empty or whitespace-only values are rejected.</param>
    /// <param name="action">Asynchronous body to execute within the step.</param>
    /// <returns>A task that completes when <paramref name="action"/> finishes.</returns>
    public async Task StepAsync(string name, string? description, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        using var step = _stepTracker.Begin(name, description);
        try
        {
            await action().ConfigureAwait(false);
        }
        catch
        {
            step.MarkFailed();
            throw;
        }
    }

    /// <summary>
    /// Creates an element query for the given selector (resolved via getTree scoring).
    /// </summary>
    /// <param name="selector">Composite selector.</param>
    /// <returns>A query that can invoke or expect against the live tree.</returns>
    public ElementQuery GetBy(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new ElementQuery(
            new SessionContext(_connection, WaitOptions, _operationLog, _treeBaseline, _timeline, _reports, TimelineOptions),
            selector
        );
    }

    /// <summary>
    /// Creates an element query for <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Automation id shorthand.</param>
    /// <returns>A query that can invoke or expect against the live tree.</returns>
    public ElementQuery GetByAutomationId(string automationId) => GetBy(Selector.ByAutomationId(automationId));

    /// <summary>
    /// Creates an element query for an exact automation / display name.
    /// </summary>
    /// <param name="name">Name criterion (hard match).</param>
    /// <returns>A query that can invoke or expect against the live tree.</returns>
    public ElementQuery GetByName(string name) => GetBy(Selector.ByName(name));

    /// <summary>
    /// Creates an element query for an exact control type label.
    /// </summary>
    /// <param name="controlType">Control type (e.g. <c>Button</c>).</param>
    /// <returns>A query that can invoke or expect against the live tree.</returns>
    public ElementQuery GetByControlType(string controlType) => GetBy(Selector.ByControlType(controlType));

    /// <summary>
    /// Captures the live visual tree for the current target window without producing a failure report on success.
    /// </summary>
    /// <param name="depth">Optional maximum tree depth (&gt;= 0). Uses <see cref="AgentConnection.DefaultTreeDepth"/> when <see langword="null"/>.</param>
    /// <param name="maxNodes">Optional maximum node count (&gt; 0). Uses <see cref="AgentConnection.DefaultTreeMaxNodes"/> when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tree snapshot and truncation flag.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="depth"/> is negative or <paramref name="maxNodes"/> is not positive.</exception>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<GetTreeResult> GetTreeAsync(int? depth = null, int? maxNodes = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _connection.GetTreeAsync(depth, maxNodes, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.GetTree, $"truncated={result.Truncated}", cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.GetTree, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lists open windows with session-local <c>windowId</c> values.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Window list result.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<ListWindowsResult> ListWindowsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _connection.ListWindowsAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.ListWindows, $"{result.Windows.Count} window(s)", cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ListWindows, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Switches the agent target window used by getTree / resolve / screenshot / actions.
    /// </summary>
    /// <param name="windowId">Session-local window id from <see cref="ListWindowsAsync"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the switch succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task SwitchToWindowAsync(int windowId, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.SwitchWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
            _treeBaseline.Clear();
            await RecordSuccessAsync(FailureSteps.SwitchWindow, $"windowId={windowId}", cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.SwitchWindow, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Performs best-effort activation on a window without changing the current target window.
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when activation finishes.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.ActivateWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(
                    FailureSteps.ActivateWindow,
                    windowId is { } id ? string.Create(CultureInfo.InvariantCulture, $"windowId={id}") : null,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ActivateWindow, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resizes a window to the specified dimensions in device-independent pixels.
    /// </summary>
    /// <param name="width">Positive target width in DIP.</param>
    /// <param name="height">Positive target height in DIP.</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the resize finishes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive or finite.</exception>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task ResizeWindowAsync(double width, double height, int? windowId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.ResizeWindowAsync(width, height, windowId, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(
                    FailureSteps.ResizeWindow,
                    string.Create(CultureInfo.InvariantCulture, $"width={width}, height={height}"),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ResizeWindow, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Moves a window to the specified coordinates in device-independent pixels.
    /// </summary>
    /// <param name="left">Target left edge coordinate in DIP.</param>
    /// <param name="top">Target top edge coordinate in DIP.</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the move finishes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="left"/> or <paramref name="top"/> is not finite.</exception>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task MoveWindowAsync(double left, double top, int? windowId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.MoveWindowAsync(left, top, windowId, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(
                    FailureSteps.MoveWindow,
                    string.Create(CultureInfo.InvariantCulture, $"left={left}, top={top}"),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.MoveWindow, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sets a window's state (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>).
    /// </summary>
    /// <param name="state">Target window state name from <see cref="WindowStates"/>.</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the state change finishes.</returns>
    /// <exception cref="ArgumentException"><paramref name="state"/> is not a valid window state.</exception>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task SetWindowStateAsync(string state, int? windowId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.SetWindowStateAsync(state, windowId, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.SetWindowState, $"state={state}", cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.SetWindowState, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until a window matching <paramref name="title"/> and/or <paramref name="automationId"/> appears.
    /// </summary>
    /// <param name="title">Optional exact window title.</param>
    /// <param name="automationId">Optional exact window automation id.</param>
    /// <param name="switchTo">When <see langword="true"/> (default), switches the target to the matched window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched window descriptor.</returns>
    /// <exception cref="ArgumentException">Neither <paramref name="title"/> nor <paramref name="automationId"/> was provided.</exception>
    /// <exception cref="GraftException">Timed out or RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task<WindowInfo> WaitForWindowAsync(
        string? title = null,
        string? automationId = null,
        bool switchTo = true,
        CancellationToken cancellationToken = default
    ) => WaitForWindowCoreAsync(WaitOptions.ResolvedExpectTimeout, title, automationId, switchTo, cancellationToken);

    /// <summary>
    /// Waits up to <paramref name="timeout"/> until a window matching <paramref name="title"/> and/or <paramref name="automationId"/> appears.
    /// </summary>
    /// <param name="timeout">Positive wait budget at most <c>4294967.294</c> seconds (<c>uint.MaxValue - 1</c> ms).</param>
    /// <param name="title">Optional exact window title.</param>
    /// <param name="automationId">Optional exact window automation id.</param>
    /// <param name="switchTo">When <see langword="true"/> (default), switches the target to the matched window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched window descriptor.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive or exceeds the maximum supported timeout.</exception>
    /// <exception cref="ArgumentException">Neither <paramref name="title"/> nor <paramref name="automationId"/> was provided.</exception>
    /// <exception cref="GraftException">Timed out or RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task<WindowInfo> WaitForWindowAsync(
        TimeSpan timeout,
        string? title = null,
        string? automationId = null,
        bool switchTo = true,
        CancellationToken cancellationToken = default
    )
    {
        ValidateWindowWaitTimeout(timeout);
        return WaitForWindowCoreAsync(timeout, title, automationId, switchTo, cancellationToken);
    }

    /// <summary>
    /// Waits until no window matches <paramref name="title"/> and/or <paramref name="automationId"/>.
    /// </summary>
    /// <param name="title">Optional exact window title.</param>
    /// <param name="automationId">Optional exact window automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the window is no longer listed.</returns>
    /// <exception cref="ArgumentException">Neither <paramref name="title"/> nor <paramref name="automationId"/> was provided.</exception>
    /// <exception cref="GraftException">Timed out or RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task WaitForWindowClosedAsync(string? title = null, string? automationId = null, CancellationToken cancellationToken = default) =>
        WaitForWindowClosedCoreAsync(WaitOptions.ResolvedExpectTimeout, title, automationId, cancellationToken);

    /// <summary>
    /// Waits up to <paramref name="timeout"/> until no window matches <paramref name="title"/> and/or <paramref name="automationId"/>.
    /// </summary>
    /// <param name="timeout">Positive wait budget at most <c>4294967.294</c> seconds (<c>uint.MaxValue - 1</c> ms).</param>
    /// <param name="title">Optional exact window title.</param>
    /// <param name="automationId">Optional exact window automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the window is no longer listed.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive or exceeds the maximum supported timeout.</exception>
    /// <exception cref="ArgumentException">Neither <paramref name="title"/> nor <paramref name="automationId"/> was provided.</exception>
    /// <exception cref="GraftException">Timed out or RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task WaitForWindowClosedAsync(
        TimeSpan timeout,
        string? title = null,
        string? automationId = null,
        CancellationToken cancellationToken = default
    )
    {
        ValidateWindowWaitTimeout(timeout);
        return WaitForWindowClosedCoreAsync(timeout, title, automationId, cancellationToken);
    }

    /// <summary>
    /// Arms the next <c>OpenFileDialog.ShowDialog</c> (via RunDialog seam) to return <paramref name="path"/> (one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmOpenFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunArmAsync(FailureSteps.ArmOpenFile, path, ct => _connection.ArmOpenFileAsync(path, ct), cancellationToken);
    }

    /// <summary>
    /// Arms the next <c>OpenFileDialog.ShowDialog</c> (via RunDialog seam) to return one or more <paramref name="paths"/> (one-shot).
    /// </summary>
    /// <param name="paths">File paths to return when <c>Multiselect</c> is enabled (the first path also populates <c>FileName</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmOpenFileAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        return RunArmAsync(FailureSteps.ArmOpenFile, string.Join(", ", paths), ct => _connection.ArmOpenFileAsync(paths, ct), cancellationToken);
    }

    /// <summary>
    /// Arms the next <c>OpenFileDialog.ShowDialog</c> (via RunDialog seam) as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmOpenFileCancelAsync(CancellationToken cancellationToken = default) =>
        RunArmAsync(FailureSteps.ArmOpenFileCancel, "cancel", ct => _connection.ArmOpenFileCancelAsync(ct), cancellationToken);

    /// <summary>
    /// Arms the next <c>SaveFileDialog.ShowDialog</c> (via RunDialog seam) to return <paramref name="path"/> (one-shot).
    /// </summary>
    /// <param name="path">File path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmSaveFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunArmAsync(FailureSteps.ArmSaveFile, path, ct => _connection.ArmSaveFileAsync(path, ct), cancellationToken);
    }

    /// <summary>
    /// Arms the next <c>SaveFileDialog.ShowDialog</c> (via RunDialog seam) as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmSaveFileCancelAsync(CancellationToken cancellationToken = default) =>
        RunArmAsync(FailureSteps.ArmSaveFileCancel, "cancel", ct => _connection.ArmSaveFileCancelAsync(ct), cancellationToken);

    /// <summary>
    /// Arms the next <c>OpenFolderDialog.ShowDialog</c> (via RunDialog seam) to return <paramref name="path"/> (one-shot).
    /// </summary>
    /// <param name="path">Folder path to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmOpenFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return RunArmAsync(FailureSteps.ArmOpenFolder, path, ct => _connection.ArmOpenFolderAsync(path, ct), cancellationToken);
    }

    /// <summary>
    /// Arms the next <c>OpenFolderDialog.ShowDialog</c> (via RunDialog seam) as cancel (one-shot).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmOpenFolderCancelAsync(CancellationToken cancellationToken = default) =>
        RunArmAsync(FailureSteps.ArmOpenFolderCancel, "cancel", ct => _connection.ArmOpenFolderCancelAsync(ct), cancellationToken);

    /// <summary>
    /// Arms the next <c>MessageBox.Show</c> (via seam) to return <paramref name="result"/> (one-shot).
    /// </summary>
    /// <param name="result">MessageBoxResult name: None, OK, Cancel, Yes, or No.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task ArmMessageBoxAsync(string result, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        return RunArmAsync(FailureSteps.ArmMessageBox, result, ct => _connection.ArmMessageBoxAsync(result, ct), cancellationToken);
    }

    /// <summary>
    /// Returns the payload captured from the most recent intercepted <c>MessageBox.Show</c> call.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Captured text, caption, button, and icon, or <see langword="null"/> if none was intercepted.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<MessageBoxCapture?> GetLastMessageBoxAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var capture = await _connection.GetLastMessageBoxAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.GetLastMessageBox, capture?.Caption ?? capture?.Text, cancellationToken).ConfigureAwait(false);
            return capture;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.GetLastMessageBox, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the pending arm status of the OpenFile, SaveFile, OpenFolder, and MessageBox test seams without consuming them.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pending arm status and count.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<PendingDialogArmsResult> GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _connection.GetPendingDialogArmsAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(
                    FailureSteps.GetDialogArms,
                    string.Create(CultureInfo.InvariantCulture, $"pendingCount={result.PendingCount}"),
                    cancellationToken
                )
                .ConfigureAwait(false);
            return result;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.GetDialogArms, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asserts that all previously armed dialog test seams (OpenFile, SaveFile, OpenFolder, and MessageBox) have been consumed.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when no dialog arms remain pending.</returns>
    /// <exception cref="GraftException">
    /// Thrown with <see cref="GraftErrorCodes.ExpectFailed"/> when one or more dialog arms remain pending, or when the underlying RPC fails.
    /// </exception>
    public async Task ExpectDialogConsumedAsync(CancellationToken cancellationToken = default)
    {
        PendingDialogArmsResult result;
        try
        {
            result = await _connection.GetPendingDialogArmsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ExpectDialogConsumed, cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }

        if (result.PendingCount > 0)
        {
            var pendingKinds = new List<string>(result.PendingCount);
            if (result.OpenFile)
            {
                pendingKinds.Add("openFile");
            }

            if (result.SaveFile)
            {
                pendingKinds.Add("saveFile");
            }

            if (result.OpenFolder)
            {
                pendingKinds.Add("openFolder");
            }

            if (result.MessageBox)
            {
                pendingKinds.Add("messageBox");
            }

            var summary = string.Join(", ", pendingKinds);
            var actual = string.Create(CultureInfo.InvariantCulture, $"{result.PendingCount} pending dialog arm(s): {summary}");
            throw await _reports
                .CreateAsync(
                    GraftErrorCodes.ExpectFailed,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Expected all dialog arms to be consumed, but {result.PendingCount} remained pending: {summary}."
                    ),
                    FailureSteps.ExpectDialogConsumed,
                    new FailureReportSelector(),
                    expected: "0 pending dialog arms",
                    actual: actual,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        await RecordSuccessAsync(FailureSteps.ExpectDialogConsumed, "0 pending dialog arms", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Captures a PNG screenshot of the current target window.
    /// Open ToolTips, Popups, and ContextMenus are composited in screen space.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public Task<Screenshot> ScreenshotAsync(CancellationToken cancellationToken = default) => ScreenshotAsync(options: null, cancellationToken);

    /// <summary>
    /// Captures a PNG screenshot of the current target window with optional atomic bounds targets and background fill.
    /// Open ToolTips, Popups, and ContextMenus are composited in screen space.
    /// </summary>
    /// <param name="options">Optional capture options (targets, padding, background).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta, DPI, optional bounds, and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<Screenshot> ScreenshotAsync(ScreenshotCaptureOptions? options, CancellationToken cancellationToken = default)
    {
        try
        {
            var (meta, pngBytes) = await _connection.ScreenshotAsync(target: null, options, cancellationToken).ConfigureAwait(false);
            var shot = new Screenshot(
                meta.Format,
                meta.Width,
                meta.Height,
                pngBytes,
                meta.PixelWidth,
                meta.PixelHeight,
                meta.DpiX,
                meta.DpiY,
                meta.Bounds,
                meta.Obstacles
            );
            await RecordSuccessAsync(
                    FailureSteps.Screenshot,
                    $"{shot.Width}x{shot.Height}:{pngBytes.Length}",
                    cancellationToken,
                    _timeline is null ? null : pngBytes
                )
                .ConfigureAwait(false);
            return shot;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.Screenshot, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Captures a PNG screenshot of the current target window and compares it against <paramref name="baselinePath"/>.
    /// </summary>
    /// <param name="baselinePath">Path to the baseline PNG file.</param>
    /// <param name="options">Optional pixel-diff thresholds, mask regions, baseline-update mode, artifact directory, and capture options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pixel comparison result.</returns>
    /// <exception cref="ArgumentException"><paramref name="baselinePath"/> or <see cref="ScreenshotExpectOptions.DiffOutputDirectory"/> is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">One or more option values are out of range or non-finite.</exception>
    /// <exception cref="GraftException">
    /// Thrown with <see cref="GraftErrorCodes.ExpectFailed"/> when the baseline is missing, dimensions differ, or pixel diff exceeds the configured threshold.
    /// </exception>
    public async Task<ScreenshotDiffResult> ExpectScreenshotAsync(
        string baselinePath,
        ScreenshotExpectOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var validated = ScreenshotExpectEvaluator.ValidateAndNormalizeOptions(baselinePath, options);

        byte[] pngBytes;
        try
        {
            (_, pngBytes) = await _connection.ScreenshotAsync(target: null, validated.CaptureOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ExpectScreenshot, cancellationToken, innerException: ex).ConfigureAwait(false);
        }

        var evaluation = await ScreenshotExpectEvaluator.EvaluateAsync(baselinePath, pngBytes, validated, cancellationToken).ConfigureAwait(false);
        if (evaluation.Success is { } result)
        {
            var detail = result.BaselineUpdated
                ? $"updated:{result.Width}x{result.Height}"
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{result.Width}x{result.Height};diff={result.DiffPixelCount}/{result.TotalPixelCount}"
                );
            await RecordSuccessAsync(FailureSteps.ExpectScreenshot, detail, cancellationToken, _timeline is null ? null : pngBytes)
                .ConfigureAwait(false);
            return result;
        }

        throw await _reports
            .CreateAsync(
                evaluation.FailureCode!,
                evaluation.FailureMessage!,
                FailureSteps.ExpectScreenshot,
                new FailureReportSelector(),
                expected: evaluation.Expected,
                actual: evaluation.Actual,
                innerException: evaluation.InnerException,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the child process id (0 if unavailable).
    /// </summary>
    public int ProcessId
    {
        get
        {
            try
            {
                return _process.Id;
            }
            catch
            {
                return 0;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Exception? primary = null;
        try
        {
            if (_timeline is not null)
            {
                try
                {
                    _ = await _timeline.FinalizeArtifactsAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    primary = ex;
                }
            }

            long? shutdownStarted = null;
            var shutdownSent = false;
            if (_gracefulShutdown && _shutdownTimeout > TimeSpan.Zero && !TryHasExited(_process))
            {
                shutdownStarted = Stopwatch.GetTimestamp();
                try
                {
                    using var shutdownCts = new CancellationTokenSource(_shutdownTimeout);
                    await _connection.ShutdownAsync(shutdownCts.Token).ConfigureAwait(false);
                    shutdownSent = true;
                }
                catch
                {
                    // Best-effort RPC: fall back to CloseMainWindow and TryKill below.
                }
            }

            try
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                primary ??= ex;
            }

            if (shutdownStarted is { } started && !TryHasExited(_process))
            {
                var remaining = _shutdownTimeout - Stopwatch.GetElapsedTime(started);
                if (remaining > TimeSpan.Zero)
                {
                    if (!shutdownSent)
                    {
                        TryCloseMainWindow(_process);
                    }

                    await TryWaitForExitAsync(_process, remaining).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            TryKill(_process);
            _process.Dispose();
        }

        if (primary is not null)
        {
            ExceptionDispatchInfo.Capture(primary).Throw();
        }
    }

    /// <summary>
    /// Finalizes timeline artifacts now (idempotent). Also runs automatically on dispose.
    /// </summary>
    /// <returns>Path to index.html when kept; otherwise null.</returns>
    public string? SaveTimeline()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _timeline?.FinalizeArtifacts();
    }

    /// <summary>
    /// Removes all active highlight overlays rendered by <c>highlight</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clearHighlight succeeds.</returns>
    public Task ClearHighlightAsync(CancellationToken cancellationToken = default) => Connection.ClearHighlightAsync(cancellationToken);

    /// <summary>
    /// Returns buffered application-side runtime diagnostics (binding errors and unhandled exceptions).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Captured diagnostic entries (oldest first).</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task<GetDiagnosticsResult> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _connection.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.GetDiagnostics, $"{result.Entries.Count} entry(s)", cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.GetDiagnostics, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Clears buffered application-side runtime diagnostics in the app under test.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the diagnostics buffer is cleared.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task ClearDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.ClearDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.ClearDiagnostics, null, cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ClearDiagnostics, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asserts that no WPF data-binding errors have been captured since the session started or diagnostics were cleared.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when no binding errors are present.</returns>
    /// <exception cref="GraftException">Thrown with <see cref="GraftErrorCodes.ExpectFailed"/> when one or more binding errors were captured.</exception>
    public async Task ExpectNoBindingErrorsAsync(CancellationToken cancellationToken = default)
    {
        GetDiagnosticsResult result;
        try
        {
            result = await _connection.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ExpectNoBindingErrors, cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }

        var errors = result.Entries.Where(entry => string.Equals(entry.Category, AppDiagnosticCategories.Binding, StringComparison.Ordinal)).ToList();
        if (errors.Count > 0)
        {
            var summary = string.Join("; ", errors.Take(3).Select(entry => entry.Message));
            throw await _reports
                .CreateAsync(
                    GraftErrorCodes.ExpectFailed,
                    $"Expected no WPF data-binding errors, but captured {errors.Count}: {summary}",
                    FailureSteps.ExpectNoBindingErrors,
                    new FailureReportSelector(),
                    expected: "0 binding errors",
                    actual: $"{errors.Count} binding error(s): {summary}",
                    appDiagnostics: result.Entries,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        await RecordSuccessAsync(FailureSteps.ExpectNoBindingErrors, "0 binding errors", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asserts that no dispatcher or AppDomain unhandled exceptions have been captured since the session started or diagnostics were cleared.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when no unhandled exceptions are present.</returns>
    /// <exception cref="GraftException">Thrown with <see cref="GraftErrorCodes.ExpectFailed"/> when one or more unhandled exceptions were captured.</exception>
    public async Task ExpectNoUnhandledExceptionsAsync(CancellationToken cancellationToken = default)
    {
        GetDiagnosticsResult result;
        try
        {
            result = await _connection.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ExpectNoUnhandledExceptions, cancellationToken, innerException: ex)
                .ConfigureAwait(false);
        }

        var errors = result
            .Entries.Where(entry =>
                string.Equals(entry.Category, AppDiagnosticCategories.DispatcherException, StringComparison.Ordinal)
                || string.Equals(entry.Category, AppDiagnosticCategories.UnhandledException, StringComparison.Ordinal)
            )
            .ToList();
        if (errors.Count > 0)
        {
            var summary = string.Join("; ", errors.Take(3).Select(entry => entry.Message));
            throw await _reports
                .CreateAsync(
                    GraftErrorCodes.ExpectFailed,
                    $"Expected no unhandled exceptions, but captured {errors.Count}: {summary}",
                    FailureSteps.ExpectNoUnhandledExceptions,
                    new FailureReportSelector(),
                    expected: "0 unhandled exceptions",
                    actual: $"{errors.Count} unhandled exception(s): {summary}",
                    appDiagnostics: result.Entries,
                    cancellationToken: cancellationToken
                )
                .ConfigureAwait(false);
        }

        await RecordSuccessAsync(FailureSteps.ExpectNoUnhandledExceptions, "0 unhandled exceptions", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pins the app's registered <c>GraftClock</c> to the given UTC timestamp.
    /// </summary>
    /// <param name="utcTime">Target timestamp (normalized to UTC).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the clock is updated.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task SetFixedTimeAsync(DateTimeOffset utcTime, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.SetFixedTimeAsync(utcTime, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(
                    FailureSteps.SetFixedTime,
                    utcTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.SetFixedTime, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Advances the app's registered <c>GraftClock</c> by <paramref name="delta"/>, firing due timers deterministically in order.
    /// </summary>
    /// <param name="delta">Non-negative duration to advance.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the advance finishes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task AdvanceTimeAsync(TimeSpan delta, CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.AdvanceTimeAsync(delta, cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.AdvanceTime, $"{delta.TotalMilliseconds:0.###}ms", cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.AdvanceTime, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resets the app's registered <c>GraftClock</c> back to live system time.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the clock is reset.</returns>
    /// <exception cref="GraftException">RPC failed (may include <see cref="GraftException.Report"/>).</exception>
    public async Task ResetClockAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _connection.ResetClockAsync(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(FailureSteps.ResetClock, null, cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, FailureSteps.ResetClock, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    private static void ValidateWindowWaitTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > AgentConnection.MaxTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "Timeout must be positive and at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }
    }

    private async Task<WindowInfo> WaitForWindowCoreAsync(
        TimeSpan timeout,
        string? title,
        string? automationId,
        bool switchTo,
        CancellationToken cancellationToken
    )
    {
        var hasTitle = !string.IsNullOrWhiteSpace(title);
        var hasAutomationId = !string.IsNullOrWhiteSpace(automationId);
        if (!hasTitle && !hasAutomationId)
        {
            throw new ArgumentException("At least one of title or automationId must be provided.");
        }

        var poll = WaitOptions.ResolvedPollInterval;
        var started = Stopwatch.GetTimestamp();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var listed = await ListForStepAsync(FailureSteps.WaitForWindow, cancellationToken).ConfigureAwait(false);
            var match = listed.Windows.FirstOrDefault(window =>
                (!hasTitle || string.Equals(window.Title, title, StringComparison.Ordinal))
                && (!hasAutomationId || string.Equals(window.AutomationId, automationId, StringComparison.Ordinal))
            );

            if (match is not null)
            {
                if (switchTo)
                {
                    try
                    {
                        await _connection.SwitchWindowAsync(match.WindowId, cancellationToken).ConfigureAwait(false);
                    }
                    catch (GraftException ex) when (ex.Code is GraftErrorCodes.WindowNotFound)
                    {
                        // The matched window closed between listWindows and switchWindow; keep polling until timeout.
                        match = null;
                    }
                    catch (GraftException ex) when (ex.Report is null)
                    {
                        throw await FailAsync(ex.Code, ex.Message, FailureSteps.WaitForWindow, cancellationToken, innerException: ex)
                            .ConfigureAwait(false);
                    }

                    if (match is not null)
                    {
                        _treeBaseline.Clear();
                        await RecordSuccessAsync(FailureSteps.WaitForWindow, $"windowId={match.WindowId};switched", cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    await RecordSuccessAsync(FailureSteps.WaitForWindow, $"windowId={match.WindowId}", cancellationToken).ConfigureAwait(false);
                }

                if (match is not null)
                {
                    return match;
                }
            }

            var remaining = timeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < poll ? remaining : poll, cancellationToken).ConfigureAwait(false);
            if (Stopwatch.GetElapsedTime(started) >= timeout)
            {
                break;
            }
        }

        var criteria =
            hasTitle && hasAutomationId ? $"title='{title}', automationId='{automationId}'"
            : hasTitle ? $"title='{title}'"
            : $"automationId='{automationId}'";

        throw await FailAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###}s waiting for window ({criteria})."),
                FailureSteps.WaitForWindow,
                cancellationToken,
                timedOut: true
            )
            .ConfigureAwait(false);
    }

    private async Task WaitForWindowClosedCoreAsync(TimeSpan timeout, string? title, string? automationId, CancellationToken cancellationToken)
    {
        var hasTitle = !string.IsNullOrWhiteSpace(title);
        var hasAutomationId = !string.IsNullOrWhiteSpace(automationId);
        if (!hasTitle && !hasAutomationId)
        {
            throw new ArgumentException("At least one of title or automationId must be provided.");
        }

        var poll = WaitOptions.ResolvedPollInterval;
        var started = Stopwatch.GetTimestamp();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var listed = await ListForStepAsync(FailureSteps.WaitForWindowClosed, cancellationToken).ConfigureAwait(false);
            var match = listed.Windows.FirstOrDefault(window =>
                (!hasTitle || string.Equals(window.Title, title, StringComparison.Ordinal))
                && (!hasAutomationId || string.Equals(window.AutomationId, automationId, StringComparison.Ordinal))
            );

            if (match is null)
            {
                var detail =
                    hasTitle && hasAutomationId ? $"title='{title}', automationId='{automationId}'"
                    : hasTitle ? $"title='{title}'"
                    : $"automationId='{automationId}'";
                await RecordSuccessAsync(FailureSteps.WaitForWindowClosed, detail, cancellationToken).ConfigureAwait(false);
                return;
            }

            var remaining = timeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < poll ? remaining : poll, cancellationToken).ConfigureAwait(false);
            if (Stopwatch.GetElapsedTime(started) >= timeout)
            {
                break;
            }
        }

        var criteria =
            hasTitle && hasAutomationId ? $"title='{title}', automationId='{automationId}'"
            : hasTitle ? $"title='{title}'"
            : $"automationId='{automationId}'";

        throw await FailAsync(
                GraftErrorCodes.ActionTimeout,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timed out after {timeout.TotalSeconds:0.###}s waiting for window to close ({criteria})."
                ),
                FailureSteps.WaitForWindowClosed,
                cancellationToken,
                timedOut: true
            )
            .ConfigureAwait(false);
    }

    private async Task<ListWindowsResult> ListForStepAsync(string step, CancellationToken cancellationToken)
    {
        try
        {
            return await _connection.ListWindowsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, step, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    private Task<GraftException> FailAsync(
        string code,
        string message,
        string step,
        CancellationToken cancellationToken,
        bool timedOut = false,
        Exception? innerException = null
    ) =>
        _reports.CreateAsync(
            code,
            message,
            step,
            new FailureReportSelector(),
            timedOut: timedOut,
            innerException: innerException,
            cancellationToken: cancellationToken
        );

    private async Task RunArmAsync(string step, string? detail, Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await action(cancellationToken).ConfigureAwait(false);
            await RecordSuccessAsync(step, detail, cancellationToken).ConfigureAwait(false);
        }
        catch (GraftException ex) when (ex.Report is null)
        {
            throw await FailAsync(ex.Code, ex.Message, step, cancellationToken, innerException: ex).ConfigureAwait(false);
        }
    }

    private async Task RecordSuccessAsync(string action, string? detail, CancellationToken cancellationToken, byte[]? pngBytes = null)
    {
        _operationLog.Record(action, detail);
        if (_timeline is not null)
        {
            await _timeline.CaptureAfterAsync(action, detail, cancellationToken, pngBytes).ConfigureAwait(false);
        }
    }

    private void TryCloseMainWindow(Process process)
    {
        try
        {
            if (_closeMainWindow is not null)
            {
                _closeMainWindow(process);
            }
            else
            {
                _ = process.CloseMainWindow();
            }
        }
        catch
        {
            // Best-effort fallback when no main window handle exists or the process exited concurrently.
        }
    }

    private static bool TryHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            return true;
        }
    }

    private static async Task TryWaitForExitAsync(Process process, TimeSpan timeout)
    {
        try
        {
            using var waitCts = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            // Timeout expired or process handle is no longer valid; finally falls back to TryKill.
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(5000);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
