using System.Text.Json;
using Graft.Instrumentation;
using Graft.Instrumentation.Screenshot;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Tests;

public sealed class ScreenshotDispatchTests : IDisposable
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly string _pipeName = "graft-ss-" + Guid.NewGuid().ToString("N");

    public ScreenshotDispatchTests()
    {
        PipeTestClient.ClearEnvironment();
        Agent.Stop();
        Agent.Reset();
    }

    public void Dispose()
    {
        Agent.Stop();
        Agent.Reset();
        PipeTestClient.ClearEnvironment();
    }

    /// <summary>
    /// screenshot without a registered provider returns action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Agent started; no screenshot provider is registered
    ///
    /// Steps:
    /// - Handshake then screenshot
    ///
    /// Expected:
    /// - ok=false with action.failed
    /// </remarks>
    [Fact]
    public async Task Screenshot_WithoutProvider_ReturnsActionFailed()
    {
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var (response, raw) = await PipeTestClient.ExchangeAsync(client, ScreenshotRequest());
        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
        Assert.Null(raw);
    }

    /// <summary>
    /// screenshot returns JSON meta then a raw PNG frame after handshake.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IScreenshotProvider registered (PNG signature payload)
    ///
    /// Steps:
    /// - Handshake then screenshot
    /// - Read JSON response then the follow-up binary frame
    ///
    /// Expected:
    /// - ok=true with format=png and matching byteLength
    /// - raw frame starts with the PNG signature
    /// </remarks>
    [Fact]
    public async Task Screenshot_WithFakeProvider_ReturnsMetaAndPngFrame()
    {
        var png = BuildMinimalPngBytes();
        Agent.Use(new AgentBackend { ScreenshotProvider = new FakeScreenshotProvider(png) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var (response, raw) = await PipeTestClient.ExchangeAsync(client, ScreenshotRequest());
        Assert.True(response.Ok, response.Error?.Message);
        Assert.True(response.Result.HasValue);

        var meta = response.Result.Value.Deserialize<ScreenshotResult>(JsonMessageCodec.Options);
        Assert.NotNull(meta);
        Assert.Equal("png", meta.Format);
        Assert.Equal(16, meta.Width);
        Assert.Equal(12, meta.Height);
        Assert.Equal(png.Length, meta.ByteLength);

        Assert.NotNull(raw);
        Assert.Equal(png.Length, raw.Length);
        Assert.True(raw.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature));
    }

    /// <summary>
    /// screenshot with an empty object payload still returns a full-window capture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IScreenshotProvider registered
    ///
    /// Steps:
    /// - Handshake then send screenshot with params={}
    ///
    /// Expected:
    /// - ok=true with full PNG frame
    /// </remarks>
    [Fact]
    public async Task Screenshot_EmptyObjectParams_ReturnsMetaAndPngFrame()
    {
        var png = BuildMinimalPngBytes();
        Agent.Use(new AgentBackend { ScreenshotProvider = new FakeScreenshotProvider(png) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse("{}");
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
            Params = doc.RootElement.Clone(),
        };
        var (response, raw) = await PipeTestClient.ExchangeAsync(client, request);

        Assert.True(response.Ok, response.Error?.Message);
        Assert.NotNull(raw);
        Assert.Equal(png.Length, raw.Length);
    }

    /// <summary>
    /// screenshot rejects empty PNG captures, byteLength mismatches, and oversized PNG payloads before sending ok=true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IScreenshotProvider returning empty bytes, mismatched Meta.ByteLength, or a PNG exceeding FrameIO.DefaultMaxPayloadBytes
    ///
    /// Steps:
    /// - Handshake then send screenshot
    /// - For the oversized payload case, send a second valid screenshot on the same connection
    ///
    /// Expected:
    /// - ok=false with action.failed and no follow-up binary frame
    /// - Connection stays usable after rejecting the oversized capture
    /// </remarks>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(16, 8)]
    public async Task Screenshot_EmptyOrMismatchedBytes_ReturnsActionFailed(int metaLength, int actualLength)
    {
        var png = new byte[actualLength];
        Agent.Use(new AgentBackend { ScreenshotProvider = new FixedScreenshotProvider(metaLength, png) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var (response, raw) = await PipeTestClient.ExchangeAsync(client, ScreenshotRequest());

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, response.Error?.Code);
        Assert.Null(raw);
    }

    /// <summary>
    /// screenshot rejects PNG captures exceeding FrameIO.DefaultMaxPayloadBytes without dropping the pipe.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IScreenshotProvider returning FrameIO.DefaultMaxPayloadBytes + 1 bytes on the first call and a small PNG on the second
    ///
    /// Steps:
    /// - Handshake, send screenshot twice on the same connection
    ///
    /// Expected:
    /// - First response is ok=false with action.failed and no binary follow-up frame
    /// - Second response is ok=true with the small PNG frame
    /// </remarks>
    [Fact]
    public async Task Screenshot_OversizedPng_ReturnsActionFailedAndKeepsConnectionAlive()
    {
        var oversized = new byte[FrameIO.DefaultMaxPayloadBytes + 1];
        var small = BuildMinimalPngBytes();
        var calls = 0;
        Agent.Use(
            new AgentBackend
            {
                ScreenshotProvider = new DelegateScreenshotProvider(_ =>
                {
                    var bytes = Interlocked.Increment(ref calls) == 1 ? oversized : small;
                    return new ScreenshotCapture
                    {
                        Meta = new ScreenshotResult
                        {
                            Format = "png",
                            Width = 16,
                            Height = 12,
                            ByteLength = bytes.Length,
                        },
                        PngBytes = bytes,
                    };
                }),
            }
        );
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        var (firstResponse, firstRaw) = await PipeTestClient.ExchangeAsync(client, ScreenshotRequest());
        Assert.False(firstResponse.Ok);
        Assert.Equal(GraftErrorCodes.ActionFailed, firstResponse.Error?.Code);
        Assert.Null(firstRaw);

        var (secondResponse, secondRaw) = await PipeTestClient.ExchangeAsync(client, ScreenshotRequest());
        Assert.True(secondResponse.Ok, secondResponse.Error?.Message);
        Assert.NotNull(secondRaw);
        Assert.Equal(small.Length, secondRaw.Length);
    }

    /// <summary>
    /// screenshot rejects negative paddingPx, invalid background, and empty target entries with selector.invalid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake IScreenshotProvider registered
    /// - Invalid JSON params payloads for paddingPx, background, and targets
    ///
    /// Steps:
    /// - Handshake then send screenshot with each invalid params object
    ///
    /// Expected:
    /// - ok=false with selector.invalid error code and no binary frame
    /// </remarks>
    [Theory]
    [InlineData("""{"paddingPx":-1}""")]
    [InlineData("""{"background":"magenta"}""")]
    [InlineData("""{"nth":-1}""")]
    [InlineData("""{"nth":0}""")]
    [InlineData("""{"targets":[{"id":"empty"}]}""")]
    [InlineData("""{"targets":[{"id":"bad","automationId":"Ok","nth":-1}]}""")]
    [InlineData("""{"dpi":23.9}""")]
    [InlineData("""{"dpi":960.1}""")]
    [InlineData("""{"dpi":0}""")]
    [InlineData("""{"dpi":-96}""")]
    [InlineData("""{"dpi":"144"}""")]
    [InlineData("""{"dpi":"NaN"}""")]
    [InlineData("""{"dpi":1e309}""")]
    [InlineData("""{"includeObstacles":"yes"}""")]
    public async Task Screenshot_InvalidAtomicOptions_ReturnsSelectorInvalid(string paramsJson)
    {
        var png = BuildMinimalPngBytes();
        Agent.Use(new AgentBackend { ScreenshotProvider = new FakeScreenshotProvider(png) });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(paramsJson);
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
            Params = doc.RootElement.Clone(),
        };
        var (response, raw) = await PipeTestClient.ExchangeAsync(client, request);

        Assert.False(response.Ok);
        Assert.Equal(GraftErrorCodes.SelectorInvalid, response.Error?.Code);
        Assert.Null(raw);
    }

    /// <summary>
    /// screenshot forwards targets, normalized background, and paddingPx to the provider.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Capturing IScreenshotProvider registered
    ///
    /// Steps:
    /// - Send screenshot with targets, paddingPx, and background="THEME"
    ///
    /// Expected:
    /// - Provider receives normalized background "theme", paddingPx=8, and the parsed target selector
    /// </remarks>
    [Fact]
    public async Task Screenshot_AtomicOptions_AreForwardedToProvider()
    {
        var png = BuildMinimalPngBytes();
        var provider = new CapturingScreenshotProvider(png);
        Agent.Use(new AgentBackend { ScreenshotProvider = provider });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(
            """{"name":"Submit","paddingPx":8,"background":"THEME","targets":[{"id":"ok","automationId":"OkButton"}]}"""
        );
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
            Params = doc.RootElement.Clone(),
        };
        var (response, _) = await PipeTestClient.ExchangeAsync(client, request);

        Assert.True(response.Ok, response.Error?.Message);
        Assert.NotNull(provider.LastOptions);
        Assert.True(provider.LastOptions.HasElementSelector);
        Assert.Equal("Submit", provider.LastOptions.Selector?.Name);
        Assert.Equal(8, provider.LastOptions.PaddingPx);
        Assert.Equal(ScreenshotBackground.Theme, provider.LastOptions.Background);
        Assert.NotNull(provider.LastOptions.Targets);
        var target = Assert.Single(provider.LastOptions.Targets);
        Assert.Equal("ok", target.Id);
        Assert.Equal("OkButton", target.Selector.AutomationId);
    }

    /// <summary>
    /// screenshot forwards valid dpi overrides (including range boundaries) and keeps Dpi null when omitted.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Capturing IScreenshotProvider registered
    /// - Valid JSON params payloads covering dpi=24, dpi=144.5, dpi=960, dpi=null, and omitted dpi
    ///
    /// Steps:
    /// - Handshake then send screenshot with each payload
    ///
    /// Expected:
    /// - ok=true and provider receives the exact Dpi value (or null when omitted/null)
    /// </remarks>
    [Theory]
    [InlineData("""{"dpi":24}""", 24.0)]
    [InlineData("""{"dpi":144.5}""", 144.5)]
    [InlineData("""{"dpi":960}""", 960.0)]
    [InlineData("""{"dpi":null}""", null)]
    [InlineData("""{}""", null)]
    public async Task Screenshot_Dpi_IsForwardedToProvider(string paramsJson, double? expectedDpi)
    {
        var png = BuildMinimalPngBytes();
        var provider = new CapturingScreenshotProvider(png);
        Agent.Use(new AgentBackend { ScreenshotProvider = provider });
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(paramsJson);
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
            Params = doc.RootElement.Clone(),
        };
        var (response, _) = await PipeTestClient.ExchangeAsync(client, request);

        Assert.True(response.Ok, response.Error?.Message);
        Assert.NotNull(provider.LastOptions);
        Assert.Equal(expectedDpi, provider.LastOptions.Dpi);
    }

    /// <summary>
    /// screenshot forwards includeObstacles to ScreenshotOptions and returns provider Obstacles in the JSON meta frame.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Capturing IScreenshotProvider returning an Obstacles entry whenever IncludeObstacles is true
    /// - Theory cases for includeObstacles true, false, null, and omitted
    ///
    /// Steps:
    /// - Handshake then send screenshot with each params JSON payload
    ///
    /// Expected:
    /// - ScreenshotOptions.IncludeObstacles matches expectedIncludeObstacles
    /// - JSON response includes obstacles when IncludeObstacles is true and omits obstacles otherwise
    /// </remarks>
    [Theory]
    [InlineData("""{"includeObstacles":true}""", true)]
    [InlineData("""{"includeObstacles":false}""", false)]
    [InlineData("""{"includeObstacles":null}""", false)]
    [InlineData("""{}""", false)]
    public async Task Screenshot_IncludeObstacles_ForwardsFlagAndSerializesObstacles(string paramsJson, bool expectedIncludeObstacles)
    {
        var png = BuildMinimalPngBytes();
        ScreenshotOptions? capturedOptions = null;
        Agent.Use(
            new AgentBackend
            {
                ScreenshotProvider = new DelegateScreenshotProvider(options =>
                {
                    capturedOptions = options;
                    return new ScreenshotCapture
                    {
                        Meta = new ScreenshotResult
                        {
                            Format = "png",
                            Width = 100,
                            Height = 80,
                            ByteLength = png.Length,
                            Obstacles = options.IncludeObstacles
                                ?
                                [
                                    new ScreenshotElementBounds
                                    {
                                        AutomationId = "LeafBtn",
                                        X = 10,
                                        Y = 12,
                                        Width = 40,
                                        Height = 20,
                                    },
                                ]
                                : null,
                        },
                        PngBytes = png,
                    };
                }),
            }
        );
        PipeTestClient.Start(_pipeName);

        await using var client = await PipeTestClient.ConnectAsync(_pipeName);
        Assert.True((await PipeTestClient.HandshakeAsync(client)).Ok);

        using var doc = JsonDocument.Parse(paramsJson);
        var request = new RequestMessage
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
            Params = doc.RootElement.Clone(),
        };
        var (response, _) = await PipeTestClient.ExchangeAsync(client, request);

        Assert.True(response.Ok, response.Error?.Message);
        Assert.NotNull(capturedOptions);
        Assert.Equal(expectedIncludeObstacles, capturedOptions.IncludeObstacles);
        var meta = response.Result!.Value.Deserialize<ScreenshotResult>(JsonMessageCodec.Options);
        Assert.NotNull(meta);
        if (expectedIncludeObstacles)
        {
            Assert.NotNull(meta.Obstacles);
            var obstacle = Assert.Single(meta.Obstacles);
            Assert.Equal("LeafBtn", obstacle.AutomationId);
        }
        else
        {
            Assert.Null(meta.Obstacles);
        }
    }

    private sealed class CapturingScreenshotProvider : IScreenshotProvider
    {
        private readonly byte[] _png;

        public CapturingScreenshotProvider(byte[] png) => _png = png;

        public ScreenshotOptions? LastOptions { get; private set; }

        public ScreenshotCapture Capture(ScreenshotOptions options)
        {
            LastOptions = options;
            return new ScreenshotCapture
            {
                Meta = new ScreenshotResult
                {
                    Format = "png",
                    Width = 16,
                    Height = 12,
                    ByteLength = _png.Length,
                },
                PngBytes = _png,
            };
        }
    }

    private sealed class DelegateScreenshotProvider(Func<ScreenshotOptions, ScreenshotCapture> capture) : IScreenshotProvider
    {
        public ScreenshotCapture Capture(ScreenshotOptions options) => capture(options);
    }

    private sealed class FixedScreenshotProvider : IScreenshotProvider
    {
        private readonly int _metaLength;
        private readonly byte[] _png;

        public FixedScreenshotProvider(int metaLength, byte[] png)
        {
            _metaLength = metaLength;
            _png = png;
        }

        public ScreenshotCapture Capture(ScreenshotOptions options) =>
            new()
            {
                Meta = new ScreenshotResult
                {
                    Format = "png",
                    Width = 16,
                    Height = 12,
                    ByteLength = _metaLength,
                },
                PngBytes = _png,
            };
    }

    private static RequestMessage ScreenshotRequest() =>
        new()
        {
            V = ProtocolVersion.Current,
            Id = "2",
            Method = ProtocolMethods.Screenshot,
        };

    private static byte[] BuildMinimalPngBytes()
    {
        // Signature plus filler. These tests check the signature, not a decoded image.
        var bytes = new byte[32];
        PngSignature.CopyTo(bytes, 0);
        return bytes;
    }

    private sealed class FakeScreenshotProvider : IScreenshotProvider
    {
        private readonly byte[] _png;

        public FakeScreenshotProvider(byte[] png) => _png = png;

        public ScreenshotCapture Capture(ScreenshotOptions options) =>
            new()
            {
                Meta = new ScreenshotResult
                {
                    Format = "png",
                    Width = 16,
                    Height = 12,
                    ByteLength = _png.Length,
                },
                PngBytes = _png,
            };
    }
}
