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
        Send(BuildDoubleClickInputs(absX, absY));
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
    public static void Drag(int fromScreenX, int fromScreenY, int toScreenX, int toScreenY)
    {
        MoveTo(fromScreenX, fromScreenY);
        var (fromAbsX, fromAbsY) = ToAbsolute(fromScreenX, fromScreenY);
        var (toAbsX, toAbsY) = ToAbsolute(toScreenX, toScreenY);
        DragCore(fromAbsX, fromAbsY, toAbsX, toAbsY, Send, Thread.Sleep);
    }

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
    /// Sends the drag mouse sequence and releases the left button in a best-effort <see langword="finally"/> block if it was pressed.
    /// </summary>
    internal static void DragCore(int fromAbsX, int fromAbsY, int toAbsX, int toAbsY, Action<NativeMethods.INPUT[]> send, Action<int> sleep)
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        var leftDownSent = false;
        var currentAbsX = fromAbsX;
        var currentAbsY = fromAbsY;

        send([CreateMouse(fromAbsX, fromAbsY, moveAbsolute | NativeMethods.MouseEventFLeftDown)]);
        leftDownSent = true;
        try
        {
            sleep(30);
            send([CreateMouse(toAbsX, toAbsY, moveAbsolute)]);
            currentAbsX = toAbsX;
            currentAbsY = toAbsY;
            sleep(30);
            send([CreateMouse(toAbsX, toAbsY, moveAbsolute | NativeMethods.MouseEventFLeftUp)]);
            leftDownSent = false;
        }
        finally
        {
            if (leftDownSent)
            {
                try
                {
                    send([CreateMouse(currentAbsX, currentAbsY, moveAbsolute | NativeMethods.MouseEventFLeftUp)]);
                }
                catch
                {
                    // Best-effort release so the original exception is never masked.
                }
            }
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

        var spanX = Math.Max(1, width - 1);
        var spanY = Math.Max(1, height - 1);
        var absX = (int)Math.Round((screenX - left) * 65535.0 / spanX);
        var absY = (int)Math.Round((screenY - top) * 65535.0 / spanY);
        return (Math.Clamp(absX, 0, 65535), Math.Clamp(absY, 0, 65535));
    }

    private static void Click(int screenX, int screenY, uint downFlag, uint upFlag)
    {
        if (!NativeMethods.SetCursorPos(screenX, screenY))
        {
            throw CreateFailed($"SetCursorPos failed at ({screenX},{screenY}).");
        }

        var (absX, absY) = ToAbsolute(screenX, screenY);
        Send(BuildClickInputs(absX, absY, downFlag, upFlag));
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

    private static ElementActionException CreateFailed(string message) => new(GraftErrorCodes.ActionFailed, message);
}

#endif
