using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Dialogs;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

/// <summary>
/// Pipe dispatch tests for <see cref="ProtocolMethods.GetDialogArms"/>.
/// </summary>
public sealed class DialogArmsDispatchTests : IDisposable
{
    private readonly string _pipeName = "graft-dialog-arms-" + Guid.NewGuid().ToString("N");

    public DialogArmsDispatchTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
        ResetAllArms();
    }

    public void Dispose()
    {
        ResetAllArms();
        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// getDialogArms reports all flags false and pendingCount 0 when all arms are reset.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - All four dialog and MessageBox arms are reset
    /// - Agent started and handshaken over named pipe (with no AgentBackend required)
    ///
    /// Steps:
    /// - Send getDialogArms
    ///
    /// Expected:
    /// - Response ok=true with openFile=false, saveFile=false, openFolder=false, messageBox=false, pendingCount=0
    /// </remarks>
    [Fact]
    public async Task GetDialogArms_WhenUnarmed_ReportsAllFalseAndZeroCount()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var result = await QueryArmsAsync(client, "2");
        Assert.False(result.OpenFile);
        Assert.False(result.SaveFile);
        Assert.False(result.OpenFolder);
        Assert.False(result.MessageBox);
        Assert.Equal(0, result.PendingCount);
    }

    /// <summary>
    /// getDialogArms reports each dialog arm individually without consuming it.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    /// - InlineData covers openFile, saveFile, openFolder, and messageBox individually
    ///
    /// Steps:
    /// - Arm only the selected kind
    /// - Call getDialogArms twice
    /// - Consume the arm via TryConsume / TryConsumeResult and call getDialogArms a third time
    ///
    /// Expected:
    /// - Both pre-consume reads report only the selected kind as true with pendingCount=1
    /// - Consuming the arm still succeeds (proving getDialogArms is non-destructive)
    /// - Post-consume read reports all false with pendingCount=0
    /// </remarks>
    [Theory]
    [InlineData("openFile")]
    [InlineData("saveFile")]
    [InlineData("openFolder")]
    [InlineData("messageBox")]
    public async Task GetDialogArms_SingleArm_ReportsWithoutConsumingAndClearsAfterConsume(string kind)
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        switch (kind)
        {
            case "openFile":
                DialogArm.OpenFile.ArmPath(@"C:\temp\open.txt");
                break;
            case "saveFile":
                DialogArm.SaveFile.ArmCancel();
                break;
            case "openFolder":
                DialogArm.OpenFolder.ArmPath(@"C:\temp");
                break;
            case "messageBox":
                MessageBoxArm.ArmResult("OK");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        var first = await QueryArmsAsync(client, "2");
        var second = await QueryArmsAsync(client, "3");

        foreach (var snapshot in new[] { first, second })
        {
            Assert.Equal(kind == "openFile", snapshot.OpenFile);
            Assert.Equal(kind == "saveFile", snapshot.SaveFile);
            Assert.Equal(kind == "openFolder", snapshot.OpenFolder);
            Assert.Equal(kind == "messageBox", snapshot.MessageBox);
            Assert.Equal(1, snapshot.PendingCount);
        }

        var consumed = kind switch
        {
            "openFile" => DialogArm.OpenFile.TryConsume(out _, out _),
            "saveFile" => DialogArm.SaveFile.TryConsume(out _, out _),
            "openFolder" => DialogArm.OpenFolder.TryConsume(out _, out _),
            "messageBox" => MessageBoxArm.TryConsumeResult(out _),
            _ => false,
        };
        Assert.True(consumed);

        var afterConsume = await QueryArmsAsync(client, "4");
        Assert.False(afterConsume.OpenFile);
        Assert.False(afterConsume.SaveFile);
        Assert.False(afterConsume.OpenFolder);
        Assert.False(afterConsume.MessageBox);
        Assert.Equal(0, afterConsume.PendingCount);
    }

    /// <summary>
    /// getDialogArms reports pendingCount 4 when all four arms are pending and drops back to 0 after reset.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started and handshaken over named pipe
    ///
    /// Steps:
    /// - Arm OpenFile, SaveFile, OpenFolder, and MessageBox simultaneously
    /// - Send getDialogArms
    /// - Reset all four arms and send getDialogArms again
    ///
    /// Expected:
    /// - First response reports all four booleans true and pendingCount=4
    /// - Second response reports all four booleans false and pendingCount=0
    /// </remarks>
    [Fact]
    public async Task GetDialogArms_AllFourArmed_ReportsCountFourThenZeroAfterReset()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        DialogArm.OpenFile.ArmPath(@"C:\temp\open.txt");
        DialogArm.SaveFile.ArmPath(@"C:\temp\save.txt");
        DialogArm.OpenFolder.ArmPath(@"C:\temp\folder");
        MessageBoxArm.ArmResult("Yes");

        var allArmed = await QueryArmsAsync(client, "2");
        Assert.True(allArmed.OpenFile);
        Assert.True(allArmed.SaveFile);
        Assert.True(allArmed.OpenFolder);
        Assert.True(allArmed.MessageBox);
        Assert.Equal(4, allArmed.PendingCount);

        ResetAllArms();

        var afterReset = await QueryArmsAsync(client, "3");
        Assert.False(afterReset.OpenFile);
        Assert.False(afterReset.SaveFile);
        Assert.False(afterReset.OpenFolder);
        Assert.False(afterReset.MessageBox);
        Assert.Equal(0, afterReset.PendingCount);
    }

    private static async Task<PendingDialogArmsResult> QueryArmsAsync(Stream client, string id)
    {
        var response = await PipeTestClient.SendAsync(
            client,
            new RequestMessage
            {
                V = ProtocolVersion.Current,
                Id = id,
                Method = ProtocolMethods.GetDialogArms,
                Params = JsonMessageCodec.SerializeParams(new EmptyParams()),
            }
        );
        Assert.True(response.Ok, response.Error?.Message);
        Assert.NotNull(response.Result);
        var decoded = response.Result.Value.Deserialize<PendingDialogArmsResult>(JsonMessageCodec.Options);
        Assert.NotNull(decoded);
        return decoded;
    }

    private static void ResetAllArms()
    {
        DialogArm.OpenFile.Reset();
        DialogArm.SaveFile.Reset();
        DialogArm.OpenFolder.Reset();
        MessageBoxArm.Reset();
    }
}
