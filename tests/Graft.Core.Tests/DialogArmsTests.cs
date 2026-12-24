using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="AgentConnection.GetPendingDialogArmsAsync"/>,
/// <see cref="GraftSession.GetPendingDialogArmsAsync"/>, and <see cref="GraftSession.ExpectDialogConsumedAsync"/>.
/// </summary>
public sealed class DialogArmsTests
{
    /// <summary>
    /// AgentConnection and GraftSession return pending dialog arms and ExpectDialogConsumedAsync succeeds when pendingCount is 0.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an in-memory named-pipe fake agent whose dialog arm state starts unarmed
    ///
    /// Steps:
    /// - Call AgentConnection.GetPendingDialogArmsAsync, GraftSession.GetPendingDialogArmsAsync, and GraftSession.ExpectDialogConsumedAsync
    ///
    /// Expected:
    /// - PendingDialogArmsResult has all booleans false and PendingCount 0
    /// - ExpectDialogConsumedAsync completes without throwing
    /// </remarks>
    [Fact]
    public async Task GetPendingDialogArmsAndExpectConsumed_WhenNonePending_Succeed()
    {
        var pipeName = "graft-arms-ok-" + Guid.NewGuid().ToString("N");
        var state = new FakeDialogArmState();
        var server = RunDialogArmsAgentAsync(pipeName, state);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = StartPlaceholderProcess();
        await using var session = new GraftSession(process, connection);
        try
        {
            var connResult = await connection.GetPendingDialogArmsAsync();
            Assert.Equal(0, connResult.PendingCount);
            Assert.False(connResult.OpenFile);
            Assert.False(connResult.SaveFile);
            Assert.False(connResult.OpenFolder);
            Assert.False(connResult.MessageBox);

            var sessionResult = await session.GetPendingDialogArmsAsync();
            Assert.Equal(0, sessionResult.PendingCount);

            await session.ExpectDialogConsumedAsync();
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectDialogConsumedAsync throws expect.failed with FailureReport listing every pending arm kind.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake named-pipe agent serving configurable PendingDialogArmsResult payloads
    ///
    /// Steps:
    /// - Configure one pending arm (openFile), call ExpectDialogConsumedAsync
    /// - Configure all four pending arms (openFile, saveFile, openFolder, messageBox), call ExpectDialogConsumedAsync
    /// - Clear all arms, call ExpectDialogConsumedAsync
    ///
    /// Expected:
    /// - Single-arm failure throws GraftException(expect.failed) with Report.Step == expectDialogConsumed, naming "openFile" only
    /// - All-four failure throws GraftException(expect.failed) with Report.Step == expectDialogConsumed, naming openFile, saveFile, openFolder, and messageBox
    /// - After clearing all arms, ExpectDialogConsumedAsync succeeds
    /// </remarks>
    [Fact]
    public async Task ExpectDialogConsumedAsync_WhenArmsPending_ThrowsExpectFailedListingAllPendingKinds()
    {
        var pipeName = "graft-arms-fail-" + Guid.NewGuid().ToString("N");
        var state = new FakeDialogArmState { Result = new PendingDialogArmsResult { OpenFile = true } };
        var server = RunDialogArmsAgentAsync(pipeName, state);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = StartPlaceholderProcess();
        await using var session = new GraftSession(process, connection);
        try
        {
            var singleEx = await Assert.ThrowsAsync<GraftException>(() => session.ExpectDialogConsumedAsync());
            Assert.Equal(GraftErrorCodes.ExpectFailed, singleEx.Code);
            Assert.Contains("openFile", singleEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("saveFile", singleEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("openFolder", singleEx.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("messageBox", singleEx.Message, StringComparison.Ordinal);
            Assert.NotNull(singleEx.Report);
            Assert.Equal(FailureSteps.ExpectDialogConsumed, singleEx.Report.Step);
            Assert.Equal("0 pending dialog arms", singleEx.Report.Expected);
            Assert.Contains("openFile", singleEx.Report.Actual, StringComparison.Ordinal);
            DeleteScreenshotIfPresent(singleEx);

            state.Result = new PendingDialogArmsResult
            {
                OpenFile = true,
                SaveFile = true,
                OpenFolder = true,
                MessageBox = true,
            };

            var allEx = await Assert.ThrowsAsync<GraftException>(() => session.ExpectDialogConsumedAsync());
            Assert.Equal(GraftErrorCodes.ExpectFailed, allEx.Code);
            Assert.Contains("openFile", allEx.Message, StringComparison.Ordinal);
            Assert.Contains("saveFile", allEx.Message, StringComparison.Ordinal);
            Assert.Contains("openFolder", allEx.Message, StringComparison.Ordinal);
            Assert.Contains("messageBox", allEx.Message, StringComparison.Ordinal);
            Assert.NotNull(allEx.Report);
            Assert.Equal(FailureSteps.ExpectDialogConsumed, allEx.Report.Step);
            Assert.Equal("0 pending dialog arms", allEx.Report.Expected);
            Assert.Contains("openFile", allEx.Report.Actual, StringComparison.Ordinal);
            Assert.Contains("saveFile", allEx.Report.Actual, StringComparison.Ordinal);
            Assert.Contains("openFolder", allEx.Report.Actual, StringComparison.Ordinal);
            Assert.Contains("messageBox", allEx.Report.Actual, StringComparison.Ordinal);
            DeleteScreenshotIfPresent(allEx);

            state.Result = new PendingDialogArmsResult();
            await session.ExpectDialogConsumedAsync();
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GetPendingDialogArmsAsync and ExpectDialogConsumedAsync wrap RPC failures with their respective FailureSteps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that returns ok=false (action.failed) for getDialogArms
    ///
    /// Steps:
    /// - Call GraftSession.GetPendingDialogArmsAsync
    /// - Call GraftSession.ExpectDialogConsumedAsync
    ///
    /// Expected:
    /// - GetPendingDialogArmsAsync throws GraftException(action.failed) with Report.Step == FailureSteps.GetDialogArms
    /// - ExpectDialogConsumedAsync throws GraftException(action.failed) with Report.Step == FailureSteps.ExpectDialogConsumed
    /// </remarks>
    [Fact]
    public async Task GetPendingDialogArmsAndExpectConsumed_WhenRpcFails_WrapWithExpectedFailureSteps()
    {
        var pipeName = "graft-arms-err-" + Guid.NewGuid().ToString("N");
        var state = new FakeDialogArmState { FailRpc = true };
        var server = RunDialogArmsAgentAsync(pipeName, state);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = StartPlaceholderProcess();
        await using var session = new GraftSession(process, connection);
        try
        {
            var getEx = await Assert.ThrowsAsync<GraftException>(() => session.GetPendingDialogArmsAsync());
            Assert.Equal(GraftErrorCodes.ActionFailed, getEx.Code);
            Assert.NotNull(getEx.Report);
            Assert.Equal(FailureSteps.GetDialogArms, getEx.Report.Step);
            DeleteScreenshotIfPresent(getEx);

            var expectEx = await Assert.ThrowsAsync<GraftException>(() => session.ExpectDialogConsumedAsync());
            Assert.Equal(GraftErrorCodes.ActionFailed, expectEx.Code);
            Assert.NotNull(expectEx.Report);
            Assert.Equal(FailureSteps.ExpectDialogConsumed, expectEx.Report.Step);
            DeleteScreenshotIfPresent(expectEx);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static void DeleteScreenshotIfPresent(GraftException ex)
    {
        if (ex.Report?.ScreenshotPath is { } path && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static Process StartPlaceholderProcess() =>
        Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        ) ?? throw new InvalidOperationException("Failed to start the placeholder process.");

    private static async Task RunDialogArmsAgentAsync(string pipeName, FakeDialogArmState state)
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await server.WaitForConnectionAsync();
        try
        {
            var handshake = await JsonMessageCodec.ReadRequestAsync(server);
            await JsonMessageCodec.WriteResponseAsync(
                server,
                new ResponseMessage
                {
                    V = ProtocolVersion.Current,
                    Id = handshake.Id,
                    Ok = true,
                }
            );

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                if (request.Method == ProtocolMethods.GetDialogArms)
                {
                    if (state.FailRpc)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "Simulated getDialogArms failure." },
                            }
                        );
                        continue;
                    }

                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(state.Result, JsonMessageCodec.Options),
                        }
                    );
                    continue;
                }

                await JsonMessageCodec.WriteResponseAsync(
                    server,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = false,
                        Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = $"Unexpected method '{request.Method}'." },
                    }
                );
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private sealed class FakeDialogArmState
    {
        public PendingDialogArmsResult Result { get; set; } = new();

        public bool FailRpc { get; set; }
    }
}
