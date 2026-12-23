using Graft.Instrumentation;

namespace Graft.Instrumentation.Tests;

public sealed class AgentTests : IDisposable
{
    public AgentTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
    }

    public void Dispose()
    {
        Agent.Stop();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// Start is a no-op when GRAFT_ENABLE is not set.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_ENABLE unset
    /// - Agent not running
    ///
    /// Steps:
    /// - Call Agent.Start
    ///
    /// Expected:
    /// - IsRunning is false and Current is null
    /// </remarks>
    [Fact]
    public void Start_WithoutEnableFlag_DoesNotStart()
    {
        Agent.Start();

        Assert.False(Agent.IsRunning);
        Assert.Null(Agent.Current);
    }

    /// <summary>
    /// Start requires GRAFT_PIPE_NAME when enabled.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_ENABLE=1
    /// - GRAFT_PIPE_NAME unset
    ///
    /// Steps:
    /// - Call Agent.Start
    ///
    /// Expected:
    /// - Throws InvalidOperationException
    /// </remarks>
    [Fact]
    public void Start_WithEnableButMissingPipeName_Throws()
    {
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");

        var ex = Assert.Throws<InvalidOperationException>(Agent.Start);
        Assert.Contains(GraftEnvironment.PipeName, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Start refuses to listen without a connect token (#83).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_ENABLE=1 and GRAFT_PIPE_NAME set
    /// - GRAFT_CONNECT_TOKEN unset, then whitespace
    ///
    /// Steps:
    /// - Call Agent.Start for each token value
    ///
    /// Expected:
    /// - Throws InvalidOperationException naming GRAFT_CONNECT_TOKEN; agent is not running
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Start_WithEnableButMissingToken_Throws(string? token)
    {
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
        Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, "graft-gate-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, token);

        var ex = Assert.Throws<InvalidOperationException>(Agent.Start);
        Assert.Contains(GraftEnvironment.ConnectToken, ex.Message, StringComparison.Ordinal);
        Assert.False(Agent.IsRunning);
    }

    /// <summary>
    /// Start captures pipe name and token when enabled.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_ENABLE=1
    /// - GRAFT_PIPE_NAME and GRAFT_CONNECT_TOKEN set
    ///
    /// Steps:
    /// - Call Agent.Start
    ///
    /// Expected:
    /// - IsRunning is true; Current exposes pipe name and token
    /// </remarks>
    [Fact]
    public void Start_WithEnableAndPipeName_SetsCurrentSession()
    {
        var pipeName = "graft-gate-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
        Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, pipeName);
        Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, "secret");

        Agent.Start();

        Assert.True(Agent.IsRunning);
        Assert.NotNull(Agent.Current);
        Assert.Equal(pipeName, Agent.Current.PipeName);
        Assert.Equal("secret", Agent.Current.ConnectToken);
    }

    /// <summary>
    /// Stop clears the active session.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with enable + pipe name + token
    ///
    /// Steps:
    /// - Call Agent.Stop
    ///
    /// Expected:
    /// - IsRunning is false and Current is null
    /// </remarks>
    [Fact]
    public void Stop_AfterStart_ClearsSession()
    {
        var pipeName = "graft-gate-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
        Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, pipeName);
        Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, "secret");
        Agent.Start();

        Agent.Stop();

        Assert.False(Agent.IsRunning);
        Assert.Null(Agent.Current);
    }

    /// <summary>
    /// AgentSession.ConnectToken is not exposed as a public property.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - AgentSession type loaded
    ///
    /// Steps:
    /// - Query public properties for ConnectToken
    ///
    /// Expected:
    /// - No public ConnectToken property exists
    /// </remarks>
    [Fact]
    public void AgentSession_ConnectToken_IsNotPublic()
    {
        var property = typeof(AgentSession).GetProperty(nameof(AgentSession.ConnectToken));

        Assert.Null(property);
    }

    /// <summary>
    /// Stop releases the state lock before waiting for session disposal so shutdown callbacks can read Agent state without blocking.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started with a fake IWindowCatalog whose ListWindows waits for Agent.ShutdownToken then reads IsRunning, Current, and Backend
    ///
    /// Steps:
    /// - Handshake and send listWindows
    /// - Once inside ListWindows, invoke Agent.Stop from another task
    ///
    /// Expected:
    /// - Agent.Stop completes within 2s (before the 5s dispose wait timeout)
    /// - The callback observes IsRunning=false, Current=null, and the registered Backend
    /// </remarks>
    [Fact]
    public async Task Stop_ReleasesStateLockBeforeDispose_AllowsShutdownCallbackToReadAgentState()
    {
        var pipeName = "graft-gate-" + Guid.NewGuid().ToString("N");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedRunning = true;
        AgentSession? observedCurrent = null;
        AgentBackend? observedBackend = null;

        var backend = new AgentBackend
        {
            WindowCatalog = new ShutdownAwareWindowCatalog(() =>
            {
                entered.TrySetResult();
                Agent.ShutdownToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(4));
                observedRunning = Agent.IsRunning;
                observedCurrent = Agent.Current;
                observedBackend = Agent.Backend;
            }),
        };

        Agent.Use(backend);
        PipeTestClient.Start(pipeName);

        await using var client = await PipeTestClient.ConnectAsync(pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var rpcTask = PipeTestClient.SendAsync(
            client,
            new Graft.Protocol.Messages.RequestMessage
            {
                V = Graft.Protocol.ProtocolVersion.Current,
                Id = "2",
                Method = Graft.Protocol.ProtocolMethods.ListWindows,
            }
        );

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Run(Agent.Stop).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(observedRunning);
        Assert.Null(observedCurrent);
        Assert.Same(backend, observedBackend);
        try
        {
            await rpcTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException)
        {
            // Expected when Agent.Stop closes the pipe before the response frame is written.
        }

        Agent.Reset();
    }

    /// <summary>
    /// Concurrent AgentSession.Dispose calls succeed without throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Active AgentSession started
    ///
    /// Steps:
    /// - Invoke Dispose concurrently from multiple tasks
    ///
    /// Expected:
    /// - Every call finishes cleanly without exception
    /// </remarks>
    [Fact]
    public async Task AgentSession_ConcurrentDispose_IsIdempotent()
    {
        var pipeName = "graft-gate-" + Guid.NewGuid().ToString("N");
        var session = new AgentSession(pipeName, "secret", backend: null);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(session.Dispose)));
    }

    private sealed class ShutdownAwareWindowCatalog(Action onListWindows) : Graft.Instrumentation.Windows.IWindowCatalog
    {
        public Graft.Protocol.Messages.ListWindowsResult ListWindows()
        {
            onListWindows();
            return new Graft.Protocol.Messages.ListWindowsResult { Windows = [] };
        }

        public void SwitchWindow(int windowId) => throw new NotSupportedException();

        public void ResizeWindow(int? windowId, double width, double height) => throw new NotSupportedException();

        public void MoveWindow(int? windowId, double left, double top) => throw new NotSupportedException();

        public void SetWindowState(int? windowId, string state) => throw new NotSupportedException();
    }
}
