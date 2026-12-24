using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Docs;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Unit tests for MCP <c>graft_screenshot</c> crop and outer canvas padding parameters,
/// post-transform returned dimensions/bounds, and <see cref="McpPathPolicy.CanonicalizeScenario"/> preservation.
/// </summary>
[Collection(McpUiCollection.Name)]
public sealed class McpScreenshotCropAndPaddingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-crop-" + Guid.NewGuid().ToString("N"));

    public McpScreenshotCropAndPaddingTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// Graft.McpServer has zero SkiaSharp assembly references.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Loaded Graft.McpServer assembly
    ///
    /// Steps:
    /// - Inspect Assembly.GetReferencedAssemblies on Graft.McpServer
    ///
    /// Expected:
    /// - No referenced assembly name contains SkiaSharp
    /// </remarks>
    [Fact]
    public void GraftMcpServerAssembly_DoesNotReferenceSkiaSharp()
    {
        var referenced = typeof(GraftAtomicTools).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referenced, name => name.Name?.Contains("SkiaSharp", StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>
    /// McpPathPolicy.CanonicalizeScenario preserves Crop, CanvasPadding, and CanvasBackground on ScreenshotOperation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - ScenarioDocument containing a ScreenshotOperation with Crop, CanvasPadding, and CanvasBackground inside allowed roots
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario
    ///
    /// Expected:
    /// - Returned ScreenshotOperation has canonicalized paths and identical Crop, CanvasPadding, and CanvasBackground values
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_PreservesCropCanvasPaddingAndCanvasBackground()
    {
        var crop = ScreenshotCropSpec.FromTargets([Selector.ByAutomationId("SaveButton")], paddingPx: 6);
        var padding = new CanvasPadding(4, 8, 12, 16);
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations =
            [
                new ScreenshotOperation(Path.Combine(_root, "shot.png"), SidecarPath: Path.Combine(_root, "shot.graft.json"))
                {
                    Crop = crop,
                    CanvasPadding = padding,
                    CanvasBackground = "#FFFFFF",
                },
            ],
        };

        var canonical = McpPathPolicy.CanonicalizeScenario(scenario, appPathOverride: null);
        var op = Assert.IsType<ScreenshotOperation>(canonical.Operations[0]);
        Assert.Equal(crop, op.Crop);
        Assert.Equal(padding, op.CanvasPadding);
        Assert.Equal("#FFFFFF", op.CanvasBackground);
    }

    /// <summary>
    /// graft_screenshot returns post-crop, post-padding dimensions, byteLength, and shifted bounds across PNG, target-union SVG, and auto-crop SVG.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Open GraftSessionHub backed by a mock named-pipe agent returning a real 120x80 RGBA PNG and target bounds
    ///
    /// Steps:
    /// - Call tools.Screenshot with format="png", explicit rect crop, object canvasPadding, canvasBackground="#F8FAFC", and sidecarPath
    /// - Call tools.Screenshot with format="svg", crop.targets, uniform integer canvasPadding=10, annotations, and sidecarPath
    /// - Call tools.Screenshot with format="svg", crop.mode="annotations", and annotations
    /// - Call tools.Screenshot with invalid crop/canvasPadding/canvasBackground inputs
    ///
    /// Expected:
    /// - Each valid call returns post-crop, post-padding width, height, pixelWidth, pixelHeight, byteLength, and shifted bounds matching written files
    /// - Invalid calls return IsError=true with action.failed without creating files or sending unnecessary RPCs
    /// </remarks>
    [Fact]
    public async Task ScreenshotTool_CropAndCanvasPadding_ReturnsPostTransformDimensionsAndShiftedBounds()
    {
        var sourcePng = EncodeSolidRgbaPng(120, 80, 200, 210, 220, 255);
        var capturedParams = new List<JsonElement?>();

        await using var hub = new GraftSessionHub();
        var pipeName = "graft-mcp-crop-tool-" + Guid.NewGuid().ToString("N");
        var serverTask = Task.Run(async () =>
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
                    var req = await JsonMessageCodec.ReadRequestAsync(server);
                    capturedParams.Add(req.Params?.Clone());

                    var bounds = new List<ScreenshotElementBounds>();
                    if (req.Params is { ValueKind: JsonValueKind.Object } paramsEl && paramsEl.TryGetProperty("targets", out var targetsEl))
                    {
                        foreach (var target in targetsEl.EnumerateArray())
                        {
                            var id = target.GetProperty("id").GetString()!;
                            bounds.Add(
                                id == "SaveButton"
                                    ? new ScreenshotElementBounds
                                    {
                                        Id = id,
                                        AutomationId = "SaveButton",
                                        X = 20,
                                        Y = 15,
                                        Width = 30,
                                        Height = 20,
                                    }
                                    : new ScreenshotElementBounds
                                    {
                                        Id = id,
                                        X = 60,
                                        Y = 25,
                                        Width = 25,
                                        Height = 20,
                                    }
                            );
                        }
                    }

                    var meta = new ScreenshotResult
                    {
                        Format = "png",
                        Width = 120,
                        Height = 80,
                        PixelWidth = 120,
                        PixelHeight = 80,
                        DpiX = 144,
                        DpiY = 144,
                        ByteLength = sourcePng.Length,
                        Bounds = bounds,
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
                    await FrameIO.WriteAsync(server, sourcePng);
                }
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                // Client disconnected.
            }
        });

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

            // 1. Plain PNG with explicit rect crop + asymmetric object canvasPadding + canvasBackground
            var pngPath = Path.Combine(_root, "rect.png");
            var pngSidecar = Path.Combine(_root, "rect.graft.json");
            var pngRes = await tools.Screenshot(
                path: pngPath,
                format: ScreenshotOutputFormat.Png,
                sidecarPath: pngSidecar,
                crop: ParseJson("""{ "x": 10, "y": 10, "width": 60, "height": 40 }"""),
                canvasPadding: ParseJson("""{ "top": 4, "right": 6, "bottom": 8, "left": 2 }"""),
                canvasBackground: "#F8FAFC"
            );
            Assert.False(pngRes.IsError ?? false);
            var diskPngBytes = await File.ReadAllBytesAsync(pngPath);
            Assert.Equal((68, 52), ReadPngDimensions(diskPngBytes));
            using (var doc = JsonDocument.Parse(ExtractText(pngRes)))
            {
                Assert.Equal(68, doc.RootElement.GetProperty("width").GetInt32());
                Assert.Equal(52, doc.RootElement.GetProperty("height").GetInt32());
                Assert.Equal(68, doc.RootElement.GetProperty("pixelWidth").GetInt32());
                Assert.Equal(52, doc.RootElement.GetProperty("pixelHeight").GetInt32());
                Assert.Equal(diskPngBytes.Length, doc.RootElement.GetProperty("byteLength").GetInt32());
            }

            var parsedPngSidecar = await SidecarJson.ReadAsync(pngSidecar);
            Assert.Equal((68, 52), (parsedPngSidecar.Image.PixelWidth, parsedPngSidecar.Image.PixelHeight));
            Assert.Equal(new ScreenshotRect(10, 10, 60, 40), parsedPngSidecar.Image.Crop);
            Assert.Equal(new CanvasPadding(4, 6, 8, 2), parsedPngSidecar.Image.CanvasPadding);
            Assert.Equal("#F8FAFC", parsedPngSidecar.Image.CanvasBackground);

            // 2. SVG with element union crop.targets + uniform integer canvasPadding + annotations
            var svgPath = Path.Combine(_root, "union.svg");
            var svgSidecar = Path.Combine(_root, "union.graft.json");
            var svgRes = await tools.Screenshot(
                path: svgPath,
                format: ScreenshotOutputFormat.Svg,
                sidecarPath: svgSidecar,
                annotations: [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
                crop: ParseJson("""{ "targets": [ { "automationId": "SaveButton" }, { "name": "Cancel" } ], "paddingPx": 5 }"""),
                canvasPadding: ParseJson("10"),
                canvasBackground: "transparent"
            );
            Assert.False(svgRes.IsError ?? false);

            // Union of (20,15,30,20) and (60,25,25,20) => (20,15,65,30); +5 => crop (15,10,75,40); +10 all sides => 95x60
            using (var doc = JsonDocument.Parse(ExtractText(svgRes)))
            {
                Assert.Equal(95, doc.RootElement.GetProperty("width").GetInt32());
                Assert.Equal(60, doc.RootElement.GetProperty("height").GetInt32());
                Assert.Equal(95, doc.RootElement.GetProperty("pixelWidth").GetInt32());
                Assert.Equal(60, doc.RootElement.GetProperty("pixelHeight").GetInt32());
                var boundsArr = doc.RootElement.GetProperty("bounds");
                var save = boundsArr.EnumerateArray().Single(b => b.GetProperty("id").GetString() == "SaveButton");

                Assert.Equal(15, save.GetProperty("x").GetInt32());
                Assert.Equal(15, save.GetProperty("y").GetInt32());
            }

            var svgDoc = XDocument.Parse(await File.ReadAllTextAsync(svgPath));
            Assert.Equal("0 0 95 60", svgDoc.Root?.Attribute("viewBox")?.Value);
            var parsedSvgSidecar = await SidecarJson.ReadAsync(svgSidecar);
            Assert.Equal(new ScreenshotRect(15, 10, 75, 40), parsedSvgSidecar.Image.Crop);
            Assert.Equal(CanvasPadding.Uniform(10), parsedSvgSidecar.Image.CanvasPadding);
            Assert.Equal("transparent", parsedSvgSidecar.Image.CanvasBackground);

            // 3. SVG with annotation auto-crop
            var autoPath = Path.Combine(_root, "auto.svg");
            var autoRes = await tools.Screenshot(
                path: autoPath,
                format: ScreenshotOutputFormat.Svg,
                annotations: [new McpScreenshotAnnotation { Type = "highlight", AutomationId = "SaveButton" }],
                crop: ParseJson("""{ "mode": "annotations", "paddingPx": 4 }"""),
                canvasPadding: ParseJson("6")
            );
            Assert.False(autoRes.IsError ?? false);

            // SaveButton (20,15,30,20) +4 => crop (16,11,38,28); +6 all sides => 50x40.
            using (var doc = JsonDocument.Parse(ExtractText(autoRes)))
            {
                Assert.Equal(50, doc.RootElement.GetProperty("pixelWidth").GetInt32());
                Assert.Equal(40, doc.RootElement.GetProperty("pixelHeight").GetInt32());
                var save = doc.RootElement.GetProperty("bounds").EnumerateArray().Single();
                Assert.Equal(10, save.GetProperty("x").GetInt32());
                Assert.Equal(10, save.GetProperty("y").GetInt32());
            }

            Assert.Equal(3, capturedParams.Count);

            // 4. Pre-capture validation rejects invalid inputs without sending RPCs or writing files
            var badPath = Path.Combine(_root, "bad.png");
            var badAuto = await tools.Screenshot(path: badPath, format: ScreenshotOutputFormat.Png, crop: ParseJson("""{ "mode": "annotations" }"""));
            Assert.True(badAuto.IsError);
            Assert.Contains(GraftErrorCodes.ActionFailed, ExtractText(badAuto), StringComparison.Ordinal);

            var badPad = await tools.Screenshot(path: badPath, canvasPadding: ParseJson("-2"));
            Assert.True(badPad.IsError);
            Assert.Contains(GraftErrorCodes.ActionFailed, ExtractText(badPad), StringComparison.Ordinal);

            var badBg = await tools.Screenshot(path: badPath, canvasBackground: "not-a-color");
            Assert.True(badBg.IsError);
            Assert.Contains(GraftErrorCodes.ActionFailed, ExtractText(badBg), StringComparison.Ordinal);

            Assert.Equal(3, capturedParams.Count);
            Assert.False(File.Exists(badPath));
        }
        finally
        {
            await hub.DisposeAsync();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Stdio MCP host advertises crop, canvasPadding, and canvasBackground on graft_screenshot's input schema.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Graft.McpServer.dll built next to test output
    ///
    /// Steps:
    /// - Connect an McpClient via StdioClientTransport and call ListToolsAsync
    /// - Inspect graft_screenshot's JsonSchema properties
    ///
    /// Expected:
    /// - graft_screenshot schema includes crop, canvasPadding, and canvasBackground properties
    /// </remarks>
    [Fact]
    public async Task ListTools_GraftScreenshot_AdvertisesCropCanvasPaddingAndCanvasBackground()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        Assert.True(File.Exists(serverDll), $"Missing server assembly: {serverDll}");

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
            }
        );

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();
        var screenshotTool = Assert.Single(tools, t => t.Name == "graft_screenshot");
        var properties = screenshotTool.JsonSchema.GetProperty("properties");
        Assert.True(properties.TryGetProperty("crop", out _));
        Assert.True(properties.TryGetProperty("canvasPadding", out _));
        Assert.True(properties.TryGetProperty("canvasBackground", out _));
    }

    private static JsonElement ParseJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string ExtractText(CallToolResult result) => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static (int Width, int Height) ReadPngDimensions(byte[] png)
    {
        Assert.True(png.Length >= 24);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        return (width, height);
    }

    private static byte[] EncodeSolidRgbaPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + (width * 4)];
            row[0] = 0;
            for (var x = 0; x < width; x++)
            {
                row[1 + (x * 4)] = r;
                row[1 + (x * 4) + 1] = g;
                row[1 + (x * 4) + 2] = b;
                row[1 + (x * 4) + 3] = a;
            }

            for (var y = 0; y < height; y++)
            {
                zlib.Write(row, 0, row.Length);
            }
        }

        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(output, "IHDR"u8, ihdr);
        WriteChunk(output, "IDAT"u8, compressed.ToArray());
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> payload)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, payload.Length);
        output.Write(buf);
        output.Write(chunkType);
        output.Write(payload);

        var combined = new byte[4 + payload.Length];
        chunkType.CopyTo(combined);
        payload.CopyTo(combined.AsSpan(4));
        var crc = 0xFFFFFFFFu;
        foreach (var value in combined)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(buf, crc ^ 0xFFFFFFFFu);
        output.Write(buf);
    }
}
