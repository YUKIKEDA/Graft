using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Input;
using Graft.Protocol;

namespace Graft.Instrumentation.Tests;

public sealed class InputInjectorTests
{
    /// <summary>
    /// TypeText with empty string is a no-op (does not throw).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - Call InputInjector.TypeText("")
    ///
    /// Expected:
    /// - Completes without exception
    /// </remarks>
    [Fact]
    public void TypeText_Empty_DoesNotThrow()
    {
        InputInjector.TypeText(string.Empty);
    }

    /// <summary>
    /// TypeText rejects null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - Call InputInjector.TypeText(null!)
    ///
    /// Expected:
    /// - ArgumentNullException
    /// </remarks>
    [Fact]
    public void TypeText_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => InputInjector.TypeText(null!));
    }

    /// <summary>
    /// Absolute SendInput coordinates are normalized against the whole virtual desktop (#85).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Virtual desktop layouts: single 1920x1080 primary; secondary monitor to the left (origin -1920,0, 3840x1080);
    ///   secondary monitor above (origin 0,-1080, 1920x2160)
    ///
    /// Steps:
    /// - NormalizeToVirtualDesktop for points at the corners and on the secondary monitor
    ///
    /// Expected:
    /// - The virtual desktop's top-left maps to (0,0) and bottom-right to (65535,65535)
    /// - A point on a negative-origin monitor maps inside the range instead of clamping to the primary
    /// </remarks>
    [Theory]
    [InlineData(0, 0, 0, 0, 1920, 1080, 0, 0)]
    [InlineData(1919, 1079, 0, 0, 1920, 1080, 65535, 65535)]
    [InlineData(-1920, 0, -1920, 0, 3840, 1080, 0, 0)]
    [InlineData(1919, 1079, -1920, 0, 3840, 1080, 65535, 65535)]
    [InlineData(-960, 540, -1920, 0, 3840, 1080, 16388, 32798)]
    [InlineData(0, 0, -1920, 0, 3840, 1080, 32776, 0)]
    [InlineData(960, -540, 0, -1080, 1920, 2160, 32785, 16391)]
    public void NormalizeToVirtualDesktop_MapsAcrossMonitors(int x, int y, int left, int top, int width, int height, int expectedX, int expectedY)
    {
        var (absX, absY) = InputInjector.NormalizeToVirtualDesktop(x, y, left, top, width, height);

        Assert.Equal(expectedX, absX);
        Assert.Equal(expectedY, absY);
    }

    /// <summary>
    /// NormalizeToVirtualDesktop throws ElementActionException when desktop width or height is non-positive.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Virtual desktop dimensions with width &lt;= 0 or height &lt;= 0 (0x1080, -10x1080, 1920x0, 1920x-1, 0x0).
    ///
    /// Steps:
    /// - Call InputInjector.NormalizeToVirtualDesktop with each invalid dimension pair.
    ///
    /// Expected:
    /// - Throws ElementActionException with GraftErrorCodes.ActionFailed.
    /// </remarks>
    [Theory]
    [InlineData(0, 1080)]
    [InlineData(-10, 1080)]
    [InlineData(1920, 0)]
    [InlineData(1920, -1)]
    [InlineData(0, 0)]
    public void NormalizeToVirtualDesktop_NonPositiveDimensions_Throws(int width, int height)
    {
        var ex = Assert.Throws<ElementActionException>(() => InputInjector.NormalizeToVirtualDesktop(0, 0, 0, 0, width, height));

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// BuildTypeTextInputs emits surrogate pairs in high-down, low-down, high-up, low-up order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Non-BMP strings containing an emoji (U+1F600) and a CJK Extension B character (U+2000B).
    ///
    /// Steps:
    /// - Call InputInjector.BuildTypeTextInputs for each string.
    ///
    /// Expected:
    /// - Emits four Unicode keyboard events ordered as high-down, low-down, high-up, low-up.
    /// </remarks>
    [Theory]
    [InlineData("\U0001F600")]
    [InlineData("\U0002000B")]
    public void BuildTypeTextInputs_SurrogatePair_EmitsPairedOrder(string text)
    {
        var inputs = InputInjector.BuildTypeTextInputs(text);

        Assert.Equal(4, inputs.Length);
        var high = text[0];
        var low = text[1];

        AssertUnicodeKey(inputs[0], high, keyUp: false);
        AssertUnicodeKey(inputs[1], low, keyUp: false);
        AssertUnicodeKey(inputs[2], high, keyUp: true);
        AssertUnicodeKey(inputs[3], low, keyUp: true);
    }

    /// <summary>
    /// BuildTypeTextInputs normalizes CRLF, LF, and CR line endings to a single VK_RETURN down and up pair.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Strings containing "\r\n", "\n", "\r", and a mixed sequence "a\r\nb\nc\rd".
    ///
    /// Steps:
    /// - Call InputInjector.BuildTypeTextInputs for each input string.
    ///
    /// Expected:
    /// - Each line ending produces exactly one VK_RETURN key-down followed by one VK_RETURN key-up event.
    /// - Surrounding BMP characters remain Unicode key-down and key-up pairs.
    /// </remarks>
    [Theory]
    [InlineData("\r\n", 1)]
    [InlineData("\n", 1)]
    [InlineData("\r", 1)]
    [InlineData("a\r\nb\nc\rd", 3)]
    public void BuildTypeTextInputs_LineEndings_NormalizedToSingleVkReturn(string text, int expectedEnterCount)
    {
        var inputs = InputInjector.BuildTypeTextInputs(text);

        var enterEvents = inputs.Where(i => i.Type == NativeMethods.InputKeyboard && i.Data.Keyboard.WVk == NativeMethods.VkReturn).ToArray();

        Assert.Equal(expectedEnterCount * 2, enterEvents.Length);
        for (var i = 0; i < enterEvents.Length; i += 2)
        {
            Assert.Equal(0u, enterEvents[i].Data.Keyboard.DwFlags & NativeMethods.KeyEventFUnicode);
            Assert.Equal(0u, enterEvents[i].Data.Keyboard.DwFlags & NativeMethods.KeyEventFKeyUp);
            Assert.Equal(NativeMethods.KeyEventFKeyUp, enterEvents[i + 1].Data.Keyboard.DwFlags & NativeMethods.KeyEventFKeyUp);
        }

        var expectedCharCount = text.Replace("\r\n", "\n", StringComparison.Ordinal).Count(ch => ch is not '\r' and not '\n');
        Assert.Equal((expectedEnterCount + expectedCharCount) * 2, inputs.Length);
    }

    /// <summary>
    /// DragCore sends left-down, move, and left-up in order without an extra release on success.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording sender and no-op sleep delegate.
    ///
    /// Steps:
    /// - Call InputInjector.DragCore from (100, 200) to (300, 400).
    ///
    /// Expected:
    /// - Sends exactly three events: LeftDown at (100, 200), Move at (300, 400), and LeftUp at (300, 400).
    /// </remarks>
    [Fact]
    public void DragCore_Success_SendsDownMoveUpWithoutExtraRelease()
    {
        var sent = new List<NativeMethods.INPUT>();

        InputInjector.DragCore(100, 200, 300, 400, inputs => sent.AddRange(inputs), _ => { });

        Assert.Equal(3, sent.Count);
        AssertMouseEvent(sent[0], 100, 200, NativeMethods.MouseEventFLeftDown);
        AssertMouseEvent(sent[1], 300, 400, expectedButtonFlag: 0u);
        AssertMouseEvent(sent[2], 300, 400, NativeMethods.MouseEventFLeftUp);
    }

    /// <summary>
    /// DragCore releases the left button at the start position when the move fails.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording sender that throws on the second call (move event).
    ///
    /// Steps:
    /// - Call InputInjector.DragCore from (100, 200) to (300, 400).
    ///
    /// Expected:
    /// - Original exception is rethrown.
    /// - A best-effort LeftUp event is sent at (100, 200).
    /// </remarks>
    [Fact]
    public void DragCore_MoveThrows_ReleasesLeftButtonAtStart()
    {
        var sent = new List<NativeMethods.INPUT>();
        var call = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragCore(
                100,
                200,
                300,
                400,
                inputs =>
                {
                    call++;
                    if (call == 2)
                    {
                        throw new InvalidOperationException("move failed");
                    }

                    sent.AddRange(inputs);
                },
                _ => { }
            )
        );

        Assert.Equal("move failed", ex.Message);
        Assert.Equal(2, sent.Count);
        AssertMouseEvent(sent[0], 100, 200, NativeMethods.MouseEventFLeftDown);
        AssertMouseEvent(sent[1], 100, 200, NativeMethods.MouseEventFLeftUp);
    }

    /// <summary>
    /// DragCore releases the left button at the destination when the sleep or left-up after move fails,
    /// without masking the original exception if the fallback release also throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording sender that throws on the third call (left-up) and also throws on the fallback release call.
    ///
    /// Steps:
    /// - Call InputInjector.DragCore from (100, 200) to (300, 400).
    ///
    /// Expected:
    /// - The original exception from the left-up call propagates unmasked.
    /// - A best-effort LeftUp attempt is made at (300, 400).
    /// </remarks>
    [Fact]
    public void DragCore_LeftUpAndFallbackThrow_ReleasesAtDestinationWithoutMaskingException()
    {
        var attempts = new List<NativeMethods.INPUT>();
        var call = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragCore(
                100,
                200,
                300,
                400,
                inputs =>
                {
                    call++;
                    attempts.AddRange(inputs);
                    if (call == 3)
                    {
                        throw new InvalidOperationException("original left-up failure");
                    }

                    if (call == 4)
                    {
                        throw new IOException("fallback release failure");
                    }
                },
                _ => { }
            )
        );

        Assert.Equal("original left-up failure", ex.Message);
        Assert.Equal(4, attempts.Count);
        AssertMouseEvent(attempts[0], 100, 200, NativeMethods.MouseEventFLeftDown);
        AssertMouseEvent(attempts[1], 300, 400, expectedButtonFlag: 0u);
        AssertMouseEvent(attempts[2], 300, 400, NativeMethods.MouseEventFLeftUp);
        AssertMouseEvent(attempts[3], 300, 400, NativeMethods.MouseEventFLeftUp);
    }

    /// <summary>
    /// DragCore does not send a left-up event when the initial left-down send throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording sender that throws on the first call (left-down).
    ///
    /// Steps:
    /// - Call InputInjector.DragCore from (100, 200) to (300, 400).
    ///
    /// Expected:
    /// - Original exception propagates and only the failed left-down call is attempted.
    /// </remarks>
    [Fact]
    public void DragCore_LeftDownThrows_DoesNotSendLeftUp()
    {
        var callCount = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragCore(
                100,
                200,
                300,
                400,
                _ =>
                {
                    callCount++;
                    throw new InvalidOperationException("left-down failed");
                },
                _ => { }
            )
        );

        Assert.Equal("left-down failed", ex.Message);
        Assert.Equal(1, callCount);
    }

    /// <summary>
    /// PressChord rejects null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - None
    ///
    /// Steps:
    /// - Call InputInjector.PressChord(null!)
    ///
    /// Expected:
    /// - Throws ArgumentNullException
    /// </remarks>
    [Fact]
    public void PressChord_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => InputInjector.PressChord(null!));
    }

    /// <summary>
    /// BuildPressChordInputs emits modifier-down, key-down, key-up, and modifier-up in reverse order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Parsed chord Control+A and deterministic scan-code mapper (vk + 0x100)
    ///
    /// Steps:
    /// - Call InputInjector.BuildPressChordInputs
    ///
    /// Expected:
    /// - Emits 4 keyboard events: Control down, A down, A up, Control up with mapped scan codes
    /// </remarks>
    [Fact]
    public void BuildPressChordInputs_SingleModifierAndKey_OrdersDownThenUp()
    {
        var chord = KeyChordParser.Parse("Control+A");

        var inputs = InputInjector.BuildPressChordInputs(chord, static vk => vk + 0x100u);

        Assert.Equal(4, inputs.Length);
        AssertVkKey(inputs[0], NativeMethods.VkControl, (ushort)(NativeMethods.VkControl + 0x100u), keyUp: false, extended: false);
        AssertVkKey(inputs[1], NativeMethods.VkA, (ushort)(NativeMethods.VkA + 0x100u), keyUp: false, extended: false);
        AssertVkKey(inputs[2], NativeMethods.VkA, (ushort)(NativeMethods.VkA + 0x100u), keyUp: true, extended: false);
        AssertVkKey(inputs[3], NativeMethods.VkControl, (ushort)(NativeMethods.VkControl + 0x100u), keyUp: true, extended: false);
    }

    /// <summary>
    /// BuildPressChordInputs reverses multiple modifier releases and marks extended keys.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Parsed chord Control+Shift+Delete (Delete is an extended key)
    ///
    /// Steps:
    /// - Call InputInjector.BuildPressChordInputs with deterministic scan-code mapper
    ///
    /// Expected:
    /// - Emits 6 events: Control down, Shift down, Delete(ext) down, Delete(ext) up, Shift up, Control up
    /// </remarks>
    [Fact]
    public void BuildPressChordInputs_MultipleModifiersAndExtendedKey_ReversesModifierReleaseAndSetsExtendedFlag()
    {
        var chord = KeyChordParser.Parse("Control+Shift+Delete");

        var inputs = InputInjector.BuildPressChordInputs(chord, static vk => vk);

        Assert.Equal(6, inputs.Length);
        AssertVkKey(inputs[0], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: false, extended: false);
        AssertVkKey(inputs[1], NativeMethods.VkShift, NativeMethods.VkShift, keyUp: false, extended: false);
        AssertVkKey(inputs[2], NativeMethods.VkDelete, NativeMethods.VkDelete, keyUp: false, extended: true);
        AssertVkKey(inputs[3], NativeMethods.VkDelete, NativeMethods.VkDelete, keyUp: true, extended: true);
        AssertVkKey(inputs[4], NativeMethods.VkShift, NativeMethods.VkShift, keyUp: true, extended: false);
        AssertVkKey(inputs[5], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);
    }

    /// <summary>
    /// SelectAllAndDeleteCore sends Control+A followed by Delete.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording chord delegate
    ///
    /// Steps:
    /// - Call InputInjector.SelectAllAndDeleteCore
    ///
    /// Expected:
    /// - First chord is Control+A
    /// - Second chord is Delete with no modifiers
    /// </remarks>
    [Fact]
    public void SelectAllAndDeleteCore_SendsControlAThenDelete()
    {
        var sent = new List<KeyChord>();

        InputInjector.SelectAllAndDeleteCore(sent.Add);

        Assert.Equal(2, sent.Count);
        Assert.Equal(["Control"], sent[0].Modifiers);
        Assert.Equal("A", sent[0].Key);
        Assert.Empty(sent[1].Modifiers);
        Assert.Equal("Delete", sent[1].Key);
    }

    /// <summary>
    /// BuildClickInputs emits button-down then button-up at the specified absolute coordinates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Left and right mouse button flag pairs
    ///
    /// Steps:
    /// - Call InputInjector.BuildClickInputs for each button pair
    ///
    /// Expected:
    /// - Returns two mouse events at (1000, 2000): down flag followed by up flag
    /// </remarks>
    [Theory]
    [InlineData(NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp)]
    [InlineData(NativeMethods.MouseEventFRightDown, NativeMethods.MouseEventFRightUp)]
    public void BuildClickInputs_LeftAndRight_EmitsDownThenUp(uint downFlag, uint upFlag)
    {
        var inputs = InputInjector.BuildClickInputs(1000, 2000, downFlag, upFlag);

        Assert.Equal(2, inputs.Length);
        AssertMouseEvent(inputs[0], 1000, 2000, downFlag);
        AssertMouseEvent(inputs[1], 1000, 2000, upFlag);
    }

    /// <summary>
    /// BuildDoubleClickInputs emits two consecutive left-button down/up pairs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Normalized absolute coordinates (1234, 5678)
    ///
    /// Steps:
    /// - Call InputInjector.BuildDoubleClickInputs
    ///
    /// Expected:
    /// - Returns four mouse events: LeftDown, LeftUp, LeftDown, LeftUp at (1234, 5678)
    /// </remarks>
    [Fact]
    public void BuildDoubleClickInputs_EmitsTwoDownUpPairs()
    {
        var inputs = InputInjector.BuildDoubleClickInputs(1234, 5678);

        Assert.Equal(4, inputs.Length);
        AssertMouseEvent(inputs[0], 1234, 5678, NativeMethods.MouseEventFLeftDown);
        AssertMouseEvent(inputs[1], 1234, 5678, NativeMethods.MouseEventFLeftUp);
        AssertMouseEvent(inputs[2], 1234, 5678, NativeMethods.MouseEventFLeftDown);
        AssertMouseEvent(inputs[3], 1234, 5678, NativeMethods.MouseEventFLeftUp);
    }

    /// <summary>
    /// BuildWheelInputs emits a move followed by a wheel event carrying the signed delta.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Positive (120) and negative (-120) wheel notch deltas
    ///
    /// Steps:
    /// - Call InputInjector.BuildWheelInputs for each delta
    ///
    /// Expected:
    /// - First event moves to (500, 600)
    /// - Second event has MouseEventFWheel and unchecked uint representation of delta
    /// </remarks>
    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void BuildWheelInputs_PositiveAndNegativeDelta_EmitsMoveThenWheel(int delta)
    {
        var inputs = InputInjector.BuildWheelInputs(500, 600, delta);

        Assert.Equal(2, inputs.Length);
        AssertMouseEvent(inputs[0], 500, 600, expectedButtonFlag: 0u);
        AssertMouseEvent(inputs[1], 500, 600, NativeMethods.MouseEventFWheel);
        Assert.Equal(unchecked((uint)delta), inputs[1].Data.Mouse.MouseData);
    }

    /// <summary>
    /// PressChordCore emits LIFO key-up cleanup for keys still down after a partial SendInput and preserves the original Win32 error.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Symmetric chord array for Ctrl+Shift+A ([CtrlD, ShiftD, AD, AU, ShiftU, CtrlU]).
    /// - Partial sent counts from 1 through 5.
    ///
    /// Steps:
    /// - Call InputInjector.PressChordCore with a fake send delegate returning each partial sent count.
    ///
    /// Expected:
    /// - Throws ElementActionException with GraftErrorCodes.ActionFailed referencing the original Win32 error code.
    /// - Sends a second compensating batch containing only the key-up events for still-pressed keys in LIFO order.
    /// </remarks>
    [Theory]
    [InlineData(1u, new ushort[] { NativeMethods.VkControl })]
    [InlineData(2u, new ushort[] { NativeMethods.VkShift, NativeMethods.VkControl })]
    [InlineData(3u, new ushort[] { NativeMethods.VkA, NativeMethods.VkShift, NativeMethods.VkControl })]
    [InlineData(4u, new ushort[] { NativeMethods.VkShift, NativeMethods.VkControl })]
    [InlineData(5u, new ushort[] { NativeMethods.VkControl })]
    public void PressChordCore_PartialSend_ReleasesPressedKeysInLifoOrder(uint sentCount, ushort[] expectedKeyUps)
    {
        var chord = CreateCtrlShiftAChord();
        var calls = new List<NativeMethods.INPUT[]>();
        var errorCalls = 0;

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.PressChordCore(
                chord,
                batch =>
                {
                    calls.Add(batch);
                    return calls.Count == 1 ? sentCount : (uint)batch.Length;
                },
                () =>
                {
                    errorCalls++;
                    return 5;
                }
            )
        );

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains($"{sentCount}/{chord.Length}", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Win32=5", ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, errorCalls);
        Assert.Equal(2, calls.Count);
        Assert.Equal(expectedKeyUps.Length, calls[1].Length);
        for (var i = 0; i < expectedKeyUps.Length; i++)
        {
            Assert.Equal(expectedKeyUps[i], calls[1][i].Data.Keyboard.WVk);
            Assert.Equal(NativeMethods.KeyEventFKeyUp, calls[1][i].Data.Keyboard.DwFlags & NativeMethods.KeyEventFKeyUp);
        }
    }

    /// <summary>
    /// PressChordCore does not emit cleanup events when zero or all events are injected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Symmetric chord array for Ctrl+Shift+A.
    ///
    /// Steps:
    /// - Call InputInjector.PressChordCore with sent=0 and sent=6.
    ///
    /// Expected:
    /// - When sent=0, throws ElementActionException after a single send call with no cleanup batch.
    /// - When sent=6, returns normally after a single send call.
    /// </remarks>
    [Fact]
    public void PressChordCore_ZeroOrCompleteSend_SkipsCleanup()
    {
        var chord = CreateCtrlShiftAChord();
        var zeroCalls = 0;

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.PressChordCore(
                chord,
                _ =>
                {
                    zeroCalls++;
                    return 0;
                },
                () => 5
            )
        );

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Equal(1, zeroCalls);

        var okCalls = 0;
        InputInjector.PressChordCore(
            chord,
            batch =>
            {
                okCalls++;
                return (uint)batch.Length;
            },
            () => 0
        );

        Assert.Equal(1, okCalls);
    }

    /// <summary>
    /// PressChordCore preserves the original ElementActionException if the best-effort cleanup send throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Symmetric chord array for Ctrl+Shift+A.
    /// - Fake send returns 2 on the first call and throws IOException on the cleanup call.
    ///
    /// Steps:
    /// - Call InputInjector.PressChordCore.
    ///
    /// Expected:
    /// - ElementActionException with Win32=87 propagates instead of IOException.
    /// </remarks>
    [Fact]
    public void PressChordCore_CleanupThrows_DoesNotMaskOriginalFailure()
    {
        var chord = CreateCtrlShiftAChord();
        var call = 0;

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.PressChordCore(
                chord,
                _ =>
                {
                    call++;
                    if (call == 1)
                    {
                        return 2;
                    }

                    throw new IOException("cleanup failed");
                },
                () => 87
            )
        );

        Assert.Equal(2, call);
        Assert.Contains("Win32=87", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// PressChordCore preserves extended-key flags on compensating key-up events.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Symmetric chord array for Ctrl+Delete where Delete carries KeyEventFExtendedKey.
    ///
    /// Steps:
    /// - Call InputInjector.BuildChordKeyUpCleanup with sent=2 (Ctrl down and Delete down injected).
    ///
    /// Expected:
    /// - Returns Delete key-up with KeyEventFExtendedKey followed by Ctrl key-up without KeyEventFExtendedKey.
    /// </remarks>
    [Fact]
    public void BuildChordKeyUpCleanup_ExtendedKey_PreservesExtendedFlag()
    {
        var chord = new[]
        {
            CreateTestVk(NativeMethods.VkControl, keyUp: false, extended: false),
            CreateTestVk(NativeMethods.VkDelete, keyUp: false, extended: true),
            CreateTestVk(NativeMethods.VkDelete, keyUp: true, extended: true),
            CreateTestVk(NativeMethods.VkControl, keyUp: true, extended: false),
        };

        var cleanup = InputInjector.BuildChordKeyUpCleanup(chord, sent: 2);

        Assert.Equal(2, cleanup.Length);
        Assert.Equal(NativeMethods.VkDelete, cleanup[0].Data.Keyboard.WVk);
        Assert.Equal(NativeMethods.KeyEventFKeyUp | NativeMethods.KeyEventFExtendedKey, cleanup[0].Data.Keyboard.DwFlags);
        Assert.Equal(NativeMethods.VkControl, cleanup[1].Data.Keyboard.WVk);
        Assert.Equal(NativeMethods.KeyEventFKeyUp, cleanup[1].Data.Keyboard.DwFlags);
    }

    /// <summary>
    /// SetForegroundWindowCore returns false for IntPtr.Zero without invoking Win32 delegates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - IntPtr.Zero handle and delegates that fail if called.
    ///
    /// Steps:
    /// - Call InputInjector.SetForegroundWindowCore with IntPtr.Zero.
    ///
    /// Expected:
    /// - Returns false and invokes no Win32 delegate.
    /// </remarks>
    [Fact]
    public void SetForegroundWindowCore_ZeroHandle_ReturnsFalseWithoutCalls()
    {
        var called = false;

        var result = InputInjector.SetForegroundWindowCore(
            IntPtr.Zero,
            _ =>
            {
                called = true;
                return false;
            },
            (_, _) =>
            {
                called = true;
                return false;
            },
            _ =>
            {
                called = true;
                return false;
            },
            () =>
            {
                called = true;
                return IntPtr.Zero;
            },
            _ => called = true
        );

        Assert.False(result);
        Assert.False(called);
    }

    /// <summary>
    /// SetForegroundWindowCore restores a minimized window, retries until foreground matches, and returns true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Non-zero target handle initially reported as iconic and not in foreground.
    /// - Foreground check matches target on the second attempt.
    ///
    /// Steps:
    /// - Call InputInjector.SetForegroundWindowCore.
    ///
    /// Expected:
    /// - Calls showWindow with SwRestore once, retries setForeground twice, sleeps once between attempts, and returns true.
    /// </remarks>
    [Fact]
    public void SetForegroundWindowCore_MinimizedAndDelayedForeground_RestoresRetriesAndReturnsTrue()
    {
        var target = new IntPtr(0x1234);
        var showCalls = new List<(IntPtr Handle, int Cmd)>();
        var setCalls = 0;
        var sleeps = 0;

        var result = InputInjector.SetForegroundWindowCore(
            target,
            _ => true,
            (h, cmd) =>
            {
                showCalls.Add((h, cmd));
                return true;
            },
            _ =>
            {
                setCalls++;
                return true;
            },
            () => setCalls >= 2 ? target : new IntPtr(0x9999),
            _ => sleeps++,
            maxAttempts: 3,
            retryDelayMs: 10
        );

        Assert.True(result);
        Assert.Single(showCalls);
        Assert.Equal((target, NativeMethods.SwRestore), showCalls[0]);
        Assert.Equal(2, setCalls);
        Assert.Equal(1, sleeps);
    }

    /// <summary>
    /// SetForegroundWindowCore returns false after maxAttempts when foreground remains another window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Non-zero target handle not iconic; getForeground always returns a different HWND even though setForeground returns true.
    ///
    /// Steps:
    /// - Call InputInjector.SetForegroundWindowCore with maxAttempts=3.
    ///
    /// Expected:
    /// - Invokes setForeground 3 times, sleeps 2 times, and returns false.
    /// </remarks>
    [Fact]
    public void SetForegroundWindowCore_ForegroundBlocked_ReturnsFalseAfterRetries()
    {
        var target = new IntPtr(0x1234);
        var other = new IntPtr(0x5678);
        var setCalls = 0;
        var sleeps = 0;

        var result = InputInjector.SetForegroundWindowCore(
            target,
            _ => false,
            (_, _) => true,
            _ =>
            {
                setCalls++;
                return true;
            },
            () => other,
            _ => sleeps++,
            maxAttempts: 3,
            retryDelayMs: 5
        );

        Assert.False(result);
        Assert.Equal(3, setCalls);
        Assert.Equal(2, sleeps);
    }

    /// <summary>
    /// BuildTrajectoryPoints starts at source, ends exactly at target, and progresses monotonically along linear and easeInOut curves.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Straight horizontal segment from (0, 0) to (100, 0) with durationMs=160 and steps=11
    ///
    /// Steps:
    /// - Call BuildTrajectoryPoints for both linear and easeInOut
    ///
    /// Expected:
    /// - First point is (0, 0), last point is (100, 0), and X never decreases
    /// - easeInOut starts slower than linear at step 1
    /// </remarks>
    [Theory]
    [InlineData(MouseEasings.Linear)]
    [InlineData(MouseEasings.EaseInOut)]
    public void BuildTrajectoryPoints_MonotonicStartToEnd(string easing)
    {
        var points = InputInjector.BuildTrajectoryPoints(0, 0, 100, 0, durationMs: 160, steps: 11, easing: easing, curvature: 0.0);

        Assert.Equal(11, points.Length);
        Assert.Equal((0, 0), points[0]);
        Assert.Equal((100, 0), points[^1]);
        for (var i = 1; i < points.Length; i++)
        {
            Assert.True(points[i].X >= points[i - 1].X, $"Step {i} regressed from {points[i - 1].X} to {points[i].X}.");
        }

        if (easing == MouseEasings.EaseInOut)
        {
            Assert.True(points[1].X < 10, $"Expected easeInOut step 1 X < 10, got {points[1].X}.");
        }
    }

    /// <summary>
    /// Non-zero curvature adds a deterministic perpendicular midpoint offset while keeping endpoints exact.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Horizontal segment from (0, 100) to (200, 100) with curvature=0.25 and steps=5
    ///
    /// Steps:
    /// - Call BuildTrajectoryPoints
    ///
    /// Expected:
    /// - Endpoints remain (0, 100) and (200, 100)
    /// - Midpoint Y shifts away from 100 by approximately 0.5 * dx * curvature (25px)
    /// </remarks>
    [Fact]
    public void BuildTrajectoryPoints_CurvatureOffsetsMidpoint()
    {
        var points = InputInjector.BuildTrajectoryPoints(0, 100, 200, 100, durationMs: 100, steps: 5, easing: MouseEasings.Linear, curvature: 0.25);

        Assert.Equal((0, 100), points[0]);
        Assert.Equal((200, 100), points[^1]);
        Assert.Equal(100, points[2].X);
        Assert.Equal(125, points[2].Y);
    }

    /// <summary>
    /// durationMs=0 or steps=1 emits a single move directly to the destination with zero sleeps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Start (10, 20), target (50, 60)
    ///
    /// Steps:
    /// - Call MoveHumanCore with durationMs=0 and with steps=1
    ///
    /// Expected:
    /// - Sends exactly one move at destination and performs no sleeps
    /// </remarks>
    [Theory]
    [InlineData(0, null)]
    [InlineData(100, 1)]
    public void MoveHumanCore_ZeroDurationOrSingleStep_MovesOnceWithoutSleep(int durationMs, int? steps)
    {
        var sent = new List<NativeMethods.INPUT[]>();
        var sleeps = new List<int>();

        InputInjector.MoveHumanCore(
            10,
            20,
            50,
            60,
            new Graft.Instrumentation.Actions.HumanMouseMotion(durationMs, steps),
            static (x, y) => (x, y),
            sent.Add,
            sleeps.Add
        );

        Assert.Single(sent);
        Assert.Equal(50, sent[0][0].Data.Mouse.Dx);
        Assert.Equal(60, sent[0][0].Data.Mouse.Dy);
        Assert.Empty(sleeps);
    }

    /// <summary>
    /// DragHumanCore releases the left mouse button in finally when a mid-flight move fails.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Send delegate throws on the second drag move after LeftDown has been sent
    ///
    /// Steps:
    /// - Invoke DragHumanCore and assert InvalidOperationException propagates
    ///
    /// Expected:
    /// - Final sent event is MouseEventFLeftUp so the button is never left stuck down
    /// </remarks>
    [Fact]
    public void DragHumanCore_MoveThrowsMidFlight_SendsLeftUpInFinally()
    {
        var events = new List<uint>();
        var movesAfterDown = 0;

        Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragHumanCore(
                0,
                0,
                10,
                10,
                110,
                10,
                new Graft.Instrumentation.Actions.HumanMouseMotion(100, Steps: 4),
                moveDurationMs: 0,
                holdMs: 10,
                static (x, y) => (x, y),
                inputs =>
                {
                    var flags = inputs[0].Data.Mouse.DwFlags;
                    events.Add(flags);
                    if ((flags & NativeMethods.MouseEventFLeftDown) != 0)
                    {
                        movesAfterDown = 1;
                    }
                    else if (movesAfterDown > 0 && (flags & NativeMethods.MouseEventFLeftUp) == 0)
                    {
                        movesAfterDown++;
                        if (movesAfterDown == 3)
                        {
                            throw new InvalidOperationException("injected failure");
                        }
                    }
                },
                static _ => { }
            )
        );

        Assert.True((events[^1] & NativeMethods.MouseEventFLeftUp) != 0, "Expected compensating LeftUp event in finally.");
    }

    /// <summary>
    /// SplitWheelDelta preserves exact total sum across steps for positive and negative deltas.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Positive, negative, and exact-multiple delta/step combinations
    ///
    /// Steps:
    /// - Call SplitWheelDelta
    ///
    /// Expected:
    /// - Array length equals steps and sum equals delta exactly
    /// </remarks>
    [Theory]
    [InlineData(360, 3)]
    [InlineData(100, 3)]
    [InlineData(-100, 3)]
    [InlineData(0, 4)]
    public void SplitWheelDelta_SumsToExactDelta(int delta, int steps)
    {
        var parts = InputInjector.SplitWheelDelta(delta, steps);

        Assert.Equal(steps, parts.Length);
        Assert.Equal(delta, parts.Sum());
    }

    /// <summary>
    /// ResolveHumanStepCount returns at least two trajectory points for small positive durations so sleeps run.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - durationMs values 0, 1, 16, and 17 with steps=null.
    ///
    /// Steps:
    /// - Call InputInjector.ResolveHumanStepCount for each duration.
    ///
    /// Expected:
    /// - durationMs=0 returns 1 point; durationMs=1 and 16 return 2 points; durationMs=17 returns 3 points.
    /// </remarks>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(16, 2)]
    [InlineData(17, 3)]
    public void ResolveHumanStepCount_DurationBoundary_IncludesStartAndEndPoints(int durationMs, int expectedCount)
    {
        Assert.Equal(expectedCount, InputInjector.ResolveHumanStepCount(durationMs, steps: null));
    }

    /// <summary>
    /// MoveHumanCore sleeps and emits start and destination points when durationMs is between 1 and 16 with steps=null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Start (10, 20), target (50, 60), durationMs=10, steps=null.
    ///
    /// Steps:
    /// - Call InputInjector.MoveHumanCore with recording send and sleep delegates.
    ///
    /// Expected:
    /// - Emits two move events ((10, 20) then (50, 60)) and sleeps once for 10 ms.
    /// </remarks>
    [Fact]
    public void MoveHumanCore_SmallPositiveDuration_EmitsStartAndEndWithSleep()
    {
        var sent = new List<NativeMethods.INPUT[]>();
        var sleeps = new List<int>();

        InputInjector.MoveHumanCore(10, 20, 50, 60, new HumanMouseMotion(DurationMs: 10), static (x, y) => (x, y), sent.Add, sleeps.Add);

        Assert.Equal(2, sent.Count);
        Assert.Equal((10, 20), (sent[0][0].Data.Mouse.Dx, sent[0][0].Data.Mouse.Dy));
        Assert.Equal((50, 60), (sent[1][0].Data.Mouse.Dx, sent[1][0].Data.Mouse.Dy));
        Assert.Equal([10], sleeps);
    }

    /// <summary>
    /// ResolveHumanStepCount and SplitWheelDelta reject excessive durations and step counts to prevent unbounded allocations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Values above InputInjector.MaxHumanDurationMs and InputInjector.MaxHumanSteps, including int.MaxValue.
    ///
    /// Steps:
    /// - Call ResolveHumanStepCount with excessive durationMs or steps, and SplitWheelDelta with excessive steps.
    ///
    /// Expected:
    /// - Each call throws ElementActionException with GraftErrorCodes.ActionFailed without allocating large arrays.
    /// </remarks>
    [Fact]
    public void HumanBounds_ExcessiveDurationOrSteps_ThrowsActionFailed()
    {
        var durationEx = Assert.Throws<ElementActionException>(() => InputInjector.ResolveHumanStepCount(int.MaxValue, steps: null));
        Assert.Equal(GraftErrorCodes.ActionFailed, durationEx.Code);

        var stepsEx = Assert.Throws<ElementActionException>(() => InputInjector.ResolveHumanStepCount(100, steps: int.MaxValue));
        Assert.Equal(GraftErrorCodes.ActionFailed, stepsEx.Code);

        var wheelEx = Assert.Throws<ElementActionException>(() => InputInjector.SplitWheelDelta(120, int.MaxValue));
        Assert.Equal(GraftErrorCodes.ActionFailed, wheelEx.Code);
    }

    /// <summary>
    /// BuildTrajectoryPoints rejects out-of-range curvature values and avoids integer overflow for extreme endpoints.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Curvature values outside [-MaxHumanCurvature, MaxHumanCurvature] and valid endpoints (int.MinValue, 0) to (int.MaxValue, 0).
    ///
    /// Steps:
    /// - Call BuildTrajectoryPoints with curvature=1e6 and -11.0.
    /// - Call BuildTrajectoryPoints with extreme int endpoints and curvature=0.0.
    ///
    /// Expected:
    /// - Excessive curvature throws ElementActionException with GraftErrorCodes.ActionFailed.
    /// - Extreme int endpoints complete without overflow and keep start and end coordinates exact.
    /// </remarks>
    [Fact]
    public void BuildTrajectoryPoints_CurvatureBoundsAndExtremeEndpoints_StaySafe()
    {
        var highEx = Assert.Throws<ElementActionException>(() =>
            InputInjector.BuildTrajectoryPoints(0, 0, 100, 0, durationMs: 100, steps: 5, easing: MouseEasings.Linear, curvature: 1e6)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, highEx.Code);

        var negEx = Assert.Throws<ElementActionException>(() =>
            InputInjector.BuildTrajectoryPoints(0, 0, 100, 0, durationMs: 100, steps: 5, easing: MouseEasings.Linear, curvature: -11.0)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, negEx.Code);

        var points = InputInjector.BuildTrajectoryPoints(
            int.MinValue,
            0,
            int.MaxValue,
            0,
            durationMs: 100,
            steps: 3,
            easing: MouseEasings.Linear,
            curvature: 0.0
        );
        Assert.Equal((int.MinValue, 0), points[0]);
        Assert.Equal((int.MaxValue, 0), points[^1]);
    }

    /// <summary>
    /// NormalizeToVirtualDesktop clamps extreme coordinates in double precision before converting to int.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Virtual desktop origin and coordinates that overflow 32-bit subtraction and double-to-int casts if unguarded.
    ///
    /// Steps:
    /// - Call NormalizeToVirtualDesktop with coordinates far above and below the virtual desktop bounds.
    ///
    /// Expected:
    /// - Coordinates far above the maximum clamp to 65535 instead of wrapping to 0; coordinates far below clamp to 0.
    /// </remarks>
    [Theory]
    [InlineData(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue, 100, 100, 65535, 65535)]
    [InlineData(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue, 100, 100, 0, 0)]
    public void NormalizeToVirtualDesktop_ExtremeOutOfRange_ClampsWithoutOverflow(
        int screenX,
        int screenY,
        int left,
        int top,
        int width,
        int height,
        int expectedX,
        int expectedY
    )
    {
        var (absX, absY) = InputInjector.NormalizeToVirtualDesktop(screenX, screenY, left, top, width, height);

        Assert.Equal(expectedX, absX);
        Assert.Equal(expectedY, absY);
    }

    /// <summary>
    /// SleepWithCancellation aborts a drag on shutdown and releases the held left mouse button in finally.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A CancellationTokenSource canceled inside the send callback right after MouseEventFLeftDown is emitted.
    ///
    /// Steps:
    /// - Invoke DragHumanCore with holdMs=5000 and sleep delegating to InputInjector.SleepWithCancellation.
    ///
    /// Expected:
    /// - Throws ElementActionException with GraftErrorCodes.ActionFailed promptly.
    /// - Final emitted mouse event is MouseEventFLeftUp.
    /// </remarks>
    [Fact]
    public void SleepWithCancellation_CanceledDuringDrag_ThrowsAndReleasesLeftButton()
    {
        using var cts = new CancellationTokenSource();
        var events = new List<uint>();

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.DragHumanCore(
                0,
                0,
                10,
                10,
                100,
                10,
                new HumanMouseMotion(DurationMs: 100, Steps: 3),
                moveDurationMs: 0,
                holdMs: 5000,
                static (x, y) => (x, y),
                inputs =>
                {
                    var flags = inputs[0].Data.Mouse.DwFlags;
                    events.Add(flags);
                    if ((flags & NativeMethods.MouseEventFLeftDown) != 0)
                    {
                        cts.Cancel();
                    }
                },
                ms => InputInjector.SleepWithCancellation(ms, cts.Token)
            )
        );

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.True((events[^1] & NativeMethods.MouseEventFLeftUp) != 0, "Expected LeftUp release on cancellation.");
    }

    /// <summary>
    /// SendMouseClicksCore emits a compensating button-up event only when a partial SendInput leaves a button down.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Click (2 events) and double-click (4 events) batches with partial sent counts 0, 1, 2, and 3.
    ///
    /// Steps:
    /// - Call InputInjector.SendMouseClicksCore with a fake send delegate returning each partial count and error code 5.
    ///
    /// Expected:
    /// - Throws ElementActionException with GraftErrorCodes.ActionFailed referencing Win32=5.
    /// - Odd partial counts (1 and 3) emit one compensating up event; even counts (0 and 2) emit no cleanup event.
    /// </remarks>
    [Theory]
    [InlineData(2, 0u, false)]
    [InlineData(2, 1u, true)]
    [InlineData(4, 1u, true)]
    [InlineData(4, 2u, false)]
    [InlineData(4, 3u, true)]
    public void SendMouseClicksCore_PartialSend_ReleasesOnlyWhenButtonRemainsDown(int inputCount, uint sentCount, bool expectsRelease)
    {
        var inputs =
            inputCount == 2
                ? InputInjector.BuildClickInputs(100, 200, NativeMethods.MouseEventFLeftDown, NativeMethods.MouseEventFLeftUp)
                : InputInjector.BuildDoubleClickInputs(100, 200);
        var calls = new List<NativeMethods.INPUT[]>();

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.SendMouseClicksCore(
                inputs,
                100,
                200,
                NativeMethods.MouseEventFLeftUp,
                batch =>
                {
                    calls.Add(batch);
                    return calls.Count == 1 ? sentCount : (uint)batch.Length;
                },
                () => 5
            )
        );

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains($"{sentCount}/{inputCount}", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Win32=5", ex.Message, StringComparison.Ordinal);
        if (expectsRelease)
        {
            Assert.Equal(2, calls.Count);
            Assert.Single(calls[1]);
            AssertMouseEvent(calls[1][0], 100, 200, NativeMethods.MouseEventFLeftUp);
        }
        else
        {
            Assert.Single(calls);
        }
    }

    /// <summary>
    /// SendMouseClicksCore preserves the original ElementActionException if the compensating button-up send throws.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Click batch (2 events) where the first send returns 1 and the cleanup send throws IOException.
    ///
    /// Steps:
    /// - Call InputInjector.SendMouseClicksCore.
    ///
    /// Expected:
    /// - ElementActionException referencing Win32=87 propagates unmasked.
    /// </remarks>
    [Fact]
    public void SendMouseClicksCore_CleanupThrows_DoesNotMaskOriginalFailure()
    {
        var inputs = InputInjector.BuildClickInputs(10, 20, NativeMethods.MouseEventFRightDown, NativeMethods.MouseEventFRightUp);
        var call = 0;

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.SendMouseClicksCore(
                inputs,
                10,
                20,
                NativeMethods.MouseEventFRightUp,
                _ =>
                {
                    call++;
                    if (call == 1)
                    {
                        return 1;
                    }

                    throw new IOException("cleanup failed");
                },
                () => 87
            )
        );

        Assert.Equal(2, call);
        Assert.Contains("Win32=87", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// NativeMethods.GetCursorPos captures Win32 last-error codes so InputInjector.GetCursorPosition reports accurate errors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Sentinel P/Invoke last error 12345 set before calling NativeMethods.GetCursorPos.
    ///
    /// Steps:
    /// - Set Marshal.SetLastPInvokeError(12345), call NativeMethods.GetCursorPos(out _), and read Marshal.GetLastWin32Error().
    ///
    /// Expected:
    /// - Marshal.GetLastWin32Error() is overwritten by the call and is no longer 12345.
    /// </remarks>
    [Fact]
    public void GetCursorPos_PInvoke_SetsLastError()
    {
        const int sentinel = 12345;
        System.Runtime.InteropServices.Marshal.SetLastPInvokeError(sentinel);
        _ = NativeMethods.GetCursorPos(out _);
        var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        Assert.NotEqual(sentinel, error);
    }

    /// <summary>
    /// KeyChordVirtualKeys.ResolveModifiers maps canonical modifiers to expected Win32 virtual keys (including Alt to VkMenu) and rejects invalid tokens.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Canonical modifier lists and invalid tokens (Win, Ctrl)
    ///
    /// Steps:
    /// - Call KeyChordVirtualKeys.ResolveModifiers with empty, [Control, Shift, Alt], null, and unknown inputs
    ///
    /// Expected:
    /// - Maps Control->0x11, Shift->0x10, Alt->0x12 (VkMenu) in press order
    /// - Null throws ArgumentNullException and unknown tokens throw ArgumentException
    /// </remarks>
    [Fact]
    public void KeyChordVirtualKeys_ResolveModifiers_MapsCanonicalTokensAndRejectsUnknown()
    {
        Assert.Empty(KeyChordVirtualKeys.ResolveModifiers(Array.Empty<string>()));
        Assert.Equal(
            [NativeMethods.VkControl, NativeMethods.VkShift, NativeMethods.VkMenu],
            KeyChordVirtualKeys.ResolveModifiers(["Control", "Shift", "Alt"])
        );
        Assert.Equal((byte)0x12, NativeMethods.VkMenu);
        Assert.Throws<ArgumentNullException>(() => KeyChordVirtualKeys.ResolveModifiers(null!));
        Assert.Throws<ArgumentException>(() => KeyChordVirtualKeys.ResolveModifiers(["Win"]));
        Assert.Throws<ArgumentException>(() => KeyChordVirtualKeys.ResolveModifiers(["Ctrl"]));
    }

    /// <summary>
    /// ClickHumanCore supports MouseButtons.Middle using MouseEventFMiddleDown and MouseEventFMiddleUp.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Recording sender and no-op sleep delegate
    ///
    /// Steps:
    /// - Call InputInjector.ClickHumanCore with button="middle"
    ///
    /// Expected:
    /// - Emits move, MiddleDown, and MiddleUp events
    /// - Unsupported button throws ElementActionException with ActionFailed
    /// </remarks>
    [Fact]
    public void ClickHumanCore_MiddleButton_EmitsMiddleDownAndUp()
    {
        var sent = new List<NativeMethods.INPUT>();

        InputInjector.ClickHumanCore(
            0,
            0,
            100,
            200,
            new HumanMouseMotion(DurationMs: 0),
            MouseButtons.Middle,
            pressMs: 10,
            static (x, y) => (x, y),
            inputs => sent.AddRange(inputs),
            _ => { }
        );

        Assert.Equal(3, sent.Count);
        AssertMouseEvent(sent[0], 100, 200, expectedButtonFlag: 0u);
        AssertMouseEvent(sent[1], 100, 200, NativeMethods.MouseEventFMiddleDown);
        AssertMouseEvent(sent[2], 100, 200, NativeMethods.MouseEventFMiddleUp);

        var ex = Assert.Throws<ElementActionException>(() =>
            InputInjector.ClickHumanCore(
                0,
                0,
                100,
                200,
                new HumanMouseMotion(DurationMs: 0),
                "xbutton1",
                pressMs: 10,
                static (x, y) => (x, y),
                _ => { },
                _ => { }
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// DragCore emits right or middle button flags and wraps the drag with forward-order modifier downs and reverse-order modifier ups.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Buttons right and middle paired with modifiers ["Ctrl", "Shift", "Alt"]
    ///
    /// Steps:
    /// - Call InputInjector.DragCore with a recording sender and deterministic scan-code mapper
    ///
    /// Expected:
    /// - Emits Control down, Shift down, Alt down, button down, move, button up, Alt up, Shift up, Control up
    /// </remarks>
    [Theory]
    [InlineData(MouseButtons.Right, NativeMethods.MouseEventFRightDown, NativeMethods.MouseEventFRightUp)]
    [InlineData(MouseButtons.Middle, NativeMethods.MouseEventFMiddleDown, NativeMethods.MouseEventFMiddleUp)]
    public void DragCore_RightAndMiddleWithModifiers_SendsLifoSequence(string button, uint downFlag, uint upFlag)
    {
        var sent = new List<NativeMethods.INPUT>();

        InputInjector.DragCore(100, 200, 300, 400, inputs => sent.AddRange(inputs), _ => { }, button, ["Ctrl", "Shift", "Alt"], static vk => vk);

        Assert.Equal(9, sent.Count);
        AssertVkKey(sent[0], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: false, extended: false);
        AssertVkKey(sent[1], NativeMethods.VkShift, NativeMethods.VkShift, keyUp: false, extended: false);
        AssertVkKey(sent[2], NativeMethods.VkMenu, NativeMethods.VkMenu, keyUp: false, extended: false);
        AssertMouseEvent(sent[3], 100, 200, downFlag);
        AssertMouseEvent(sent[4], 300, 400, expectedButtonFlag: 0u);
        AssertMouseEvent(sent[5], 300, 400, upFlag);
        AssertVkKey(sent[6], NativeMethods.VkMenu, NativeMethods.VkMenu, keyUp: true, extended: false);
        AssertVkKey(sent[7], NativeMethods.VkShift, NativeMethods.VkShift, keyUp: true, extended: false);
        AssertVkKey(sent[8], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);
    }

    /// <summary>
    /// DragCore releases the mouse button and only still-pressed modifiers in reverse order regardless of which SendInput step fails.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Two modifiers ["Control", "Alt"] and middle button (7 sends on happy path: CtrlDown, AltDown, MidDown, Move, MidUp, AltUp, CtrlUp)
    /// - Failure injected on each send index 1 through 7
    ///
    /// Steps:
    /// - Call InputInjector.DragCore throwing InvalidOperationException on failOnCall
    ///
    /// Expected:
    /// - Original InvalidOperationException propagates
    /// - Cleanup sends exact reverse-order releases for only the still-held button and modifiers
    /// </remarks>
    [Theory]
    [InlineData(1, false, new byte[0])]
    [InlineData(2, false, new byte[] { NativeMethods.VkControl })]
    [InlineData(3, false, new byte[] { NativeMethods.VkMenu, NativeMethods.VkControl })]
    [InlineData(4, true, new byte[] { NativeMethods.VkMenu, NativeMethods.VkControl })]
    [InlineData(5, true, new byte[] { NativeMethods.VkMenu, NativeMethods.VkControl })]
    [InlineData(6, false, new byte[] { NativeMethods.VkMenu, NativeMethods.VkControl })]
    [InlineData(7, false, new byte[] { NativeMethods.VkControl })]
    public void DragCore_FailureAtAnyStep_ReleasesOnlyRemainingButtonAndModifiersInReverseOrder(
        int failOnCall,
        bool expectCleanupButtonUp,
        byte[] expectedCleanupModifierVks
    )
    {
        var cleanup = new List<NativeMethods.INPUT>();
        var call = 0;
        var failed = false;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragCore(
                100,
                200,
                300,
                400,
                inputs =>
                {
                    call++;
                    if (call == failOnCall)
                    {
                        failed = true;
                        throw new InvalidOperationException($"fail-{failOnCall}");
                    }

                    if (failed)
                    {
                        cleanup.AddRange(inputs);
                    }
                },
                _ => { },
                MouseButtons.Middle,
                ["Control", "Alt"],
                static vk => vk
            )
        );

        Assert.Equal($"fail-{failOnCall}", ex.Message);
        var idx = 0;
        if (expectCleanupButtonUp)
        {
            Assert.True(cleanup.Count > 0, "Expected button-up cleanup event.");
            var expectedX = failOnCall >= 5 ? 300 : 100;
            var expectedY = failOnCall >= 5 ? 400 : 200;
            AssertMouseEvent(cleanup[idx++], expectedX, expectedY, NativeMethods.MouseEventFMiddleUp);
        }

        Assert.Equal(expectedCleanupModifierVks.Length, cleanup.Count - idx);
        for (var i = 0; i < expectedCleanupModifierVks.Length; i++)
        {
            AssertVkKey(cleanup[idx + i], expectedCleanupModifierVks[i], expectedCleanupModifierVks[i], keyUp: true, extended: false);
        }
    }

    /// <summary>
    /// DragCore still attempts every remaining modifier release in finally even if best-effort button-up and an earlier modifier-up throw, without masking the primary exception.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DragCore with ["Control", "Shift"] and Right button where move throws primary InvalidOperationException, and cleanup button-up and Shift-up also throw IOException
    ///
    /// Steps:
    /// - Call InputInjector.DragCore
    ///
    /// Expected:
    /// - Primary InvalidOperationException propagates unmasked
    /// - Cleanup attempts RightUp, Shift key-up, and Control key-up in order
    /// </remarks>
    [Fact]
    public void DragCore_CleanupThrowsPerSend_StillReleasesRemainingModifiersWithoutMaskingPrimary()
    {
        var cleanupAttempts = new List<NativeMethods.INPUT>();
        var call = 0;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragCore(
                10,
                20,
                30,
                40,
                inputs =>
                {
                    call++;
                    if (call == 4)
                    {
                        throw new InvalidOperationException("primary move failure");
                    }

                    if (call > 4)
                    {
                        cleanupAttempts.AddRange(inputs);
                        if (call is 5 or 6)
                        {
                            throw new IOException($"cleanup failure {call}");
                        }
                    }
                },
                _ => { },
                MouseButtons.Right,
                ["Control", "Shift"],
                static vk => vk
            )
        );

        Assert.Equal("primary move failure", ex.Message);
        Assert.Equal(3, cleanupAttempts.Count);
        AssertMouseEvent(cleanupAttempts[0], 10, 20, NativeMethods.MouseEventFRightUp);
        AssertVkKey(cleanupAttempts[1], NativeMethods.VkShift, NativeMethods.VkShift, keyUp: true, extended: false);
        AssertVkKey(cleanupAttempts[2], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);
    }

    /// <summary>
    /// DragHumanCore supports right/middle buttons and modifiers, and releases button and pressed modifiers in reverse order on mid-flight failure or shutdown cancellation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DragHumanCore with middle button and ["Ctrl", "Alt"]
    /// - Case 1: full success; Case 2: cancellation during holdMs sleep after button-down; Case 3: failure on 2nd modifier key-down
    ///
    /// Steps:
    /// - Invoke DragHumanCore for each case and capture emitted INPUT sequence
    ///
    /// Expected:
    /// - Success sends start move, Control down, Alt down, MiddleDown, trajectory moves, MiddleUp, Alt up, Control up
    /// - Cancellation releases MiddleUp, Alt up, Control up in reverse order and throws ActionFailed
    /// - Failure on 2nd modifier key-down releases only Control up without MiddleUp
    /// </remarks>
    [Fact]
    public void DragHumanCore_ButtonsModifiersAndFailureCleanup_BehaveAsSpecified()
    {
        var happy = new List<NativeMethods.INPUT>();
        InputInjector.DragHumanCore(
            0,
            0,
            10,
            10,
            50,
            50,
            new HumanMouseMotion(DurationMs: 0, Steps: 2),
            moveDurationMs: 0,
            holdMs: 0,
            static (x, y) => (x, y),
            inputs => happy.AddRange(inputs),
            _ => { },
            MouseButtons.Middle,
            ["Ctrl", "Alt"],
            static vk => vk
        );

        Assert.Equal(9, happy.Count);
        AssertMouseEvent(happy[0], 10, 10, expectedButtonFlag: 0u);
        AssertVkKey(happy[1], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: false, extended: false);
        AssertVkKey(happy[2], NativeMethods.VkMenu, NativeMethods.VkMenu, keyUp: false, extended: false);
        AssertMouseEvent(happy[3], 10, 10, NativeMethods.MouseEventFMiddleDown);
        AssertMouseEvent(happy[4], 10, 10, expectedButtonFlag: 0u);
        AssertMouseEvent(happy[5], 50, 50, expectedButtonFlag: 0u);
        AssertMouseEvent(happy[6], 50, 50, NativeMethods.MouseEventFMiddleUp);
        AssertVkKey(happy[7], NativeMethods.VkMenu, NativeMethods.VkMenu, keyUp: true, extended: false);
        AssertVkKey(happy[8], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);

        using var cts = new CancellationTokenSource();
        var canceledEvents = new List<NativeMethods.INPUT>();
        var cancelEx = Assert.Throws<ElementActionException>(() =>
            InputInjector.DragHumanCore(
                0,
                0,
                10,
                10,
                50,
                50,
                new HumanMouseMotion(DurationMs: 100, Steps: 3),
                moveDurationMs: 0,
                holdMs: 5000,
                static (x, y) => (x, y),
                inputs =>
                {
                    canceledEvents.AddRange(inputs);
                    if (inputs[0].Type == NativeMethods.InputMouse && (inputs[0].Data.Mouse.DwFlags & NativeMethods.MouseEventFMiddleDown) != 0)
                    {
                        cts.Cancel();
                    }
                },
                ms => InputInjector.SleepWithCancellation(ms, cts.Token),
                MouseButtons.Middle,
                ["Ctrl", "Alt"],
                static vk => vk
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, cancelEx.Code);
        Assert.Equal(7, canceledEvents.Count);
        AssertMouseEvent(canceledEvents[4], 10, 10, NativeMethods.MouseEventFMiddleUp);
        AssertVkKey(canceledEvents[5], NativeMethods.VkMenu, NativeMethods.VkMenu, keyUp: true, extended: false);
        AssertVkKey(canceledEvents[6], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);

        var modFailCleanup = new List<NativeMethods.INPUT>();
        var modCall = 0;
        var modFailed = false;
        var modEx = Assert.Throws<InvalidOperationException>(() =>
            InputInjector.DragHumanCore(
                0,
                0,
                10,
                10,
                50,
                50,
                new HumanMouseMotion(DurationMs: 0, Steps: 2),
                moveDurationMs: 0,
                holdMs: 0,
                static (x, y) => (x, y),
                inputs =>
                {
                    modCall++;
                    if (modCall == 3)
                    {
                        modFailed = true;
                        throw new InvalidOperationException("second mod down failed");
                    }

                    if (modFailed)
                    {
                        modFailCleanup.AddRange(inputs);
                    }
                },
                _ => { },
                MouseButtons.Right,
                ["Control", "Shift"],
                static vk => vk
            )
        );
        Assert.Equal("second mod down failed", modEx.Message);
        Assert.Single(modFailCleanup);
        AssertVkKey(modFailCleanup[0], NativeMethods.VkControl, NativeMethods.VkControl, keyUp: true, extended: false);
    }

    private static NativeMethods.INPUT[] CreateCtrlShiftAChord() =>
        [
            CreateTestVk(NativeMethods.VkControl, keyUp: false, extended: false),
            CreateTestVk(NativeMethods.VkShift, keyUp: false, extended: false),
            CreateTestVk(NativeMethods.VkA, keyUp: false, extended: false),
            CreateTestVk(NativeMethods.VkA, keyUp: true, extended: false),
            CreateTestVk(NativeMethods.VkShift, keyUp: true, extended: false),
            CreateTestVk(NativeMethods.VkControl, keyUp: true, extended: false),
        ];

    private static NativeMethods.INPUT CreateTestVk(ushort vk, bool keyUp, bool extended) =>
        new()
        {
            Type = NativeMethods.InputKeyboard,
            Data = new NativeMethods.InputUnion
            {
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    WVk = vk,
                    DwFlags = (keyUp ? NativeMethods.KeyEventFKeyUp : 0u) | (extended ? NativeMethods.KeyEventFExtendedKey : 0u),
                },
            },
        };

    private static void AssertVkKey(NativeMethods.INPUT input, byte expectedVk, ushort expectedScan, bool keyUp, bool extended)
    {
        Assert.Equal(NativeMethods.InputKeyboard, input.Type);
        Assert.Equal(expectedVk, input.Data.Keyboard.WVk);
        Assert.Equal(expectedScan, input.Data.Keyboard.WScan);
        var expectedFlags = (keyUp ? NativeMethods.KeyEventFKeyUp : 0u) | (extended ? NativeMethods.KeyEventFExtendedKey : 0u);
        Assert.Equal(expectedFlags, input.Data.Keyboard.DwFlags);
    }

    private static void AssertUnicodeKey(NativeMethods.INPUT input, char expectedChar, bool keyUp)
    {
        Assert.Equal(NativeMethods.InputKeyboard, input.Type);
        Assert.Equal(0, input.Data.Keyboard.WVk);
        Assert.Equal(expectedChar, (char)input.Data.Keyboard.WScan);
        var expectedFlags = NativeMethods.KeyEventFUnicode | (keyUp ? NativeMethods.KeyEventFKeyUp : 0u);
        Assert.Equal(expectedFlags, input.Data.Keyboard.DwFlags);
    }

    private static void AssertMouseEvent(NativeMethods.INPUT input, int expectedX, int expectedY, uint expectedButtonFlag)
    {
        const uint moveAbsolute = NativeMethods.MouseEventFMove | NativeMethods.MouseEventFAbsolute | NativeMethods.MouseEventFVirtualDesk;
        Assert.Equal(NativeMethods.InputMouse, input.Type);
        Assert.Equal(expectedX, input.Data.Mouse.Dx);
        Assert.Equal(expectedY, input.Data.Mouse.Dy);
        Assert.Equal(moveAbsolute | expectedButtonFlag, input.Data.Mouse.DwFlags);
    }
}
