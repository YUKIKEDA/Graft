using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for graceful shutdown options, wire RPC, Scenario parsing, and <see cref="GraftSession.DisposeAsync"/> fallback sequence.
/// </summary>
public sealed class GracefulShutdownTests
{
    /// <summary>
    /// LaunchOptions defaults GracefulShutdown to true and ShutdownTimeout to 5 seconds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh LaunchOptions with only AppPath specified
    ///
    /// Steps:
    /// - Read LaunchOptions.DefaultShutdownTimeout, GracefulShutdown, and ShutdownTimeout
    ///
    /// Expected:
    /// - DefaultShutdownTimeout equals 5 seconds
    /// - GracefulShutdown is true and ShutdownTimeout equals 5 seconds
    /// </remarks>
    [Fact]
    public void LaunchOptions_Defaults_EnableGracefulShutdownWithFiveSecondTimeout()
    {
        var options = new LaunchOptions { AppPath = "App.exe" };

        Assert.Equal(TimeSpan.FromSeconds(5), LaunchOptions.DefaultShutdownTimeout);
        Assert.True(options.GracefulShutdown);
        Assert.Equal(LaunchOptions.DefaultShutdownTimeout, options.ShutdownTimeout);
        Assert.Equal(1, ScenarioDocument.CurrentVersion);
    }

    /// <summary>
    /// Application.LaunchAsync rejects negative or oversized ShutdownTimeout values before spawning a process.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with ShutdownTimeout set to -1ms or AgentConnection.MaxTimeout + 1ms
    ///
    /// Steps:
    /// - Call Application.LaunchAsync for each invalid ShutdownTimeout
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException before starting any process
    /// </remarks>
    [Theory]
    [InlineData(-1)]
    [InlineData(-5000)]
    [InlineData(4_294_967_295)]
    public async Task LaunchAsync_InvalidShutdownTimeout_ThrowsArgumentOutOfRangeException(long timeoutMs)
    {
        var options = new LaunchOptions { AppPath = "missing.exe", ShutdownTimeout = TimeSpan.FromMilliseconds(timeoutMs) };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Application.LaunchAsync(options));
    }

    /// <summary>
    /// GraftSession constructor rejects negative or oversized shutdownTimeout values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection backed by an in-memory pipe agent
    ///
    /// Steps:
    /// - Construct GraftSession via the shutdown-options internal constructor with negative and oversized shutdownTimeout
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException for each invalid shutdownTimeout
    /// </remarks>
    [Theory]
    [InlineData(-1)]
    [InlineData(4_294_967_295)]
    public async Task GraftSession_InvalidShutdownTimeout_ThrowsArgumentOutOfRangeException(long timeoutMs)
    {
        var pipeName = "graft-ctor-timeout-" + Guid.NewGuid().ToString("N");
        var server = RunShutdownAgentAsync(pipeName, _ => Task.FromResult(OkResponse()));

        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        try
        {
            using var process = new Process();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new GraftSession(process, connection, timeline: null, gracefulShutdown: true, shutdownTimeout: TimeSpan.FromMilliseconds(timeoutMs))
            );
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession preserves the 3-parameter internal constructor signature reflected by tests.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSession type metadata
    ///
    /// Steps:
    /// - Reflect the non-public constructor accepting (Process, AgentConnection, TimelineOptions)
    ///
    /// Expected:
    /// - Constructor is found and returns non-null
    /// </remarks>
    [Fact]
    public void GraftSession_ThreeParameterInternalConstructor_IsPreservedForReflection()
    {
        var ctor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        );

        Assert.NotNull(ctor);
    }

    /// <summary>
    /// ScenarioJson parses launch gracefulShutdown and shutdownTimeoutSeconds including zero and upper bound values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON documents with omitted, false/0, and true/2.5/4294967.294 shutdown settings
    ///
    /// Steps:
    /// - Parse each document with ScenarioJson.Parse
    ///
    /// Expected:
    /// - LaunchOperation defaults GracefulShutdown to true and ShutdownTimeout to null when omitted
    /// - Explicit values map accurately, including 0 seconds as TimeSpan.Zero
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParseLaunchShutdownOptions_PopulatesLaunchOperation()
    {
        var omitted = ScenarioJson.Parse("""{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""");
        var omittedLaunch = Assert.IsType<LaunchOperation>(Assert.Single(omitted.Operations));
        Assert.True(omittedLaunch.GracefulShutdown);
        Assert.Null(omittedLaunch.ShutdownTimeout);

        var immediate = ScenarioJson.Parse(
            """{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "gracefulShutdown": false, "shutdownTimeoutSeconds": 0 } ] }"""
        );
        var immediateLaunch = Assert.IsType<LaunchOperation>(Assert.Single(immediate.Operations));
        Assert.False(immediateLaunch.GracefulShutdown);
        Assert.Equal(TimeSpan.Zero, immediateLaunch.ShutdownTimeout);

        var custom = ScenarioJson.Parse(
            """{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "gracefulShutdown": true, "shutdownTimeoutSeconds": 2.5 } ] }"""
        );
        var customLaunch = Assert.IsType<LaunchOperation>(Assert.Single(custom.Operations));
        Assert.True(customLaunch.GracefulShutdown);
        Assert.Equal(TimeSpan.FromSeconds(2.5), customLaunch.ShutdownTimeout);

        var maxBound = ScenarioJson.Parse(
            """{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": 4294967.294 } ] }"""
        );
        var maxLaunch = Assert.IsType<LaunchOperation>(Assert.Single(maxBound.Operations));
        Assert.Equal(AgentConnection.MaxTimeout, maxLaunch.ShutdownTimeout);
    }

    /// <summary>
    /// ScenarioJson rejects invalid gracefulShutdown or shutdownTimeoutSeconds values with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch steps with wrong types, negative shutdownTimeoutSeconds, or overflowing/out-of-range values
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each invalid step payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "gracefulShutdown": "yes" }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "gracefulShutdown": 1 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": -0.1 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": -5 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": 1e309 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": 1e20 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": 4294967.295 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": 5000000 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": "5" }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "shutdownTimeoutSeconds": true }""")]
    public void ScenarioJson_InvalidLaunchShutdownOptions_ThrowsActionFailed(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioRunner pre-validates programmatic LaunchOperation ShutdownTimeout and maps shutdown options onto LaunchOptions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocument instances with invalid ShutdownTimeout (-1s and oversized) and valid shutdown options
    ///
    /// Steps:
    /// - Run invalid documents through ScenarioRunner.RunAsync and verify rejection before launch
    /// - Run valid documents with a recording launcher delegate capturing the resolved LaunchOptions
    ///
    /// Expected:
    /// - Invalid timeouts throw GraftException with code action.failed without calling launcher
    /// - Omitted ShutdownTimeout defaults to LaunchOptions.DefaultShutdownTimeout and explicit values pass through
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_ValidatesAndMapsShutdownOptionsToLaunchOptions()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");

        foreach (var badTimeout in new[] { TimeSpan.FromMilliseconds(-1), AgentConnection.MaxTimeout + TimeSpan.FromMilliseconds(1) })
        {
            var invalidDoc = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new LaunchOperation(missing, ShutdownTimeout: badTimeout)],
            };
            var launcherCalled = false;
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(
                    invalidDoc,
                    options: null,
                    (_, _) =>
                    {
                        launcherCalled = true;
                        throw new InvalidOperationException("Launcher should not run.");
                    }
                )
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.False(launcherCalled);
        }

        LaunchOptions? capturedDefault = null;
        await RunScenarioCapturingLaunchOptionsAsync(
            new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation(missing)] },
            opts => capturedDefault = opts
        );
        Assert.NotNull(capturedDefault);
        Assert.True(capturedDefault.GracefulShutdown);
        Assert.Equal(LaunchOptions.DefaultShutdownTimeout, capturedDefault.ShutdownTimeout);

        LaunchOptions? capturedCustom = null;
        await RunScenarioCapturingLaunchOptionsAsync(
            new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new LaunchOperation(missing, GracefulShutdown: false, ShutdownTimeout: TimeSpan.FromSeconds(2))],
            },
            opts => capturedCustom = opts
        );
        Assert.NotNull(capturedCustom);
        Assert.False(capturedCustom.GracefulShutdown);
        Assert.Equal(TimeSpan.FromSeconds(2), capturedCustom.ShutdownTimeout);
    }

    /// <summary>
    /// AgentConnection.ShutdownAsync sends the shutdown wire method and surfaces agent errors as GraftException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection backed by an in-memory named-pipe agent returning ok then action.failed
    ///
    /// Steps:
    /// - Call ShutdownAsync twice
    ///
    /// Expected:
    /// - First call sends method "shutdown" and succeeds
    /// - Second call throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public async Task AgentConnection_ShutdownAsync_SendsShutdownAndMapsErrors()
    {
        var pipeName = "graft-conn-shutdown-" + Guid.NewGuid().ToString("N");
        var methods = new List<string>();
        var callCount = 0;
        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                methods.Add(req.Method);
                callCount++;
                return Task.FromResult(callCount == 1 ? OkResponse(req.Id) : ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, "cannot close"));
            }
        );

        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        try
        {
            await connection.ShutdownAsync();
            var ex = await Assert.ThrowsAsync<GraftException>(() => connection.ShutdownAsync());
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains("cannot close", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal([ProtocolMethods.Shutdown, ProtocolMethods.Shutdown], methods);
    }

    /// <summary>
    /// DisposeAsync handles an unstarted Process even when GracefulShutdown is true without throwing before disposing the connection.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GraftSession constructed with an unstarted new Process(), connected AgentConnection, GracefulShutdown=true, and 5s ShutdownTimeout
    ///
    /// Steps:
    /// - Call session.DisposeAsync()
    ///
    /// Expected:
    /// - DisposeAsync completes without throwing InvalidOperationException
    /// - No shutdown RPC or CloseMainWindow fallback runs and the pipe connection is closed cleanly
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_UnstartedProcessWithGracefulShutdown_DisposesConnectionWithoutThrowing()
    {
        var pipeName = "graft-unstarted-" + Guid.NewGuid().ToString("N");
        var receivedMethods = new List<string>();
        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                receivedMethods.Add(req.Method);
                return Task.FromResult(OkResponse(req.Id));
            }
        );

        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var closeMainWindowCalls = 0;
        var session = new GraftSession(
            new Process(),
            connection,
            timeline: null,
            gracefulShutdown: true,
            shutdownTimeout: LaunchOptions.DefaultShutdownTimeout,
            closeMainWindow: _ => Interlocked.Increment(ref closeMainWindowCalls)
        );

        await session.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(receivedMethods);
        Assert.Equal(0, closeMainWindowCalls);
    }

    /// <summary>
    /// DisposeAsync sends shutdown, skips CloseMainWindow, and lets the child process exit cleanly before the timeout.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process waiting on redirected stdin so closing stdin causes a clean exit (exit code 0)
    /// - Mock agent responds ok to shutdown and signals the child to exit cleanly
    /// - GraftSession configured with GracefulShutdown=true and ShutdownTimeout=5s
    ///
    /// Steps:
    /// - Call session.DisposeAsync()
    ///
    /// Expected:
    /// - shutdown RPC is received before pipe close
    /// - CloseMainWindow fallback is not called
    /// - Process exits cleanly with exit code 0 well within the 5s timeout
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_GracefulShutdownSucceeds_ExitsCleanlyWithoutKill()
    {
        var pipeName = "graft-graceful-ok-" + Guid.NewGuid().ToString("N");
        var markerPath = Path.Combine(Path.GetTempPath(), $"graft-clean-exit-{Guid.NewGuid():N}.txt");
        var receivedMethods = new List<string>();
        var process = StartCleanExitSentinelProcess(markerPath);
        var closeMainWindowCalls = 0;

        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                receivedMethods.Add(req.Method);
                if (req.Method == ProtocolMethods.Shutdown)
                {
                    SignalCleanExit(process);
                }

                return Task.FromResult(OkResponse(req.Id));
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                timeline: null,
                gracefulShutdown: true,
                shutdownTimeout: TimeSpan.FromSeconds(5),
                closeMainWindow: _ => Interlocked.Increment(ref closeMainWindowCalls)
            );

            var sw = Stopwatch.StartNew();
            await session.DisposeAsync();
            sw.Stop();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([ProtocolMethods.Shutdown], receivedMethods);
            Assert.Equal(0, closeMainWindowCalls);
            Assert.True(File.Exists(markerPath), "Child process did not run its clean-exit command before termination.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"Graceful exit took {sw.Elapsed}.");
        }
        finally
        {
            TryKillAndDispose(process);
            TryDeleteFile(markerPath);
        }
    }

    /// <summary>
    /// DisposeAsync falls back to CloseMainWindow when the shutdown RPC fails and budget remains, allowing clean exit.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process waiting on redirected stdin before writing a clean-exit marker file
    /// - Mock agent fails shutdown with action.failed
    /// - Injected closeMainWindow callback signals clean process exit
    ///
    /// Steps:
    /// - Call session.DisposeAsync() with GracefulShutdown=true and ShutdownTimeout=5s
    ///
    /// Expected:
    /// - shutdown RPC is attempted and fails
    /// - CloseMainWindow fallback runs once and the child writes its clean-exit marker before exiting
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ShutdownRpcFailsWithRemainingBudget_FallsBackToCloseMainWindow()
    {
        var pipeName = "graft-graceful-fallback-" + Guid.NewGuid().ToString("N");
        var markerPath = Path.Combine(Path.GetTempPath(), $"graft-fallback-exit-{Guid.NewGuid():N}.txt");
        var receivedMethods = new List<string>();
        var process = StartCleanExitSentinelProcess(markerPath);
        var closeMainWindowCalls = 0;

        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                receivedMethods.Add(req.Method);
                return Task.FromResult(ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, "shutdown unsupported"));
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                timeline: null,
                gracefulShutdown: true,
                shutdownTimeout: TimeSpan.FromSeconds(5),
                closeMainWindow: p =>
                {
                    Interlocked.Increment(ref closeMainWindowCalls);
                    SignalCleanExit(p);
                }
            );

            var sw = Stopwatch.StartNew();
            await session.DisposeAsync();
            sw.Stop();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([ProtocolMethods.Shutdown], receivedMethods);
            Assert.Equal(1, closeMainWindowCalls);
            Assert.True(File.Exists(markerPath), "Child process did not run its clean-exit command after CloseMainWindow fallback.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"Fallback exit took {sw.Elapsed}.");
        }
        finally
        {
            TryKillAndDispose(process);
            TryDeleteFile(markerPath);
        }
    }

    /// <summary>
    /// DisposeAsync skips CloseMainWindow and kills the process directly when the shutdown RPC exhausts ShutdownTimeout.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process that does not exit on its own
    /// - Mock agent stalls on the shutdown RPC until the pipe closes
    /// - GraftSession configured with GracefulShutdown=true and ShutdownTimeout=500ms
    ///
    /// Steps:
    /// - Call session.DisposeAsync()
    ///
    /// Expected:
    /// - shutdown RPC is sent and times out after ~500ms
    /// - CloseMainWindow is skipped because remaining budget is zero or negative
    /// - Process is terminated by TryKill in finally
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ShutdownRpcExhaustsTimeout_SkipsCloseMainWindowAndKills()
    {
        var pipeName = "graft-rpc-timeout-" + Guid.NewGuid().ToString("N");
        var shutdownReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var serverHold = new CancellationTokenSource();
        var process = StartStdinWaitingProcess();
        var processId = process.Id;
        var closeMainWindowCalls = 0;

        var server = RunShutdownAgentAsync(
            pipeName,
            async req =>
            {
                if (req.Method == ProtocolMethods.Shutdown)
                {
                    shutdownReceived.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, serverHold.Token);
                }

                return OkResponse(req.Id);
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                timeline: null,
                gracefulShutdown: true,
                shutdownTimeout: TimeSpan.FromMilliseconds(500),
                closeMainWindow: _ => Interlocked.Increment(ref closeMainWindowCalls)
            );

            var sw = Stopwatch.StartNew();
            await session.DisposeAsync();
            sw.Stop();
            serverHold.Cancel();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(shutdownReceived.Task.IsCompletedSuccessfully);
            Assert.Equal(0, closeMainWindowCalls);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"DisposeAsync hung for {sw.Elapsed}.");
            AssertProcessGone(processId);
        }
        finally
        {
            serverHold.Cancel();
            TryKillAndDispose(process);
        }
    }

    /// <summary>
    /// DisposeAsync forcibly kills a hanging process once ShutdownTimeout elapses after shutdown RPC succeeds.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process that ignores shutdown and stays alive
    /// - Mock agent acknowledges shutdown with ok=true
    /// - GraftSession configured with GracefulShutdown=true and ShutdownTimeout=200ms
    ///
    /// Steps:
    /// - Call session.DisposeAsync()
    ///
    /// Expected:
    /// - shutdown RPC succeeds, CloseMainWindow is not called, and after ~200ms the child process is killed
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ProcessHangsAfterShutdown_KillsAfterTimeout()
    {
        var pipeName = "graft-hang-kill-" + Guid.NewGuid().ToString("N");
        var receivedMethods = new List<string>();
        var process = StartStdinWaitingProcess();
        var processId = process.Id;
        var closeMainWindowCalls = 0;

        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                receivedMethods.Add(req.Method);
                return Task.FromResult(OkResponse(req.Id));
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                timeline: null,
                gracefulShutdown: true,
                shutdownTimeout: TimeSpan.FromMilliseconds(200),
                closeMainWindow: _ => Interlocked.Increment(ref closeMainWindowCalls)
            );

            var sw = Stopwatch.StartNew();
            await session.DisposeAsync();
            sw.Stop();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal([ProtocolMethods.Shutdown], receivedMethods);
            Assert.Equal(0, closeMainWindowCalls);
            Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(150), $"Expected wait near 200ms timeout, elapsed {sw.Elapsed}.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"DisposeAsync took too long: {sw.Elapsed}.");
            AssertProcessGone(processId);
        }
        finally
        {
            TryKillAndDispose(process);
        }
    }

    /// <summary>
    /// DisposeAsync kills immediately without sending shutdown or calling CloseMainWindow when GracefulShutdown is false or ShutdownTimeout is zero.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process paired with an in-memory agent recording RPCs
    /// - InlineData covering (gracefulShutdown=false, timeoutMs=5000) and (gracefulShutdown=true, timeoutMs=0)
    ///
    /// Steps:
    /// - Call session.DisposeAsync() twice to verify immediate kill and idempotency
    ///
    /// Expected:
    /// - No shutdown RPC is sent and CloseMainWindow is not invoked
    /// - Process is terminated immediately without waiting 5 seconds
    /// - Second DisposeAsync call is a no-op
    /// </remarks>
    [Theory]
    [InlineData(false, 5000)]
    [InlineData(true, 0)]
    public async Task DisposeAsync_GracefulDisabledOrZeroTimeout_KillsImmediatelyAndIsIdempotent(bool gracefulShutdown, int timeoutMs)
    {
        var pipeName = "graft-immediate-kill-" + Guid.NewGuid().ToString("N");
        var receivedMethods = new List<string>();
        var process = StartStdinWaitingProcess();
        var processId = process.Id;
        var closeMainWindowCalls = 0;

        var server = RunShutdownAgentAsync(
            pipeName,
            req =>
            {
                receivedMethods.Add(req.Method);
                return Task.FromResult(OkResponse(req.Id));
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                timeline: null,
                gracefulShutdown: gracefulShutdown,
                shutdownTimeout: TimeSpan.FromMilliseconds(timeoutMs),
                closeMainWindow: _ => Interlocked.Increment(ref closeMainWindowCalls)
            );

            var sw = Stopwatch.StartNew();
            await session.DisposeAsync();
            await session.DisposeAsync();
            sw.Stop();
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Empty(receivedMethods);
            Assert.Equal(0, closeMainWindowCalls);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Immediate kill took {sw.Elapsed}.");
            AssertProcessGone(processId);
        }
        finally
        {
            TryKillAndDispose(process);
        }
    }

    /// <summary>
    /// DisposeAsync still performs graceful shutdown and closes the connection when timeline finalization throws, then rethrows the primary exception.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running child process waiting on redirected stdin before writing a clean-exit marker file
    /// - GraftSession configured with TimelineRetention.Always and one recorded operation
    /// - A directory created at timeline.json inside the timeline output directory so FinalizeArtifactsAsync throws
    ///
    /// Steps:
    /// - Execute ListWindowsAsync to capture one timeline frame, create the conflicting timeline.json directory, then call DisposeAsync
    ///
    /// Expected:
    /// - DisposeAsync throws UnauthorizedAccessException or IOException from timeline finalization
    /// - shutdown RPC still ran, the pipe connection closed, and the child exited cleanly
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_TimelineFinalizeThrows_StillShutsDownCleanlyAndRethrowsPrimary()
    {
        var pipeName = "graft-primary-ex-" + Guid.NewGuid().ToString("N");
        var markerPath = Path.Combine(Path.GetTempPath(), $"graft-primary-exit-{Guid.NewGuid():N}.txt");
        var timelineDir = Path.Combine(Path.GetTempPath(), $"graft-primary-tl-{Guid.NewGuid():N}");
        var process = StartCleanExitSentinelProcess(markerPath);
        var shutdownSent = false;
        byte[] minimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        var server = RunTimelineAndShutdownAgentAsync(
            pipeName,
            minimalPng,
            () =>
            {
                shutdownSent = true;
                SignalCleanExit(process);
            }
        );

        try
        {
            var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
            var session = new GraftSession(
                process,
                connection,
                new TimelineOptions { OutputDirectory = timelineDir, Retention = TimelineRetention.Always },
                gracefulShutdown: true,
                shutdownTimeout: TimeSpan.FromSeconds(5)
            );

            _ = await session.ListWindowsAsync();
            Directory.CreateDirectory(Path.Combine(timelineDir, "timeline.json"));

            var ex = await Assert.ThrowsAnyAsync<Exception>(() => session.DisposeAsync().AsTask());
            await server.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(ex is UnauthorizedAccessException or IOException, $"Unexpected exception type: {ex.GetType()}");
            Assert.True(shutdownSent);
            Assert.True(File.Exists(markerPath), "Child process did not exit cleanly after timeline finalization failure.");
        }
        finally
        {
            TryKillAndDispose(process);
            TryDeleteFile(markerPath);
            TryDeleteDirectory(timelineDir);
        }
    }

    private static async Task RunScenarioCapturingLaunchOptionsAsync(ScenarioDocument doc, Action<LaunchOptions> capture)
    {
        var pipeName = "graft-runner-map-" + Guid.NewGuid().ToString("N");
        var server = RunShutdownAgentAsync(pipeName, req => Task.FromResult(OkResponse(req.Id)));
        try
        {
            await ScenarioRunner.RunAsync(
                doc,
                options: null,
                async (opts, ct) =>
                {
                    capture(opts);
                    var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), ct);
                    return new GraftSession(new Process(), connection);
                }
            );
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static Process StartCleanExitSentinelProcess(string markerPath) =>
        Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c set /p _= & echo clean>\"{markerPath}\" & exit /b 0",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        ) ?? throw new InvalidOperationException("Failed to start child test process.");

    private static Process StartStdinWaitingProcess() =>
        Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c set /p _=",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        ) ?? throw new InvalidOperationException("Failed to start child test process.");

    private static void SignalCleanExit(Process process)
    {
        try
        {
            process.StandardInput.WriteLine("ok");
            process.StandardInput.Close();
        }
        catch
        {
            // Process may have already exited.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private static void TryKillAndDispose(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(3000);
            }
        }
        catch
        {
            // Already exited or disposed by GraftSession.DisposeAsync.
        }

        try
        {
            process.Dispose();
        }
        catch
        {
            // Already disposed.
        }
    }

    private static async Task RunTimelineAndShutdownAgentAsync(string pipeName, byte[] pngBytes, Action onShutdown)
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
            await JsonMessageCodec.WriteResponseAsync(server, OkResponse(handshake.Id));

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                if (request.Method == ProtocolMethods.ListWindows)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(new ListWindowsResult { Windows = [] }, JsonMessageCodec.Options),
                        }
                    );
                }
                else if (request.Method == ProtocolMethods.Screenshot)
                {
                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 1,
                        Height = 1,
                        ByteLength = pngBytes.Length,
                    };
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(meta, JsonMessageCodec.Options),
                        }
                    );
                    await FrameIO.WriteAsync(server, pngBytes);
                }
                else if (request.Method == ProtocolMethods.Shutdown)
                {
                    onShutdown();
                    await JsonMessageCodec.WriteResponseAsync(server, OkResponse(request.Id));
                }
                else
                {
                    await JsonMessageCodec.WriteResponseAsync(server, OkResponse(request.Id));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static void AssertProcessGone(int processId)
    {
        try
        {
            using var existing = Process.GetProcessById(processId);
            Assert.True(existing.HasExited, $"Process {processId} is still running after DisposeAsync.");
        }
        catch (ArgumentException)
        {
            // Process already exited and no longer exists in the OS table.
        }
    }

    private static ResponseMessage OkResponse(string id = "1") =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
        };

    private static ResponseMessage ErrorResponse(string id, string code, string message) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = false,
            Error = new ErrorObject { Code = code, Message = message },
        };

    private static async Task RunShutdownAgentAsync(string pipeName, Func<RequestMessage, Task<ResponseMessage>> onRequest)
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
            await JsonMessageCodec.WriteResponseAsync(server, OkResponse(handshake.Id));

            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                var response = await onRequest(request);
                await JsonMessageCodec.WriteResponseAsync(server, response);
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException or OperationCanceledException)
        {
            // Client disconnected or test canceled server hold.
        }
    }
}
