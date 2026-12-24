using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ScenarioEnvironmentTests
{
    /// <summary>
    /// docs/scenario.schema.json declares launch.environment while keeping schema and protocol versions at 1.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - docs/scenario.schema.json exists in the repository.
    ///
    /// Steps:
    /// - Read v.const and $defs.launch.properties.environment from docs/scenario.schema.json.
    /// - Check ScenarioDocument.CurrentVersion and ProtocolVersion.Current.
    ///
    /// Expected:
    /// - Versions remain 1.
    /// - launch.environment is an object with non-whitespace propertyNames and string additionalProperties.
    /// </remarks>
    [Fact]
    public void Schema_DeclaresLaunchEnvironmentAndKeepsVersionsAtOne()
    {
        Assert.Equal(1, ScenarioDocument.CurrentVersion);
        Assert.Equal(1, ProtocolVersion.Current);

        using var schema = JsonDocument.Parse(File.ReadAllText(RepoFile("docs", "scenario.schema.json")));
        Assert.Equal(1, schema.RootElement.GetProperty("properties").GetProperty("v").GetProperty("const").GetInt32());

        var envSchema = schema.RootElement.GetProperty("$defs").GetProperty("launch").GetProperty("properties").GetProperty("environment");
        Assert.Equal("object", envSchema.GetProperty("type").GetString());
        var propertyNames = envSchema.GetProperty("propertyNames");
        Assert.Equal(1, propertyNames.GetProperty("minLength").GetInt32());
        Assert.Equal(@"\S", propertyNames.GetProperty("pattern").GetString());
        Assert.Equal("string", envSchema.GetProperty("additionalProperties").GetProperty("type").GetString());
    }

    /// <summary>
    /// ScenarioJson parses valid launch.environment objects including empty string values into LaunchOperation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch step with two environment entries, one having an empty string value.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse.
    ///
    /// Expected:
    /// - LaunchOperation.Environment contains both entries and supports case-insensitive lookups.
    /// </remarks>
    [Fact]
    public void Parse_LaunchWithEnvironment_PopulatesCaseInsensitiveDictionary()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.exe",
                  "environment": {
                    "FEATURE_FLAG": "enabled",
                    "EMPTY_VALUE": ""
                  }
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);
        var launch = Assert.IsType<LaunchOperation>(Assert.Single(doc.Operations));
        Assert.NotNull(launch.Environment);
        Assert.Equal(2, launch.Environment.Count);
        Assert.Equal("enabled", launch.Environment["FEATURE_FLAG"]);
        Assert.Equal("enabled", launch.Environment["feature_flag"]);
        Assert.Equal(string.Empty, launch.Environment["EMPTY_VALUE"]);
    }

    /// <summary>
    /// ScenarioJson distinguishes omitted launch.environment from an empty object.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - One launch step omitting environment and one specifying an empty environment object.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on both payloads.
    ///
    /// Expected:
    /// - Omitted environment produces null; empty object produces an empty non-null dictionary.
    /// </remarks>
    [Fact]
    public void Parse_LaunchEnvironmentOmittedOrEmpty_ReturnsNullOrEmpty()
    {
        const string omittedJson = """{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""";
        const string emptyJson = """{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "environment": {} } ] }""";

        var omitted = Assert.IsType<LaunchOperation>(Assert.Single(ScenarioJson.Parse(omittedJson).Operations));
        var empty = Assert.IsType<LaunchOperation>(Assert.Single(ScenarioJson.Parse(emptyJson).Operations));

        Assert.Null(omitted.Environment);
        Assert.NotNull(empty.Environment);
        Assert.Empty(empty.Environment);
    }

    /// <summary>
    /// ScenarioJson rejects non-object environment values and non-string entry values without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Launch step JSON payloads where environment is not an object or an entry value is null, number, boolean, array, or object containing a secret marker.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload.
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed and omits the secret marker from the message.
    /// </remarks>
    [Theory]
    [InlineData("""["SECRET_VAL"]""", "SECRET_VAL")]
    [InlineData("\"SECRET_VAL\"", "SECRET_VAL")]
    [InlineData("987654", "987654")]
    [InlineData("null", "")]
    [InlineData("true", "")]
    [InlineData("""{ "KEY": null }""", "")]
    [InlineData("""{ "KEY": 987654 }""", "987654")]
    [InlineData("""{ "KEY": true }""", "true")]
    [InlineData("""{ "KEY": false }""", "false")]
    [InlineData("""{ "KEY": ["SECRET_VAL"] }""", "SECRET_VAL")]
    [InlineData("""{ "KEY": { "nested": "SECRET_VAL" } }""", "SECRET_VAL")]
    public void Parse_LaunchWithInvalidEnvironmentShape_ThrowsWithoutLeakingValue(string environmentJson, string secretMarker)
    {
        var json = $$"""{ "v": 1, "steps": [ { "action": "launch", "appPath": "App.exe", "environment": {{environmentJson}} } ] }""";

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        if (secretMarker.Length > 0)
        {
            Assert.DoesNotContain(secretMarker, ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// ScenarioJson rejects empty or whitespace-only environment keys without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Launch step JSON with empty, space-only, or tab-only environment keys mapped to a secret value.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload.
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed and omits the secret value from the message.
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Parse_LaunchWithBlankEnvironmentKey_ThrowsWithoutLeakingValue(string key)
    {
        const string secret = "super-secret-blank-key-value";
        var json = $$"""
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.exe",
                  "environment": { {{JsonSerializer.Serialize(key)}}: {{JsonSerializer.Serialize(secret)}} }
                }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioJson rejects exact and case-insensitive duplicate keys within launch.environment without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Launch step JSON defining either exact duplicate keys or differing-case duplicates with distinct secret values.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload.
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed naming the duplicate key and omitting both secret values.
    /// </remarks>
    [Theory]
    [InlineData("API_KEY", "API_KEY")]
    [InlineData("API_KEY", "api_key")]
    public void Parse_LaunchWithDuplicateEnvironmentKeys_ThrowsWithoutLeakingValue(string firstKey, string secondKey)
    {
        const string firstSecret = "first-secret-duplicate-value";
        const string secondSecret = "second-secret-duplicate-value";
        var json = $$"""
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.exe",
                  "environment": {
                    "{{firstKey}}": "{{firstSecret}}",
                    "{{secondKey}}": "{{secondSecret}}"
                  }
                }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains(secondKey, ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(firstSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secondSecret, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioJson rejects reserved GRAFT_* environment keys case-insensitively without leaking values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Launch step JSON setting GRAFT_ENABLE, GRAFT_PIPE_NAME, or GRAFT_CONNECT_TOKEN in upper or mixed casing to a secret value.
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each key.
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed naming the reserved key and omitting the secret value.
    /// </remarks>
    [Theory]
    [InlineData(GraftEnvironmentNames.Enable)]
    [InlineData("graft_enable")]
    [InlineData(GraftEnvironmentNames.PipeName)]
    [InlineData("Graft_Pipe_Name")]
    [InlineData(GraftEnvironmentNames.ConnectToken)]
    [InlineData("graft_connect_token")]
    public void Parse_LaunchWithReservedEnvironmentKey_ThrowsWithoutLeakingValue(string reservedKey)
    {
        const string secret = "super-secret-reserved-value";
        var json = $$"""
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.exe",
                  "environment": { "{{reservedKey}}": "{{secret}}" }
                }
              ]
            }
            """;

        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains(reservedKey, ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ScenarioRunner merges LaunchOperation.Environment and ScenarioRunOptions.Environment with options winning case-insensitively.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario launch step defining SHARED and SCENARIO_ONLY.
    /// - ScenarioRunOptions defining shared and OPTIONS_ONLY.
    /// - Fake launcher that captures LaunchOptions and throws a sentinel exception to avoid spawning an app.
    ///
    /// Steps:
    /// - Run ScenarioRunner.RunAsync with both layers set, and with both layers null.
    ///
    /// Expected:
    /// - Combined launch receives three keys where shared overrides SHARED with the options value and casing.
    /// - Null layers pass Environment as null.
    /// </remarks>
    [Fact]
    public async Task RunAsync_MergesLaunchAndOptionsEnvironment_OptionsWinCaseInsensitively()
    {
        var launchEnv = new Dictionary<string, string>(StringComparer.Ordinal) { ["SHARED"] = "from-scenario", ["SCENARIO_ONLY"] = "s-value" };
        var optionsEnv = new Dictionary<string, string>(StringComparer.Ordinal) { ["shared"] = "from-options", ["OPTIONS_ONLY"] = "o-value" };

        LaunchOptions? captured = null;
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation("App.exe", Environment: launchEnv)],
        };

        await Assert.ThrowsAsync<SentinelException>(() =>
            ScenarioRunner.RunAsync(
                scenario,
                new ScenarioRunOptions { Environment = optionsEnv },
                (launchOptions, _) =>
                {
                    captured = launchOptions;
                    throw new SentinelException();
                }
            )
        );

        Assert.NotNull(captured?.Environment);
        Assert.Equal(3, captured.Environment.Count);
        Assert.Equal("from-options", captured.Environment["SHARED"]);
        Assert.Equal("from-options", captured.Environment["shared"]);
        Assert.Contains("shared", captured.Environment.Keys);
        Assert.DoesNotContain("SHARED", captured.Environment.Keys);
        Assert.Equal("s-value", captured.Environment["SCENARIO_ONLY"]);
        Assert.Equal("o-value", captured.Environment["OPTIONS_ONLY"]);

        LaunchOptions? capturedNull = null;
        await Assert.ThrowsAsync<SentinelException>(() =>
            ScenarioRunner.RunAsync(
                new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("App.exe")] },
                new ScenarioRunOptions(),
                (launchOptions, _) =>
                {
                    capturedNull = launchOptions;
                    throw new SentinelException();
                }
            )
        );
        Assert.Null(capturedNull?.Environment);
    }

    /// <summary>
    /// ScenarioRunner rejects invalid LaunchOperation.Environment and ScenarioRunOptions.Environment before invoking the launcher.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Dictionaries using StringComparer.Ordinal covering blank key, null value, case-insensitive duplicate keys, and reserved GRAFT_* keys.
    /// - Fake launcher that fails the test if invoked.
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync once with the invalid dictionary on LaunchOperation and once on ScenarioRunOptions.
    ///
    /// Expected:
    /// - Both calls throw GraftException with code action.failed before launching and omit secret values from the message.
    /// </remarks>
    [Theory]
    [InlineData("blank")]
    [InlineData("nullValue")]
    [InlineData("duplicate")]
    [InlineData("reserved")]
    public async Task RunAsync_InvalidEnvironment_ThrowsBeforeLaunchWithoutLeakingValue(string kind)
    {
        const string firstSecret = "runner-secret-one";
        const string secondSecret = "runner-secret-two";
        IReadOnlyDictionary<string, string> invalid = kind switch
        {
            "blank" => new Dictionary<string, string>(StringComparer.Ordinal) { ["   "] = firstSecret },
            "nullValue" => new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = null! },
            "duplicate" => new Dictionary<string, string>(StringComparer.Ordinal) { ["TOKEN"] = firstSecret, ["token"] = secondSecret },
            "reserved" => new Dictionary<string, string>(StringComparer.Ordinal) { ["graft_connect_token"] = firstSecret },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var launchCalled = false;
        Task<GraftSession> FailingLauncher(LaunchOptions launchOptions, CancellationToken cancellationToken)
        {
            launchCalled = true;
            throw new InvalidOperationException("Launcher must not be called.");
        }

        var fromLaunch = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(
                new ScenarioDocument
                {
                    Version = ScenarioDocument.CurrentVersion,
                    Operations = [new LaunchOperation("App.exe", Environment: invalid)],
                },
                null,
                FailingLauncher
            )
        );
        Assert.False(launchCalled);
        Assert.Equal(GraftErrorCodes.ActionFailed, fromLaunch.Code);
        Assert.DoesNotContain(firstSecret, fromLaunch.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secondSecret, fromLaunch.Message, StringComparison.Ordinal);

        var fromOptions = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(
                new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("App.exe")] },
                new ScenarioRunOptions { Environment = invalid },
                FailingLauncher
            )
        );
        Assert.False(launchCalled);
        Assert.Equal(GraftErrorCodes.ActionFailed, fromOptions.Code);
        Assert.DoesNotContain(firstSecret, fromOptions.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secondSecret, fromOptions.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Failing scenarios never emit launch or option environment variable values in OperationLog, FailureReport, or exception messages.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - In-memory named pipe agent returning an empty visual tree so ExpectName times out and attaches a FailureReport.
    /// - LaunchOperation.Environment and ScenarioRunOptions.Environment contain distinct secret sentinel values.
    ///
    /// Steps:
    /// - Execute ScenarioRunner.RunAsync with launch and expectName("Missing", "Expected").
    /// - Serialize the attached FailureReport via FailureReportJson.Serialize.
    ///
    /// Expected:
    /// - Neither secret value appears in ex.Message, OperationLog entries, or serialized FailureReport JSON.
    /// </remarks>
    [Fact]
    public async Task RunAsync_FailureWithEnvironmentSecrets_DoesNotLeakValuesIntoLogsOrReport()
    {
        const string scenarioSecret = "env-secret-from-scenario-9911";
        const string optionsSecret = "env-secret-from-options-8822";
        var pipeName = "graft-env-noleak-" + Guid.NewGuid().ToString("N");
        var server = RunEmptyTreeAgentAsync(pipeName);

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new LaunchOperation("App.exe", Environment: new Dictionary<string, string> { ["API_TOKEN"] = scenarioSecret }),
                new ExpectNameOperation(Selector.ByAutomationId("Missing"), "Expected"),
            ],
        };

        var options = new ScenarioRunOptions { Environment = new Dictionary<string, string> { ["DB_PASSWORD"] = optionsSecret } };

        var ex = await Assert.ThrowsAsync<GraftException>(() =>
            ScenarioRunner.RunAsync(scenario, options, async (_, _) => await CreateSessionAsync(pipeName, TimeSpan.FromMilliseconds(120)))
        );

        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(ex.Report);
        if (ex.Report.ScreenshotPath is { } shotPath && File.Exists(shotPath))
        {
            File.Delete(shotPath);
        }

        var reportJson = FailureReportJson.Serialize(ex.Report);
        var logDetails = string.Join("\n", ex.Report.RecentOperations?.Select(entry => $"{entry.Action}:{entry.Detail}") ?? []);

        Assert.DoesNotContain(scenarioSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(optionsSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scenarioSecret, logDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(optionsSecret, logDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(scenarioSecret, reportJson, StringComparison.Ordinal);
        Assert.DoesNotContain(optionsSecret, reportJson, StringComparison.Ordinal);
    }

    private sealed class SentinelException : Exception;

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, TimeSpan timeout)
    {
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
            ) ?? throw new InvalidOperationException("Failed to start the placeholder process.");
        return new GraftSession(process, connection)
        {
            WaitOptions = new WaitOptions
            {
                ExpectTimeout = timeout,
                ActionTimeout = timeout,
                PollInterval = TimeSpan.FromMilliseconds(25),
            },
        };
    }

    private static async Task RunEmptyTreeAgentAsync(string pipeName)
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
                if (request.Method == ProtocolMethods.GetTree)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = request.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(
                                new GetTreeResult
                                {
                                    Root = new TreeNode
                                    {
                                        ControlType = "Window",
                                        Name = "Sample",
                                        AutomationId = "Main",
                                        Bounds = new ElementBounds(),
                                        Children = [],
                                    },
                                },
                                JsonMessageCodec.Options
                            ),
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

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate " + string.Join('/', parts) + " from the test base directory.");
    }
}
