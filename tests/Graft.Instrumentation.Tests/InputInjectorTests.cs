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
