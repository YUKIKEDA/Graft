using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class LaunchOptionsTests
{
    /// <summary>
    /// BuildStartInfo normalizes appPath, wires WorkingDirectory, NoBuild, and Arguments (after '--') for csproj launches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A relative csproj path, working directory, NoBuild=true, and arguments including spaces
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - FileName is dotnet, ArgumentList contains --project with the full csproj path, --no-build, '--', and each argument verbatim
    /// - WorkingDirectory is normalized to a full path
    /// </remarks>
    [Fact]
    public void BuildStartInfo_Csproj_WiresWorkingDirectoryNoBuildAndArguments()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "graft-workdir");
        var args = new[] { "--flag", "value with spaces" };

        var psi = AppProcessLauncher.BuildStartInfo(
            "App.csproj",
            "pipe",
            "token",
            "GraftTest",
            workingDirectory: workDir,
            arguments: args,
            noBuild: true
        );

        Assert.Equal("dotnet", psi.FileName);
        Assert.Equal(Path.GetFullPath(workDir), psi.WorkingDirectory);
        Assert.Equal(
            ["run", "--project", Path.GetFullPath("App.csproj"), "-c", "GraftTest", "--no-build", "--", "--flag", "value with spaces"],
            psi.ArgumentList
        );
    }

    /// <summary>
    /// BuildStartInfo omits the '--' separator when csproj arguments contain only nulls and filters nulls otherwise.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A csproj launch with null-only arguments and one with mixed null and non-null arguments
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo for both cases
    ///
    /// Expected:
    /// - Null-only arguments do not emit a dangling '--'
    /// - Mixed arguments emit '--' followed only by non-null entries
    /// </remarks>
    [Fact]
    public void BuildStartInfo_Csproj_FiltersNullArgumentsBeforeSeparator()
    {
        var nullOnly = AppProcessLauncher.BuildStartInfo("App.csproj", "pipe", "token", "GraftTest", arguments: [null!, null!]);
        var mixed = AppProcessLauncher.BuildStartInfo("App.csproj", "pipe", "token", "GraftTest", arguments: [null!, "--ok", null!]);

        Assert.DoesNotContain("--", nullOnly.ArgumentList);
        Assert.Equal(["run", "--project", Path.GetFullPath("App.csproj"), "-c", "GraftTest", "--", "--ok"], mixed.ArgumentList);
    }

    /// <summary>
    /// BuildStartInfo skips reserved GRAFT_* environment keys case-insensitively before applying authoritative values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Extra environment dictionary containing differently cased GRAFT_ENABLE, GRAFT_PIPE_NAME, and GRAFT_CONNECT_TOKEN plus a normal variable
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - Reserved keys contain only Graft's authoritative values with no differing-case duplicates
    /// - Non-reserved custom variables are preserved
    /// </remarks>
    [Fact]
    public void BuildStartInfo_ExtraEnvironment_SkipsReservedGraftKeysCaseInsensitively()
    {
        var extra = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["graft_enable"] = "0",
            ["Graft_Pipe_Name"] = "hijacked",
            ["graft_connect_token"] = "bad",
            ["CUSTOM_VAR"] = "kept",
        };

        var psi = AppProcessLauncher.BuildStartInfo("App.exe", "real-pipe", "real-token", "GraftTest", extraEnvironment: extra);

        Assert.Equal("1", psi.Environment[GraftEnvironmentNames.Enable]);
        Assert.Equal("real-pipe", psi.Environment[GraftEnvironmentNames.PipeName]);
        Assert.Equal("real-token", psi.Environment[GraftEnvironmentNames.ConnectToken]);
        Assert.Equal("kept", psi.Environment["CUSTOM_VAR"]);
        Assert.DoesNotContain(psi.Environment.Keys, k => k is "graft_enable" or "Graft_Pipe_Name" or "graft_connect_token");
    }

    /// <summary>
    /// BuildStartInfo normalizes executable paths and passes Arguments directly without dotnet run flags.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A relative exe path, NoBuild=true, and two arguments
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - FileName is the normalized full path to App.exe and ArgumentList contains only the two arguments verbatim
    /// </remarks>
    [Fact]
    public void BuildStartInfo_Executable_WiresArgumentsDirectly()
    {
        var psi = AppProcessLauncher.BuildStartInfo("App.exe", "pipe", "token", "GraftTest", arguments: ["--mode", "headless"], noBuild: true);

        Assert.Equal(Path.GetFullPath("App.exe"), psi.FileName);
        Assert.Equal(["--mode", "headless"], psi.ArgumentList);
    }

    /// <summary>
    /// ScenarioJson parses extended launch options into LaunchOperation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch step with workingDirectory, arguments, noBuild, and initial window geometry
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - LaunchOperation carries every parsed option accurately
    /// </remarks>
    [Fact]
    public void Parse_LaunchWithExtendedOptions_PopulatesLaunchOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.csproj",
                  "workingDirectory": "sub",
                  "arguments": ["--seed", "hello world"],
                  "noBuild": true,
                  "initialWindowWidth": 1280,
                  "initialWindowHeight": 720,
                  "initialWindowX": 100,
                  "initialWindowY": 50
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);
        var launch = Assert.IsType<LaunchOperation>(Assert.Single(doc.Operations));
        Assert.Equal("sub", launch.WorkingDirectory);
        Assert.Equal(["--seed", "hello world"], launch.Arguments);
        Assert.True(launch.NoBuild);
        Assert.Equal(1280, launch.InitialWindowWidth);
        Assert.Equal(720, launch.InitialWindowHeight);
        Assert.Equal(100, launch.InitialWindowX);
        Assert.Equal(50, launch.InitialWindowY);
    }

    /// <summary>
    /// ScenarioJson rejects invalid extended launch options.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch steps with zero width, non-string argument, and non-boolean noBuild
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 0 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 800 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowHeight": 600 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowX": 10 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowY": 20 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "arguments": [123] }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "noBuild": "yes" }""")]
    public void Parse_LaunchWithInvalidExtendedOptions_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioJson rejects partial initial window size or position pairs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch steps specifying only initialWindowWidth, initialWindowHeight, initialWindowX, or initialWindowY
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each partial-pair payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed naming the missing pair requirement
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 800 }""", "initialWindowHeight")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowHeight": 600 }""", "initialWindowWidth")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowX": 100 }""", "initialWindowY")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowY": 50 }""", "initialWindowX")]
    public void Parse_LaunchWithPartialWindowBounds_ThrowsGraftException(string stepJson, string expectedMention)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains(expectedMention, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioJson accepts complete initial window size-only and position-only pairs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch steps specifying width with height only, or X with Y only
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - LaunchOperation populates the supplied pair and leaves the other pair null
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 800, "initialWindowHeight": 600 }""", 800, 600, null, null)]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowX": 100, "initialWindowY": 50 }""", null, null, 100, 50)]
    public void Parse_LaunchWithCompleteSingleWindowPair_PopulatesLaunchOperation(
        string stepJson,
        int? expectedWidth,
        int? expectedHeight,
        int? expectedX,
        int? expectedY
    )
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var doc = ScenarioJson.Parse(json);
        var launch = Assert.IsType<LaunchOperation>(Assert.Single(doc.Operations));
        Assert.Equal(expectedWidth, launch.InitialWindowWidth);
        Assert.Equal(expectedHeight, launch.InitialWindowHeight);
        Assert.Equal(expectedX, launch.InitialWindowX);
        Assert.Equal(expectedY, launch.InitialWindowY);
    }

    /// <summary>
    /// Application.LaunchAsync rejects non-positive initial window dimensions before spawning a process.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with InitialWindowWidth=0 or InitialWindowHeight=-10
    ///
    /// Steps:
    /// - Call Application.LaunchAsync
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(0, null)]
    [InlineData(null, -10)]
    public async Task LaunchAsync_NonPositiveWindowSize_ThrowsArgumentOutOfRangeException(int? width, int? height)
    {
        var options = new LaunchOptions
        {
            AppPath = "missing.exe",
            InitialWindowWidth = width,
            InitialWindowHeight = height,
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Application.LaunchAsync(options));
    }

    /// <summary>
    /// Application.LaunchAsync rejects partial initial window size or position pairs before spawning a process.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with only one member of Width/Height or X/Y specified
    ///
    /// Steps:
    /// - Call Application.LaunchAsync for each partial pair
    ///
    /// Expected:
    /// - Throws ArgumentException
    /// </remarks>
    [Theory]
    [InlineData(800, null, null, null)]
    [InlineData(null, 600, null, null)]
    [InlineData(null, null, 100, null)]
    [InlineData(null, null, null, 50)]
    public async Task LaunchAsync_PartialWindowBounds_ThrowsArgumentException(int? width, int? height, int? x, int? y)
    {
        var options = new LaunchOptions
        {
            AppPath = "missing.exe",
            InitialWindowWidth = width,
            InitialWindowHeight = height,
            InitialWindowX = x,
            InitialWindowY = y,
        };

        await Assert.ThrowsAsync<ArgumentException>(() => Application.LaunchAsync(options));
    }

    /// <summary>
    /// WindowPlacement.TryApplyInitialBoundsAsync applies size then position over IPC and skips RPCs when unset.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection backed by an in-memory named-pipe agent recording received RPCs
    ///
    /// Steps:
    /// - Call TryApplyInitialBoundsAsync with no bounds, size only, move only, and both size and move
    ///
    /// Expected:
    /// - Unset bounds return false with no RPC sent
    /// - Size-only sends resizeWindow, move-only sends moveWindow, and both send resizeWindow then moveWindow
    /// </remarks>
    [Fact]
    public async Task TryApplyInitialBoundsAsync_AppliesConfiguredPairsOverIpc()
    {
        var pipeName = "graft-win-place-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunWindowPlacementAgentAsync(pipeName, received, (_, _) => null);

        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        try
        {
            Assert.False(await WindowPlacement.TryApplyInitialBoundsAsync(connection, new LaunchOptions { AppPath = "App.csproj" }));
            Assert.Empty(received);

            Assert.True(
                await WindowPlacement.TryApplyInitialBoundsAsync(
                    connection,
                    new LaunchOptions
                    {
                        AppPath = "App.csproj",
                        InitialWindowWidth = 1024,
                        InitialWindowHeight = 768,
                    }
                )
            );
            Assert.True(
                await WindowPlacement.TryApplyInitialBoundsAsync(
                    connection,
                    new LaunchOptions
                    {
                        AppPath = "App.csproj",
                        InitialWindowX = 40,
                        InitialWindowY = 20,
                    }
                )
            );
            Assert.True(
                await WindowPlacement.TryApplyInitialBoundsAsync(
                    connection,
                    new LaunchOptions
                    {
                        AppPath = "App.csproj",
                        InitialWindowWidth = 1280,
                        InitialWindowHeight = 720,
                        InitialWindowX = 10,
                        InitialWindowY = 15,
                    }
                )
            );
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(
            [ProtocolMethods.ResizeWindow, ProtocolMethods.MoveWindow, ProtocolMethods.ResizeWindow, ProtocolMethods.MoveWindow],
            received.Select(entry => entry.Method)
        );
        Assert.Equal(1024, received[0].Params!.Value.GetProperty("width").GetDouble());
        Assert.Equal(768, received[0].Params!.Value.GetProperty("height").GetDouble());
        Assert.Equal(40, received[1].Params!.Value.GetProperty("left").GetDouble());
        Assert.Equal(20, received[1].Params!.Value.GetProperty("top").GetDouble());
        Assert.Equal(1280, received[2].Params!.Value.GetProperty("width").GetDouble());
        Assert.Equal(720, received[2].Params!.Value.GetProperty("height").GetDouble());
        Assert.Equal(10, received[3].Params!.Value.GetProperty("left").GetDouble());
        Assert.Equal(15, received[3].Params!.Value.GetProperty("top").GetDouble());
    }

    /// <summary>
    /// WindowPlacement.TryApplyInitialBoundsAsync retries on window.notFound and returns false when the budget expires.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection where the first resizeWindow returns window.notFound and the second succeeds
    /// - Connected AgentConnection where resizeWindow always returns window.notFound
    ///
    /// Steps:
    /// - Call TryApplyInitialBoundsAsync against both agents with a short retryTimeout
    ///
    /// Expected:
    /// - Transient window.notFound retries and returns true after the second call
    /// - Persistent window.notFound returns false once retryTimeout elapses
    /// </remarks>
    [Fact]
    public async Task TryApplyInitialBoundsAsync_RetriesWindowNotFoundUntilSuccessOrTimeout()
    {
        var retryPipe = "graft-win-retry-" + Guid.NewGuid().ToString("N");
        var retryCalls = new List<(string Method, JsonElement? Params)>();
        var retryServer = RunWindowPlacementAgentAsync(retryPipe, retryCalls, (_, count) => count == 1 ? GraftErrorCodes.WindowNotFound : null);
        await using (var connection = await Application.ConnectAsync(retryPipe, "secret", TimeSpan.FromSeconds(5)))
        {
            var applied = await WindowPlacement.TryApplyInitialBoundsAsync(
                connection,
                new LaunchOptions
                {
                    AppPath = "App.csproj",
                    InitialWindowWidth = 900,
                    InitialWindowHeight = 600,
                },
                retryTimeout: TimeSpan.FromSeconds(2)
            );
            Assert.True(applied);
        }

        await retryServer.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, retryCalls.Count);

        var timeoutPipe = "graft-win-timeout-" + Guid.NewGuid().ToString("N");
        var timeoutCalls = new List<(string Method, JsonElement? Params)>();
        var timeoutServer = RunWindowPlacementAgentAsync(timeoutPipe, timeoutCalls, (_, _) => GraftErrorCodes.WindowNotFound);
        await using (var connection = await Application.ConnectAsync(timeoutPipe, "secret", TimeSpan.FromSeconds(5)))
        {
            var applied = await WindowPlacement.TryApplyInitialBoundsAsync(
                connection,
                new LaunchOptions
                {
                    AppPath = "App.csproj",
                    InitialWindowWidth = 900,
                    InitialWindowHeight = 600,
                },
                retryTimeout: TimeSpan.FromMilliseconds(40)
            );
            Assert.False(applied);
        }

        await timeoutServer.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(timeoutCalls);
    }

    /// <summary>
    /// WindowPlacement.TryApplyInitialBoundsAsync propagates non-window.notFound RPC errors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected AgentConnection where resizeWindow returns action.failed
    ///
    /// Steps:
    /// - Call TryApplyInitialBoundsAsync with valid initial dimensions
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public async Task TryApplyInitialBoundsAsync_ActionFailed_PropagatesGraftException()
    {
        var pipeName = "graft-win-fail-" + Guid.NewGuid().ToString("N");
        var received = new List<(string Method, JsonElement? Params)>();
        var server = RunWindowPlacementAgentAsync(pipeName, received, (_, _) => GraftErrorCodes.ActionFailed);

        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            WindowPlacement.TryApplyInitialBoundsAsync(
                connection,
                new LaunchOptions
                {
                    AppPath = "App.csproj",
                    InitialWindowWidth = 900,
                    InitialWindowHeight = 600,
                },
                retryTimeout: TimeSpan.FromSeconds(1)
            )
        );
        await connection.DisposeAsync();
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Single(received);
    }

    /// <summary>
    /// Application.LaunchAsync rejects half-specified initial window size or position pairs and timeouts exceeding CancelAfter limits.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with only one dimension or coordinate, or timeout of 5,000,000 seconds
    ///
    /// Steps:
    /// - Call Application.LaunchAsync
    ///
    /// Expected:
    /// - Throws ArgumentException for half-specified pairs and ArgumentOutOfRangeException for oversized timeout
    /// </remarks>
    [Fact]
    public async Task LaunchAsync_HalfSpecifiedBoundsOrOversizedTimeout_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", InitialWindowWidth = 800 })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", InitialWindowX = 10 })
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", Timeout = TimeSpan.FromSeconds(5_000_000) })
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Application.ConnectAsync("pipe", "token", TimeSpan.FromSeconds(5_000_000)));
    }

    private static async Task RunWindowPlacementAgentAsync(
        string pipeName,
        List<(string Method, JsonElement? Params)> received,
        Func<string, int, string?> errorCodeForCall
    )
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

            var callIndex = 0;
            while (true)
            {
                var request = await JsonMessageCodec.ReadRequestAsync(server);
                callIndex++;
                received.Add((request.Method, request.Params?.Clone()));
                var errorCode = errorCodeForCall(request.Method, callIndex);
                var response = errorCode is null
                    ? new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = true,
                    }
                    : new ResponseMessage
                    {
                        V = ProtocolVersion.Current,
                        Id = request.Id,
                        Ok = false,
                        Error = new ErrorObject { Code = errorCode, Message = $"Simulated {errorCode}." },
                    };
                await JsonMessageCodec.WriteResponseAsync(server, response);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
