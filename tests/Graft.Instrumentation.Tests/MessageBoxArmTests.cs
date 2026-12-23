using Graft.Instrumentation.Dialogs;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

public sealed class MessageBoxArmTests
{
    /// <summary>
    /// ArmResult is one-shot: first consume returns result, second is unarmed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MessageBoxArm starts clean (Reset)
    ///
    /// Steps:
    /// - ArmResult Yes
    /// - TryConsume twice
    ///
    /// Expected:
    /// - First: Yes; second: false
    /// </remarks>
    [Fact]
    public void ArmResult_IsOneShot()
    {
        MessageBoxArm.Reset();
        MessageBoxArm.ArmResult("Yes");
        Assert.True(MessageBoxArm.TryConsume(out var result));
        Assert.Equal("Yes", result);
        Assert.False(MessageBoxArm.TryConsume(out _));
    }

    /// <summary>
    /// Invalid result names and numeric strings are rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MessageBoxArm.Reset
    ///
    /// Steps:
    /// - ArmResult with unknown name "Maybe" and numeric strings "1" and "99"
    ///
    /// Expected:
    /// - ArgumentException for each rejected input and no arm left pending
    /// </remarks>
    [Theory]
    [InlineData("Maybe")]
    [InlineData("1")]
    [InlineData("99")]
    public void ArmResult_RejectsUnknownName(string invalid)
    {
        MessageBoxArm.Reset();
        Assert.Throws<ArgumentException>(() => MessageBoxArm.ArmResult(invalid));
        Assert.False(MessageBoxArm.TryConsumeResult(out _));
    }

    /// <summary>
    /// TryConsumeResult returns the validated MessageBoxArmResult enum value once regardless of input casing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MessageBoxArm starts clean (Reset).
    ///
    /// Steps:
    /// - ArmResult with "ok", "yes", "no", "cancel", and "none".
    /// - Consume with TryConsumeResult twice.
    ///
    /// Expected:
    /// - First consume returns true with the matching enum value; second consume returns false with None.
    /// </remarks>
    [Theory]
    [InlineData("none", MessageBoxArmResult.None)]
    [InlineData("ok", MessageBoxArmResult.OK)]
    [InlineData("cancel", MessageBoxArmResult.Cancel)]
    [InlineData("yes", MessageBoxArmResult.Yes)]
    [InlineData("no", MessageBoxArmResult.No)]
    public void TryConsumeResult_ReturnsValidatedEnumOnce(string input, MessageBoxArmResult expected)
    {
        MessageBoxArm.Reset();
        MessageBoxArm.ArmResult(input);

        Assert.True(MessageBoxArm.TryConsumeResult(out var actual));
        Assert.Equal(expected, actual);
        Assert.False(MessageBoxArm.TryConsumeResult(out var second));
        Assert.Equal(MessageBoxArmResult.None, second);
    }

    /// <summary>
    /// RecordCapture persists the latest MessageBoxCapture until ArmResult or Reset clears it.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MessageBoxArm starts clean (Reset).
    ///
    /// Steps:
    /// - Record a capture with text, caption, button, and icon.
    /// - Read LastCapture twice.
    /// - Call ArmResult("OK") and verify LastCapture is cleared.
    /// - Record again, call Reset, and read LastCapture.
    ///
    /// Expected:
    /// - LastCapture returns the recorded payload on repeated reads and becomes null after ArmResult or Reset.
    /// </remarks>
    [Fact]
    public void RecordCapture_StoresLatestUntilArmResultOrReset()
    {
        MessageBoxArm.Reset();
        var capture = new MessageBoxCapture
        {
            Text = "Proceed?",
            Caption = "Confirm",
            Button = "YesNo",
            Icon = "Question",
        };

        MessageBoxArm.RecordCapture(capture);
        Assert.Equal(capture, MessageBoxArm.LastCapture);
        Assert.Equal(capture, MessageBoxArm.LastCapture);

        MessageBoxArm.ArmResult("OK");
        Assert.Null(MessageBoxArm.LastCapture);

        MessageBoxArm.RecordCapture(capture);
        MessageBoxArm.Reset();
        Assert.Null(MessageBoxArm.LastCapture);
    }
}
