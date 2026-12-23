using System.IO.Pipes;
using System.Text.Json;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Wire-level robustness of <see cref="AgentConnection"/> against a scripted fake agent.
/// </summary>
public sealed class AgentConnectionProtocolTests
{
    private const string Token = "secret";

    /// <summary>
    /// A response whose id does not match the request is rejected and the connection is poisoned.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent accepts the handshake, then answers the next request with a different id
    ///
    /// Steps:
    /// - ConnectAsync, then InvokeAsync
    /// - Call InvokeAsync again
    ///
    /// Expected:
    /// - First call throws GraftException pipe.disconnected mentioning the id mismatch
    /// - Second call fails fast with pipe.disconnected
    /// </remarks>
    [Fact]
    public async Task MismatchedResponseId_ThrowsPipeDisconnected_AndPoisonsConnection()
    {
        var pipeName = NewPipeName();
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = "999",
                        Ok = true,
                    }
                );
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        var first = await Assert.ThrowsAsync<GraftException>(() => connection.InvokeAsync("A"));
        Assert.Equal(GraftErrorCodes.PipeDisconnected, first.Code);
        Assert.Contains("does not match", first.Message, StringComparison.Ordinal);

        var second = await Assert.ThrowsAsync<GraftException>(() => connection.InvokeAsync("B"));
        Assert.Equal(GraftErrorCodes.PipeDisconnected, second.Code);

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// A malformed response frame is normalized to GraftException instead of a raw JsonException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent accepts the handshake, then answers with a frame that is not valid JSON
    ///
    /// Steps:
    /// - ConnectAsync, then InvokeAsync
    ///
    /// Expected:
    /// - GraftException with code pipe.disconnected (inner exception is JsonException)
    /// </remarks>
    [Fact]
    public async Task MalformedResponseFrame_ThrowsGraftException()
    {
        var pipeName = NewPipeName();
        var server = RunFakeAgentAsync(pipeName, async (stream, request) => await FrameIO.WriteAsync(stream, "{broken"u8.ToArray()));

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        var ex = await Assert.ThrowsAsync<GraftException>(() => connection.InvokeAsync("A"));
        Assert.Equal(GraftErrorCodes.PipeDisconnected, ex.Code);
        Assert.IsAssignableFrom<JsonException>(ex.InnerException);

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// A response left unread by a cancelled call is discarded by the next call instead of being misattributed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent delays its answer to the first post-handshake request, answers later ones immediately
    ///
    /// Steps:
    /// - InvokeAsync("slow") with a token cancelled before the answer arrives
    /// - InvokeAsync("fast") without cancellation
    ///
    /// Expected:
    /// - First call throws OperationCanceledException
    /// - Second call succeeds (the stale ok=false response for "slow" is skipped)
    /// </remarks>
    [Fact]
    public async Task CancelledCall_StaleResponseIsDiscarded()
    {
        var pipeName = NewPipeName();
        var calls = 0;
        var slowRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSlowResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    slowRequestReceived.TrySetResult();
                    await allowSlowResponse.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    await JsonMessageCodec.WriteResponseAsync(
                        stream,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = false,
                            Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "stale" },
                        }
                    );
                    return;
                }

                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                    }
                );
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        using (var cts = new CancellationTokenSource())
        {
            var slowTask = connection.InvokeAsync("slow", cts.Token);
            await slowRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slowTask);
        }

        allowSlowResponse.TrySetResult();
        await connection.InvokeAsync("fast");

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// A protocol mismatch during Connect names both the agent package and the Graft.Core version.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent answers the handshake with protocol.versionMismatch
    ///
    /// Steps:
    /// - Application.ConnectAsync
    ///
    /// Expected:
    /// - GraftException protocol.versionMismatch whose message keeps the agent text and adds "Graft.Core"
    /// </remarks>
    [Fact]
    public async Task Handshake_VersionMismatch_MessageNamesCoreVersion()
    {
        var pipeName = NewPipeName();
        var server = RunFakeAgentAsync(
            pipeName,
            (_, _) => Task.CompletedTask,
            handshakeError: new ErrorObject
            {
                Code = GraftErrorCodes.ProtocolVersionMismatch,
                Message = "Agent (Graft.Instrumentation 9.9.9) speaks v=2.",
            }
        );

        var ex = await Assert.ThrowsAsync<GraftException>(() => Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5)));

        Assert.Equal(GraftErrorCodes.ProtocolVersionMismatch, ex.Code);
        Assert.Contains("Graft.Instrumentation 9.9.9", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Graft.Core ", ex.Message, StringComparison.Ordinal);
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Cancelling a screenshot call mid-way through the binary follow-up frame faults the connection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent sends an OK screenshot response and only the 4-byte frame length prefix, then stalls
    ///
    /// Steps:
    /// - Call ScreenshotAsync with a cancellation token that fires while reading the binary frame
    /// - Call InvokeAsync afterward
    ///
    /// Expected:
    /// - ScreenshotAsync throws OperationCanceledException
    /// - The subsequent InvokeAsync fails fast with pipe.disconnected instead of reading leftover bytes
    /// </remarks>
    [Fact]
    public async Task Screenshot_CancelledDuringBinaryFrame_FaultsConnection()
    {
        var pipeName = NewPipeName();
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                        Result = JsonMessageCodec.SerializeParams(new ScreenshotResult { Format = "png", ByteLength = 1024 }),
                    }
                );

                // Write only the 4-byte length prefix so FrameIO.ReadAsync blocks mid-frame.
                var prefix = new byte[FrameIO.LengthPrefixSize];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prefix, 1024);
                await stream.WriteAsync(prefix);
                await stream.FlushAsync();
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.ScreenshotAsync(cts.Token));
        }

        var next = await Assert.ThrowsAsync<GraftException>(() => connection.InvokeAsync("after"));
        Assert.Equal(GraftErrorCodes.PipeDisconnected, next.Code);

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// A pre-cancelled token rejects the call before writing without faulting the connection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent answers normal invoke requests with OK
    ///
    /// Steps:
    /// - Call ScreenshotAsync with an already-cancelled CancellationToken
    /// - Call InvokeAsync afterward with a live token
    ///
    /// Expected:
    /// - First call throws OperationCanceledException
    /// - Second call succeeds on the same connection
    /// </remarks>
    [Fact]
    public async Task Screenshot_PreCancelledToken_DoesNotFaultConnection()
    {
        var pipeName = NewPipeName();
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                    }
                );
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.ScreenshotAsync(cts.Token));

        await connection.InvokeAsync("after");

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Cancelling a screenshot call before its JSON response arrives drains the stale response and binary frame on the next call.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent delays the screenshot response and its PNG frame, then answers the next invoke immediately
    ///
    /// Steps:
    /// - Call ScreenshotAsync with a token cancelled before the response arrives
    /// - Call InvokeAsync afterward
    ///
    /// Expected:
    /// - ScreenshotAsync throws OperationCanceledException
    /// - InvokeAsync drains both the stale response and its binary follow-up frame and succeeds
    /// </remarks>
    [Fact]
    public async Task Screenshot_CancelledBeforeResponse_NextCallDrainsBinaryFollowUp()
    {
        var pipeName = NewPipeName();
        var calls = 0;
        var png = new byte[] { 1, 2, 3, 4 };
        var requestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    requestReceived.TrySetResult();
                    await releaseServer.Task;
                    await JsonMessageCodec.WriteResponseAsync(
                        stream,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonMessageCodec.SerializeParams(new ScreenshotResult { Format = "png", ByteLength = png.Length }),
                        }
                    );
                    await FrameIO.WriteAsync(stream, png);
                    return;
                }

                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                    }
                );
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));

        using (var cts = new CancellationTokenSource())
        {
            var screenshotTask = connection.ScreenshotAsync(cts.Token);
            await requestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => screenshotTask.WaitAsync(TimeSpan.FromSeconds(2)));
        }

        releaseServer.TrySetResult();
        await connection.InvokeAsync("after").WaitAsync(TimeSpan.FromSeconds(2));

        await connection.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        await server.WaitAsync(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// Concurrent DisposeAsync calls during a blocked RPC complete cleanly without deadlocking.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent accepts the handshake and never replies to the next request
    ///
    /// Steps:
    /// - Start InvokeAsync("hung") without cancellation
    /// - Invoke DisposeAsync concurrently from two tasks while the RPC is in flight
    /// - Call InvokeAsync again after disposal completes
    ///
    /// Expected:
    /// - Both DisposeAsync calls complete within the timeout
    /// - The in-flight call exits with pipe.disconnected or ObjectDisposedException
    /// - A subsequent call throws ObjectDisposedException
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ConcurrentWithInFlightRpc_CompletesWithoutDeadlock()
    {
        var pipeName = NewPipeName();
        var requestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var serverRelease = new CancellationTokenSource();
        var server = RunFakeAgentAsync(
            pipeName,
            async (_, _) =>
            {
                requestReceived.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, serverRelease.Token);
                }
                catch (OperationCanceledException)
                {
                    // Test finished.
                }
            }
        );

        var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));
        var inFlight = connection.InvokeAsync("hung");
        await requestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var dispose1 = connection.DisposeAsync().AsTask();
        var dispose2 = connection.DisposeAsync().AsTask();
        await Task.WhenAll(dispose1, dispose2).WaitAsync(TimeSpan.FromSeconds(5));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => inFlight.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(
            ex is ObjectDisposedException || (ex is GraftException ge && ge.Code == GraftErrorCodes.PipeDisconnected),
            $"Unexpected exception: {ex}"
        );
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.InvokeAsync("after"));

        serverRelease.Cancel();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// SelectManyAsync accepts an empty index list and sends it on the wire to clear selection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent captures the selectMany request payload and replies ok=true
    ///
    /// Steps:
    /// - ConnectAsync, then call SelectManyAsync with an empty array
    ///
    /// Expected:
    /// - Call succeeds and the wire params contain "indexes":[]
    /// </remarks>
    [Fact]
    public async Task SelectManyAsync_EmptyIndexes_SendsEmptyArrayAndSucceeds()
    {
        var pipeName = NewPipeName();
        string? capturedParams = null;
        var server = RunFakeAgentAsync(
            pipeName,
            async (stream, request) =>
            {
                capturedParams = request.Params?.GetRawText();
                await JsonMessageCodec.WriteResponseAsync(
                    stream,
                    new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                    }
                );
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, Token, TimeSpan.FromSeconds(5));
        await connection.SelectManyAsync(new SelectorQuery { AutomationId = "List" }, []);

        Assert.NotNull(capturedParams);
        Assert.Contains("\"indexes\":[]", capturedParams, StringComparison.Ordinal);

        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static string NewPipeName() => "graft-proto-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Accepts one client, answers the handshake, then hands every later request to <paramref name="onRequest"/>.
    /// </summary>
    private static async Task RunFakeAgentAsync(string pipeName, Func<Stream, RequestMessage, Task> onRequest, ErrorObject? handshakeError = null)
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
                    Ok = handshakeError is null,
                    Error = handshakeError,
                }
            );
            if (handshakeError is not null)
            {
                return;
            }

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                await onRequest(server, request);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
