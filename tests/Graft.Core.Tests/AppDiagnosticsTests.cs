using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Core.Scenario;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for app diagnostics retrieval, FailureReport attachment, assertions, and scenario parsing.
/// </summary>
public sealed class AppDiagnosticsTests
{
    /// <summary>
    /// FailureReport JSON round-trips appDiagnostics entries.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - FailureReport containing one binding diagnostic entry
    ///
    /// Steps:
    /// - Serialize and deserialize with FailureReportJson
    ///
    /// Expected:
    /// - Deserialized AppDiagnostics matches the original entry
    /// </remarks>
    [Fact]
    public void FailureReport_RoundTripsAppDiagnostics()
    {
        var original = new FailureReport
        {
            Step = FailureSteps.ExpectNoBindingErrors,
            TimedOut = false,
            Selector = new FailureReportSelector(),
            AppDiagnostics =
            [
                new AppDiagnosticEntry
                {
                    Timestamp = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero),
                    Category = AppDiagnosticCategories.Binding,
                    Message = "Property 'Missing' not found",
                    Source = "System.Windows.Data",
                },
            ],
        };

        var json = FailureReportJson.Serialize(original);
        var decoded = FailureReportJson.Deserialize(json);

        Assert.NotNull(decoded.AppDiagnostics);
        var entry = Assert.Single(decoded.AppDiagnostics);
        Assert.Equal(AppDiagnosticCategories.Binding, entry.Category);
        Assert.Equal("Property 'Missing' not found", entry.Message);
        Assert.Equal("System.Windows.Data", entry.Source);
    }

    /// <summary>
    /// ScenarioJson parses expectNoBindingErrors with no extra properties.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Minimal v=1 scenario JSON containing expectNoBindingErrors
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - Produces a single ExpectNoBindingErrorsOperation
    /// </remarks>
    [Fact]
    public void ScenarioJson_ParsesExpectNoBindingErrors()
    {
        const string json = """{ "v": 1, "steps": [ { "action": "expectNoBindingErrors" } ] }""";

        var doc = ScenarioJson.Parse(json);

        Assert.IsType<ExpectNoBindingErrorsOperation>(Assert.Single(doc.Operations));
    }

    /// <summary>
    /// ExpectNoBindingErrorsAsync and ExpectNoUnhandledExceptionsAsync fail with matching entries and pass after clear.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by an in-memory pipe fake storing binding and dispatcher exception entries
    ///
    /// Steps:
    /// - Call ExpectNoBindingErrorsAsync and ExpectNoUnhandledExceptionsAsync while entries exist
    /// - Call ClearDiagnosticsAsync and invoke both assertions again
    ///
    /// Expected:
    /// - Initial assertions throw GraftException (expect.failed) with AppDiagnostics attached
    /// - After ClearDiagnosticsAsync, both assertions succeed
    /// </remarks>
    [Fact]
    public async Task ExpectNoDiagnostics_FailsWhenPresent_PassesAfterClear()
    {
        var entries = new List<AppDiagnosticEntry>
        {
            new()
            {
                Timestamp = DateTimeOffset.UtcNow,
                Category = AppDiagnosticCategories.Binding,
                Message = "MissingProperty",
            },
            new()
            {
                Timestamp = DateTimeOffset.UtcNow,
                Category = AppDiagnosticCategories.DispatcherException,
                Message = "InvalidOperationException: Boom",
            },
        };

        var pipeName = "graft-diag-" + Guid.NewGuid().ToString("N");
        var server = RunDiagnosticsAgentAsync(pipeName, entries);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 60 127.0.0.1 >NUL",
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        )!;
        await using var session = new GraftSession(process, connection);
        try
        {
            var bindingEx = await Assert.ThrowsAsync<GraftException>(() => session.ExpectNoBindingErrorsAsync());
            Assert.Equal(GraftErrorCodes.ExpectFailed, bindingEx.Code);
            Assert.NotNull(bindingEx.Report?.AppDiagnostics);
            Assert.Equal(2, bindingEx.Report.AppDiagnostics.Count);

            var unhandledEx = await Assert.ThrowsAsync<GraftException>(() => session.ExpectNoUnhandledExceptionsAsync());
            Assert.Equal(GraftErrorCodes.ExpectFailed, unhandledEx.Code);
            Assert.NotNull(unhandledEx.Report?.AppDiagnostics);

            await session.ClearDiagnosticsAsync();
            await session.ExpectNoBindingErrorsAsync();
            await session.ExpectNoUnhandledExceptionsAsync();
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// FailureReportFactory skips getDiagnostics RPC when given a pre-captured empty list, and fetches when null.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected FailureReportFactory with IncludeAppDiagnostics set to true
    /// - Fake named-pipe agent counting getDiagnostics calls and returning one binding entry
    ///
    /// Steps:
    /// - Call CreateAsync with appDiagnostics set to an empty array
    /// - Call CreateAsync with appDiagnostics set to null
    ///
    /// Expected:
    /// - First call leaves Report.AppDiagnostics null and does not invoke getDiagnostics (count stays 0)
    /// - Second call invokes getDiagnostics once and attaches the fetched entry
    /// </remarks>
    [Fact]
    public async Task CreateAsync_WithEmptyPreCapturedDiagnostics_SkipsGetDiagnosticsRpc()
    {
        var entries = new List<AppDiagnosticEntry>
        {
            new()
            {
                Timestamp = DateTimeOffset.UtcNow,
                Category = AppDiagnosticCategories.Binding,
                Message = "FetchedError",
            },
        };
        var getDiagnosticsCalls = 0;

        var pipeName = "graft-diag-empty-" + Guid.NewGuid().ToString("N");
        var server = RunDiagnosticsAgentAsync(pipeName, entries, () => Interlocked.Increment(ref getDiagnosticsCalls));
        await using var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var factory = new FailureReportFactory(connection, new OperationLog(), new TreeBaseline(), timeline: null) { IncludeAppDiagnostics = true };
        try
        {
            var stubRoot = new TreeNode
            {
                ControlType = "Window",
                Name = "Stub",
                AutomationId = string.Empty,
                Bounds = new ElementBounds
                {
                    X = 0,
                    Y = 0,
                    Width = 100,
                    Height = 100,
                },
                Children = [],
            };
            var preCapturedEmpty = await factory.CreateAsync(
                GraftErrorCodes.ExpectFailed,
                "empty pre-captured",
                FailureSteps.ExpectNoBindingErrors,
                new FailureReportSelector(),
                treeRoot: stubRoot,
                appDiagnostics: []
            );
            Assert.Null(preCapturedEmpty.Report?.AppDiagnostics);
            Assert.Equal(0, Volatile.Read(ref getDiagnosticsCalls));

            var fetched = await factory.CreateAsync(
                GraftErrorCodes.ExpectFailed,
                "fetch when null",
                FailureSteps.ExpectNoBindingErrors,
                new FailureReportSelector(),
                treeRoot: stubRoot,
                appDiagnostics: null
            );
            Assert.NotNull(fetched.Report?.AppDiagnostics);
            Assert.Equal("FetchedError", Assert.Single(fetched.Report.AppDiagnostics).Message);
            Assert.Equal(1, Volatile.Read(ref getDiagnosticsCalls));
        }
        finally
        {
            await connection.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RunDiagnosticsAgentAsync(string pipeName, List<AppDiagnosticEntry> entries, Action? onGetDiagnostics = null)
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
                switch (request.Method)
                {
                    case ProtocolMethods.Screenshot:
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = false,
                                Error = new ErrorObject { Code = GraftErrorCodes.ActionFailed, Message = "No screenshot in test." },
                            }
                        );
                        break;
                    case ProtocolMethods.GetDiagnostics:
                        onGetDiagnostics?.Invoke();
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = true,
                                Result = JsonSerializer.SerializeToElement(
                                    new GetDiagnosticsResult { Entries = entries.ToArray() },
                                    JsonMessageCodec.Options
                                ),
                            }
                        );
                        break;
                    case ProtocolMethods.ClearDiagnostics:
                        entries.Clear();
                        await JsonMessageCodec.WriteResponseAsync(
                            server,
                            new ResponseMessage
                            {
                                V = ProtocolVersion.Current,
                                Id = request.Id,
                                Ok = true,
                            }
                        );
                        break;
                    default:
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
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
