using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for Scenario JSON root <c>waitOptions</c>, per-step <c>timeoutMs</c>,
/// <see cref="ScenarioRunOptions.WaitOptions"/>, <see cref="ElementQuery.WithWaitOptions"/>,
/// <see cref="ElementQuery.WithTimeout"/>, and <see cref="GraftSession"/> window-wait timeout overloads (#399).
/// </summary>
public sealed class TimeoutOverridesTests
{
    /// <summary>
    /// ElementQuery.WithWaitOptions rejects a null WaitOptions instance.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent
    ///
    /// Steps:
    /// - Call GetByAutomationId("Btn").WithWaitOptions(null!)
    ///
    /// Expected:
    /// - Throws ArgumentNullException
    /// </remarks>
    [Fact]
    public async Task ElementQuery_WithWaitOptions_Null_ThrowsArgumentNullException()
    {
        var (session, server) = await CreateSessionAsync(DefaultHandler);
        try
        {
            Assert.Throws<ArgumentNullException>(() => session.GetByAutomationId("Btn").WithWaitOptions(null!));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ElementQuery.WithTimeout rejects non-positive and above-MaxTimeout durations before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent
    /// - Invalid durations: 0ms, -1ms, MaxTimeout + 1ms, and TimeSpan.MaxValue
    ///
    /// Steps:
    /// - Call GetByAutomationId("Btn").WithTimeout(timeout) for each invalid value
    ///
    /// Expected:
    /// - Every call throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public async Task ElementQuery_WithTimeout_OutOfRange_ThrowsArgumentOutOfRangeException()
    {
        var (session, server) = await CreateSessionAsync(DefaultHandler);
        try
        {
            var query = session.GetByAutomationId("Btn");
            var invalid = new[]
            {
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(-1),
                AgentConnection.MaxTimeout + TimeSpan.FromMilliseconds(1),
                TimeSpan.MaxValue,
            };

            foreach (var timeout in invalid)
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => query.WithTimeout(timeout));
            }
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ElementQuery.WithTimeout and WithWaitOptions return immutable queries without mutating the base query or session WaitOptions.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session WaitOptions with 5s ActionTimeout/ExpectTimeout and 15ms PollInterval
    /// - Fake agent returning an empty visual tree so waits time out
    ///
    /// Steps:
    /// - Create baseQuery = session.GetByAutomationId("Missing")
    /// - Derive shortQuery = baseQuery.WithTimeout(TimeSpan.FromMilliseconds(90))
    /// - Derive customQuery = baseQuery.WithWaitOptions(new WaitOptions { ActionTimeout = TimeSpan.FromMilliseconds(75), ExpectTimeout = TimeSpan.FromMilliseconds(75), PollInterval = TimeSpan.FromMilliseconds(15) })
    /// - Await shortQuery.WaitForAsync() and customQuery.InvokeAsync()
    ///
    /// Expected:
    /// - shortQuery times out around 0.09s and customQuery times out around 0.075s
    /// - session.WaitOptions still reports 5s for ActionTimeout and ExpectTimeout
    /// </remarks>
    [Fact]
    public async Task ElementQuery_WithTimeoutAndWithWaitOptions_AreImmutableAndOverrideTimeouts()
    {
        var emptyTree = Node("Window", "Main", "Main", []);
        var (session, server) = await CreateSessionAsync(request =>
            request.Method == ProtocolMethods.GetTree
                ? OkResponse(request.Id, new GetTreeResult { Root = emptyTree })
                : ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}")
        );

        session.WaitOptions = new WaitOptions
        {
            ActionTimeout = TimeSpan.FromSeconds(5),
            ExpectTimeout = TimeSpan.FromSeconds(5),
            PollInterval = TimeSpan.FromMilliseconds(15),
        };

        try
        {
            var baseQuery = session.GetByAutomationId("Missing");
            var shortQuery = baseQuery.WithTimeout(TimeSpan.FromMilliseconds(90));
            var customQuery = baseQuery.WithWaitOptions(
                new WaitOptions
                {
                    ActionTimeout = TimeSpan.FromMilliseconds(75),
                    ExpectTimeout = TimeSpan.FromMilliseconds(75),
                    PollInterval = TimeSpan.FromMilliseconds(15),
                }
            );

            var waitEx = await Assert.ThrowsAsync<GraftException>(() => shortQuery.WaitForAsync());
            Assert.Equal(GraftErrorCodes.ActionTimeout, waitEx.Code);
            Assert.Contains("0.09s", waitEx.Message, StringComparison.Ordinal);

            var actionEx = await Assert.ThrowsAsync<GraftException>(() => customQuery.InvokeAsync());
            Assert.Equal(GraftErrorCodes.ActionTimeout, actionEx.Code);
            Assert.Contains("0.075s", actionEx.Message, StringComparison.Ordinal);

            Assert.Equal(TimeSpan.FromSeconds(5), session.WaitOptions.ActionTimeout);
            Assert.Equal(TimeSpan.FromSeconds(5), session.WaitOptions.ExpectTimeout);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ElementQuery.WithTimeout preserves PollInterval, stability/occlusion settings, selector, and relative steps in either chaining order.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session WaitOptions with RequireStable=true, RequireUnoccluded=true, StableFrames=4, StabilitySampleInterval=25ms, StabilityTolerance=0.5, PollInterval=15ms
    /// - Fake agent returning Panel containing child Button "Go" and capturing waitForStable parameters
    ///
    /// Steps:
    /// - Call InvokeAsync on both GetByAutomationId("Panel").ChildByName("Go").WithTimeout(350ms) and GetByAutomationId("Panel").WithTimeout(420ms).ChildByName("Go")
    ///
    /// Expected:
    /// - Both calls succeed and forward stableFrames=4, frameIntervalMs=25, checkOcclusion=true, tolerance=0.5, and timeoutMs bounded by the overridden timeouts
    /// </remarks>
    [Fact]
    public async Task ElementQuery_WithTimeout_PreservesStabilitySettingsAndRelativeSteps()
    {
        var tree = Node("Window", "Main", "Main", [Node("Panel", "Host", "Panel", [Node("Button", "Go", "GoBtn", [])])]);
        var stableRequests = new List<JsonElement>();

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                return OkResponse(request.Id, new GetTreeResult { Root = tree });
            }

            if (request.Method == ProtocolMethods.WaitForStable)
            {
                stableRequests.Add(request.Params!.Value.Clone());
                return OkResponse(request.Id);
            }

            if (request.Method == ProtocolMethods.Invoke)
            {
                return OkResponse(request.Id);
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        session.WaitOptions = new WaitOptions
        {
            ActionTimeout = TimeSpan.FromSeconds(5),
            ExpectTimeout = TimeSpan.FromSeconds(10),
            PollInterval = TimeSpan.FromMilliseconds(15),
            RequireStable = true,
            RequireUnoccluded = true,
            StableFrames = 4,
            StabilitySampleInterval = TimeSpan.FromMilliseconds(25),
            StabilityTolerance = 0.5,
        };

        try
        {
            await session.GetByAutomationId("Panel").ChildByName("Go").WithTimeout(TimeSpan.FromMilliseconds(350)).InvokeAsync();
            await session.GetByAutomationId("Panel").WithTimeout(TimeSpan.FromMilliseconds(420)).ChildByName("Go").InvokeAsync();

            Assert.Equal(2, stableRequests.Count);
            foreach (var payload in stableRequests)
            {
                Assert.Equal("GoBtn", payload.GetProperty("automationId").GetString());
                Assert.Equal(4, payload.GetProperty("stableFrames").GetInt32());
                Assert.Equal(25, payload.GetProperty("frameIntervalMs").GetInt32());
                Assert.True(payload.GetProperty("checkOcclusion").GetBoolean());
                Assert.Equal(0.5, payload.GetProperty("tolerance").GetDouble());
            }

            Assert.InRange(stableRequests[0].GetProperty("timeoutMs").GetInt32(), 1, 350);
            Assert.InRange(stableRequests[1].GetProperty("timeoutMs").GetInt32(), 1, 420);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ElementQuery.WithWaitOptions preserves WaitOptions non-positive fallback semantics.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning the target button only on the second getTree poll after a short delay
    /// - WaitOptions with ExpectTimeout=TimeSpan.Zero (which falls back to 10s) and PollInterval=TimeSpan.FromMilliseconds(15)
    ///
    /// Steps:
    /// - Call GetByAutomationId("DelayedBtn").WithWaitOptions(zeroTimeoutOptions).WaitForAsync()
    ///
    /// Expected:
    /// - Does not throw on TimeSpan.Zero and resolves the delayed button on the second poll
    /// </remarks>
    [Fact]
    public async Task ElementQuery_WithWaitOptions_NonPositiveTimeoutFallsBackToDefault()
    {
        var polls = 0;
        var emptyTree = Node("Window", "Main", "Main", []);
        var readyTree = Node("Window", "Main", "Main", [Node("Button", "Delayed", "DelayedBtn", [])]);

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method == ProtocolMethods.GetTree)
            {
                polls++;
                return OkResponse(request.Id, new GetTreeResult { Root = polls >= 2 ? readyTree : emptyTree });
            }

            return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
        });

        try
        {
            var node = await session
                .GetByAutomationId("DelayedBtn")
                .WithWaitOptions(new WaitOptions { ExpectTimeout = TimeSpan.Zero, PollInterval = TimeSpan.FromMilliseconds(15) })
                .WaitForAsync();

            Assert.Equal("DelayedBtn", node.AutomationId);
            Assert.Equal(2, polls);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession.WaitForWindowAsync and WaitForWindowClosedAsync timeout overloads validate timeout and criteria before IPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call WaitForWindowAsync and WaitForWindowClosedAsync with 0ms, -5ms, MaxTimeout + 1ms, and valid timeout with neither title nor automationId
    ///
    /// Expected:
    /// - Invalid timeouts throw ArgumentOutOfRangeException; missing title/automationId throws ArgumentException
    /// </remarks>
    [Fact]
    public async Task GraftSession_WindowWaitTimeoutOverloads_ValidateArgumentsBeforeIpc()
    {
        var (session, server) = await CreateSessionAsync(request =>
            throw new InvalidOperationException($"Unexpected RPC '{request.Method}' before argument validation.")
        );

        try
        {
            var invalidTimeouts = new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(-5), AgentConnection.MaxTimeout + TimeSpan.FromMilliseconds(1) };

            foreach (var bad in invalidTimeouts)
            {
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.WaitForWindowAsync(bad, title: "Dialog"));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.WaitForWindowClosedAsync(bad, title: "Dialog"));
            }

            await Assert.ThrowsAsync<ArgumentException>(() => session.WaitForWindowAsync(TimeSpan.FromSeconds(1)));
            await Assert.ThrowsAsync<ArgumentException>(() => session.WaitForWindowClosedAsync(TimeSpan.FromSeconds(1)));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession.WaitForWindowAsync and WaitForWindowClosedAsync overloads honor the explicit timeout without breaking existing named-argument calls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session WaitOptions with 5s ExpectTimeout and 15ms PollInterval
    /// - Fake agent always listing only Main window (so "Missing" never opens and "Main" never closes)
    ///
    /// Steps:
    /// - Call WaitForWindowAsync(TimeSpan.FromMilliseconds(80), title: "Missing")
    /// - Call WaitForWindowClosedAsync(title: "Main", timeout: TimeSpan.FromMilliseconds(85))
    /// - Call existing WaitForWindowAsync(title: "Main", switchTo: false) and WaitForWindowClosedAsync(title: "Missing")
    ///
    /// Expected:
    /// - Explicit timeout calls time out with 0.08s and 0.085s messages
    /// - Existing named-argument calls compile unambiguously and succeed immediately
    /// </remarks>
    [Fact]
    public async Task GraftSession_WindowWaitTimeoutOverloads_HonorTimeoutAndKeepNamedArgsUnambiguous()
    {
        var mainOnly = new ListWindowsResult
        {
            Windows =
            [
                new WindowInfo
                {
                    WindowId = 1,
                    Title = "Main",
                    AutomationId = "Main",
                },
            ],
        };

        var (session, server) = await CreateSessionAsync(request =>
            request.Method == ProtocolMethods.ListWindows
                ? OkResponse(request.Id, mainOnly)
                : ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}")
        );

        session.WaitOptions = new WaitOptions { ExpectTimeout = TimeSpan.FromSeconds(5), PollInterval = TimeSpan.FromMilliseconds(15) };

        try
        {
            var openEx = await Assert.ThrowsAsync<GraftException>(() => session.WaitForWindowAsync(TimeSpan.FromMilliseconds(80), title: "Missing"));
            Assert.Equal(GraftErrorCodes.ActionTimeout, openEx.Code);
            Assert.Contains("0.08s", openEx.Message, StringComparison.Ordinal);

            var closeEx = await Assert.ThrowsAsync<GraftException>(() =>
                session.WaitForWindowClosedAsync(title: "Main", timeout: TimeSpan.FromMilliseconds(85))
            );
            Assert.Equal(GraftErrorCodes.ActionTimeout, closeEx.Code);
            Assert.Contains("0.085s", closeEx.Message, StringComparison.Ordinal);

            // Existing named-argument calls without timeout must remain unambiguous.
            var found = await session.WaitForWindowAsync(title: "Main", switchTo: false);
            Assert.Equal(1, found.WindowId);
            await session.WaitForWindowClosedAsync(title: "Missing");
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// GraftSession.WaitForWindowAsync and WaitForWindowClosedAsync succeed with a longer explicit timeout when session ExpectTimeout is short.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session WaitOptions has a 40ms ExpectTimeout and 15ms PollInterval
    /// - Fake agent delays window appearance and closure by ~120ms (longer than 40ms, well within 1500ms)
    ///
    /// Steps:
    /// - Call WaitForWindowAsync(TimeSpan.FromMilliseconds(1500), title: "DelayedDialog", switchTo: false)
    /// - Call WaitForWindowClosedAsync(TimeSpan.FromMilliseconds(1500), title: "DelayedDialog")
    ///
    /// Expected:
    /// - Both calls succeed despite the 40ms session ExpectTimeout
    /// </remarks>
    [Fact]
    public async Task GraftSession_WindowWaitTimeoutOverloads_LongerExplicitTimeoutSucceedsPastShortSessionDefault()
    {
        var startedOpen = Stopwatch.GetTimestamp();
        long? startedClose = null;

        var (session, server) = await CreateSessionAsync(request =>
        {
            if (request.Method != ProtocolMethods.ListWindows)
            {
                return ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");
            }

            var windows = new List<WindowInfo>
            {
                new()
                {
                    WindowId = 1,
                    Title = "Main",
                    AutomationId = "Main",
                },
            };

            var openVisible = startedClose is null
                ? Stopwatch.GetElapsedTime(startedOpen) >= TimeSpan.FromMilliseconds(120)
                : Stopwatch.GetElapsedTime(startedClose.Value) < TimeSpan.FromMilliseconds(120);

            if (openVisible)
            {
                windows.Add(
                    new WindowInfo
                    {
                        WindowId = 2,
                        Title = "DelayedDialog",
                        AutomationId = "DelayedDialog",
                    }
                );
            }

            return OkResponse(request.Id, new ListWindowsResult { Windows = windows });
        });

        session.WaitOptions = new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(40), PollInterval = TimeSpan.FromMilliseconds(15) };

        try
        {
            var matched = await session.WaitForWindowAsync(TimeSpan.FromMilliseconds(1500), title: "DelayedDialog", switchTo: false);
            Assert.Equal(2, matched.WindowId);

            startedClose = Stopwatch.GetTimestamp();
            await session.WaitForWindowClosedAsync(TimeSpan.FromMilliseconds(1500), title: "DelayedDialog");
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ScenarioJson.Parse compiles root waitOptions (full, partial, empty, boundary) and per-step timeoutMs.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid Scenario JSON documents with full, partial, empty, and max-int root waitOptions and per-step timeoutMs on timed steps including inside a group
    ///
    /// Steps:
    /// - Parse each document with ScenarioJson.Parse
    ///
    /// Expected:
    /// - ScenarioDocument.WaitOptions matches parsed millisecond TimeSpan values (null for omitted properties)
    /// - TimedScenarioOperation.TimeoutMs and WaitForStableOperation.TimeoutMs match parsed integers
    /// </remarks>
    [Fact]
    public void ScenarioJson_Parse_ValidRootWaitOptionsAndStepTimeoutMs_Compiles()
    {
        const string fullJson = """
            {
              "v": 1,
              "waitOptions": {
                "actionTimeoutMs": 1200,
                "expectTimeoutMs": 2147483647,
                "pollIntervalMs": 1
              },
              "steps": [
                { "action": "launch", "appPath": "App.exe" },
                { "action": "invoke", "automationId": "Btn", "timeoutMs": 3000 },
                { "action": "waitFor", "automationId": "Ready", "timeoutMs": 1 },
                { "action": "waitForWindow", "title": "Dialog", "timeoutMs": 2500 },
                { "action": "waitForWindowClosed", "title": "Dialog", "timeoutMs": 1500 },
                { "action": "invokeOpeningWindow", "automationId": "OpenBtn", "timeoutMs": 4000 },
                { "action": "waitForStable", "automationId": "Panel", "timeoutMs": 2000 },
                { "action": "screenshot", "path": "shot.png", "timeoutMs": 500 },
                { "action": "expectScreenshot", "baselinePath": "base.png", "timeoutMs": 600 },
                {
                  "action": "group",
                  "name": "Nested",
                  "steps": [
                    { "action": "expectName", "automationId": "Status", "name": "Done", "timeoutMs": 2147483647 }
                  ]
                }
              ]
            }
            """;

        var full = ScenarioJson.Parse(fullJson);
        Assert.NotNull(full.WaitOptions);
        Assert.Equal(TimeSpan.FromMilliseconds(1200), full.WaitOptions.ActionTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), full.WaitOptions.ExpectTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(1), full.WaitOptions.PollInterval);

        Assert.Equal(3000, Assert.IsType<InvokeOperation>(full.Operations[1]).TimeoutMs);
        Assert.Equal(1, Assert.IsType<WaitForOperation>(full.Operations[2]).TimeoutMs);
        Assert.Equal(2500, Assert.IsType<WaitForWindowOperation>(full.Operations[3]).TimeoutMs);
        Assert.Equal(1500, Assert.IsType<WaitForWindowClosedOperation>(full.Operations[4]).TimeoutMs);
        Assert.Equal(4000, Assert.IsType<InvokeOpeningWindowOperation>(full.Operations[5]).TimeoutMs);
        Assert.Equal(2000, Assert.IsType<WaitForStableOperation>(full.Operations[6]).TimeoutMs);
        Assert.Equal(500, Assert.IsType<ScreenshotOperation>(full.Operations[7]).TimeoutMs);
        Assert.Equal(600, Assert.IsType<ExpectScreenshotOperation>(full.Operations[8]).TimeoutMs);

        var group = Assert.IsType<GroupOperation>(full.Operations[9]);
        Assert.Equal(int.MaxValue, Assert.IsType<ExpectNameOperation>(Assert.Single(group.Steps)).TimeoutMs);

        const string partialJson = """
            {
              "v": 1,
              "waitOptions": { "expectTimeoutMs": 4500 },
              "steps": [ { "action": "launch", "appPath": "App.exe" } ]
            }
            """;
        var partial = ScenarioJson.Parse(partialJson);
        Assert.NotNull(partial.WaitOptions);
        Assert.Null(partial.WaitOptions.ActionTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(4500), partial.WaitOptions.ExpectTimeout);
        Assert.Null(partial.WaitOptions.PollInterval);

        const string emptyWaitOptionsJson = """
            {
              "v": 1,
              "waitOptions": {},
              "steps": [ { "action": "launch", "appPath": "App.exe" } ]
            }
            """;
        var emptyWaitOptions = ScenarioJson.Parse(emptyWaitOptionsJson);
        Assert.NotNull(emptyWaitOptions.WaitOptions);
        Assert.Null(emptyWaitOptions.WaitOptions.ActionTimeout);
        Assert.Null(emptyWaitOptions.WaitOptions.ExpectTimeout);
        Assert.Null(emptyWaitOptions.WaitOptions.PollInterval);
    }

    /// <summary>
    /// ScenarioJson.Parse rejects invalid root waitOptions and invalid step timeoutMs values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid payloads covering non-object waitOptions, unknown waitOptions field, 0, negative, float, string, null, and int32 overflow
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse on each payload
    ///
    /// Expected:
    /// - Every payload throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "v": 1, "waitOptions": null, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": [], "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "extra": 10 }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "actionTimeoutMs": 0 }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "expectTimeoutMs": -1 }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "pollIntervalMs": 1.5 }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "actionTimeoutMs": 2147483648 }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "pollIntervalMs": "50" }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "waitOptions": { "expectTimeoutMs": null }, "steps": [ { "action": "launch", "appPath": "App.exe" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": 0 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": -5 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": 1.5 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": 2147483648 } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": "100" } ] }""")]
    [InlineData("""{ "v": 1, "steps": [ { "action": "invoke", "automationId": "Btn", "timeoutMs": null } ] }""")]
    public void ScenarioJson_Parse_InvalidWaitOptionsOrTimeoutMs_ThrowsActionFailed(string json)
    {
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ScenarioJson.Parse rejects timeoutMs as an unknown property on every excluded action.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Step JSON payloads for all 20 actions excluded from per-step timeoutMs, each carrying "timeoutMs": 500
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each excluded step
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed mentioning unknown property 'timeoutMs'
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "waitForTransient", "automationId": "Toast", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "group", "name": "G", "steps": [ { "action": "listWindows" } ], "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "clearHighlight", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "expectNoBindingErrors", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "listWindows", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "switchWindow", "windowId": 1, "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "resizeWindow", "width": 800, "height": 600, "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "moveWindow", "left": 10, "top": 20, "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "setWindowState", "state": "normal", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "activateWindow", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armOpenFile", "path": "a.txt", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armOpenFileCancel", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armSaveFile", "path": "a.txt", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armSaveFileCancel", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armOpenFolder", "path": "dir", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armOpenFolderCancel", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "armMessageBox", "result": "OK", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "setFixedTime", "utcTime": "2026-01-01T00:00:00Z", "timeoutMs": 500 }""")]
    [InlineData("""{ "action": "advanceTime", "deltaMs": 100, "timeoutMs": 500 }""")]
    public void ScenarioJson_Parse_ExcludedStepWithTimeoutMs_ThrowsUnknownProperty(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("timeoutMs", ex.Message, StringComparison.Ordinal);
        Assert.Contains("unknown property", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ScenarioRunner pre-validates programmatic ScenarioWaitOptions fields and step TimeoutMs before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Programmatic ScenarioDocument instances with invalid ActionTimeout/ExpectTimeout/PollInterval (0, negative, > int.MaxValue ms) or TimeoutMs <= 0 (including nested in a group and on WaitForStableOperation)
    /// - Even when ScenarioRunOptions.WaitOptions is supplied, invalid ScenarioDocument.WaitOptions must still be rejected
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync with a launcher delegate that throws if invoked
    ///
    /// Expected:
    /// - Every invalid document throws GraftException with code action.failed before launching
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_ProgrammaticInvalidWaitOptionsOrTimeoutMs_ThrowsBeforeLaunch()
    {
        var launchCalled = false;
        Task<GraftSession> NeverLaunch(LaunchOptions launchOptions, CancellationToken cancellationToken)
        {
            launchCalled = true;
            throw new InvalidOperationException("Launcher must not run.");
        }

        var overMax = TimeSpan.FromMilliseconds((double)int.MaxValue + 1);
        var invalidWaitDocs = new[]
        {
            new ScenarioWaitOptions(ActionTimeout: TimeSpan.Zero),
            new ScenarioWaitOptions(ActionTimeout: TimeSpan.FromMilliseconds(-1)),
            new ScenarioWaitOptions(ActionTimeout: overMax),
            new ScenarioWaitOptions(ExpectTimeout: TimeSpan.Zero),
            new ScenarioWaitOptions(ExpectTimeout: TimeSpan.FromTicks(-1)),
            new ScenarioWaitOptions(ExpectTimeout: TimeSpan.MaxValue),
            new ScenarioWaitOptions(PollInterval: TimeSpan.Zero),
            new ScenarioWaitOptions(PollInterval: TimeSpan.FromMilliseconds(-10)),
            new ScenarioWaitOptions(PollInterval: overMax),
        };

        foreach (var badWait in invalidWaitDocs)
        {
            var doc = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                WaitOptions = badWait,
                Operations = [new LaunchOperation("Fake.exe")],
            };

            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                ScenarioRunner.RunAsync(doc, new ScenarioRunOptions { WaitOptions = new WaitOptions() }, NeverLaunch)
            );
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }

        var invalidStepOps = new ScenarioOperation[]
        {
            new InvokeOperation(Selector.ByAutomationId("Btn")) { TimeoutMs = 0 },
            new WaitForOperation(Selector.ByAutomationId("Btn")) { TimeoutMs = -5 },
            new WaitForWindowOperation("Dialog", null, true) { TimeoutMs = 0 },
            new WaitForWindowClosedOperation("Dialog", null) { TimeoutMs = -1 },
            new WaitForStableOperation(Selector.ByAutomationId("Btn"), TimeoutMs: 0),
            new GroupOperation("Nested", [new ExpectNameOperation(Selector.ByAutomationId("Status"), "OK") { TimeoutMs = 0 }]),
        };

        foreach (var badOp in invalidStepOps)
        {
            var doc = new ScenarioDocument { Version = ScenarioDocument.CurrentVersion, Operations = [new LaunchOperation("Fake.exe"), badOp] };

            var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(doc, options: null, NeverLaunch));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains("timeoutMs", ex.Message, StringComparison.Ordinal);
        }

        Assert.False(launchCalled);
    }

    /// <summary>
    /// ScenarioRunner applies precedence: per-step timeoutMs > ScenarioRunOptions.WaitOptions > ScenarioDocument.WaitOptions > WaitOptions defaults.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning an empty visual tree so waitFor and invoke time out and report their effective budget in the message
    ///
    /// Steps:
    /// - Run 1: document root waitOptions sets expectTimeoutMs=90 and pollIntervalMs=15 (omitting actionTimeoutMs) -> waitFor times out at 0.09s
    /// - Run 2: document root waitOptions sets expectTimeoutMs=5000, ScenarioRunOptions.WaitOptions sets ExpectTimeout=80ms and ActionTimeout=TimeSpan.Zero -> replaces document waitOptions as a whole (keeping ActionTimeout default 5s fallback) and waitFor times out at 0.08s
    /// - Run 3: document root waitOptions sets expectTimeoutMs=5000, ScenarioRunOptions.WaitOptions sets ExpectTimeout=4000ms, per-step waitFor timeoutMs=70 -> times out at 0.07s without mutating session.WaitOptions
    ///
    /// Expected:
    /// - Each run observes the exact effective timeout required by precedence, and session.WaitOptions stays intact after per-step timeoutMs
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_WaitOptionsPrecedence_FollowsSpecOrder()
    {
        var emptyTree = Node("Window", "Main", "Main", []);
        ResponseMessage EmptyTreeHandler(RequestMessage request) =>
            request.Method == ProtocolMethods.GetTree
                ? OkResponse(request.Id, new GetTreeResult { Root = emptyTree })
                : ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");

        // 1. Document root waitOptions applies partial overrides and falls back omitted fields to WaitOptions defaults.
        WaitOptions? capturedAfterDoc = null;
        var doc1 = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "expectTimeoutMs": 90, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "waitFor", "automationId": "Missing" }
              ]
            }
            """
        );
        var res1 = await RunScenarioWithFakeAgentAsync(doc1, null, EmptyTreeHandler, s => capturedAfterDoc = s.WaitOptions);
        Assert.Equal(ScenarioRunStatuses.Failed, res1.Status);
        Assert.Equal(GraftErrorCodes.ActionTimeout, res1.Error?.Code);
        Assert.Contains("0.09s", res1.Error?.Message, StringComparison.Ordinal);
        Assert.NotNull(capturedAfterDoc);
        Assert.Equal(WaitOptions.DefaultActionTimeout, capturedAfterDoc.ActionTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(90), capturedAfterDoc.ExpectTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(15), capturedAfterDoc.PollInterval);

        // 2. ScenarioRunOptions.WaitOptions replaces document waitOptions as a whole and keeps <= TimeSpan.Zero fallback semantics.
        WaitOptions? capturedAfterOverride = null;
        var doc2 = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "actionTimeoutMs": 12000, "expectTimeoutMs": 5000, "pollIntervalMs": 50 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "waitFor", "automationId": "Missing" }
              ]
            }
            """
        );
        var runOpts2 = new ScenarioRunOptions
        {
            WaitOptions = new WaitOptions
            {
                ActionTimeout = TimeSpan.Zero,
                ExpectTimeout = TimeSpan.FromMilliseconds(80),
                PollInterval = TimeSpan.FromMilliseconds(15),
            },
        };
        var res2 = await RunScenarioWithFakeAgentAsync(doc2, runOpts2, EmptyTreeHandler, s => capturedAfterOverride = s.WaitOptions);
        Assert.Equal(ScenarioRunStatuses.Failed, res2.Status);
        Assert.Equal(GraftErrorCodes.ActionTimeout, res2.Error?.Code);
        Assert.Contains("0.08s", res2.Error?.Message, StringComparison.Ordinal);
        Assert.NotNull(capturedAfterOverride);
        Assert.Equal(TimeSpan.Zero, capturedAfterOverride.ActionTimeout);
        Assert.Equal(WaitOptions.DefaultActionTimeout, capturedAfterOverride.ResolvedActionTimeout);

        // 3. Per-step timeoutMs overrides both ScenarioRunOptions.WaitOptions and document waitOptions without mutating session.WaitOptions.
        WaitOptions? capturedAfterStep = null;
        var doc3 = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "actionTimeoutMs": 5000, "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "waitFor", "automationId": "Missing", "timeoutMs": 70 }
              ]
            }
            """
        );
        var runOpts3 = new ScenarioRunOptions
        {
            WaitOptions = new WaitOptions
            {
                ActionTimeout = TimeSpan.FromSeconds(4),
                ExpectTimeout = TimeSpan.FromSeconds(4),
                PollInterval = TimeSpan.FromMilliseconds(15),
            },
        };
        var res3 = await RunScenarioWithFakeAgentAsync(doc3, runOpts3, EmptyTreeHandler, s => capturedAfterStep = s.WaitOptions);
        Assert.Equal(ScenarioRunStatuses.Failed, res3.Status);
        Assert.Equal(GraftErrorCodes.ActionTimeout, res3.Error?.Code);
        Assert.Contains("0.07s", res3.Error?.Message, StringComparison.Ordinal);
        Assert.NotNull(capturedAfterStep);
        Assert.Equal(TimeSpan.FromSeconds(4), capturedAfterStep.ExpectTimeout);
    }

    /// <summary>
    /// ScenarioRunner honors per-step timeoutMs on element actions, waitForWindow, waitForWindowClosed, invokeOpeningWindow, and whole-window vs clipped screenshots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent supporting getTree, listWindows, invokeOpeningWindow, and screenshot (returning a valid 1x1 PNG)
    /// - Long root waitOptions (5000ms) so per-step timeoutMs values (60ms-85ms) prove the override took effect
    ///
    /// Steps:
    /// - Run invoke with timeoutMs=65 against missing element -> action.timeout with 0.065s
    /// - Run waitForWindow with timeoutMs=75 against non-matching windows -> action.timeout with 0.075s
    /// - Run waitForWindowClosed with timeoutMs=80 against persistent Main window -> action.timeout with 0.08s
    /// - Run invokeOpeningWindow with timeoutMs=85 when no new window opens -> action.timeout with 0.085s
    /// - Run whole-window screenshot and expectScreenshot with timeoutMs=70 (no element target) -> both pass without polling
    /// - Run element-clipped screenshot with timeoutMs=60 against missing element -> action.timeout with 0.06s
    ///
    /// Expected:
    /// - Every timed-out step fails with action.timeout matching its per-step timeoutMs
    /// - Whole-window screenshot and expectScreenshot with timeoutMs succeed without polling
    /// </remarks>
    [Fact]
    public async Task ScenarioRunner_PerStepTimeoutMs_AppliesAcrossActionsWindowWaitsAndScreenshots()
    {
        var emptyTree = Node("Window", "Main", "Main", []);
        var openBtnTree = Node("Window", "Main", "Main", [Node("Button", "Open", "OpenBtn", [])]);
        var mainOnly = new ListWindowsResult
        {
            Windows =
            [
                new WindowInfo
                {
                    WindowId = 1,
                    Title = "Main",
                    AutomationId = "Main",
                },
            ],
        };

        var invokeDoc = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "actionTimeoutMs": 5000, "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "invoke", "automationId": "Missing", "timeoutMs": 65 }
              ]
            }
            """
        );
        var invokeRes = await RunScenarioWithFakeAgentAsync(invokeDoc, null, req => OkResponse(req.Id, new GetTreeResult { Root = emptyTree }));
        Assert.Equal(GraftErrorCodes.ActionTimeout, invokeRes.Error?.Code);
        Assert.Contains("0.065s", invokeRes.Error?.Message, StringComparison.Ordinal);

        var winDoc = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "waitForWindow", "title": "NeverAppears", "timeoutMs": 75 }
              ]
            }
            """
        );
        var winRes = await RunScenarioWithFakeAgentAsync(winDoc, null, req => OkResponse(req.Id, mainOnly));
        Assert.Equal(GraftErrorCodes.ActionTimeout, winRes.Error?.Code);
        Assert.Contains("0.075s", winRes.Error?.Message, StringComparison.Ordinal);

        var winCloseDoc = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "waitForWindowClosed", "title": "Main", "timeoutMs": 80 }
              ]
            }
            """
        );
        var winCloseRes = await RunScenarioWithFakeAgentAsync(winCloseDoc, null, req => OkResponse(req.Id, mainOnly));
        Assert.Equal(GraftErrorCodes.ActionTimeout, winCloseRes.Error?.Code);
        Assert.Contains("0.08s", winCloseRes.Error?.Message, StringComparison.Ordinal);

        var invokeOpenMissingDoc = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "actionTimeoutMs": 5000, "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "invokeOpeningWindow", "automationId": "MissingOpenBtn", "timeoutMs": 68 }
              ]
            }
            """
        );
        var invokeOpenMissingRes = await RunScenarioWithFakeAgentAsync(
            invokeOpenMissingDoc,
            null,
            req =>
                req.Method switch
                {
                    ProtocolMethods.GetTree => OkResponse(req.Id, new GetTreeResult { Root = emptyTree }),
                    ProtocolMethods.ListWindows => OkResponse(req.Id, mainOnly),
                    _ => ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, $"Unexpected {req.Method}"),
                }
        );
        Assert.Equal(GraftErrorCodes.ActionTimeout, invokeOpenMissingRes.Error?.Code);
        Assert.Contains("0.068s", invokeOpenMissingRes.Error?.Message, StringComparison.Ordinal);

        var invokeOpenDoc = ScenarioJson.Parse(
            """
            {
              "v": 1,
              "waitOptions": { "actionTimeoutMs": 5000, "expectTimeoutMs": 5000, "pollIntervalMs": 15 },
              "steps": [
                { "action": "launch", "appPath": "Fake.exe" },
                { "action": "invokeOpeningWindow", "automationId": "OpenBtn", "timeoutMs": 85 }
              ]
            }
            """
        );
        var invokeOpenRes = await RunScenarioWithFakeAgentAsync(
            invokeOpenDoc,
            null,
            req =>
                req.Method switch
                {
                    ProtocolMethods.GetTree => OkResponse(req.Id, new GetTreeResult { Root = openBtnTree }),
                    ProtocolMethods.ListWindows => OkResponse(req.Id, mainOnly),
                    ProtocolMethods.InvokeOpeningWindow => OkResponse(req.Id),
                    _ => ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, $"Unexpected {req.Method}"),
                }
        );
        Assert.Equal(GraftErrorCodes.ActionTimeout, invokeOpenRes.Error?.Code);
        Assert.Contains("0.085s", invokeOpenRes.Error?.Message, StringComparison.Ordinal);

        var tempDir = Path.Combine(Path.GetTempPath(), "graft-timeout-shots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var png = PngCodec.EncodeRgba(1, 1, [255, 0, 0, 255]);
            var shotPath = Path.Combine(tempDir, "window.png");
            var baselinePath = Path.Combine(tempDir, "baseline.png");
            await File.WriteAllBytesAsync(baselinePath, png);

            var wholeWindowDoc = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations =
                [
                    new LaunchOperation("Fake.exe"),
                    new ScreenshotOperation(shotPath) { TimeoutMs = 70 },
                    new ExpectScreenshotOperation(baselinePath) { TimeoutMs = 70 },
                ],
            };
            var getTreeCount = 0;
            var wholeWindowRes = await RunScenarioWithFakeScreenshotAgentAsync(
                wholeWindowDoc,
                png,
                onGetTree: () =>
                {
                    getTreeCount++;
                    return emptyTree;
                }
            );
            Assert.Equal(ScenarioRunStatuses.Passed, wholeWindowRes.Status);
            Assert.Equal(0, getTreeCount);
            Assert.True(File.Exists(shotPath));

            var clippedShotDoc = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                WaitOptions = new ScenarioWaitOptions(ExpectTimeout: TimeSpan.FromSeconds(5), PollInterval: TimeSpan.FromMilliseconds(15)),
                Operations =
                [
                    new LaunchOperation("Fake.exe"),
                    new ScreenshotOperation(shotPath, Selector.ByAutomationId("Missing")) { TimeoutMs = 60 },
                ],
            };
            var clippedRes = await RunScenarioWithFakeScreenshotAgentAsync(clippedShotDoc, png, onGetTree: () => emptyTree);
            Assert.Equal(ScenarioRunStatuses.Failed, clippedRes.Status);
            Assert.Equal(GraftErrorCodes.ActionTimeout, clippedRes.Error?.Code);
            Assert.Contains("0.06s", clippedRes.Error?.Message, StringComparison.Ordinal);

            var clippedExpectShotDoc = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                WaitOptions = new ScenarioWaitOptions(ExpectTimeout: TimeSpan.FromSeconds(5), PollInterval: TimeSpan.FromMilliseconds(15)),
                Operations =
                [
                    new LaunchOperation("Fake.exe"),
                    new ExpectScreenshotOperation(baselinePath, Selector.ByAutomationId("Missing")) { TimeoutMs = 62 },
                ],
            };
            var clippedExpectRes = await RunScenarioWithFakeScreenshotAgentAsync(clippedExpectShotDoc, png, onGetTree: () => emptyTree);
            Assert.Equal(ScenarioRunStatuses.Failed, clippedExpectRes.Status);
            Assert.Equal(GraftErrorCodes.ActionTimeout, clippedExpectRes.Error?.Code);
            Assert.Contains("0.062s", clippedExpectRes.Error?.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static ResponseMessage DefaultHandler(RequestMessage request) =>
        ErrorResponse(request.Id, GraftErrorCodes.ActionFailed, $"Unexpected {request.Method}");

    private static async Task<ScenarioRunResult> RunScenarioWithFakeAgentAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options,
        Func<RequestMessage, ResponseMessage> handler,
        Action<GraftSession>? onBeforeDispose = null
    )
    {
        var pipeName = "graft-to-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, handler);
        GraftSession? launchedSession = null;
        try
        {
            var result = await ScenarioRunner.RunWithResultAsync(
                scenario,
                options,
                async (_, ct) =>
                {
                    launchedSession = await CreateSessionForPipeAsync(pipeName, ct);
                    return launchedSession;
                }
            );
            if (launchedSession is not null)
            {
                onBeforeDispose?.Invoke(launchedSession);
            }

            return result;
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<ScenarioRunResult> RunScenarioWithFakeScreenshotAgentAsync(
        ScenarioDocument scenario,
        byte[] png,
        Func<TreeNode> onGetTree
    )
    {
        var pipeName = "graft-to-shot-" + Guid.NewGuid().ToString("N");
        var server = Task.Run(async () =>
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await pipe.WaitForConnectionAsync();
            try
            {
                var handshake = await JsonMessageCodec.ReadRequestAsync(pipe);
                await JsonMessageCodec.WriteResponseAsync(pipe, OkResponse(handshake.Id));
                while (true)
                {
                    var req = await JsonMessageCodec.ReadRequestAsync(pipe);
                    if (req.Method == ProtocolMethods.Screenshot)
                    {
                        await JsonMessageCodec.WriteResponseAsync(
                            pipe,
                            OkResponse(
                                req.Id,
                                new ScreenshotResult
                                {
                                    Format = "png",
                                    Width = 1,
                                    Height = 1,
                                    ByteLength = png.Length,
                                }
                            )
                        );
                        await FrameIO.WriteAsync(pipe, png);
                        continue;
                    }

                    if (req.Method == ProtocolMethods.GetTree)
                    {
                        await JsonMessageCodec.WriteResponseAsync(pipe, OkResponse(req.Id, new GetTreeResult { Root = onGetTree() }));
                        continue;
                    }

                    await JsonMessageCodec.WriteResponseAsync(pipe, ErrorResponse(req.Id, GraftErrorCodes.ActionFailed, $"Unexpected {req.Method}"));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

        try
        {
            return await ScenarioRunner.RunWithResultAsync(scenario, options: null, (_, ct) => CreateSessionForPipeAsync(pipeName, ct));
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<(GraftSession Session, Task Server)> CreateSessionAsync(Func<RequestMessage, ResponseMessage> handler)
    {
        var pipeName = "graft-to-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, handler);
        var session = await CreateSessionForPipeAsync(pipeName, CancellationToken.None);
        return (session, server);
    }

    private static async Task<GraftSession> CreateSessionForPipeAsync(string pipeName, CancellationToken cancellationToken)
    {
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5), cancellationToken);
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

        return new GraftSession(process, connection);
    }

    private static async Task RunFakeAgentAsync(string pipeName, Func<RequestMessage, ResponseMessage> handler)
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
                var response = handler(request);
                await JsonMessageCodec.WriteResponseAsync(server, response);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }

    private static ResponseMessage OkResponse(string id) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
        };

    private static ResponseMessage OkResponse<T>(string id, T result) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
            Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
        };

    private static ResponseMessage ErrorResponse(string id, string code, string message) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = false,
            Error = new ErrorObject { Code = code, Message = message },
        };

    private static TreeNode Node(string controlType, string name, string automationId, TreeNode[] children) =>
        new()
        {
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Bounds = new ElementBounds(),
            Enabled = true,
            Visible = true,
            Children = children,
        };
}
