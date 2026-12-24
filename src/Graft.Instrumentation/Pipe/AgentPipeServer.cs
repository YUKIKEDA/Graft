using System.IO.Pipes;
using System.Text.Json;
using Graft.Instrumentation;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Pipe;

#if GRAFT_TEST

/// <summary>
/// Named-pipe listener for a single client with reconnect after disconnect.
/// </summary>
/// <remarks>
/// Uses <see cref="PipeOptions.CurrentUserOnly"/> (same-user ACL). At most one
/// <see cref="NamedPipeServerStream"/> instance is created at a time so a second
/// client cannot complete a connection while the first is active.
/// </remarks>
internal sealed partial class AgentPipeServer : IDisposable
{
    private static readonly string AgentVersion = DescribeVersion(typeof(AgentPipeServer).Assembly);
    private static readonly TimeSpan DefaultHandshakeReadTimeout = TimeSpan.FromSeconds(5);

    private readonly string _pipeName;
    private readonly string _connectToken;
    private readonly AgentBackend? _backend;
    private readonly TimeSpan _handshakeReadTimeout;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private int _disposed;

    /// <summary>
    /// Initializes and starts the accept loop.
    /// </summary>
    /// <param name="pipeName">Pipe name (without <c>\\.\pipe\</c> prefix).</param>
    /// <param name="connectToken">Expected handshake token.</param>
    /// <param name="backend">Framework services. A missing service fails that wire method.</param>
    /// <param name="handshakeReadTimeout">Maximum time to wait for a pre-handshake request frame.</param>
    public AgentPipeServer(string pipeName, string connectToken, AgentBackend? backend, TimeSpan? handshakeReadTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectToken);
        if (handshakeReadTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(handshakeReadTimeout), timeout, "Timeout must be positive.");
        }

        _pipeName = pipeName;
        _connectToken = connectToken;
        _backend = backend;
        _handshakeReadTimeout = handshakeReadTimeout ?? DefaultHandshakeReadTimeout;
        _loop = RunAsync(_cts.Token);
    }

    /// <summary>
    /// Gets the backend this server dispatches against.
    /// </summary>
    internal AgentBackend? Backend => _backend;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        var completed = false;
        try
        {
            completed = _loop.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Shutdown races with accept/read cancellation.
            completed = true;
        }

        if (completed)
        {
            _cts.Dispose();
        }
        else
        {
            _ = _loop.ContinueWith(
                static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                _cts,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServer();
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                await HandleConnectionAsync(server, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected or pipe broken; accept again.
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // A single misbehaving connection must never take down the accept loop.
                System.Diagnostics.Trace.TraceWarning($"Graft agent pipe: connection dropped after unexpected error: {ex}");
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private NamedPipeServerStream CreateServer() =>
        new(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );

    private async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken cancellationToken)
    {
        var handshaken = false;
        try
        {
            while (!cancellationToken.IsCancellationRequested && server.IsConnected)
            {
                RequestMessage request;
                try
                {
                    if (!handshaken)
                    {
                        using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        handshakeCts.CancelAfter(_handshakeReadTimeout);
                        request = await JsonMessageCodec.ReadRequestAsync(server, handshakeCts.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        request = await JsonMessageCodec.ReadRequestAsync(server, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Pre-handshake read timed out; drop the idle client so another client can connect.
                    break;
                }
                catch (EndOfStreamException)
                {
                    break;
                }
                catch (IOException)
                {
                    break;
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    // Malformed JSON, null envelope, or an invalid / oversized length prefix. The stream
                    // position is no longer trustworthy, so drop this connection and accept a new one.
                    System.Diagnostics.Trace.TraceWarning($"Graft agent pipe: dropping connection after malformed frame: {ex.Message}");
                    break;
                }

                (ResponseMessage Response, bool CloseAfterWrite, byte[]? BinaryFollowUp) dispatched;
                try
                {
                    using (Agent.PushShutdownToken(cancellationToken))
                    {
                        dispatched = await DispatchAsync(request, handshaken, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    dispatched = (
                        Error(request.Id ?? string.Empty, GraftErrorCodes.ActionFailed, ex.Message),
                        CloseAfterWrite: !handshaken,
                        BinaryFollowUp: null
                    );
                }

                var (response, closeAfterWrite, binaryFollowUp) = dispatched;
                var responseBytes = JsonMessageCodec.EncodeResponse(response);
                if (responseBytes.Length > FrameIO.DefaultMaxPayloadBytes)
                {
                    response = Error(
                        response.Id,
                        GraftErrorCodes.ActionFailed,
                        $"Response payload size {responseBytes.Length} bytes exceeds maximum frame payload {FrameIO.DefaultMaxPayloadBytes} bytes."
                    );
                    responseBytes = JsonMessageCodec.EncodeResponse(response);
                    binaryFollowUp = null;
                }

                if (response.Ok && request.Method == ProtocolMethods.Handshake)
                {
                    handshaken = true;
                }

                try
                {
                    await FrameIO.WriteAsync(server, responseBytes, cancellationToken: cancellationToken).ConfigureAwait(false);

                    if (binaryFollowUp is not null)
                    {
                        await FrameIO.WriteAsync(server, binaryFollowUp, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (IOException)
                {
                    break;
                }

                if (closeAfterWrite)
                {
                    break;
                }
            }
        }
        finally
        {
            // Never let unconsumed one-shot dialog arms or highlight overlays leak across client disconnects or test runs.
            Agent.ResetDialogArms();
            if (!cancellationToken.IsCancellationRequested)
            {
                using (Agent.PushShutdownToken(cancellationToken))
                {
                    Agent.ClearHighlightsBestEffort(_backend);
                }
            }
        }
    }

    private static string DescribeVersion(System.Reflection.Assembly assembly) =>
        assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()
            ?.InformationalVersion
        ?? assembly.GetName().Version?.ToString()
        ?? "unknown";

    private bool IsTokenValid(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(token),
            System.Text.Encoding.UTF8.GetBytes(_connectToken)
        );
    }

    private static ResponseMessage Ok(string id, JsonElement? result = null) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
            Result = result,
        };

    private static ResponseMessage Error(string id, string code, string message) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = false,
            Error = new ErrorObject { Code = code, Message = message },
        };
}

#endif
