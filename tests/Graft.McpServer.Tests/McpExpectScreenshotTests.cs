using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for <c>graft_expect_screenshot</c> and <see cref="McpPathPolicy"/> confinement on <see cref="ExpectScreenshotOperation"/>.
/// </summary>
[Collection(McpUiCollection.Name)]
public sealed class McpExpectScreenshotTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-expect-" + Guid.NewGuid().ToString("N"));

    public McpExpectScreenshotTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(ScreenshotExpectOptions.UpdateSnapshotsEnvironmentVariable, null);
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// McpPathPolicy.CanonicalizeScenario validates and canonicalizes expectScreenshot paths at top level and inside nested group steps.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to temp root
    /// - Scenarios containing expectScreenshot at top level and inside a nested group step
    ///
    /// Steps:
    /// - Canonicalize a valid scenario with relative paths inside allowed root
    /// - Attempt to canonicalize top-level and nested group scenarios where baselinePath or diffOutputDir escapes the root
    ///
    /// Expected:
    /// - Valid scenario paths are rewritten to canonical full paths
    /// - Escaping baselinePath and diffOutputDir are rejected with GraftException action.failed at both top level and inside group
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_ExpectScreenshot_TopLevelAndNestedGroup_EnforcesAllowedRoots()
    {
        var insideBaseline = Path.Combine(_root, "baselines", "main.png");
        var insideDiffDir = Path.Combine(_root, "diffs");
        var validDoc = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new ExpectScreenshotOperation(insideBaseline, DiffOutputDir: insideDiffDir),
                new GroupOperation("nested", [new ExpectScreenshotOperation(insideBaseline, DiffOutputDir: insideDiffDir)]),
            ],
        };

        var canonical = McpPathPolicy.CanonicalizeScenario(validDoc, appPathOverride: null);
        var topOp = Assert.IsType<ExpectScreenshotOperation>(canonical.Operations[0]);
        Assert.Equal(Path.GetFullPath(insideBaseline), topOp.BaselinePath);
        Assert.Equal(Path.GetFullPath(insideDiffDir), topOp.DiffOutputDir);

        var groupOp = Assert.IsType<GroupOperation>(canonical.Operations[1]);
        var nestedOp = Assert.IsType<ExpectScreenshotOperation>(groupOp.Steps[0]);
        Assert.Equal(Path.GetFullPath(insideBaseline), nestedOp.BaselinePath);
        Assert.Equal(Path.GetFullPath(insideDiffDir), nestedOp.DiffOutputDir);

        var escapedBaseline = Path.Combine(_root, "..", "escape.png");
        var escapedDiff = Path.Combine(_root, "..", "escape-diffs");

        var topBaselineEx = Assert.Throws<GraftException>(() =>
            McpPathPolicy.CanonicalizeScenario(
                new ScenarioDocument { Version = 1, Operations = [new ExpectScreenshotOperation(escapedBaseline)] },
                appPathOverride: null
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, topBaselineEx.Code);
        Assert.Contains("expectScreenshot.baselinePath", topBaselineEx.Message, StringComparison.Ordinal);

        var nestedBaselineEx = Assert.Throws<GraftException>(() =>
            McpPathPolicy.CanonicalizeScenario(
                new ScenarioDocument { Version = 1, Operations = [new GroupOperation("g", [new ExpectScreenshotOperation(escapedBaseline)])] },
                appPathOverride: null
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, nestedBaselineEx.Code);
        Assert.Contains("expectScreenshot.baselinePath", nestedBaselineEx.Message, StringComparison.Ordinal);

        var nestedDiffEx = Assert.Throws<GraftException>(() =>
            McpPathPolicy.CanonicalizeScenario(
                new ScenarioDocument
                {
                    Version = 1,
                    Operations = [new GroupOperation("g", [new ExpectScreenshotOperation(insideBaseline, DiffOutputDir: escapedDiff)])],
                },
                appPathOverride: null
            )
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, nestedDiffEx.Code);
        Assert.Contains("expectScreenshot.diffOutputDir", nestedDiffEx.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// graft_expect_screenshot updates and matches baselines inside allowed roots and rejects paths outside allowed roots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub session backed by an in-memory mock agent returning a valid 2x2 PNG
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to temp root
    ///
    /// Steps:
    /// - Call ExpectScreenshot with updateBaseline=true outside allowed root (expect error, no file created)
    /// - Call ExpectScreenshot with diffOutputDir outside allowed root (expect error)
    /// - Call ExpectScreenshot with updateBaseline=true inside allowed root (expect matched + baselineUpdated)
    /// - Call ExpectScreenshot with updateBaseline=false against the created baseline (expect matched)
    /// - Call ExpectScreenshot against a different baseline inside allowed root (expect IsError=true with expect.failed and artifacts written)
    ///
    /// Expected:
    /// - Outside-root paths are rejected before writing anything
    /// - Inside-root update, match, and mismatch return structured JSON results and write mismatch artifacts inside diffOutputDir
    /// </remarks>
    [Fact]
    public async Task ExpectScreenshotTool_EnforcesPathPolicyAndComparesPixels()
    {
        var pngA = Create2x2Png(10, 20, 30, 255);
        var pngB = Create2x2Png(200, 20, 30, 255);

        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-es-" + Guid.NewGuid().ToString("N");
        var serverTask = RunMockAgentAsync(pipeName, pngA);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var sessionCtor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        )!;
        hub.SetSession((GraftSession)sessionCtor.Invoke([new Process(), connection, null]));

        try
        {
            var tools = new GraftAtomicTools(hub);

            var escapedBaseline = Path.Combine(_root, "..", $"escape-{Guid.NewGuid():N}.png");
            var escapedRes = await tools.ExpectScreenshot(escapedBaseline, updateBaseline: true);
            Assert.True(escapedRes.IsError);
            Assert.False(File.Exists(escapedBaseline));

            var baseline = Path.Combine(_root, "base.png");
            var escapedDiffDir = Path.Combine(_root, "..", "escape-diffs");
            var escapedDiffRes = await tools.ExpectScreenshot(baseline, diffOutputDir: escapedDiffDir);
            Assert.True(escapedDiffRes.IsError);

            var updateRes = await tools.ExpectScreenshot(baseline, updateBaseline: true);
            Assert.False(updateRes.IsError ?? false);
            using (var doc = JsonDocument.Parse(ExtractText(updateRes)))
            {
                Assert.True(doc.RootElement.GetProperty("matched").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("baselineUpdated").GetBoolean());
            }

            Assert.True(File.Exists(baseline));

            var matchRes = await tools.ExpectScreenshot(baseline, automationId: "Hero");
            Assert.False(matchRes.IsError ?? false);
            using (var doc = JsonDocument.Parse(ExtractText(matchRes)))
            {
                Assert.True(doc.RootElement.GetProperty("matched").GetBoolean());
                Assert.False(doc.RootElement.GetProperty("baselineUpdated").GetBoolean());
                Assert.Equal(0, doc.RootElement.GetProperty("diffPixelCount").GetInt32());
                Assert.Equal("Hero", doc.RootElement.GetProperty("automationId").GetString());
            }

            var diffBaseline = Path.Combine(_root, "other.png");
            await File.WriteAllBytesAsync(diffBaseline, pngB);
            var diffDir = Path.Combine(_root, "out-diffs");
            var mismatchRes = await tools.ExpectScreenshot(diffBaseline, diffOutputDir: diffDir);
            Assert.True(mismatchRes.IsError);
            Assert.Contains(GraftErrorCodes.ExpectFailed, ExtractText(mismatchRes), StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(diffDir, "other.actual.png")));
            Assert.True(File.Exists(Path.Combine(diffDir, "other.diff.png")));
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// graft_screenshot and graft_expect_screenshot reject invalid dpi with action.failed and forward valid dpi overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a recording mock agent returning a 2x2 PNG
    /// - GRAFT_MCP_ALLOWED_ROOTS restricted to temp root
    ///
    /// Steps:
    /// - Call Screenshot and ExpectScreenshot with invalid dpi values (23.9, 960.1, 0, -96, NaN, infinities)
    /// - Call Screenshot with dpi=144.0 (no other options), Screenshot with dpi omitted, and ExpectScreenshot with dpi=192.0
    ///
    /// Expected:
    /// - Invalid calls return IsError=true with action.failed and send zero screenshot RPCs
    /// - Valid calls forward dpi=144.0, omit dpi, and forward dpi=192.0 respectively
    /// </remarks>
    [Fact]
    public async Task ScreenshotAndExpectScreenshotTools_ValidateAndForwardDpi()
    {
        var png = Create2x2Png(10, 20, 30, 255);
        var baseline = Path.Combine(_root, "dpi-base.png");
        var shotPath = Path.Combine(_root, "dpi-shot.png");
        var omittedPath = Path.Combine(_root, "dpi-omitted.png");
        await File.WriteAllBytesAsync(baseline, png);

        var captured = new List<JsonElement?>();
        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-dpi-" + Guid.NewGuid().ToString("N");
        var serverTask = RunMockAgentAsync(pipeName, png, captured);
        var connection = await Application.ConnectAsync(pipeName, "secret", TimeSpan.FromSeconds(5));
        var sessionCtor = typeof(GraftSession).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(Process), typeof(AgentConnection), typeof(TimelineOptions)],
            modifiers: null
        )!;
        hub.SetSession((GraftSession)sessionCtor.Invoke([new Process(), connection, null]));

        try
        {
            var tools = new GraftAtomicTools(hub);
            foreach (var badDpi in new[] { 23.9, 960.1, 0.0, -96.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                var shotErr = await tools.Screenshot(shotPath, dpi: badDpi);
                Assert.True(shotErr.IsError);
                Assert.Contains(GraftErrorCodes.ActionFailed, ExtractText(shotErr), StringComparison.Ordinal);

                var expectErr = await tools.ExpectScreenshot(baseline, dpi: badDpi);
                Assert.True(expectErr.IsError);
                Assert.Contains(GraftErrorCodes.ActionFailed, ExtractText(expectErr), StringComparison.Ordinal);
            }

            Assert.Empty(captured);
            Assert.False(File.Exists(shotPath));

            var shotRes = await tools.Screenshot(shotPath, dpi: 144.0);
            Assert.False(shotRes.IsError ?? false);
            using (var doc = JsonDocument.Parse(ExtractText(shotRes)))
            {
                Assert.Equal(144.0, doc.RootElement.GetProperty("dpiX").GetDouble());
                Assert.Equal(144.0, doc.RootElement.GetProperty("dpiY").GetDouble());
            }

            var omittedRes = await tools.Screenshot(omittedPath);
            Assert.False(omittedRes.IsError ?? false);

            var expectRes = await tools.ExpectScreenshot(baseline, dpi: 192.0);
            Assert.False(expectRes.IsError ?? false);

            Assert.Equal(3, captured.Count);
            Assert.Equal(144.0, captured[0]!.Value.GetProperty("dpi").GetDouble());
            Assert.False(captured[1] is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("dpi", out _));
            Assert.Equal(192.0, captured[2]!.Value.GetProperty("dpi").GetDouble());
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static string ExtractText(CallToolResult result) => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static byte[] Create2x2Png(byte r, byte g, byte b, byte a)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < 2; y++)
            {
                zlib.WriteByte(0);
                for (var x = 0; x < 2; x++)
                {
                    zlib.WriteByte(r);
                    zlib.WriteByte(g);
                    zlib.WriteByte(b);
                    zlib.WriteByte(a);
                }
            }
        }

        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(output, "IHDR"u8, [0, 0, 0, 2, 0, 0, 0, 2, 8, 6, 0, 0, 0]);
        WriteChunk(output, "IDAT"u8, compressed.ToArray());
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        Span<byte> buf = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf, payload.Length);
        output.Write(buf);
        output.Write(type);
        output.Write(payload);

        var combined = new byte[4 + payload.Length];
        type.CopyTo(combined);
        payload.CopyTo(combined.AsSpan(4));
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < combined.Length; i++)
        {
            crc ^= combined[i];
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf, crc ^ 0xFFFFFFFFu);
        output.Write(buf);
    }

    private static async Task RunMockAgentAsync(string pipeName, byte[] pngBytes, List<JsonElement?>? capturedParams = null)
    {
        await using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await server.WaitForConnectionAsync();

        var root = new TreeNode
        {
            RuntimeId = 1,
            AutomationId = "Main",
            Name = "Main",
            ControlType = "Window",
            Bounds = new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = 2,
                Height = 2,
            },
            Enabled = true,
            Visible = true,
            Children =
            [
                new TreeNode
                {
                    RuntimeId = 2,
                    AutomationId = "Hero",
                    Name = "Hero",
                    ControlType = "Button",
                    Bounds = new ElementBounds
                    {
                        X = 0,
                        Y = 0,
                        Width = 2,
                        Height = 2,
                    },
                    Enabled = true,
                    Visible = true,
                    Children = [],
                },
            ],
        };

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
                var req = await JsonMessageCodec.ReadRequestAsync(server);
                if (req.Method == ProtocolMethods.GetTree)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(new GetTreeResult { Root = root }, JsonMessageCodec.Options),
                        }
                    );
                }
                else if (req.Method == ProtocolMethods.GetDiagnostics)
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(new GetDiagnosticsResult { Entries = [] }, JsonMessageCodec.Options),
                        }
                    );
                }
                else if (req.Method == ProtocolMethods.Screenshot)
                {
                    capturedParams?.Add(req.Params?.Clone());
                    double? echoDpi =
                        req.Params is { ValueKind: JsonValueKind.Object } paramObj
                        && paramObj.TryGetProperty("dpi", out var dpiProp)
                        && dpiProp.TryGetDouble(out var parsedDpi)
                            ? parsedDpi
                            : null;
                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 2,
                        Height = 2,
                        PixelWidth = 2,
                        PixelHeight = 2,
                        DpiX = echoDpi,
                        DpiY = echoDpi,
                        ByteLength = pngBytes.Length,
                    };
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = true,
                            Result = JsonSerializer.SerializeToElement(meta, JsonMessageCodec.Options),
                        }
                    );
                    await FrameIO.WriteAsync(server, pngBytes);
                }
                else
                {
                    await JsonMessageCodec.WriteResponseAsync(
                        server,
                        new ResponseMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = req.Id,
                            Ok = true,
                        }
                    );
                }
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
        {
            // Client disconnected.
        }
    }
}
