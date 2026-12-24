using System.Runtime.InteropServices;
using Graft.Instrumentation.Actions;
using Graft.Protocol;

namespace Graft.Instrumentation.Input;

#if GRAFT_TEST

/// <summary>
/// Win32 <c>SendInput</c> helpers for mouse click and Unicode text (agent-side).
/// </summary>
public static class InputInjector
{
    /// <summary>
    /// Attempts to restore (if minimized) and bring <paramref name="windowHandle"/> to the foreground, verifying activation.
    /// </summary>
    /// <param name="windowHandle">HWND.</param>
    /// <returns><see langword="true"/> if <paramref name="windowHandle"/> is the foreground window; otherwise <see langword="false"/>.</returns>
    public static bool SetForegroundWindow(IntPtr windowHandle) =>
        SetForegroundWindowCore(
            windowHandle,
            NativeMethods.IsIconic,
            NativeMethods.ShowWindow,
            NativeMethods.SetForegroundWindow,
            NativeMethods.GetForegroundWindow,
            Thread.Sleep
        );

    /// <summary>
    /// Moves the cursor to screen coordinates and performs a left click.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    public static void LeftClick(int screenX, int screenY) =>
        Click(screenX, screenY, NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp);

    /// <summary>
    /// Moves the cursor to screen coordinates and performs a right click.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    public static void RightClick(int screenX, int screenY) =>
        Click(screenX, screenY, NativeMethods.MouseEventFRightDown, NativeMethods.MouseEventFRightUp);

    /// <summary>
    /// Moves the cursor to screen coordinates and performs a left double-click.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    public static void DoubleClick(int screenX, int screenY)
    {
        if (!NativeMethods.SetCursorPos(screenX, screenY))
        {
            throw CreateFailed($"SetCursorPos failed at ({screenX},{screenY}).");
        }

        var (absX, absY) = ToAbsolute(screenX, screenY);
        SendMouseClicksCore(BuildDoubleClickInputs(absX, absY), absX, absY, NativeMethods.MouseEventFLeftUp, SendRaw, Marshal.GetLastWin32Error);
    }

    /// <summary>
    /// Moves the cursor to screen coordinates without clicking.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    public static void MoveTo(int screenX, int screenY)
    {
        if (!NativeMethods.SetCursorPos(screenX, screenY))
        {
            throw CreateFailed($"SetCursorPos failed at ({screenX},{screenY}).");
        }

        var (absX, absY) = ToAbsolute(screenX, screenY);
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        Send([CreateMouse(absX, absY, moveAbsolute)]);
    }

    /// <summary>
    /// Drags with the left button from one screen point to another.
    /// </summary>
    /// <param name="fromScreenX">Start screen X.</param>
    /// <param name="fromScreenY">Start screen Y.</param>
    /// <param name="toScreenX">End screen X.</param>
    /// <param name="toScreenY">End screen Y.</param>
    public static void Drag(int fromScreenX, int fromScreenY, int toScreenX, int toScreenY) =>
        Drag(fromScreenX, fromScreenY, toScreenX, toScreenY, MouseButtons.Left, modifiers: null);

    /// <summary>
    /// Drags with <paramref name="button"/> and optional <paramref name="modifiers"/> from one screen point to another.
    /// </summary>
    /// <param name="fromScreenX">Start screen X.</param>
    /// <param name="fromScreenY">Start screen Y.</param>
    /// <param name="toScreenX">End screen X.</param>
    /// <param name="toScreenY">End screen Y.</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/>, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="modifiers">Optional modifier keys held during the drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).</param>
    public static void Drag(int fromScreenX, int fromScreenY, int toScreenX, int toScreenY, string button, IReadOnlyList<string>? modifiers = null)
    {
        ValidateButton(button);
        var normalizedModifiers = ValidateModifiers(modifiers);
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        MoveTo(fromScreenX, fromScreenY);
        var (fromAbsX, fromAbsY) = ToAbsolute(fromScreenX, fromScreenY);
        var (toAbsX, toAbsY) = ToAbsolute(toScreenX, toScreenY);
        DragCore(fromAbsX, fromAbsY, toAbsX, toAbsY, Send, ms => SleepWithCancellation(ms, shutdownToken), button, normalizedModifiers);
    }

    /// <summary>
    /// Default button press dwell duration for human-paced clicks, in milliseconds.
    /// </summary>
    public const int DefaultHumanPressMs = 50;

    /// <summary>
    /// Default pause between clicks for human-paced double-clicks, in milliseconds.
    /// </summary>
    public const int DefaultHumanDoubleClickIntervalMs = 80;

    /// <summary>
    /// Default dwell duration after button down and before button up in human-paced drags, in milliseconds.
    /// </summary>
    public const int DefaultHumanDragHoldMs = 30;

    /// <summary>
    /// Maximum step count accepted by human-paced mouse trajectory and wheel operations.
    /// </summary>
    internal const int MaxHumanSteps = 10_000;

    /// <summary>
    /// Maximum duration, dwell, or interval accepted by human-paced mouse operations, in milliseconds.
    /// </summary>
    internal const int MaxHumanDurationMs = 60_000;

    /// <summary>
    /// Maximum absolute quadratic Bezier curvature accepted for human-paced mouse trajectories.
    /// </summary>
    internal const double MaxHumanCurvature = 10.0;

    /// <summary>
    /// Moves to screen coordinates and scrolls the mouse wheel by <paramref name="delta"/>.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    /// <param name="delta">Wheel delta (typically multiples of 120; positive = away from user).</param>
    public static void Wheel(int screenX, int screenY, int delta)
    {
        MoveTo(screenX, screenY);
        var (absX, absY) = ToAbsolute(screenX, screenY);
        Send(BuildWheelInputs(absX, absY, delta));
    }

    /// <summary>
    /// Moves the cursor from its current position to screen coordinates along a deterministic eased trajectory.
    /// </summary>
    /// <param name="toScreenX">Target screen X in pixels.</param>
    /// <param name="toScreenY">Target screen Y in pixels.</param>
    /// <param name="motion">Motion timing, easing, and curvature.</param>
    public static void MoveHuman(int toScreenX, int toScreenY, HumanMouseMotion motion)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ValidateMotion(motion);
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        var (fromX, fromY) = GetCursorPosition();
        MoveHumanCore(fromX, fromY, toScreenX, toScreenY, motion, ToAbsolute, Send, ms => SleepWithCancellation(ms, shutdownToken));
    }

    /// <summary>
    /// Moves the cursor along a deterministic eased trajectory and clicks with a press dwell.
    /// </summary>
    /// <param name="toScreenX">Target screen X in pixels.</param>
    /// <param name="toScreenY">Target screen Y in pixels.</param>
    /// <param name="motion">Motion timing, easing, and curvature.</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/>, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    public static void ClickHuman(int toScreenX, int toScreenY, HumanMouseMotion motion, string button, int pressMs)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ValidateMotion(motion);
        ValidateButton(button);
        ValidateDuration(pressMs, "pressMs");
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        var (fromX, fromY) = GetCursorPosition();
        ClickHumanCore(fromX, fromY, toScreenX, toScreenY, motion, button, pressMs, ToAbsolute, Send, ms => SleepWithCancellation(ms, shutdownToken));
    }

    /// <summary>
    /// Moves the cursor along a deterministic eased trajectory and double-clicks with dwell and interval pauses.
    /// </summary>
    /// <param name="toScreenX">Target screen X in pixels.</param>
    /// <param name="toScreenY">Target screen Y in pixels.</param>
    /// <param name="motion">Motion timing, easing, and curvature.</param>
    /// <param name="pressMs">Button press dwell duration in milliseconds.</param>
    /// <param name="intervalMs">Pause between the two clicks in milliseconds.</param>
    public static void DoubleClickHuman(int toScreenX, int toScreenY, HumanMouseMotion motion, int pressMs, int intervalMs)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ValidateMotion(motion);
        ValidateDuration(pressMs, "pressMs");
        ValidateDuration(intervalMs, "intervalMs");
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        var (fromX, fromY) = GetCursorPosition();
        DoubleClickHumanCore(
            fromX,
            fromY,
            toScreenX,
            toScreenY,
            motion,
            pressMs,
            intervalMs,
            ToAbsolute,
            Send,
            ms => SleepWithCancellation(ms, shutdownToken)
        );
    }

    /// <summary>
    /// Moves to the source point, presses the left button, drags along an eased trajectory, and releases at the target.
    /// </summary>
    /// <param name="fromScreenX">Start screen X in pixels.</param>
    /// <param name="fromScreenY">Start screen Y in pixels.</param>
    /// <param name="toScreenX">End screen X in pixels.</param>
    /// <param name="toScreenY">End screen Y in pixels.</param>
    /// <param name="motion">Drag trajectory timing, easing, and curvature.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the start point before pressing.</param>
    /// <param name="holdMs">Dwell duration in milliseconds after pressing and before releasing.</param>
    public static void DragHuman(
        int fromScreenX,
        int fromScreenY,
        int toScreenX,
        int toScreenY,
        HumanMouseMotion motion,
        int moveDurationMs,
        int holdMs
    ) => DragHuman(fromScreenX, fromScreenY, toScreenX, toScreenY, motion, moveDurationMs, holdMs, MouseButtons.Left, modifiers: null);

    /// <summary>
    /// Moves to the source point, presses optional modifiers and <paramref name="button"/>, drags along an eased trajectory, and releases at the target.
    /// </summary>
    /// <param name="fromScreenX">Start screen X in pixels.</param>
    /// <param name="fromScreenY">Start screen Y in pixels.</param>
    /// <param name="toScreenX">End screen X in pixels.</param>
    /// <param name="toScreenY">End screen Y in pixels.</param>
    /// <param name="motion">Drag trajectory timing, easing, and curvature.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the start point before pressing.</param>
    /// <param name="holdMs">Dwell duration in milliseconds after pressing and before releasing.</param>
    /// <param name="button">Mouse button (<see cref="MouseButtons.Left"/>, <see cref="MouseButtons.Right"/>, or <see cref="MouseButtons.Middle"/>).</param>
    /// <param name="modifiers">Optional modifier keys held during the drag (<c>Control</c>/<c>Ctrl</c>, <c>Shift</c>, or <c>Alt</c>).</param>
    public static void DragHuman(
        int fromScreenX,
        int fromScreenY,
        int toScreenX,
        int toScreenY,
        HumanMouseMotion motion,
        int moveDurationMs,
        int holdMs,
        string button,
        IReadOnlyList<string>? modifiers = null
    )
    {
        ArgumentNullException.ThrowIfNull(motion);
        ValidateMotion(motion);
        ValidateDuration(moveDurationMs, "moveDurationMs");
        ValidateDuration(holdMs, "holdMs");
        ValidateButton(button);
        var normalizedModifiers = ValidateModifiers(modifiers);
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        var (cursorX, cursorY) = GetCursorPosition();
        DragHumanCore(
            cursorX,
            cursorY,
            fromScreenX,
            fromScreenY,
            toScreenX,
            toScreenY,
            motion,
            moveDurationMs,
            holdMs,
            ToAbsolute,
            Send,
            ms => SleepWithCancellation(ms, shutdownToken),
            button,
            normalizedModifiers
        );
    }

    /// <summary>
    /// Moves to screen coordinates and scrolls the mouse wheel across <paramref name="steps"/> paced steps.
    /// </summary>
    /// <param name="screenX">Screen X in pixels.</param>
    /// <param name="screenY">Screen Y in pixels.</param>
    /// <param name="delta">Total wheel delta.</param>
    /// <param name="steps">Number of wheel steps (must be positive).</param>
    /// <param name="intervalMs">Pause between wheel steps in milliseconds.</param>
    /// <param name="moveDurationMs">Duration in milliseconds to move to the target before scrolling.</param>
    public static void WheelHuman(int screenX, int screenY, int delta, int steps, int intervalMs, int moveDurationMs)
    {
        ValidateSteps(steps, "steps");
        ValidateDuration(intervalMs, "intervalMs");
        ValidateDuration(moveDurationMs, "moveDurationMs");
        var shutdownToken = Agent.ShutdownToken;
        ThrowIfShuttingDown(shutdownToken);
        var (cursorX, cursorY) = GetCursorPosition();
        WheelHumanCore(
            cursorX,
            cursorY,
            screenX,
            screenY,
            delta,
            steps,
            intervalMs,
            moveDurationMs,
            ToAbsolute,
            Send,
            ms => SleepWithCancellation(ms, shutdownToken)
        );
    }

    /// <summary>
    /// Types <paramref name="text"/> via Unicode key events (no chord DSL).
    /// </summary>
    /// <param name="text">Literal text to type (may be empty).</param>
    public static void TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return;
        }

        Send(BuildTypeTextInputs(text));
    }

    /// <summary>
    /// Sends Ctrl+A then Delete (select-all + clear) via virtual keys.
    /// </summary>
    public static void SelectAllAndDelete() => SelectAllAndDeleteCore(PressChord);

    /// <summary>
    /// Sends one keyboard chord (modifiers down → key → modifiers up).
    /// </summary>
    /// <param name="chord">Normalized chord.</param>
    public static void PressChord(KeyChord chord)
    {
        var inputs = BuildPressChordInputs(chord, static vk => NativeMethods.MapVirtualKey(vk, NativeMethods.MapVkToVsc));
        PressChordCore(inputs, SendRaw, Marshal.GetLastWin32Error);
    }

    /// <summary>
    /// Sends the Ctrl+A then Delete chords through <paramref name="pressChord"/>.
    /// </summary>
    internal static void SelectAllAndDeleteCore(Action<KeyChord> pressChord)
    {
        ArgumentNullException.ThrowIfNull(pressChord);
        pressChord(KeyChordParser.Parse("Control+A"));
        pressChord(KeyChordParser.Parse("Delete"));
    }

    /// <summary>
    /// Builds mouse inputs for a single button click at normalized virtual-desktop coordinates.
    /// </summary>
    internal static NativeMethods.INPUT[] BuildClickInputs(int absX, int absY, uint downFlag, uint upFlag)
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        return [CreateMouse(absX, absY, moveAbsolute | downFlag), CreateMouse(absX, absY, moveAbsolute | upFlag)];
    }

    /// <summary>
    /// Builds mouse inputs for a left double-click at normalized virtual-desktop coordinates.
    /// </summary>
    internal static NativeMethods.INPUT[] BuildDoubleClickInputs(int absX, int absY)
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        return
        [
            CreateMouse(absX, absY, moveAbsolute | NativeMethods.MouseEventFLeftDown),
            CreateMouse(absX, absY, moveAbsolute | NativeMethods.MouseEventFLeftUp),
            CreateMouse(absX, absY, moveAbsolute | NativeMethods.MouseEventFLeftDown),
            CreateMouse(absX, absY, moveAbsolute | NativeMethods.MouseEventFLeftUp),
        ];
    }

    /// <summary>
    /// Builds mouse inputs for moving and scrolling the wheel at normalized virtual-desktop coordinates.
    /// </summary>
    internal static NativeMethods.INPUT[] BuildWheelInputs(int absX, int absY, int delta)
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        return [CreateMouse(absX, absY, moveAbsolute), CreateMouseWheel(absX, absY, delta)];
    }

    /// <summary>
    /// Builds keyboard inputs for <paramref name="chord"/> (modifiers down, key down/up, modifiers up in reverse order).
    /// </summary>
    internal static NativeMethods.INPUT[] BuildPressChordInputs(KeyChord chord, Func<uint, uint> mapScanCode)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(mapScanCode);
        var (mods, key, extended) = KeyChordVirtualKeys.Resolve(chord);
        var inputs = new NativeMethods.INPUT[(mods.Length * 2) + 2];
        var index = 0;
        foreach (var mod in mods)
        {
            inputs[index++] = CreateVk(mod, keyUp: false, extended: false, mapScanCode);
        }

        inputs[index++] = CreateVk(key, keyUp: false, extended, mapScanCode);
        inputs[index++] = CreateVk(key, keyUp: true, extended, mapScanCode);

        for (var i = mods.Length - 1; i >= 0; i--)
        {
            inputs[index++] = CreateVk(mods[i], keyUp: true, extended: false, mapScanCode);
        }

        return inputs;
    }

    /// <summary>
    /// Restores <paramref name="windowHandle"/> if minimized and verifies foreground activation with bounded retries.
    /// </summary>
    internal static bool SetForegroundWindowCore(
        IntPtr windowHandle,
        Func<IntPtr, bool> isIconic,
        Func<IntPtr, int, bool> showWindow,
        Func<IntPtr, bool> setForeground,
        Func<IntPtr> getForeground,
        Action<int> sleep,
        int maxAttempts = 3,
        int retryDelayMs = 10
    )
    {
        if (windowHandle == IntPtr.Zero)
        {
            return false;
        }

        if (isIconic(windowHandle))
        {
            showWindow(windowHandle, NativeMethods.SwRestore);
        }
        else if (getForeground() == windowHandle)
        {
            return true;
        }

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            setForeground(windowHandle);
            if (getForeground() == windowHandle)
            {
                return true;
            }

            if (attempt + 1 < maxAttempts)
            {
                sleep(retryDelayMs);
            }
        }

        return false;
    }

    /// <summary>
    /// Sends a symmetric chord sequence (<c>[mods down, key down, key up, mods up]</c>) and performs
    /// best-effort key-up cleanup for any key whose down event was injected before a partial failure.
    /// </summary>
    internal static void PressChordCore(NativeMethods.INPUT[] inputs, Func<NativeMethods.INPUT[], uint> send, Func<int> getLastError)
    {
        var sent = send(inputs);
        if (sent == inputs.Length)
        {
            return;
        }

        var error = getLastError();
        if (sent > 0 && sent < inputs.Length)
        {
            var cleanup = BuildChordKeyUpCleanup(inputs, sent);
            if (cleanup.Length > 0)
            {
                try
                {
                    send(cleanup);
                }
                catch
                {
                    // Best-effort release so the original failure is never masked.
                }
            }
        }

        throw CreateFailed($"SendInput injected {sent}/{inputs.Length} events (Win32={error}).");
    }

    /// <summary>
    /// Builds compensating key-up events in LIFO order for keys pressed in the first <paramref name="sent"/>
    /// slots of a symmetric chord array without their mirrored key-up having been injected.
    /// </summary>
    internal static NativeMethods.INPUT[] BuildChordKeyUpCleanup(NativeMethods.INPUT[] inputs, uint sent)
    {
        var half = inputs.Length / 2;
        var lastPressedIndex = Math.Min((int)sent, half) - 1;
        if (lastPressedIndex < 0)
        {
            return [];
        }

        var cleanup = new List<NativeMethods.INPUT>(lastPressedIndex + 1);
        for (var i = lastPressedIndex; i >= 0; i--)
        {
            var mirrorIndex = inputs.Length - 1 - i;
            if (mirrorIndex >= sent)
            {
                cleanup.Add(inputs[mirrorIndex]);
            }
        }

        return cleanup.ToArray();
    }

    /// <summary>
    /// Sends the drag mouse and modifier sequence, guaranteeing best-effort button release and reverse-order modifier release in <see langword="finally"/>.
    /// </summary>
    internal static void DragCore(
        int fromAbsX,
        int fromAbsY,
        int toAbsX,
        int toAbsY,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep,
        string button = MouseButtons.Left,
        IReadOnlyList<string>? modifiers = null,
        Func<uint, uint>? mapScanCode = null
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        var (downFlag, upFlag) = ResolveButtonFlags(button);
        var modVks = KeyChordVirtualKeys.ResolveModifiers(ValidateModifiers(modifiers));
        var buttonDownSent = false;
        var pressedModCount = 0;
        var currentAbsX = fromAbsX;
        var currentAbsY = fromAbsY;

        try
        {
            for (var i = 0; i < modVks.Length; i++)
            {
                send([CreateVk(modVks[i], keyUp: false, extended: false, mapScanCode)]);
                pressedModCount++;
            }

            send([CreateMouse(fromAbsX, fromAbsY, moveAbsolute | downFlag)]);
            buttonDownSent = true;
            sleep(30);
            send([CreateMouse(toAbsX, toAbsY, moveAbsolute)]);
            currentAbsX = toAbsX;
            currentAbsY = toAbsY;
            sleep(30);
            send([CreateMouse(toAbsX, toAbsY, moveAbsolute | upFlag)]);
            buttonDownSent = false;

            for (var i = pressedModCount - 1; i >= 0; i--)
            {
                send([CreateVk(modVks[i], keyUp: true, extended: false, mapScanCode)]);
                pressedModCount--;
            }
        }
        finally
        {
            ReleaseDragCleanup(currentAbsX, currentAbsY, upFlag, buttonDownSent, modVks, pressedModCount, send, mapScanCode);
        }
    }

    /// <summary>
    /// Default frame interval (~60 Hz) used to derive step counts for human-paced mouse motion.
    /// </summary>
    internal const int DefaultHumanStepIntervalMs = 16;

    /// <summary>
    /// Sends a mouse click or double-click batch and emits a best-effort button-up event if a partial
    /// <c>SendInput</c> call left a button pressed down.
    /// </summary>
    internal static void SendMouseClicksCore(
        NativeMethods.INPUT[] inputs,
        int absX,
        int absY,
        uint upFlag,
        Func<NativeMethods.INPUT[], uint> send,
        Func<int> getLastError
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        var sent = send(inputs);
        if (sent == inputs.Length)
        {
            return;
        }

        var error = getLastError();
        if (sent < inputs.Length && sent % 2 == 1)
        {
            try
            {
                send([CreateMouse(absX, absY, moveAbsolute | upFlag)]);
            }
            catch
            {
                // Best-effort release so the original failure is never masked.
            }
        }

        throw CreateFailed($"SendInput injected {sent}/{inputs.Length} events (Win32={error}).");
    }

    /// <summary>
    /// Sleeps for <paramref name="milliseconds"/> while aborting immediately when <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    internal static void SleepWithCancellation(int milliseconds, CancellationToken cancellationToken)
    {
        ThrowIfShuttingDown(cancellationToken);
        if (milliseconds <= 0)
        {
            return;
        }

        if (cancellationToken.CanBeCanceled)
        {
            if (cancellationToken.WaitHandle.WaitOne(milliseconds))
            {
                ThrowIfShuttingDown(cancellationToken);
            }

            return;
        }

        Thread.Sleep(milliseconds);
    }

    /// <summary>
    /// Resolves the number of trajectory steps from <paramref name="durationMs"/> and optional <paramref name="steps"/>.
    /// </summary>
    internal static int ResolveHumanStepCount(int durationMs, int? steps)
    {
        ValidateDuration(durationMs, "durationMs");
        if (steps is { } explicitSteps)
        {
            ValidateSteps(explicitSteps, "steps");
            return explicitSteps;
        }

        if (durationMs == 0)
        {
            return 1;
        }

        return (int)Math.Ceiling(durationMs / (double)DefaultHumanStepIntervalMs) + 1;
    }

    /// <summary>
    /// Evaluates the requested easing curve at normalized progress <paramref name="t"/> in [0, 1].
    /// </summary>
    internal static double EvaluateEasing(double t, string easing)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);
        return easing switch
        {
            MouseEasings.EaseInOut => clamped < 0.5 ? 4.0 * clamped * clamped * clamped : 1.0 - (Math.Pow((-2.0 * clamped) + 2.0, 3.0) / 2.0),
            MouseEasings.Linear => clamped,
            _ => throw CreateFailed($"Unsupported easing '{easing}'. Expected '{MouseEasings.EaseInOut}' or '{MouseEasings.Linear}'."),
        };
    }

    /// <summary>
    /// Computes deterministic trajectory pixel coordinates from (<paramref name="fromX"/>, <paramref name="fromY"/>)
    /// to (<paramref name="toX"/>, <paramref name="toY"/>) using easing and an optional quadratic Bezier arc.
    /// </summary>
    internal static (int X, int Y)[] BuildTrajectoryPoints(
        int fromX,
        int fromY,
        int toX,
        int toY,
        int durationMs,
        int? steps = null,
        string easing = MouseEasings.EaseInOut,
        double curvature = 0.0
    )
    {
        ValidateEasing(easing);
        ValidateCurvature(curvature);
        var count = ResolveHumanStepCount(durationMs, steps);
        if (count == 1)
        {
            return [(toX, toY)];
        }

        var dx = (double)toX - fromX;
        var dy = (double)toY - fromY;
        var controlX = (((double)fromX + toX) / 2.0) + (-dy * curvature);
        var controlY = (((double)fromY + toY) / 2.0) + (dx * curvature);

        var points = new (int X, int Y)[count];
        for (var i = 0; i < count; i++)
        {
            if (i == count - 1)
            {
                points[i] = (toX, toY);
                continue;
            }

            var t = i / (double)(count - 1);
            var u = EvaluateEasing(t, easing);
            var inv = 1.0 - u;
            var x = (inv * inv * fromX) + (2.0 * inv * u * controlX) + (u * u * toX);
            var y = (inv * inv * fromY) + (2.0 * inv * u * controlY) + (u * u * toY);
            points[i] = ((int)Math.Clamp(Math.Round(x), int.MinValue, int.MaxValue), (int)Math.Clamp(Math.Round(y), int.MinValue, int.MaxValue));
        }

        return points;
    }

    /// <summary>
    /// Splits <paramref name="delta"/> deterministically across <paramref name="steps"/> entries whose sum equals <paramref name="delta"/>.
    /// </summary>
    internal static int[] SplitWheelDelta(int delta, int steps)
    {
        ValidateSteps(steps, "steps");
        var parts = new int[steps];
        var baseDelta = delta / steps;
        var remainder = delta % steps;
        var adjust = remainder > 0 ? 1 : -1;
        var absRemainder = Math.Abs(remainder);
        for (var i = 0; i < steps; i++)
        {
            parts[i] = baseDelta + (i < absRemainder ? adjust : 0);
        }

        return parts;
    }

    /// <summary>
    /// Moves the cursor across the eased trajectory points using injected conversion, send, and sleep delegates.
    /// </summary>
    internal static (int AbsX, int AbsY) MoveHumanCore(
        int fromX,
        int fromY,
        int toX,
        int toY,
        HumanMouseMotion motion,
        Func<int, int, (int AbsX, int AbsY)> toAbsolute,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        ValidateMotion(motion);
        var points = BuildTrajectoryPoints(fromX, fromY, toX, toY, motion.DurationMs, motion.Steps, motion.Easing, motion.Curvature);
        var elapsed = 0;
        var lastAbs = toAbsolute(points[0].X, points[0].Y);
        for (var i = 0; i < points.Length; i++)
        {
            if (i > 0 && motion.DurationMs > 0)
            {
                var targetElapsed = (int)Math.Round(motion.DurationMs * (double)i / (points.Length - 1));
                var delay = targetElapsed - elapsed;
                if (delay > 0)
                {
                    sleep(delay);
                    elapsed += delay;
                }
            }

            lastAbs = toAbsolute(points[i].X, points[i].Y);
            send([CreateMouse(lastAbs.AbsX, lastAbs.AbsY, moveAbsolute)]);
        }

        return lastAbs;
    }

    /// <summary>
    /// Moves along the trajectory and clicks the specified button with a press dwell and best-effort release on failure.
    /// </summary>
    internal static void ClickHumanCore(
        int fromX,
        int fromY,
        int toX,
        int toY,
        HumanMouseMotion motion,
        string button,
        int pressMs,
        Func<int, int, (int AbsX, int AbsY)> toAbsolute,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep
    )
    {
        ValidateMotion(motion);
        ValidateDuration(pressMs, "pressMs");
        var (downFlag, upFlag) = ResolveButtonFlags(button);
        var (absX, absY) = MoveHumanCore(fromX, fromY, toX, toY, motion, toAbsolute, send, sleep);
        PressAndRelease(absX, absY, downFlag, upFlag, pressMs, send, sleep);
    }

    /// <summary>
    /// Moves along the trajectory and performs a left double-click with dwell and inter-click interval pauses.
    /// </summary>
    internal static void DoubleClickHumanCore(
        int fromX,
        int fromY,
        int toX,
        int toY,
        HumanMouseMotion motion,
        int pressMs,
        int intervalMs,
        Func<int, int, (int AbsX, int AbsY)> toAbsolute,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep
    )
    {
        ValidateMotion(motion);
        ValidateDuration(pressMs, "pressMs");
        ValidateDuration(intervalMs, "intervalMs");
        var (absX, absY) = MoveHumanCore(fromX, fromY, toX, toY, motion, toAbsolute, send, sleep);
        PressAndRelease(absX, absY, NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp, pressMs, send, sleep);
        if (intervalMs > 0)
        {
            sleep(intervalMs);
        }

        PressAndRelease(absX, absY, NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp, pressMs, send, sleep);
    }

    /// <summary>
    /// Moves to the drag start, presses optional modifiers and the configured button, drags along the eased trajectory,
    /// and guarantees best-effort button and reverse-order modifier release in <see langword="finally"/>.
    /// </summary>
    internal static void DragHumanCore(
        int cursorX,
        int cursorY,
        int fromX,
        int fromY,
        int toX,
        int toY,
        HumanMouseMotion motion,
        int moveDurationMs,
        int holdMs,
        Func<int, int, (int AbsX, int AbsY)> toAbsolute,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep,
        string button = MouseButtons.Left,
        IReadOnlyList<string>? modifiers = null,
        Func<uint, uint>? mapScanCode = null
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        ValidateMotion(motion);
        ValidateDuration(moveDurationMs, "moveDurationMs");
        ValidateDuration(holdMs, "holdMs");
        var (downFlag, upFlag) = ResolveButtonFlags(button);
        var modVks = KeyChordVirtualKeys.ResolveModifiers(ValidateModifiers(modifiers));

        var startMotion = new HumanMouseMotion(moveDurationMs, Easing: motion.Easing, Curvature: motion.Curvature);
        var (currentAbsX, currentAbsY) = MoveHumanCore(cursorX, cursorY, fromX, fromY, startMotion, toAbsolute, send, sleep);
        var buttonDownSent = false;
        var pressedModCount = 0;

        try
        {
            for (var i = 0; i < modVks.Length; i++)
            {
                send([CreateVk(modVks[i], keyUp: false, extended: false, mapScanCode)]);
                pressedModCount++;
            }

            send([CreateMouse(currentAbsX, currentAbsY, moveAbsolute | downFlag)]);
            buttonDownSent = true;

            if (holdMs > 0)
            {
                sleep(holdMs);
            }

            var points = BuildTrajectoryPoints(fromX, fromY, toX, toY, motion.DurationMs, motion.Steps, motion.Easing, motion.Curvature);
            var elapsed = 0;
            for (var i = 0; i < points.Length; i++)
            {
                if (i > 0 && motion.DurationMs > 0)
                {
                    var targetElapsed = (int)Math.Round(motion.DurationMs * (double)i / (points.Length - 1));
                    var delay = targetElapsed - elapsed;
                    if (delay > 0)
                    {
                        sleep(delay);
                        elapsed += delay;
                    }
                }

                var nextAbs = toAbsolute(points[i].X, points[i].Y);
                send([CreateMouse(nextAbs.AbsX, nextAbs.AbsY, moveAbsolute)]);
                currentAbsX = nextAbs.AbsX;
                currentAbsY = nextAbs.AbsY;
            }

            if (holdMs > 0)
            {
                sleep(holdMs);
            }

            send([CreateMouse(currentAbsX, currentAbsY, moveAbsolute | upFlag)]);
            buttonDownSent = false;

            for (var i = pressedModCount - 1; i >= 0; i--)
            {
                send([CreateVk(modVks[i], keyUp: true, extended: false, mapScanCode)]);
                pressedModCount--;
            }
        }
        finally
        {
            ReleaseDragCleanup(currentAbsX, currentAbsY, upFlag, buttonDownSent, modVks, pressedModCount, send, mapScanCode);
        }
    }

    /// <summary>
    /// Moves to the target point and emits <paramref name="steps"/> paced wheel events totaling <paramref name="delta"/>.
    /// </summary>
    internal static void WheelHumanCore(
        int cursorX,
        int cursorY,
        int targetX,
        int targetY,
        int delta,
        int steps,
        int intervalMs,
        int moveDurationMs,
        Func<int, int, (int AbsX, int AbsY)> toAbsolute,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep
    )
    {
        ValidateSteps(steps, "steps");
        ValidateDuration(intervalMs, "intervalMs");
        ValidateDuration(moveDurationMs, "moveDurationMs");

        var (absX, absY) = MoveHumanCore(cursorX, cursorY, targetX, targetY, new HumanMouseMotion(moveDurationMs), toAbsolute, send, sleep);
        var deltas = SplitWheelDelta(delta, steps);
        for (var i = 0; i < deltas.Length; i++)
        {
            send([CreateMouseWheel(absX, absY, deltas[i])]);
            if (i + 1 < deltas.Length && intervalMs > 0)
            {
                sleep(intervalMs);
            }
        }
    }

    internal static void ValidateMotion(HumanMouseMotion motion)
    {
        ValidateDuration(motion.DurationMs, "durationMs");
        if (motion.Steps is { } steps)
        {
            ValidateSteps(steps, "steps");
        }

        ValidateEasing(motion.Easing);
        ValidateCurvature(motion.Curvature);
        ValidateFinite(motion.OffsetX, "offsetX");
        ValidateFinite(motion.OffsetY, "offsetY");
    }

    internal static void ValidateEasing(string easing)
    {
        if (easing is not (MouseEasings.EaseInOut or MouseEasings.Linear))
        {
            throw CreateFailed($"Unsupported easing '{easing}'. Expected '{MouseEasings.EaseInOut}' or '{MouseEasings.Linear}'.");
        }
    }

    internal static void ValidateButton(string button) => _ = ResolveButtonFlags(button);

    internal static IReadOnlyList<string> ValidateModifiers(IReadOnlyList<string>? modifiers)
    {
        try
        {
            return KeyChordParser.NormalizeModifiers(modifiers);
        }
        catch (ArgumentException ex)
        {
            throw CreateFailed(ex.Message);
        }
    }

    internal static IReadOnlyList<string> ValidateDragActionOptions(DragActionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateButton(options.Button);
        var normalizedModifiers = ValidateModifiers(options.Modifiers);
        ValidateDragPoint(options.FromPoint, "from");
        ValidateDragPoint(options.ToPoint, "to");
        return normalizedModifiers;
    }

    internal static void ValidateDragPoint(DragPointSpec? point, string side)
    {
        if (point is null)
        {
            return;
        }

        if (!DragPointOrigins.IsValid(point.Origin))
        {
            throw CreateFailed(
                $"Unsupported drag origin '{point.Origin}'. Expected '{DragPointOrigins.Center}', '{DragPointOrigins.TopLeft}', or '{DragPointOrigins.Ratio}'."
            );
        }

        ValidateFinite(point.X, $"{side}OffsetX");
        ValidateFinite(point.Y, $"{side}OffsetY");

        if (string.Equals(point.Origin, DragPointOrigins.TopLeft, StringComparison.Ordinal) && (point.X < 0.0 || point.Y < 0.0))
        {
            throw CreateFailed($"{side}OffsetX and {side}OffsetY must be zero or positive when origin is '{DragPointOrigins.TopLeft}'.");
        }

        if (string.Equals(point.Origin, DragPointOrigins.Ratio, StringComparison.Ordinal) && (point.X is < 0.0 or > 1.0 || point.Y is < 0.0 or > 1.0))
        {
            throw CreateFailed($"{side}OffsetX and {side}OffsetY must be between 0.0 and 1.0 when origin is '{DragPointOrigins.Ratio}'.");
        }
    }

    internal static void ValidateDuration(int value, string name)
    {
        if (value < 0 || value > MaxHumanDurationMs)
        {
            throw CreateFailed($"{name} must be between 0 and {MaxHumanDurationMs}.");
        }
    }

    internal static void ValidateSteps(int value, string name)
    {
        if (value <= 0 || value > MaxHumanSteps)
        {
            throw CreateFailed($"{name} must be between 1 and {MaxHumanSteps}.");
        }
    }

    internal static void ValidateCurvature(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > MaxHumanCurvature)
        {
            throw CreateFailed($"curvature must be a finite number between -{MaxHumanCurvature} and {MaxHumanCurvature}.");
        }
    }

    internal static void ValidateNonNegative(int value, string name)
    {
        if (value < 0)
        {
            throw CreateFailed($"{name} must be zero or positive.");
        }
    }

    internal static void ValidatePositive(int value, string name)
    {
        if (value <= 0)
        {
            throw CreateFailed($"{name} must be a positive integer.");
        }
    }

    internal static void ValidateFinite(double value, string name)
    {
        if (!double.IsFinite(value))
        {
            throw CreateFailed($"{name} must be a finite number.");
        }
    }

    /// <summary>
    /// Builds Win32 keyboard input events for <paramref name="text"/>, normalizing line endings to
    /// <c>VK_RETURN</c> and keeping UTF-16 surrogate pairs paired as high-down, low-down, high-up, low-up.
    /// </summary>
    internal static NativeMethods.INPUT[] BuildTypeTextInputs(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var inputs = new List<NativeMethods.INPUT>(text.Length * 2);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                inputs.Add(CreateVk(NativeMethods.VkReturn, keyUp: false, extended: false));
                inputs.Add(CreateVk(NativeMethods.VkReturn, keyUp: true, extended: false));
                continue;
            }

            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                var low = text[i + 1];
                inputs.Add(CreateUnicodeKey(ch, keyUp: false));
                inputs.Add(CreateUnicodeKey(low, keyUp: false));
                inputs.Add(CreateUnicodeKey(ch, keyUp: true));
                inputs.Add(CreateUnicodeKey(low, keyUp: true));
                i++;
                continue;
            }

            inputs.Add(CreateUnicodeKey(ch, keyUp: false));
            inputs.Add(CreateUnicodeKey(ch, keyUp: true));
        }

        return inputs.ToArray();
    }

    /// <summary>
    /// Maps a screen pixel to the 0..65535 range used by <c>MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK</c>,
    /// relative to the whole virtual desktop (secondary monitors and negative origins included).
    /// </summary>
    internal static (int AbsX, int AbsY) NormalizeToVirtualDesktop(int screenX, int screenY, int left, int top, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw CreateFailed($"Virtual desktop dimensions are invalid ({width}x{height}).");
        }

        var spanX = Math.Max(1.0, (double)width - 1.0);
        var spanY = Math.Max(1.0, (double)height - 1.0);
        var absX = (int)Math.Clamp(Math.Round(((double)screenX - left) * 65535.0 / spanX), 0.0, 65535.0);
        var absY = (int)Math.Clamp(Math.Round(((double)screenY - top) * 65535.0 / spanY), 0.0, 65535.0);
        return (absX, absY);
    }

    private static void Click(int screenX, int screenY, uint downFlag, uint upFlag)
    {
        if (!NativeMethods.SetCursorPos(screenX, screenY))
        {
            throw CreateFailed($"SetCursorPos failed at ({screenX},{screenY}).");
        }

        var (absX, absY) = ToAbsolute(screenX, screenY);
        SendMouseClicksCore(BuildClickInputs(absX, absY, downFlag, upFlag), absX, absY, upFlag, SendRaw, Marshal.GetLastWin32Error);
    }

    private static (int AbsX, int AbsY) ToAbsolute(int screenX, int screenY) =>
        NormalizeToVirtualDesktop(
            screenX,
            screenY,
            NativeMethods.GetSystemMetrics(NativeMethods.SmXVirtualScreen),
            NativeMethods.GetSystemMetrics(NativeMethods.SmYVirtualScreen),
            NativeMethods.GetSystemMetrics(NativeMethods.SmCxVirtualScreen),
            NativeMethods.GetSystemMetrics(NativeMethods.SmCyVirtualScreen)
        );

    private static uint SendRaw(NativeMethods.INPUT[] inputs) =>
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());

    private static void Send(NativeMethods.INPUT[] inputs)
    {
        var sent = SendRaw(inputs);
        if (sent != inputs.Length)
        {
            throw CreateFailed($"SendInput injected {sent}/{inputs.Length} events (Win32={Marshal.GetLastWin32Error()}).");
        }
    }

    private static NativeMethods.INPUT CreateMouse(int absX, int absY, uint flags) =>
        new()
        {
            Type = NativeMethods.InputMouse,
            Data = new NativeMethods.InputUnion
            {
                Mouse = new NativeMethods.MOUSEINPUT
                {
                    Dx = absX,
                    Dy = absY,
                    DwFlags = flags,
                },
            },
        };

    private static NativeMethods.INPUT CreateMouseWheel(int absX, int absY, int delta) =>
        new()
        {
            Type = NativeMethods.InputMouse,
            Data = new NativeMethods.InputUnion
            {
                Mouse = new NativeMethods.MOUSEINPUT
                {
                    Dx = absX,
                    Dy = absY,
                    MouseData = unchecked((uint)delta),
                    DwFlags =
                        NativeMethods.MouseEventFWheel
                        | NativeMethods.MouseEventFMove
                        | NativeMethods.MouseEventFAbsolute
                        | NativeMethods.MouseEventFVirtualDesk,
                },
            },
        };

    private static NativeMethods.INPUT CreateUnicodeKey(char ch, bool keyUp) =>
        new()
        {
            Type = NativeMethods.InputKeyboard,
            Data = new NativeMethods.InputUnion
            {
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    WVk = 0,
                    WScan = ch,
                    DwFlags = NativeMethods.KeyEventFUnicode | (keyUp ? NativeMethods.KeyEventFKeyUp : 0),
                },
            },
        };

    private static NativeMethods.INPUT CreateVk(byte vk, bool keyUp, bool extended, Func<uint, uint>? mapScanCode = null)
    {
        var scan = (ushort)(mapScanCode is null ? NativeMethods.MapVirtualKey(vk, NativeMethods.MapVkToVsc) : mapScanCode(vk));
        var flags = keyUp ? NativeMethods.KeyEventFKeyUp : 0u;
        if (extended)
        {
            flags |= NativeMethods.KeyEventFExtendedKey;
        }

        return new NativeMethods.INPUT
        {
            Type = NativeMethods.InputKeyboard,
            Data = new NativeMethods.InputUnion
            {
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    WVk = vk,
                    WScan = scan,
                    DwFlags = flags,
                },
            },
        };
    }

    private static void ThrowIfShuttingDown(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw CreateFailed("Mouse action was canceled because the agent is shutting down.");
        }
    }

    private static ElementActionException CreateFailed(string message) => new(GraftErrorCodes.ActionFailed, message);

    private static (uint Down, uint Up) ResolveButtonFlags(string button) =>
        button switch
        {
            MouseButtons.Left => (NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp),
            MouseButtons.Right => (NativeMethods.MouseEventFRightDown, NativeMethods.MouseEventFRightUp),
            MouseButtons.Middle => (NativeMethods.MouseEventFMiddleDown, NativeMethods.MouseEventFMiddleUp),
            _ => throw CreateFailed(
                $"Unsupported button '{button}'. Expected '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
            ),
        };

    private static void ReleaseDragCleanup(
        int currentAbsX,
        int currentAbsY,
        uint upFlag,
        bool buttonDownSent,
        byte[] modVks,
        int pressedModCount,
        Action<NativeMethods.INPUT[]> send,
        Func<uint, uint>? mapScanCode
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        if (buttonDownSent)
        {
            try
            {
                send([CreateMouse(currentAbsX, currentAbsY, moveAbsolute | upFlag)]);
            }
            catch
            {
                // Best-effort release so the original exception is never masked.
            }
        }

        for (var i = pressedModCount - 1; i >= 0; i--)
        {
            try
            {
                send([CreateVk(modVks[i], keyUp: true, extended: false, mapScanCode)]);
            }
            catch
            {
                // Best-effort release so the original exception is never masked.
            }
        }
    }

    private static void PressAndRelease(
        int absX,
        int absY,
        uint downFlag,
        uint upFlag,
        int pressMs,
        Action<NativeMethods.INPUT[]> send,
        Action<int> sleep
    )
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        var downSent = false;
        send([CreateMouse(absX, absY, moveAbsolute | downFlag)]);
        downSent = true;
        try
        {
            if (pressMs > 0)
            {
                sleep(pressMs);
            }

            send([CreateMouse(absX, absY, moveAbsolute | upFlag)]);
            downSent = false;
        }
        finally
        {
            if (downSent)
            {
                try
                {
                    send([CreateMouse(absX, absY, moveAbsolute | upFlag)]);
                }
                catch
                {
                    // Best-effort release so the original exception is never masked.
                }
            }
        }
    }

    private static (int X, int Y) GetCursorPosition()
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            throw CreateFailed($"GetCursorPos failed (Win32={Marshal.GetLastWin32Error()}).");
        }

        return (point.X, point.Y);
    }
}

#endif
