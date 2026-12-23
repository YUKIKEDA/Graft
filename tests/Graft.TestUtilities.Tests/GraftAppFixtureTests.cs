using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using Graft.Core;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using Graft.TestUtilities;

namespace Graft.TestUtilities.Tests;

/// <summary>
/// Guards GraftAppFixture lifetime before a real process is launched.
/// </summary>
public sealed class GraftAppFixtureTests
{
    /// <summary>
    /// Session is unavailable until InitializeAsync stores a launched session.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Probe fixture constructed, InitializeAsync not called
    ///
    /// Steps:
    /// - Read Session
    ///
    /// Expected:
    /// - InvalidOperationException
    /// </remarks>
    [Fact]
    public void Session_BeforeInitialize_Throws()
    {
        var fixture = new ProbeFixture();

        var ex = Assert.Throws<InvalidOperationException>(() => fixture.Session);

        Assert.Contains("collection starts", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// InitializeAsync forwards CreateLaunchOptions into the launch seam.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Probe overrides LaunchAsync to throw ProbeLaunchException with the app path
    ///
    /// Steps:
    /// - InitializeAsync
    ///
    /// Expected:
    /// - ProbeLaunchException.AppPath equals the options path
    /// - Session still throws because no session was stored
    /// </remarks>
    [Fact]
    public async Task InitializeAsync_ForwardsLaunchOptions()
    {
        var fixture = new ProbeFixture();

        var ex = await Assert.ThrowsAsync<ProbeLaunchException>(() => fixture.InitializeAsync());

        Assert.Equal(ProbeFixture.AppPath, ex.AppPath);
        Assert.Throws<InvalidOperationException>(() => fixture.Session);
    }

    /// <summary>
    /// DisposeAsync before a successful launch does nothing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Probe fixture never started
    ///
    /// Steps:
    /// - DisposeAsync
    ///
    /// Expected:
    /// - Completes without throwing
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_BeforeInitialize_Completes()
    {
        var fixture = new ProbeFixture();

        await fixture.DisposeAsync();
    }

    /// <summary>
    /// A null options instance is rejected before launch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Probe returns null from CreateLaunchOptions
    ///
    /// Steps:
    /// - InitializeAsync
    ///
    /// Expected:
    /// - ArgumentNullException
    /// - LaunchAsync was not called
    /// </remarks>
    [Fact]
    public async Task InitializeAsync_NullOptions_Throws()
    {
        var fixture = new NullOptionsFixture();

        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.InitializeAsync());

        Assert.False(fixture.LaunchCalled);
    }

    /// <summary>
    /// A failed dispose keeps the session so a later DisposeAsync can try again.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fixture owns a disposable that throws on the first DisposeAsync
    ///
    /// Steps:
    /// - DisposeAsync, expect the failure
    /// - DisposeAsync again
    /// - DisposeAsync once more
    ///
    /// Expected:
    /// - First call throws and OwnsSession stays true
    /// - Second call disposes and clears ownership
    /// - Third call does not dispose again
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_WhenDisposeThrows_KeepsSessionUntilSuccess()
    {
        var owned = new FlakyDisposable();
        var fixture = new ProbeFixture();
        fixture.AdoptForTests(owned);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DisposeAsync());

        Assert.Equal(1, owned.Calls);
        Assert.True(fixture.OwnsSession);

        await fixture.DisposeAsync();

        Assert.Equal(2, owned.Calls);
        Assert.False(fixture.OwnsSession);

        await fixture.DisposeAsync();

        Assert.Equal(2, owned.Calls);
    }

    /// <summary>
    /// ResetAsync throws InvalidOperationException when no session has been initialized.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Probe fixture constructed, InitializeAsync not called
    ///
    /// Steps:
    /// - Call ResetAsync
    ///
    /// Expected:
    /// - Throws InvalidOperationException
    /// </remarks>
    [Fact]
    public async Task ResetAsync_BeforeInitialize_Throws()
    {
        var fixture = new ProbeFixture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResetAsync());
    }

    /// <summary>
    /// ResetAsync runs the configured reset callback before OnResetAsync, forwards the token, and ConfigureReset(null) clears the callback.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - RecordingFixture initialized with a real GraftSession backed by an in-memory named-pipe agent
    ///
    /// Steps:
    /// - Configure a reset callback via ConfigureReset and call ResetAsync with a specific CancellationToken
    /// - Call ConfigureReset(null) and call ResetAsync again
    ///
    /// Expected:
    /// - First ResetAsync runs callback then OnResetAsync with the same session and cancellation token
    /// - Second ResetAsync skips the cleared callback and still invokes OnResetAsync
    /// </remarks>
    [Fact]
    public async Task ResetAsync_RunsConfiguredHandlerBeforeOnReset_AndNullClearsHandler()
    {
        var pipeName = "graft-fixture-reset-" + Guid.NewGuid().ToString("N");
        var server = RunHandshakeAgentAsync(pipeName);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var process =
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                }
            ) ?? throw new InvalidOperationException("Failed to start placeholder process.");
        var ctor = typeof(GraftSession).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            types: [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        );
        Assert.NotNull(ctor);
        var session = (GraftSession)ctor!.Invoke([process, connection, null]);
        var fixture = new RecordingFixture(session);
        using var cts = new CancellationTokenSource();
        var events = new List<string>();
        CancellationToken? callbackToken = null;
        GraftSession? callbackSession = null;

        try
        {
            await fixture.InitializeAsync();
            fixture.ConfigureReset(
                (s, ct) =>
                {
                    events.Add("handler");
                    callbackSession = s;
                    callbackToken = ct;
                    return Task.CompletedTask;
                }
            );
            fixture.OnResetInvoked = (s, ct) =>
            {
                events.Add("override");
                Assert.Same(session, s);
                Assert.Equal(cts.Token, ct);
            };

            await fixture.ResetAsync(cts.Token);

            Assert.Equal(["handler", "override"], events);
            Assert.Same(session, callbackSession);
            Assert.Equal(cts.Token, callbackToken);

            events.Clear();
            fixture.ConfigureReset(null);
            await fixture.ResetAsync(cts.Token);

            Assert.Equal(["override"], events);
        }
        finally
        {
            await fixture.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RunHandshakeAgentAsync(string pipeName)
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
                _ = await JsonMessageCodec.ReadRequestAsync(server);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private sealed class RecordingFixture : GraftAppFixture
    {
        private readonly GraftSession _session;

        public RecordingFixture(GraftSession session)
        {
            _session = session;
        }

        public Action<GraftSession, CancellationToken>? OnResetInvoked { get; set; }

        protected override LaunchOptions CreateLaunchOptions() => new() { AppPath = "recording.csproj" };

        protected override Task<GraftSession> LaunchAsync(LaunchOptions options, CancellationToken cancellationToken) => Task.FromResult(_session);

        protected override Task OnResetAsync(GraftSession session, CancellationToken cancellationToken)
        {
            OnResetInvoked?.Invoke(session, cancellationToken);
            return Task.CompletedTask;
        }
    }

    private sealed class ProbeFixture : GraftAppFixture
    {
        public const string AppPath = "probe.csproj";

        protected override LaunchOptions CreateLaunchOptions() => new() { AppPath = AppPath };

        protected override Task<GraftSession> LaunchAsync(LaunchOptions options, CancellationToken cancellationToken) =>
            throw new ProbeLaunchException(options.AppPath);
    }

    private sealed class NullOptionsFixture : GraftAppFixture
    {
        public bool LaunchCalled { get; private set; }

        protected override LaunchOptions CreateLaunchOptions() => null!;

        protected override Task<GraftSession> LaunchAsync(LaunchOptions options, CancellationToken cancellationToken)
        {
            LaunchCalled = true;
            throw new InvalidOperationException("launch should not run");
        }
    }

    private sealed class ProbeLaunchException : Exception
    {
        public ProbeLaunchException(string appPath)
            : base(appPath)
        {
            AppPath = appPath;
        }

        public string AppPath { get; }
    }

    private sealed class FlakyDisposable : IAsyncDisposable
    {
        public int Calls { get; private set; }

        public ValueTask DisposeAsync()
        {
            Calls++;
            if (Calls == 1)
            {
                throw new InvalidOperationException("dispose failed");
            }

            return ValueTask.CompletedTask;
        }
    }
}
