using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// Low-level named-pipe session to an instrumented agent (Connect + Handshake + RPC).
/// </summary>
/// <remarks>
/// Prefer <c>Application.LaunchAsync</c> (M2 Batch 2+) for the documented main path.
/// This type is the Connect / wire surface used by Launch and advanced callers.
/// </remarks>
public sealed partial class AgentConnection : IAsyncDisposable
{
    private readonly NamedPipeClientStream _stream;

    // Serializes each write-request / read-response exchange so concurrent callers cannot interleave frames.
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    // Requests whose response was never read because the caller cancelled before reading began.
    // Value: whether an OK response is followed by a binary frame (screenshot). Guarded by _ioLock.
    private readonly Dictionary<string, bool> _abandoned = new(StringComparer.Ordinal);

    // A read started with CancellationToken.None and parked when the caller cancelled.
    // The next send awaits this instead of starting a second read on the same pipe.
    // Guarded by _ioLock. Never observe a cancelled Stream.ReadAsync: that leaves the
    // operation running and the following read waits forever.
    private Task<ResponseMessage>? _parkedResponse;
    private bool _broken;
    private int _nextId = 1;

    // Starts at 1 (owned by the connection until DisposeAsync releases it).
    // Whichever thread decrements this to 0 disposes _ioLock.
    private int _ioLockRefs = 1;
    private int _disposed;
    private int _streamDisposed;

    private AgentConnection(NamedPipeClientStream stream)
    {
        _stream = stream;
    }

    /// <summary>
    /// Maximum timeout accepted by <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/> (<c>uint.MaxValue - 1</c> ms).
    /// </summary>
    internal static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <summary>
    /// Connects to the agent pipe and completes Handshake.
    /// </summary>
    /// <param name="pipeName">Named pipe name (<c>GRAFT_PIPE_NAME</c>).</param>
    /// <param name="token">Connect token (<c>GRAFT_CONNECT_TOKEN</c>).</param>
    /// <param name="timeout">Overall connect + handshake budget (both phases share this).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An open, handshaken connection.</returns>
    /// <exception cref="GraftException">Connection, handshake, or overall timeout failed.</exception>
    public static async Task<AgentConnection> ConnectAsync(
        string pipeName,
        string token,
        TimeSpan timeout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (timeout <= TimeSpan.Zero || timeout > MaxTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "Timeout must be positive and at most 4294967.294 seconds (uint.MaxValue - 1 ms)."
            );
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var budgetToken = timeoutCts.Token;

        AgentConnection? connection = null;
        try
        {
            var stream = await ConnectPipeAsync(pipeName, budgetToken).ConfigureAwait(false);
            connection = new AgentConnection(stream);
            await connection.HandshakeAsync(token, budgetToken).ConfigureAwait(false);
            var result = connection;
            connection = null;
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GraftException(
                GraftErrorCodes.ActionTimeout,
                string.Create(CultureInfo.InvariantCulture, $"Connect + handshake timed out after {timeout.TotalSeconds:0.###}s.")
            );
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Default maximum depth requested by <see cref="GetTreeAsync(CancellationToken)"/>.
    /// </summary>
    public const int DefaultTreeDepth = 50;

    /// <summary>
    /// Default maximum node count requested by <see cref="GetTreeAsync(CancellationToken)"/>.
    /// </summary>
    public const int DefaultTreeMaxNodes = 4000;

    /// <summary>
    /// Calls <c>getTree</c> with default depth / maxNodes limits.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tree result from the agent.</returns>
    /// <exception cref="GraftException">RPC failed or result missing.</exception>
    public Task<GetTreeResult> GetTreeAsync(CancellationToken cancellationToken = default) =>
        GetTreeAsync(DefaultTreeDepth, DefaultTreeMaxNodes, cancellationToken);

    /// <summary>
    /// Calls <c>getTree</c> with optional depth and maxNodes limits.
    /// </summary>
    /// <param name="depth">Optional maximum tree depth (&gt;= 0). Uses <see cref="DefaultTreeDepth"/> when <see langword="null"/>.</param>
    /// <param name="maxNodes">Optional maximum node count (&gt; 0). Uses <see cref="DefaultTreeMaxNodes"/> when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tree result from the agent.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="depth"/> is negative or <paramref name="maxNodes"/> is not positive.</exception>
    /// <exception cref="GraftException">RPC failed or result missing.</exception>
    public async Task<GetTreeResult> GetTreeAsync(int? depth, int? maxNodes, CancellationToken cancellationToken = default)
    {
        if (depth is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, "Depth must be zero or positive.");
        }

        if (maxNodes is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxNodes), maxNodes, "MaxNodes must be positive.");
        }

        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.GetTree,
                    Params = JsonMessageCodec.SerializeParams(
                        new GetTreeParams { Depth = depth ?? DefaultTreeDepth, MaxNodes = maxNodes ?? DefaultTreeMaxNodes }
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "getTree failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "getTree returned no result.");
        }

        return resultElement.Deserialize<GetTreeResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "getTree result deserialized to null.");
    }

    /// <summary>
    /// Calls <c>invoke</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when invoke succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task InvokeAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Invoke,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "invoke failed.");
    }

    /// <summary>
    /// Calls <c>rightClick</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when rightClick succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task RightClickAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.RightClick,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "rightClick failed.");
    }

    /// <summary>
    /// Calls <c>doubleClick</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when doubleClick succeeds.</returns>
    public async Task DoubleClickAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.DoubleClick,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "doubleClick failed.");
    }

    /// <summary>
    /// Calls <c>hover</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when hover succeeds.</returns>
    public async Task HoverAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Hover,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "hover failed.");
    }

    /// <summary>
    /// Calls <c>drag</c> from one element to another.
    /// </summary>
    /// <param name="target">Source selector.</param>
    /// <param name="to">Destination selector.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when drag succeeds.</returns>
    public Task DragAsync(SelectorQuery target, SelectorQuery to, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(to);
        return DragAsync(target, to, options: null, cancellationToken);
    }

    /// <summary>
    /// Calls <c>drag</c> from <paramref name="target"/> to optional <paramref name="to"/> (same element when <see langword="null"/>) with optional <paramref name="options"/>.
    /// </summary>
    /// <param name="target">Source selector.</param>
    /// <param name="to">Optional destination selector, or <see langword="null"/> for a same-element drag.</param>
    /// <param name="options">Optional drag button, modifiers, origin, and coordinates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when drag succeeds.</returns>
    public async Task DragAsync(SelectorQuery target, SelectorQuery? to, DragOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var opts = ValidateDragOptions(options);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Drag,
                    Params = JsonMessageCodec.SerializeParams(ApplyDrag(target, to, opts)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "drag failed.");
    }

    /// <summary>
    /// Calls <c>clickAt</c> with DIP offsets from the element's clickable point.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="offsetX">Horizontal DIP offset.</param>
    /// <param name="offsetY">Vertical DIP offset.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickAt succeeds.</returns>
    public async Task ClickAtAsync(SelectorQuery target, double offsetX, double offsetY, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!double.IsFinite(offsetX))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetX), offsetX, "Offset must be a finite number.");
        }

        if (!double.IsFinite(offsetY))
        {
            throw new ArgumentOutOfRangeException(nameof(offsetY), offsetY, "Offset must be a finite number.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ClickAt,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ClickAtParams { OffsetX = offsetX, OffsetY = offsetY }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "clickAt failed.");
    }

    /// <summary>
    /// Calls <c>wheel</c> over the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="delta">Wheel delta (typically multiples of 120).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when wheel succeeds.</returns>
    public async Task WheelAsync(SelectorQuery target, int delta, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Wheel,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new WheelParams { Delta = delta }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "wheel failed.");
    }

    /// <summary>
    /// Calls <c>moveHuman</c> to move the cursor to the target element along an eased trajectory.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when moveHuman succeeds.</returns>
    public async Task MoveHumanAsync(
        SelectorQuery target,
        int durationMs,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        var opts = ValidateHumanMouseOptions(options);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.MoveHuman,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new MoveHumanParams
                            {
                                OffsetX = opts.OffsetX == 0 ? null : opts.OffsetX,
                                OffsetY = opts.OffsetY == 0 ? null : opts.OffsetY,
                                DurationMs = durationMs,
                                Steps = opts.Steps,
                                Easing = opts.Easing,
                                Curvature = opts.Curvature == 0 ? null : opts.Curvature,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "moveHuman failed.");
    }

    /// <summary>
    /// Calls <c>clickHuman</c> to move to the target element along an eased trajectory and click.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/>, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickHuman succeeds.</returns>
    public async Task ClickHumanAsync(
        SelectorQuery target,
        int durationMs,
        string button = MouseButtons.Left,
        int pressMs = 50,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(pressMs);
        if (!MouseButtons.IsValid(button))
        {
            throw new ArgumentOutOfRangeException(
                nameof(button),
                button,
                $"Button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
            );
        }

        var opts = ValidateHumanMouseOptions(options);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ClickHuman,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new ClickHumanParams
                            {
                                OffsetX = opts.OffsetX == 0 ? null : opts.OffsetX,
                                OffsetY = opts.OffsetY == 0 ? null : opts.OffsetY,
                                DurationMs = durationMs,
                                Steps = opts.Steps,
                                Easing = opts.Easing,
                                Curvature = opts.Curvature == 0 ? null : opts.Curvature,
                                Button = button,
                                PressMs = pressMs,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "clickHuman failed.");
    }

    /// <summary>
    /// Calls <c>doubleClickHuman</c> to move to the target element along an eased trajectory and double-click.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="durationMs">Total move duration in milliseconds (must be non-negative).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds (must be non-negative).</param>
    /// <param name="intervalMs">Pause between the two clicks in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional motion and offset settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when doubleClickHuman succeeds.</returns>
    public async Task DoubleClickHumanAsync(
        SelectorQuery target,
        int durationMs,
        int pressMs = 50,
        int intervalMs = 80,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(pressMs);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMs);
        var opts = ValidateHumanMouseOptions(options);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.DoubleClickHuman,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new DoubleClickHumanParams
                            {
                                OffsetX = opts.OffsetX == 0 ? null : opts.OffsetX,
                                OffsetY = opts.OffsetY == 0 ? null : opts.OffsetY,
                                DurationMs = durationMs,
                                Steps = opts.Steps,
                                Easing = opts.Easing,
                                Curvature = opts.Curvature == 0 ? null : opts.Curvature,
                                PressMs = pressMs,
                                IntervalMs = intervalMs,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "doubleClickHuman failed.");
    }

    /// <summary>
    /// Calls <c>dragHuman</c> to drag from source to destination along an eased trajectory.
    /// </summary>
    /// <param name="target">Source selector.</param>
    /// <param name="to">Destination selector.</param>
    /// <param name="durationMs">Drag move duration in milliseconds (must be non-negative).</param>
    /// <param name="moveDurationMs">Optional move-to-source duration in milliseconds (must be non-negative).</param>
    /// <param name="holdMs">Optional dwell duration after press and before release in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional trajectory settings (offsets are ignored for drag).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dragHuman succeeds.</returns>
    public Task DragHumanAsync(
        SelectorQuery target,
        SelectorQuery to,
        int durationMs,
        int moveDurationMs = 0,
        int holdMs = 30,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(to);
        return DragHumanAsync(target, to, durationMs, dragOptions: null, moveDurationMs, holdMs, options, cancellationToken);
    }

    /// <summary>
    /// Calls <c>dragHuman</c> to drag from <paramref name="target"/> to optional <paramref name="to"/> (same element when <see langword="null"/>) along an eased trajectory.
    /// </summary>
    /// <param name="target">Source selector.</param>
    /// <param name="to">Optional destination selector, or <see langword="null"/> for a same-element drag.</param>
    /// <param name="durationMs">Drag move duration in milliseconds (must be non-negative).</param>
    /// <param name="dragOptions">Optional drag button, modifiers, origin, and start/destination coordinates.</param>
    /// <param name="moveDurationMs">Optional move-to-source duration in milliseconds (must be non-negative).</param>
    /// <param name="holdMs">Optional dwell duration after press and before release in milliseconds (must be non-negative).</param>
    /// <param name="options">Optional trajectory settings (offsets are ignored for drag).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dragHuman succeeds.</returns>
    public async Task DragHumanAsync(
        SelectorQuery target,
        SelectorQuery? to,
        int durationMs,
        DragOptions? dragOptions,
        int moveDurationMs = 0,
        int holdMs = 30,
        HumanMouseOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(moveDurationMs);
        ArgumentOutOfRangeException.ThrowIfNegative(holdMs);
        var resolvedDrag = ValidateDragOptions(dragOptions);
        var opts = ValidateHumanMouseOptions(options);
        ThrowIfDisposed();

        var drag = ApplyTarget(
            new DragHumanParams
            {
                ToAutomationId = to?.AutomationId,
                ToName = to?.Name,
                ToControlType = to?.ControlType,
                ToNearAutomationId = to?.NearAutomationId,
                ToNth = to?.Nth,
                DurationMs = durationMs,
                MoveDurationMs = moveDurationMs,
                HoldMs = holdMs,
                Steps = opts.Steps,
                Easing = opts.Easing,
                Curvature = opts.Curvature == 0 ? null : opts.Curvature,
                Button = string.Equals(resolvedDrag.Button, MouseButtons.Left, StringComparison.Ordinal) ? null : resolvedDrag.Button,
                Modifiers = resolvedDrag.Modifiers,
                Origin = string.Equals(resolvedDrag.Origin, DragPointOrigins.Center, StringComparison.Ordinal) ? null : resolvedDrag.Origin,
                FromOffsetX = resolvedDrag.FromOffsetX,
                FromOffsetY = resolvedDrag.FromOffsetY,
                ToOffsetX = resolvedDrag.ToOffsetX,
                ToOffsetY = resolvedDrag.ToOffsetY,
            },
            target
        );

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.DragHuman,
                    Params = JsonMessageCodec.SerializeParams(drag),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "dragHuman failed.");
    }

    /// <summary>
    /// Calls <c>wheelHuman</c> to scroll the mouse wheel over an element in paced steps.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="delta">Total wheel delta.</param>
    /// <param name="steps">Number of wheel steps (must be positive).</param>
    /// <param name="intervalMs">Pause between wheel steps in milliseconds (must be non-negative).</param>
    /// <param name="moveDurationMs">Optional move duration to target before scrolling (must be non-negative).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when wheelHuman succeeds.</returns>
    public async Task WheelHumanAsync(
        SelectorQuery target,
        int delta,
        int steps,
        int intervalMs,
        int moveDurationMs = 0,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMs);
        ArgumentOutOfRangeException.ThrowIfNegative(moveDurationMs);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.WheelHuman,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new WheelHumanParams
                            {
                                Delta = delta,
                                Steps = steps,
                                IntervalMs = intervalMs,
                                MoveDurationMs = moveDurationMs,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "wheelHuman failed.");
    }

    /// <summary>
    /// Calls <c>waitForStable</c> to verify an element's bounds stabilize and optionally check hit-test occlusion.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="stableFrames">Optional consecutive stationary sample count (&gt;= 2).</param>
    /// <param name="frameIntervalMs">Optional delay between samples in milliseconds (&gt;= 0).</param>
    /// <param name="timeoutMs">Optional timeout budget in milliseconds (&gt; 0).</param>
    /// <param name="checkOcclusion">Whether to run visual hit-test occlusion checking.</param>
    /// <param name="tolerance">Optional maximum allowed bounds delta in logical DIPs.</param>
    /// <param name="checkStability">Whether to verify bounding-box stability across consecutive samples.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the element is stable (and unoccluded when requested).</returns>
    public async Task WaitForStableAsync(
        SelectorQuery target,
        int? stableFrames = null,
        int? frameIntervalMs = null,
        int? timeoutMs = null,
        bool checkOcclusion = false,
        double? tolerance = null,
        bool checkStability = true,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (stableFrames is < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(stableFrames), stableFrames, "StableFrames must be at least 2.");
        }

        if (frameIntervalMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIntervalMs), frameIntervalMs, "FrameIntervalMs must be zero or positive.");
        }

        if (timeoutMs is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), timeoutMs, "TimeoutMs must be positive.");
        }

        if (tolerance is { } tol && (!double.IsFinite(tol) || tol < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "Tolerance must be a finite non-negative number.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.WaitForStable,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new WaitForStableParams
                            {
                                StableFrames = stableFrames,
                                FrameIntervalMs = frameIntervalMs,
                                TimeoutMs = timeoutMs,
                                CheckStability = checkStability,
                                CheckOcclusion = checkOcclusion,
                                Tolerance = tolerance,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "waitForStable failed.");
    }

    /// <summary>
    /// Calls <c>highlight</c> to render a non-hit-testable adorner highlight around an element.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="durationMs">Optional auto-removal duration in milliseconds.</param>
    /// <param name="label">Optional caption label.</param>
    /// <param name="color">Optional color string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when highlight succeeds.</returns>
    public async Task HighlightAsync(
        SelectorQuery target,
        int? durationMs = null,
        string? label = null,
        string? color = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (durationMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "DurationMs must be zero or positive.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Highlight,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new HighlightParams
                            {
                                DurationMs = durationMs,
                                Label = label,
                                Color = color,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "highlight failed.");
    }

    /// <summary>
    /// Calls <c>clearHighlight</c> to remove all active highlight overlays.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clearHighlight succeeds.</returns>
    public async Task ClearHighlightAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ClearHighlight,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "clearHighlight failed.");
    }

    /// <summary>
    /// Calls <c>dropFiles</c> to simulate dropping files onto a WPF <c>AllowDrop</c> element.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="paths">Non-empty list of file paths.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when dropFiles succeeds.</returns>
    public async Task DropFilesAsync(SelectorQuery target, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("paths must contain at least one file path.", nameof(paths));
        }

        var pathArray = new string[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(paths[i]))
            {
                throw new ArgumentException($"paths[{i}] must be a non-empty file path.", nameof(paths));
            }

            pathArray[i] = paths[i];
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.DropFiles,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new DropFilesParams { Paths = pathArray }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "dropFiles failed.");
    }

    /// <summary>
    /// Calls <c>setValue</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="value">Replacement text (empty string clears).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setValue succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SetValueAsync(SelectorQuery target, string value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(value);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SetValue,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new SetValueParams { Value = value }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "setValue failed.");
    }

    /// <summary>
    /// Calls <c>toggle</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when toggle succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ToggleAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Toggle,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "toggle failed.");
    }

    /// <summary>
    /// Calls <c>sendKeys</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="text">Literal text to type.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when sendKeys succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SendKeysAsync(SelectorQuery target, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(text);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SendKeys,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new SendKeysParams { Text = text }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "sendKeys failed.");
    }

    /// <summary>
    /// Calls <c>typeHuman</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="text">Literal text to type.</param>
    /// <param name="delayMs">Milliseconds to wait between Unicode scalars.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when typeHuman succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task TypeHumanAsync(SelectorQuery target, string text, int delayMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.TypeHuman,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new TypeHumanParams { Text = text, DelayMs = delayMs }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "typeHuman failed.");
    }

    /// <summary>
    /// Calls <c>paste</c> to paste text into an element via the clipboard without SendInput.
    /// </summary>
    /// <param name="target">Target selector.</param>
    /// <param name="text">Text to paste.</param>
    /// <param name="restoreClipboard">When <see langword="true"/>, restores the previous clipboard contents after pasting.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when paste succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task PasteAsync(SelectorQuery target, string text, bool restoreClipboard = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(text);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Paste,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(new PasteParams { Text = text, RestoreClipboard = restoreClipboard }, target)
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "paste failed.");
    }

    /// <summary>
    /// Calls <c>pressKeys</c> for one keyboard chord on an element.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="keys">Chord DSL (e.g. <c>Control+A</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when pressKeys succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task PressKeysAsync(SelectorQuery target, string keys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.PressKeys,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new PressKeysParams { Keys = keys }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "pressKeys failed.");
    }

    /// <summary>
    /// Calls <c>scrollIntoView</c> and returns the realized element identity.
    /// </summary>
    /// <param name="target">Target element or list automation id.</param>
    /// <param name="index">Optional list item index (virtualized lists).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Identity of the scrolled element.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task<ElementIdentity> ScrollIntoViewAsync(SelectorQuery target, int? index = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (index is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index must be zero or positive.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ScrollIntoView,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ScrollIntoViewParams { Index = index }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "scrollIntoView failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "scrollIntoView returned no result.");
        }

        return resultElement.Deserialize<ElementIdentity>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "scrollIntoView result deserialized to null.");
    }

    /// <summary>
    /// Calls <c>select</c> for a list/combo item by index.
    /// </summary>
    /// <param name="target">List or combo automation id.</param>
    /// <param name="index">Zero-based item index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SelectAsync(SelectorQuery target, int index, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Select,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new SelectParams { Index = index }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "select failed.");
    }

    /// <summary>
    /// Calls <c>select</c> with an item name key.
    /// </summary>
    /// <param name="target">List / combo / tab automation id.</param>
    /// <param name="key">Item display / automation name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when select succeeds.</returns>
    public async Task SelectByKeyAsync(SelectorQuery target, string key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Select,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new SelectParams { Key = key }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "select failed.");
    }

    /// <summary>
    /// Calls <c>selectTree</c> for a slash-separated AutomationId path under a TreeView.
    /// </summary>
    /// <param name="target">TreeView automation id.</param>
    /// <param name="path">Slash-separated AutomationId segments.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectTree succeeds.</returns>
    public async Task SelectTreeAsync(SelectorQuery target, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SelectTree,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementPathParams { Path = path }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "selectTree failed.");
    }

    /// <summary>
    /// Calls <c>selectMany</c> to replace ListBox or DataGrid multi-selection by indexes.
    /// </summary>
    /// <param name="target">ListBox or DataGrid automation id.</param>
    /// <param name="indexes">Zero-based item/row indexes (empty clears selection).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMany succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SelectManyAsync(SelectorQuery target, IReadOnlyList<int> indexes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(indexes);
        foreach (var index in indexes)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(indexes), index, "Indexes must be zero or positive.");
            }
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SelectMany,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new SelectManyParams { Indexes = indexes }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "selectMany failed.");
    }

    /// <summary>
    /// Calls <c>selectMenu</c> for a slash-separated AutomationId path under a menu root.
    /// </summary>
    /// <param name="target">Menu or open ContextMenu automation id.</param>
    /// <param name="path">Slash-separated AutomationId segments (root not included).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectMenu succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SelectMenuAsync(SelectorQuery target, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SelectMenu,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementPathParams { Path = path }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "selectMenu failed.");
    }

    /// <summary>
    /// Calls <c>getCellText</c> for a DataGrid cell by column index.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task<string> GetCellTextAsync(SelectorQuery target, int row, int column, CancellationToken cancellationToken = default) =>
        GetCellTextCoreAsync(target, row, rowWhere: null, column, columnKey: null, cancellationToken);

    /// <summary>
    /// Calls <c>getCellText</c> for a DataGrid cell by column Header key.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task<string> GetCellTextAsync(SelectorQuery target, int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return GetCellTextCoreAsync(target, row, rowWhere: null, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Calls <c>getCellText</c> for a DataGrid cell on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task<string> GetCellTextAsync(
        SelectorQuery target,
        DataGridRowCondition rowWhere,
        int column,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        return GetCellTextCoreAsync(target, row: null, rowWhere, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Calls <c>getCellText</c> for a DataGrid cell on the row matched by <paramref name="rowWhere"/> using a column Header key.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Cell display text.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task<string> GetCellTextAsync(
        SelectorQuery target,
        DataGridRowCondition rowWhere,
        string columnKey,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return GetCellTextCoreAsync(target, row: null, rowWhere, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Calls <c>setCellValue</c> for a DataGrid cell by column index.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task SetCellValueAsync(SelectorQuery target, int row, int column, string value, CancellationToken cancellationToken = default) =>
        SetCellValueCoreAsync(target, row, rowWhere: null, column, columnKey: null, value, cancellationToken);

    /// <summary>
    /// Calls <c>setCellValue</c> for a DataGrid cell by column Header key.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task SetCellValueAsync(SelectorQuery target, int row, string columnKey, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SetCellValueCoreAsync(target, row, rowWhere: null, column: null, columnKey, value, cancellationToken);
    }

    /// <summary>
    /// Calls <c>setCellValue</c> for a DataGrid cell on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="value">Replacement text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task SetCellValueAsync(
        SelectorQuery target,
        DataGridRowCondition rowWhere,
        int column,
        string value,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        return SetCellValueCoreAsync(target, row: null, rowWhere, column, columnKey: null, value, cancellationToken);
    }

    /// <summary>
    /// Calls <c>setCellValue</c> for a DataGrid cell on the row matched by <paramref name="rowWhere"/> using a column Header key.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Replacement text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when setCellValue succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public Task SetCellValueAsync(
        SelectorQuery target,
        DataGridRowCondition rowWhere,
        string columnKey,
        string value,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SetCellValueCoreAsync(target, row: null, rowWhere, column: null, columnKey, value, cancellationToken);
    }

    /// <summary>
    /// Calls <c>selectCell</c> by column index.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(SelectorQuery target, int row, int column, CancellationToken cancellationToken = default) =>
        SelectCellCoreAsync(target, row, rowWhere: null, column, columnKey: null, cancellationToken);

    /// <summary>
    /// Calls <c>selectCell</c> by column Header key.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(SelectorQuery target, int row, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SelectCellCoreAsync(target, row, rowWhere: null, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Calls <c>selectCell</c> on the row matched by <paramref name="rowWhere"/> using a column index.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="column">Zero-based column index.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(SelectorQuery target, DataGridRowCondition rowWhere, int column, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        return SelectCellCoreAsync(target, row: null, rowWhere, column, columnKey: null, cancellationToken);
    }

    /// <summary>
    /// Calls <c>selectCell</c> on the row matched by <paramref name="rowWhere"/> using a column Header key.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="rowWhere">Text-condition row matcher.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectCell succeeds.</returns>
    public Task SelectCellAsync(SelectorQuery target, DataGridRowCondition rowWhere, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rowWhere);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        return SelectCellCoreAsync(target, row: null, rowWhere, column: null, columnKey, cancellationToken);
    }

    /// <summary>
    /// Calls <c>selectRow</c> by column Header key and cell value.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Exact cell display text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public Task SelectRowAsync(SelectorQuery target, string columnKey, string value, CancellationToken cancellationToken = default) =>
        SelectRowAsync(target, columnKey, value, DataGridRowMatchModes.Exact, cancellationToken);

    /// <summary>
    /// Calls <c>selectRow</c> by column Header key, cell value, and ordinal match mode.
    /// </summary>
    /// <param name="target">DataGrid selector.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="value">Cell display text to match.</param>
    /// <param name="match">Ordinal match mode (<see cref="DataGridRowMatchModes.Exact"/> or <see cref="DataGridRowMatchModes.Contains"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when selectRow succeeds.</returns>
    public async Task SelectRowAsync(
        SelectorQuery target,
        string columnKey,
        string value,
        string match,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ArgumentNullException.ThrowIfNull(value);
        ValidateRowMatchMode(match, value);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SelectRow,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new SelectRowParams
                            {
                                ColumnKey = columnKey,
                                Value = value,
                                Match = match,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "selectRow failed.");
    }

    /// <summary>
    /// Calls <c>clickColumnHeader</c>.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="columnKey">Column Header string.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when clickColumnHeader succeeds.</returns>
    public async Task ClickColumnHeaderAsync(SelectorQuery target, string columnKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(columnKey);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ClickColumnHeader,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ColumnKeyParams { ColumnKey = columnKey }, target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "clickColumnHeader failed.");
    }

    /// <summary>
    /// Calls <c>addRow</c>.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when addRow succeeds.</returns>
    public async Task AddRowAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.AddRow,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "addRow failed.");
    }

    /// <summary>
    /// Calls <c>deleteSelectedRows</c>.
    /// </summary>
    /// <param name="target">DataGrid automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when deleteSelectedRows succeeds.</returns>
    public async Task DeleteSelectedRowsAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.DeleteSelectedRows,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "deleteSelectedRows failed.");
    }

    /// <summary>
    /// Calls <c>expand</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when expand succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ExpandAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Expand,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "expand failed.");
    }

    /// <summary>
    /// Calls <c>collapse</c> for the element with the given automation id.
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when collapse succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task CollapseAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Collapse,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "collapse failed.");
    }

    /// <summary>
    /// Calls <c>listWindows</c> and returns session-local window descriptors.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Open windows in the target process.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task<ListWindowsResult> ListWindowsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ListWindows,
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "listWindows failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "listWindows returned no result.");
        }

        return resultElement.Deserialize<ListWindowsResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "listWindows result deserialized to null.");
    }

    /// <summary>
    /// Calls <c>switchWindow</c> to set the agent target window.
    /// </summary>
    /// <param name="windowId">Session-local window id from <see cref="ListWindowsAsync"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the switch succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SwitchWindowAsync(int windowId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SwitchWindow,
                    Params = JsonMessageCodec.SerializeParams(new WindowIdParams { WindowId = windowId }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "switchWindow failed.");
    }

    /// <summary>
    /// Calls <c>activateWindow</c> to perform best-effort activation on a window without changing the target window.
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when activation finishes.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ActivateWindowAsync(int? windowId = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ActivateWindow,
                    Params = JsonMessageCodec.SerializeParams(new WindowIdParams { WindowId = windowId }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "activateWindow failed.");
    }

    /// <summary>
    /// Calls <c>resizeWindow</c> to resize a window in device-independent pixels.
    /// </summary>
    /// <param name="width">Positive target width in DIP.</param>
    /// <param name="height">Positive target height in DIP.</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the resize finishes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive or finite.</exception>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ResizeWindowAsync(double width, double height, int? windowId = null, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be a positive finite number.");
        }

        if (!double.IsFinite(height) || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be a positive finite number.");
        }

        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ResizeWindow,
                    Params = JsonMessageCodec.SerializeParams(
                        new ResizeWindowParams
                        {
                            WindowId = windowId,
                            Width = width,
                            Height = height,
                        }
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "resizeWindow failed.");
    }

    /// <summary>
    /// Calls <c>moveWindow</c> to move a window in device-independent pixels.
    /// </summary>
    /// <param name="left">Target left edge coordinate in DIP.</param>
    /// <param name="top">Target top edge coordinate in DIP.</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the move finishes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="left"/> or <paramref name="top"/> is not finite.</exception>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task MoveWindowAsync(double left, double top, int? windowId = null, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(left))
        {
            throw new ArgumentOutOfRangeException(nameof(left), left, "Left must be a finite number.");
        }

        if (!double.IsFinite(top))
        {
            throw new ArgumentOutOfRangeException(nameof(top), top, "Top must be a finite number.");
        }

        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.MoveWindow,
                    Params = JsonMessageCodec.SerializeParams(
                        new MoveWindowParams
                        {
                            WindowId = windowId,
                            Left = left,
                            Top = top,
                        }
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "moveWindow failed.");
    }

    /// <summary>
    /// Calls <c>setWindowState</c> to change a window's state.
    /// </summary>
    /// <param name="state">Target window state (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>).</param>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the state change finishes.</returns>
    /// <exception cref="ArgumentException"><paramref name="state"/> is not a valid window state.</exception>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SetWindowStateAsync(string state, int? windowId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        if (!WindowStates.IsValid(state))
        {
            throw new ArgumentException($"State must be one of: {string.Join(", ", WindowStates.All)}.", nameof(state));
        }

        ThrowIfDisposed();
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SetWindowState,
                    Params = JsonMessageCodec.SerializeParams(new SetWindowStateParams { WindowId = windowId, State = state }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "setWindowState failed.");
    }

    /// <summary>
    /// Calls <c>invokeOpeningWindow</c> (non-blocking UI invoke for dialogs that may open).
    /// </summary>
    /// <param name="target">Target automation id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the invoke is queued.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task InvokeOpeningWindowAsync(SelectorQuery target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.InvokeOpeningWindow,
                    Params = JsonMessageCodec.SerializeParams(ApplyTarget(new ElementTargetParams(), target)),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "invokeOpeningWindow failed.");
    }

    /// <summary>
    /// Calls <c>armOpenFile</c> to arm the next Graft OpenFile seam with a path (OK).
    /// </summary>
    /// <param name="path">File path to return from the seam.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmOpenFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmOpenFile,
                    Params = JsonMessageCodec.SerializeParams(new DialogPathParams { Path = path }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armOpenFile failed.");
    }

    /// <summary>
    /// Calls <c>armOpenFile</c> to arm the next Graft OpenFile seam with one or more paths (OK).
    /// </summary>
    /// <param name="paths">File paths to return from the seam.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmOpenFileAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        var pathArray = new string[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(paths[i]))
            {
                throw new ArgumentException($"paths[{i}] must be a non-empty string.", nameof(paths));
            }

            pathArray[i] = paths[i];
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmOpenFile,
                    Params = JsonMessageCodec.SerializeParams(new DialogPathParams { Paths = pathArray }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armOpenFile failed.");
    }

    /// <summary>
    /// Calls <c>armOpenFileCancel</c> to arm the next Graft OpenFile seam as cancel.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmOpenFileCancelAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmOpenFileCancel,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armOpenFileCancel failed.");
    }

    /// <summary>
    /// Calls <c>armSaveFile</c> to arm the next Graft SaveFile seam with a path (OK).
    /// </summary>
    /// <param name="path">File path to return from the seam.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmSaveFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmSaveFile,
                    Params = JsonMessageCodec.SerializeParams(new DialogPathParams { Path = path }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armSaveFile failed.");
    }

    /// <summary>
    /// Calls <c>armSaveFileCancel</c> to arm the next Graft SaveFile seam as cancel.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmSaveFileCancelAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmSaveFileCancel,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armSaveFileCancel failed.");
    }

    /// <summary>
    /// Calls <c>armOpenFolder</c> to arm the next Graft OpenFolder seam with a path (OK).
    /// </summary>
    /// <param name="path">Folder path to return from the seam.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmOpenFolderAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmOpenFolder,
                    Params = JsonMessageCodec.SerializeParams(new DialogPathParams { Path = path }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armOpenFolder failed.");
    }

    /// <summary>
    /// Calls <c>armOpenFolderCancel</c> to arm the next Graft OpenFolder seam as cancel.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmOpenFolderCancelAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmOpenFolderCancel,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armOpenFolderCancel failed.");
    }

    /// <summary>
    /// Calls <c>armMessageBox</c> to arm the next MessageBox.Show with a result (OK).
    /// </summary>
    /// <param name="result">MessageBoxResult name: None, OK, Cancel, Yes, or No.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when arming succeeds.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ArmMessageBoxAsync(string result, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ArmMessageBox,
                    Params = JsonMessageCodec.SerializeParams(new MessageBoxArmParams { Result = result }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "armMessageBox failed.");
    }

    /// <summary>
    /// Calls <c>getLastMessageBox</c> to inspect the most recent intercepted <c>MessageBox.Show</c> payload.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Captured payload, or <see langword="null"/> if none was intercepted since the last reset.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task<MessageBoxCapture?> GetLastMessageBoxAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.GetLastMessageBox,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "getLastMessageBox failed.");
        if (response.Result is not { ValueKind: JsonValueKind.Object } resultElement)
        {
            return null;
        }

        return resultElement.Deserialize<MessageBoxCapture>(JsonMessageCodec.Options);
    }

    /// <summary>
    /// Calls <c>getDialogArms</c> to inspect which one-shot dialog test seams still have a pending arm without consuming them.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pending arm status for OpenFile, SaveFile, OpenFolder, and MessageBox.</returns>
    /// <exception cref="GraftException">RPC failed or result missing.</exception>
    public async Task<PendingDialogArmsResult> GetPendingDialogArmsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.GetDialogArms,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "getDialogArms failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "getDialogArms returned no result.");
        }

        return resultElement.Deserialize<PendingDialogArmsResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "getDialogArms result deserialized to null.");
    }

    /// <summary>
    /// Calls <c>getDiagnostics</c> to retrieve buffered application-side runtime diagnostics.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Captured diagnostic entries in chronological order (oldest first).</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task<GetDiagnosticsResult> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.GetDiagnostics,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "getDiagnostics failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "getDiagnostics returned no result.");
        }

        return resultElement.Deserialize<GetDiagnosticsResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "getDiagnostics result deserialized to null.");
    }

    /// <summary>
    /// Calls <c>clearDiagnostics</c> to reset the agent's buffered runtime diagnostics.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the buffer is cleared.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ClearDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ClearDiagnostics,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "clearDiagnostics failed.");
    }

    /// <summary>
    /// Calls <c>setFixedTime</c> to pin the app's registered <c>GraftClock</c> to a UTC timestamp.
    /// </summary>
    /// <param name="utcTime">Target timestamp (converted to UTC ISO-8601 round-trip format).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the clock is updated.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task SetFixedTimeAsync(DateTimeOffset utcTime, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SetFixedTime,
                    Params = JsonMessageCodec.SerializeParams(
                        new SetFixedTimeParams { UtcTime = utcTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) }
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "setFixedTime failed.");
    }

    /// <summary>
    /// Calls <c>advanceTime</c> to advance the app's registered <c>GraftClock</c> by <paramref name="delta"/>.
    /// </summary>
    /// <param name="delta">Non-negative duration to advance.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when due timers have fired.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delta"/> is negative.</exception>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task AdvanceTimeAsync(TimeSpan delta, CancellationToken cancellationToken = default)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Time advance delta must be non-negative.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.AdvanceTime,
                    Params = JsonMessageCodec.SerializeParams(new AdvanceTimeParams { DeltaMs = delta.TotalMilliseconds }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "advanceTime failed.");
    }

    /// <summary>
    /// Calls <c>resetClock</c> to restore the app's registered <c>GraftClock</c> to live system time.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the clock is reset.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ResetClockAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.ResetClock,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "resetClock failed.");
    }

    /// <summary>
    /// Calls <c>shutdown</c> to request a graceful shutdown of the app under test.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the agent acknowledges the shutdown request.</returns>
    /// <exception cref="GraftException">RPC failed.</exception>
    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Shutdown,
                    Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "shutdown failed.");
    }

    /// <summary>
    /// Calls <c>screenshot</c> and reads the following raw PNG frame.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed or frame mismatch.</exception>
    public Task<(ScreenshotResult Meta, byte[] PngBytes)> ScreenshotAsync(CancellationToken cancellationToken = default) =>
        ScreenshotAsync(target: null, cancellationToken);

    /// <summary>
    /// Calls <c>screenshot</c> for the target window, or an element clip when <paramref name="target"/> has a criterion.
    /// </summary>
    /// <param name="target">Element selector. Null clips the window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed or frame mismatch.</exception>
    public Task<(ScreenshotResult Meta, byte[] PngBytes)> ScreenshotAsync(SelectorQuery? target, CancellationToken cancellationToken = default) =>
        ScreenshotCoreAsync(target, runtimeId: null, options: null, cancellationToken);

    /// <summary>
    /// Calls <c>screenshot</c> with optional element clip, atomic target bounds measurement, padding crop, and background fill.
    /// </summary>
    /// <param name="target">Optional element selector. Null captures the target window.</param>
    /// <param name="options">Optional capture options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed or frame mismatch.</exception>
    public Task<(ScreenshotResult Meta, byte[] PngBytes)> ScreenshotAsync(
        SelectorQuery? target,
        ScreenshotCaptureOptions? options,
        CancellationToken cancellationToken = default
    ) => ScreenshotCoreAsync(target, runtimeId: null, options, cancellationToken);

    /// <summary>
    /// Calls <c>screenshot</c> for the target window, or an element clip when a selector is given.
    /// </summary>
    /// <param name="automationId">Optional automation id to clip.</param>
    /// <param name="runtimeId">Optional runtime id to clip when no selector field is set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Screenshot meta and PNG bytes.</returns>
    /// <exception cref="GraftException">RPC failed or frame mismatch.</exception>
    public Task<(ScreenshotResult Meta, byte[] PngBytes)> ScreenshotAsync(
        string? automationId,
        int? runtimeId,
        CancellationToken cancellationToken = default
    ) =>
        ScreenshotCoreAsync(
            string.IsNullOrWhiteSpace(automationId) ? null : new SelectorQuery { AutomationId = automationId },
            runtimeId,
            options: null,
            cancellationToken
        );

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Close the pipe first so any in-flight read/write holding _ioLock unblocks instead of deadlocking.
        await DisposeStreamOnceAsync().ConfigureAwait(false);

        if (TryAcquireIoLockRef())
        {
            var lockAcquired = false;
            try
            {
                await _ioLock.WaitAsync().ConfigureAwait(false);
                lockAcquired = true;
                ObserveAndClearParkedResponse();
                _abandoned.Clear();
                _broken = true;
            }
            finally
            {
                if (lockAcquired)
                {
                    _ioLock.Release();
                }

                ReleaseIoLockRef();
            }
        }

        ReleaseIoLockRef();
    }

    internal static DragOptions ValidateDragOptions(DragOptions? options) => (options ?? DragOptions.Default).ValidateAndNormalize();

    internal static HumanMouseOptions ValidateHumanMouseOptions(HumanMouseOptions? options)
    {
        var opts = options ?? HumanMouseOptions.Default;
        if (opts.Steps is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), opts.Steps, "Steps must be positive.");
        }

        if (opts.Easing is not (MouseEasings.EaseInOut or MouseEasings.Linear))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                opts.Easing,
                $"Easing must be '{MouseEasings.EaseInOut}' or '{MouseEasings.Linear}'."
            );
        }

        if (!double.IsFinite(opts.Curvature))
        {
            throw new ArgumentOutOfRangeException(nameof(options), opts.Curvature, "Curvature must be a finite number.");
        }

        if (!double.IsFinite(opts.OffsetX))
        {
            throw new ArgumentOutOfRangeException(nameof(options), opts.OffsetX, "OffsetX must be a finite number.");
        }

        if (!double.IsFinite(opts.OffsetY))
        {
            throw new ArgumentOutOfRangeException(nameof(options), opts.OffsetY, "OffsetY must be a finite number.");
        }

        return opts;
    }

    internal static string? ValidateScreenshotCaptureOptions(ScreenshotCaptureOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        if (options.PaddingPx is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.PaddingPx, "PaddingPx must be non-negative.");
        }

        if (!ScreenshotBackground.TryNormalize(options.Background, out var background))
        {
            throw new ArgumentException(
                $"Background must be '{ScreenshotBackground.Transparent}', '{ScreenshotBackground.Theme}', or '{ScreenshotBackground.White}'.",
                nameof(options)
            );
        }

        if (!ScreenshotDpi.IsValid(options.Dpi))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.Dpi,
                string.Create(CultureInfo.InvariantCulture, $"Dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}.")
            );
        }

        if (options.Targets is { Count: > 0 } targets)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var entry = targets[i];
                if (entry is null)
                {
                    throw new ArgumentException($"Targets[{i}] must not be null.", nameof(options));
                }

                if (entry.Selector is null)
                {
                    throw new ArgumentException($"Targets[{i}].Selector must not be null.", nameof(options));
                }

                if (!entry.Selector.HasCriterion)
                {
                    throw new ArgumentException($"Targets[{i}].Selector must specify at least one criterion.", nameof(options));
                }

                if (entry.Selector.Nth is < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(options), entry.Selector.Nth, $"Targets[{i}].Selector.Nth must be non-negative.");
                }
            }
        }

        return background;
    }

    internal static void ValidateRowMatchMode(string match, string value)
    {
        if (!DataGridRowMatchModes.IsValid(match))
        {
            throw new ArgumentOutOfRangeException(
                nameof(match),
                match,
                $"Match mode must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'."
            );
        }

        if (string.Equals(match, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && value.Length == 0)
        {
            throw new ArgumentException($"Value must be non-empty when match mode is '{DataGridRowMatchModes.Contains}'.", nameof(value));
        }
    }

    private async Task<(ScreenshotResult Meta, byte[] PngBytes)> ScreenshotCoreAsync(
        SelectorQuery? target,
        int? runtimeId,
        ScreenshotCaptureOptions? options,
        CancellationToken cancellationToken
    )
    {
        var background = ValidateScreenshotCaptureOptions(options);
        ThrowIfDisposed();

        var hasOptions =
            options is not null
            && (
                options.Targets is { Count: > 0 }
                || options.PaddingPx is not null
                || !string.IsNullOrWhiteSpace(options.Background)
                || options.Dpi is not null
                || options.IncludeObstacles
            );

        JsonElement? paramsElement = null;
        if (target?.HasCriterion == true || runtimeId is not null || hasOptions)
        {
            var holder = new ScreenshotParams();
            if (target?.HasCriterion == true)
            {
                ApplyTarget(holder, target);
            }

            if (runtimeId is not null)
            {
                holder.RuntimeId = runtimeId;
            }

            if (options is not null)
            {
                holder.PaddingPx = options.PaddingPx;
                holder.Background = background;
                holder.Dpi = options.Dpi;
                holder.IncludeObstacles = options.IncludeObstacles ? true : null;
                if (options.Targets is { Count: > 0 } targets)
                {
                    holder.Targets = targets
                        .Select(entry => new ScreenshotTargetParams
                        {
                            Id = entry.Id,
                            AutomationId = entry.Selector.AutomationId,
                            Name = entry.Selector.Name,
                            ControlType = entry.Selector.ControlType,
                            NearAutomationId = entry.Selector.NearAutomationId,
                            Nth = entry.Selector.Nth,
                        })
                        .ToList();
                }
            }

            paramsElement = JsonMessageCodec.SerializeParams(holder);
        }

        var (response, binary) = await SendCoreAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Screenshot,
                    Params = paramsElement,
                },
                expectsBinaryFollowUp: true,
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "screenshot failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "screenshot returned no result.");
        }

        var meta =
            resultElement.Deserialize<ScreenshotResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "screenshot result deserialized to null.");

        var pngBytes = binary ?? Array.Empty<byte>();
        if (pngBytes.Length != meta.ByteLength)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"screenshot byteLength mismatch: meta={meta.ByteLength}, frame={pngBytes.Length}."
            );
        }

        return (meta, pngBytes);
    }

    private async Task<string> GetCellTextCoreAsync(
        SelectorQuery target,
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (row is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "Row must be zero or positive.");
        }

        rowWhere?.Validate();
        if (column is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Column must be zero or positive.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.GetCellText,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new CellParams
                            {
                                Row = row,
                                RowWhere = rowWhere?.ToParams(),
                                Column = column,
                                ColumnKey = columnKey,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "getCellText failed.");
        if (response.Result is not { } resultElement)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "getCellText returned no result.");
        }

        var result =
            resultElement.Deserialize<CellTextResult>(JsonMessageCodec.Options)
            ?? throw new GraftException(GraftErrorCodes.ActionFailed, "getCellText result deserialized to null.");
        return result.Text;
    }

    private async Task SetCellValueCoreAsync(
        SelectorQuery target,
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        string value,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (row is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "Row must be zero or positive.");
        }

        rowWhere?.Validate();
        if (column is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Column must be zero or positive.");
        }

        ArgumentNullException.ThrowIfNull(value);
        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SetCellValue,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new CellParams
                            {
                                Row = row,
                                RowWhere = rowWhere?.ToParams(),
                                Column = column,
                                ColumnKey = columnKey,
                                Value = value,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "setCellValue failed.");
    }

    private async Task SelectCellCoreAsync(
        SelectorQuery target,
        int? row,
        DataGridRowCondition? rowWhere,
        int? column,
        string? columnKey,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        if (row is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, "Row must be zero or positive.");
        }

        rowWhere?.Validate();
        if (column is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Column must be zero or positive.");
        }

        ThrowIfDisposed();

        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.SelectCell,
                    Params = JsonMessageCodec.SerializeParams(
                        ApplyTarget(
                            new CellParams
                            {
                                Row = row,
                                RowWhere = rowWhere?.ToParams(),
                                Column = column,
                                ColumnKey = columnKey,
                            },
                            target
                        )
                    ),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        EnsureOk(response, "selectCell failed.");
    }

    private async Task HandshakeAsync(string token, CancellationToken cancellationToken)
    {
        var response = await SendAsync(
                new RequestMessage
                {
                    V = ProtocolVersion.Current,
                    Id = NextId(),
                    Method = ProtocolMethods.Handshake,
                    Params = JsonMessageCodec.SerializeParams(new HandshakeParams { Token = token }),
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        if (!response.Ok && response.Error?.Code == GraftErrorCodes.ProtocolVersionMismatch)
        {
            // Name both sides so the user knows which package to update.
            throw new GraftException(
                GraftErrorCodes.ProtocolVersionMismatch,
                $"{response.Error.Message} (This client is Graft.Core {CoreVersion}, protocol v={ProtocolVersion.Current}.)"
            );
        }

        EnsureOk(response, "Handshake failed.");
    }

    private static string CoreVersion =>
        typeof(AgentConnection)
            .Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()
            ?.InformationalVersion
        ?? typeof(AgentConnection).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private static async Task<NamedPipeClientStream> ConnectPipeAsync(string pipeName, CancellationToken cancellationToken)
    {
        var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await stream.ConnectAsync(200, cancellationToken).ConfigureAwait(false);
                    return stream;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<ResponseMessage> SendAsync(RequestMessage request, CancellationToken cancellationToken)
    {
        var (response, _) = await SendCoreAsync(request, expectsBinaryFollowUp: false, cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// Writes one request and reads its correlated response (plus the binary follow-up frame for an OK
    /// screenshot) while holding the I/O lock.
    /// </summary>
    /// <remarks>
    /// Responses to requests abandoned by an earlier cancellation are drained and discarded. Any other
    /// id mismatch or malformed frame means the stream can no longer be trusted, so the connection is
    /// marked broken and every later call fails fast with <c>pipe.disconnected</c>.
    /// </remarks>
    private async Task<(ResponseMessage Response, byte[]? Binary)> SendCoreAsync(
        RequestMessage request,
        bool expectsBinaryFollowUp,
        CancellationToken cancellationToken
    )
    {
        if (!TryAcquireIoLockRef())
        {
            throw new ObjectDisposedException(nameof(AgentConnection));
        }

        var lockAcquired = false;
        try
        {
            await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lockAcquired = true;
            ThrowIfDisposed();

            if (_broken)
            {
                throw new GraftException(
                    GraftErrorCodes.PipeDisconnected,
                    "Named pipe connection is unusable after an earlier protocol error. Relaunch or reconnect."
                );
            }

            // Reject pre-cancelled tokens before touching the stream so we never fault a healthy connection.
            cancellationToken.ThrowIfCancellationRequested();

            var writingRequest = false;
            var readingBinary = false;
            var written = false;
            ResponseMessage? response = null;
            try
            {
                // Drain any response left parked by an earlier cancellation before writing a new request.
                // Writing while a parked read is still pending can deadlock a zero-buffer Windows named pipe.
                while (_parkedResponse is not null)
                {
                    var stale = await ReadResponseOrParkAsync(cancellationToken).ConfigureAwait(false);
                    if (stale.Id is not null && _abandoned.Remove(stale.Id, out var staleHasBinary))
                    {
                        if (staleHasBinary && stale.Ok)
                        {
                            readingBinary = true;
                            _ = await FrameIO.ReadAsync(_stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                            readingBinary = false;
                        }

                        continue;
                    }

                    _broken = true;
                    var unexpectedIdMessage =
                        $"Unexpected response id '{stale.Id}' while draining a cancelled request before {request.Method}. "
                        + "The connection was marked unusable.";
                    throw new GraftException(GraftErrorCodes.PipeDisconnected, unexpectedIdMessage);
                }

                writingRequest = true;
                await JsonMessageCodec.WriteRequestAsync(_stream, request, cancellationToken).ConfigureAwait(false);
                writingRequest = false;
                written = true;

                while (true)
                {
                    var candidate = await ReadResponseOrParkAsync(cancellationToken).ConfigureAwait(false);
                    if (string.Equals(candidate.Id, request.Id, StringComparison.Ordinal))
                    {
                        response = candidate;
                        break;
                    }

                    if (candidate.Id is not null && _abandoned.Remove(candidate.Id, out var staleHasBinary))
                    {
                        if (staleHasBinary && candidate.Ok)
                        {
                            readingBinary = true;
                            _ = await FrameIO.ReadAsync(_stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                            readingBinary = false;
                        }

                        continue;
                    }

                    _broken = true;
                    var mismatchMessage =
                        $"Response id '{candidate.Id}' does not match request id '{request.Id}' ({request.Method}). "
                        + "The connection was marked unusable.";
                    throw new GraftException(GraftErrorCodes.PipeDisconnected, mismatchMessage);
                }

                byte[]? binary = null;
                if (expectsBinaryFollowUp && response.Ok)
                {
                    readingBinary = true;
                    binary = await FrameIO.ReadAsync(_stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                    readingBinary = false;
                }

                return (response, binary);
            }
            catch (OperationCanceledException) when (writingRequest || readingBinary)
            {
                // A cancelled mid-stream write or binary read may leave partial frame bytes on the pipe.
                await FaultLockedAsync().ConfigureAwait(false);
                throw;
            }
            catch (OperationCanceledException) when (written)
            {
                if (response is null)
                {
                    _abandoned[request.Id] = expectsBinaryFollowUp;
                }

                throw;
            }
            catch (IOException ex)
            {
                _broken = true;
                throw new GraftException(GraftErrorCodes.PipeDisconnected, "Named pipe connection was lost.", ex);
            }
            catch (ObjectDisposedException ex)
            {
                _broken = true;
                throw new GraftException(GraftErrorCodes.PipeDisconnected, "Named pipe connection was disposed.", ex);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _broken = true;
                throw new GraftException(GraftErrorCodes.PipeDisconnected, $"Received a malformed response frame: {ex.Message}", ex);
            }
        }
        finally
        {
            if (lockAcquired)
            {
                _ioLock.Release();
            }

            ReleaseIoLockRef();
        }
    }

    /// <summary>
    /// Reads the next response without cancelling the pipe read itself.
    /// </summary>
    /// <remarks>
    /// <see cref="Stream.ReadAsync(Memory{byte}, CancellationToken)"/> can throw while the read
    /// stays in flight. A later read on the same pipe then waits forever. On caller cancellation
    /// the in-flight read is parked for the next <see cref="SendCoreAsync"/>, which discards it
    /// via <see cref="_abandoned"/>.
    /// </remarks>
    private async Task<ResponseMessage> ReadResponseOrParkAsync(CancellationToken cancellationToken)
    {
        var readTask = _parkedResponse ?? JsonMessageCodec.ReadResponseAsync(_stream, CancellationToken.None);
        _parkedResponse = null;

        if (!cancellationToken.CanBeCanceled)
        {
            return await readTask.ConfigureAwait(false);
        }

        using var race = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cancelTask = Task.Delay(Timeout.Infinite, race.Token);
        var winner = await Task.WhenAny(readTask, cancelTask).ConfigureAwait(false);
        if (!race.IsCancellationRequested)
        {
            race.Cancel();
        }

        if (winner != readTask)
        {
            _parkedResponse = readTask;
            throw new OperationCanceledException(cancellationToken);
        }

        return await readTask.ConfigureAwait(false);
    }

    private string NextId() => Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void ObserveAndClearParkedResponse()
    {
        if (_parkedResponse is { } parked)
        {
            _parkedResponse = null;
            _ = parked.ContinueWith(
                static task => _ = task.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );
        }
    }

    private async Task FaultLockedAsync()
    {
        _broken = true;
        _abandoned.Clear();
        ObserveAndClearParkedResponse();
        await DisposeStreamOnceAsync().ConfigureAwait(false);
    }

    private ValueTask DisposeStreamOnceAsync() =>
        Interlocked.Exchange(ref _streamDisposed, 1) == 0 ? _stream.DisposeAsync() : ValueTask.CompletedTask;

    private bool TryAcquireIoLockRef()
    {
        while (true)
        {
            var current = Volatile.Read(ref _ioLockRefs);
            if (current == 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _ioLockRefs, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    private void ReleaseIoLockRef()
    {
        if (Interlocked.Decrement(ref _ioLockRefs) == 0)
        {
            _ioLock.Dispose();
        }
    }

    private static void EnsureOk(ResponseMessage response, string fallbackMessage)
    {
        if (response.Ok)
        {
            return;
        }

        var code = response.Error?.Code ?? GraftErrorCodes.ActionFailed;
        var message = response.Error?.Message ?? fallbackMessage;
        throw new GraftException(code, message);
    }

    private static T ApplyTarget<T>(T holder, SelectorQuery query)
        where T : ElementTargetParams
    {
        ArgumentNullException.ThrowIfNull(query);
        holder.AutomationId = query.AutomationId;
        holder.Name = query.Name;
        holder.ControlType = query.ControlType;
        holder.NearAutomationId = query.NearAutomationId;
        holder.Nth = query.Nth;
        return holder;
    }

    private static DragParams ApplyDrag(SelectorQuery from, SelectorQuery? to, DragOptions options)
    {
        var drag = ApplyTarget(new DragParams(), from);
        if (to is not null)
        {
            drag.ToAutomationId = to.AutomationId;
            drag.ToName = to.Name;
            drag.ToControlType = to.ControlType;
            drag.ToNearAutomationId = to.NearAutomationId;
            drag.ToNth = to.Nth;
        }

        drag.Button = string.Equals(options.Button, MouseButtons.Left, StringComparison.Ordinal) ? null : options.Button;
        drag.Modifiers = options.Modifiers;
        drag.Origin = string.Equals(options.Origin, DragPointOrigins.Center, StringComparison.Ordinal) ? null : options.Origin;
        drag.FromOffsetX = options.FromOffsetX;
        drag.FromOffsetY = options.FromOffsetY;
        drag.ToOffsetX = options.ToOffsetX;
        drag.ToOffsetY = options.ToOffsetY;
        return drag;
    }
}
