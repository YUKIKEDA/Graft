using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core.Diagnostics;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

/// <summary>
/// Unit tests for <see cref="DataGridRowCondition"/>, <c>selectRow.match</c>, and <c>rowWhere</c> cell operations in <see cref="Graft.Core"/>.
/// </summary>
public sealed class DataGridRowWhereTests
{
    /// <summary>
    /// Core DataGrid rowWhere and selectRow entry points validate arguments before sending IPC requests.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a fake agent that fails if any post-handshake RPC arrives
    ///
    /// Steps:
    /// - Call GetCellTextAsync, SetCellValueAsync, SelectCellAsync, ExpectCellTextAsync, and SelectRowAsync with invalid rowWhere or match values
    ///
    /// Expected:
    /// - Null rowWhere or null Value throws ArgumentNullException
    /// - Blank ColumnKey or empty Value with match="contains" throws ArgumentException
    /// - Unknown match mode throws ArgumentOutOfRangeException
    /// </remarks>
    [Fact]
    public async Task CoreEntryPoints_InvalidRowWhereOrMatch_ThrowBeforeIpc()
    {
        var pipeName = "graft-core-dg-validate-" + Guid.NewGuid().ToString("N");
        var server = RunFakeAgentAsync(pipeName, _ => throw new InvalidOperationException("Unexpected RPC before validation."));
        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var query = session.GetByAutomationId("Grid");
            var conn = session.Connection;
            var target = new SelectorQuery { AutomationId = "Grid" };

            await Assert.ThrowsAsync<ArgumentNullException>(() => query.GetCellTextAsync((DataGridRowCondition)null!, 0));
            await Assert.ThrowsAsync<ArgumentNullException>(() => query.SetCellValueAsync((DataGridRowCondition)null!, "Col", "v"));
            await Assert.ThrowsAsync<ArgumentNullException>(() => query.SelectCellAsync((DataGridRowCondition)null!, 0));
            await Assert.ThrowsAsync<ArgumentNullException>(() => query.ExpectCellTextAsync((DataGridRowCondition)null!, "Col", "v"));

            var nullValue = new DataGridRowCondition("Title", null!);
            var blankCol = new DataGridRowCondition("   ", "v");
            var emptyContains = new DataGridRowCondition("Title", string.Empty, DataGridRowMatchModes.Contains);
            var badMatch = new DataGridRowCondition("Title", "v", "regex");

            await Assert.ThrowsAsync<ArgumentNullException>(() => query.GetCellTextAsync(nullValue, "Status"));
            await Assert.ThrowsAsync<ArgumentException>(() => query.GetCellTextAsync(blankCol, "Status"));
            await Assert.ThrowsAsync<ArgumentException>(() => query.GetCellTextAsync(emptyContains, "Status"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.GetCellTextAsync(badMatch, "Status"));

            await Assert.ThrowsAsync<ArgumentException>(() => conn.GetCellTextAsync(target, emptyContains, "Status"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SetCellValueAsync(target, badMatch, 0, "x"));
            await Assert.ThrowsAsync<ArgumentException>(() => conn.SelectCellAsync(target, blankCol, 0));

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.SelectRowAsync("Title", "v", "regex"));
            await Assert.ThrowsAsync<ArgumentException>(() => query.SelectRowAsync("Title", string.Empty, DataGridRowMatchModes.Contains));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => conn.SelectRowAsync(target, "Title", "v", "Exact"));
            await Assert.ThrowsAsync<ArgumentException>(() => conn.SelectRowAsync(target, "Title", string.Empty, DataGridRowMatchModes.Contains));
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ElementQuery DataGrid rowWhere and selectRow(match) methods transmit the expected wire payloads and redact secrets when requested.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Connected session backed by a recording fake agent exposing DataGrid "Grid"
    ///
    /// Steps:
    /// - Call SelectRowAsync with match="contains", GetCellTextAsync, SetCellValueAsync(redact: true), SelectCellAsync, and ExpectCellTextAsync with DataGridRowCondition
    ///
    /// Expected:
    /// - Each wire request carries the expected rowWhere or match fields without setting row alongside rowWhere
    /// - SetCellValueAsync sends plaintext on the wire while redacting the secret from OperationLog
    /// </remarks>
    [Fact]
    public async Task ElementQuery_RowWhereAndSelectRowMatch_SendExpectedWirePayloads()
    {
        var pipeName = "graft-core-dg-wire-" + Guid.NewGuid().ToString("N");
        var recorded = new List<(string Method, JsonElement Params)>();
        var failNextSetCell = false;
        var server = RunFakeAgentAsync(
            pipeName,
            request =>
            {
                if (request.Method == ProtocolMethods.GetTree)
                {
                    return Ok(request.Id, GridTree());
                }

                recorded.Add((request.Method, request.Params!.Value.Clone()));
                if (request.Method == ProtocolMethods.SetCellValue && failNextSetCell)
                {
                    return Error(request.Id, GraftErrorCodes.ActionFailed, "Forced setCellValue failure.");
                }

                return request.Method == ProtocolMethods.GetCellText ? Ok(request.Id, new CellTextResult { Text = "Done" }) : Ok(request.Id, new { });
            }
        );

        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var grid = session.GetByAutomationId("Grid");
            var where = new DataGridRowCondition("Title", "Needle", DataGridRowMatchModes.Contains);

            await grid.SelectRowAsync("Title", "Needle", DataGridRowMatchModes.Contains);
            Assert.Equal("Done", await grid.GetCellTextAsync(where, "Status"));
            await grid.SetCellValueAsync(where, "Secret", "top-secret-42", redact: true);
            await grid.SelectCellAsync(where, 0);
            await grid.ExpectCellTextAsync(where, "Status", "Done");

            failNextSetCell = true;
            var failure = await Assert.ThrowsAsync<GraftException>(() => grid.SetCellValueAsync(where, "Secret", "top-secret-42", redact: true));
            Assert.NotNull(failure.Report);
            Assert.Equal(OperationLog.RedactedValue, failure.Report.Expected);
            Assert.NotNull(failure.Report.RecentOperations);
            Assert.Contains(
                failure.Report.RecentOperations,
                op =>
                    op.Action == FailureSteps.SetCellValue
                    && op.Detail is not null
                    && op.Detail.Contains(OperationLog.RedactedValue, StringComparison.Ordinal)
            );
            Assert.DoesNotContain(
                failure.Report.RecentOperations,
                op => op.Detail is not null && op.Detail.Contains("top-secret-42", StringComparison.Ordinal)
            );

            Assert.Equal(6, recorded.Count);

            Assert.Equal(ProtocolMethods.SelectRow, recorded[0].Method);
            Assert.Equal("contains", recorded[0].Params.GetProperty("match").GetString());

            Assert.Equal(ProtocolMethods.GetCellText, recorded[1].Method);
            Assert.False(recorded[1].Params.TryGetProperty("row", out _));
            Assert.Equal("Title", recorded[1].Params.GetProperty("rowWhere").GetProperty("columnKey").GetString());
            Assert.Equal("Needle", recorded[1].Params.GetProperty("rowWhere").GetProperty("value").GetString());
            Assert.Equal("contains", recorded[1].Params.GetProperty("rowWhere").GetProperty("match").GetString());

            Assert.Equal(ProtocolMethods.SetCellValue, recorded[2].Method);
            Assert.Equal("top-secret-42", recorded[2].Params.GetProperty("value").GetString());

            Assert.Equal(ProtocolMethods.SelectCell, recorded[3].Method);
            Assert.Equal(0, recorded[3].Params.GetProperty("column").GetInt32());
            Assert.Equal("Needle", recorded[3].Params.GetProperty("rowWhere").GetProperty("value").GetString());
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCellTextAsync with rowWhere retries ElementNotFound (resetting cached host) until the row appears, and throws ActionTimeout when it never appears.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning element.notFound on the first getCellText call and "Ready" on the second call
    /// - Second run returning element.notFound on every getCellText call
    ///
    /// Steps:
    /// - Call ExpectCellTextAsync(rowWhere, "Status", "Ready") on both fake agents
    ///
    /// Expected:
    /// - First run re-fetches getTree after the element.notFound miss and succeeds on poll 2
    /// - Second run times out with action.timeout and attaches a FailureReport
    /// </remarks>
    [Fact]
    public async Task ExpectCellTextAsync_RowWhere_RetriesElementNotFoundAndResetsHost()
    {
        var pipeName = "graft-core-dg-retry-" + Guid.NewGuid().ToString("N");
        var getTreeCalls = 0;
        var getCellCalls = 0;
        var server = RunFakeAgentAsync(
            pipeName,
            request =>
            {
                if (request.Method == ProtocolMethods.GetTree)
                {
                    getTreeCalls++;
                    return Ok(request.Id, GridTree());
                }

                if (request.Method == ProtocolMethods.GetCellText)
                {
                    getCellCalls++;
                    return getCellCalls == 1
                        ? Error(request.Id, GraftErrorCodes.ElementNotFound, "No DataGrid row matched.")
                        : Ok(request.Id, new CellTextResult { Text = "Ready" });
                }

                return Error(request.Id, GraftErrorCodes.ActionFailed, "Unexpected");
            }
        );

        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(2));
        try
        {
            var where = new DataGridRowCondition("Title", "AsyncRow");
            await session.GetByAutomationId("Grid").ExpectCellTextAsync(where, "Status", "Ready");
            Assert.Equal(2, getCellCalls);
            Assert.True(getTreeCalls >= 2, $"Expected host reset to re-fetch getTree; got {getTreeCalls} calls.");
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var timeoutPipe = "graft-core-dg-timeout-" + Guid.NewGuid().ToString("N");
        var timeoutServer = RunFakeAgentAsync(
            timeoutPipe,
            request =>
                request.Method == ProtocolMethods.GetTree
                    ? Ok(request.Id, GridTree())
                    : Error(request.Id, GraftErrorCodes.ElementNotFound, "No row matched.")
        );

        await using var timeoutSession = await CreateSessionAsync(timeoutPipe, TimeSpan.FromMilliseconds(120));
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                timeoutSession.GetByAutomationId("Grid").ExpectCellTextAsync(new DataGridRowCondition("Title", "Missing"), "Status", "Ready")
            );
            Assert.Equal(GraftErrorCodes.ActionTimeout, ex.Code);
            Assert.NotNull(ex.Report);
            Assert.True(ex.Report.TimedOut);
        }
        finally
        {
            await timeoutSession.DisposeAsync();
            await timeoutServer.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCellTextAsync with rowWhere fails fast with a FailureReport on ActionFailed, ElementAmbiguous, SelectorInvalid, and ElementNotActionable without waiting for ExpectTimeout.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Session configured with a 10-second ExpectTimeout
    /// - Fake agent returns one of action.failed, element.ambiguous, selector.invalid, or element.notActionable on getCellText
    ///
    /// Steps:
    /// - Call ExpectCellTextAsync(rowWhere, "Status", "Ready")
    ///
    /// Expected:
    /// - Throws immediately after exactly one getCellText RPC with the original error code and a non-null FailureReport
    /// </remarks>
    [Theory]
    [InlineData(GraftErrorCodes.ActionFailed, "rowWhere requires a DataGrid (got ListView).")]
    [InlineData(GraftErrorCodes.ElementAmbiguous, "Multiple DataGrid rows matched.")]
    [InlineData(GraftErrorCodes.SelectorInvalid, "Invalid rowWhere.")]
    [InlineData(GraftErrorCodes.ElementNotActionable, "DataGrid is disabled.")]
    public async Task ExpectCellTextAsync_RowWhere_FailsFastWithReportOnNonRetriableErrors(string errorCode, string errorMessage)
    {
        var pipeName = "graft-core-dg-fast-" + Guid.NewGuid().ToString("N");
        var getCellCalls = 0;
        var server = RunFakeAgentAsync(
            pipeName,
            request =>
            {
                if (request.Method == ProtocolMethods.GetTree)
                {
                    return Ok(request.Id, GridTree());
                }

                if (request.Method == ProtocolMethods.GetCellText)
                {
                    getCellCalls++;
                    return Error(request.Id, errorCode, errorMessage);
                }

                return Error(request.Id, GraftErrorCodes.ActionFailed, "Unexpected");
            }
        );

        await using var session = await CreateSessionAsync(pipeName, TimeSpan.FromSeconds(10));
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                session.GetByAutomationId("Grid").ExpectCellTextAsync(new DataGridRowCondition("Title", "Row"), "Status", "Ready")
            );
            Assert.Equal(errorCode, ex.Code);
            Assert.Equal(errorMessage, ex.Message);
            Assert.Equal(1, getCellCalls);
            Assert.NotNull(ex.Report);
            Assert.Equal(FailureSteps.ExpectCellText, ex.Report.Step);
            Assert.Equal("Ready", ex.Report.Expected);
        }
        finally
        {
            await session.DisposeAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// ExpectCellTextAsync with rowWhere throws ExpectFailed on persistent mismatch, while legacy index-based ExpectCellTextAsync still retries ActionFailed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake agent returning "Pending" for rowWhere ExpectCellTextAsync
    /// - Second fake agent returning action.failed on poll 1 and "Done" on poll 2 for legacy index-based ExpectCellTextAsync(0, "Status", "Done")
    ///
    /// Steps:
    /// - Run rowWhere ExpectCellTextAsync expecting "Done" until 120ms timeout
    /// - Run legacy index-based ExpectCellTextAsync expecting "Done"
    ///
    /// Expected:
    /// - rowWhere mismatch throws expect.failed with Expected="Done", Actual="Pending", and a FailureReport
    /// - Legacy index-based ExpectCellTextAsync retries action.failed and succeeds on poll 2
    /// </remarks>
    [Fact]
    public async Task ExpectCellTextAsync_RowWhereMismatchAndLegacyIndexActionFailedRetry_BehaveAsDesigned()
    {
        var mismatchPipe = "graft-core-dg-mismatch-" + Guid.NewGuid().ToString("N");
        var mismatchServer = RunFakeAgentAsync(
            mismatchPipe,
            request =>
                request.Method == ProtocolMethods.GetTree ? Ok(request.Id, GridTree()) : Ok(request.Id, new CellTextResult { Text = "Pending" })
        );

        await using var mismatchSession = await CreateSessionAsync(mismatchPipe, TimeSpan.FromMilliseconds(120));
        try
        {
            var ex = await Assert.ThrowsAsync<GraftException>(() =>
                mismatchSession.GetByAutomationId("Grid").ExpectCellTextAsync(new DataGridRowCondition("Title", "Row"), "Status", "Done")
            );
            Assert.Equal(GraftErrorCodes.ExpectFailed, ex.Code);
            Assert.NotNull(ex.Report);
            Assert.Equal("Done", ex.Report.Expected);
            Assert.Equal("Pending", ex.Report.Actual);
        }
        finally
        {
            await mismatchSession.DisposeAsync();
            await mismatchServer.WaitAsync(TimeSpan.FromSeconds(5));
        }

        var legacyPipe = "graft-core-dg-legacy-" + Guid.NewGuid().ToString("N");
        var legacyCellCalls = 0;
        var legacyServer = RunFakeAgentAsync(
            legacyPipe,
            request =>
            {
                if (request.Method == ProtocolMethods.GetTree)
                {
                    return Ok(request.Id, GridTree());
                }

                legacyCellCalls++;
                return legacyCellCalls == 1
                    ? Error(request.Id, GraftErrorCodes.ActionFailed, "Row container temporarily unrealized.")
                    : Ok(request.Id, new CellTextResult { Text = "Done" });
            }
        );

        await using var legacySession = await CreateSessionAsync(legacyPipe, TimeSpan.FromSeconds(2));
        try
        {
            await legacySession.GetByAutomationId("Grid").ExpectCellTextAsync(0, "Status", "Done");
            Assert.Equal(2, legacyCellCalls);
        }
        finally
        {
            await legacySession.DisposeAsync();
            await legacyServer.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static GetTreeResult GridTree() =>
        new()
        {
            Root = new TreeNode
            {
                ControlType = "Window",
                Name = "Main",
                AutomationId = "Main",
                Bounds = new ElementBounds(),
                Children =
                [
                    new TreeNode
                    {
                        ControlType = "DataGrid",
                        Name = "Grid",
                        AutomationId = "Grid",
                        Enabled = true,
                        Visible = true,
                        Bounds = new ElementBounds(),
                        Children = [],
                    },
                ],
            },
        };

    private static ResponseMessage Ok<T>(string id, T result) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = true,
            Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
        };

    private static ResponseMessage Error(string id, string code, string message) =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = id,
            Ok = false,
            Error = new ErrorObject { Code = code, Message = message },
        };

    private static async Task<GraftSession> CreateSessionAsync(string pipeName, TimeSpan expectTimeout)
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
                ActionTimeout = TimeSpan.FromSeconds(2),
                ExpectTimeout = expectTimeout,
                PollInterval = TimeSpan.FromMilliseconds(20),
            },
        };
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
                var response = handler(request);
                await JsonMessageCodec.WriteResponseAsync(server, response);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
