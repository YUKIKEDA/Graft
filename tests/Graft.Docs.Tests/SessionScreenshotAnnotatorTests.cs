using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Docs.Tests;

public sealed class SessionScreenshotAnnotatorTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    /// <summary>
    /// Selector overloads deduplicate equivalent selectors across string and Selector forms and allocate collision-free fallback ids.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty SessionScreenshotAnnotator
    /// - Selectors mixing automationId "target-1", matching string "target-1", non-AutomationId name "Save", nth 1, and distinct arrow targets
    ///
    /// Steps:
    /// - Register all five annotation kinds using both string and Selector overloads
    /// - Apply the recorded pending actions to an AnnotatedScreenshotBuilder with matching bounds
    ///
    /// Expected:
    /// - Matching selectors share target id "target-1"
    /// - Distinct non-AutomationId and nth selectors receive "target-2" and "target-3" without colliding with "target-1"
    /// - Pending actions produce all five expected annotations
    /// </remarks>
    [Fact]
    public void SelectorOverloads_DeduplicateMatchingSelectorsAndAvoidFallbackCollisions()
    {
        var annotator = new SessionScreenshotAnnotator()
            .Highlight(Selector.ByAutomationId("target-1"), spotlight: true)
            .Redact("target-1", RedactionMode.Pixelate)
            .Callout(new Selector { Name = "Save" }, "Save changes", CalloutPlacement.Top)
            .NumberedStep(new Selector { AutomationId = "target-1", Nth = 1 }, 2)
            .Arrow(Selector.ByAutomationId("target-1"), new Selector { Name = "Save" }, "Next");

        Assert.Equal(["target-1", "target-2", "target-3"], annotator.Targets.Select(t => t.Id));
        Assert.Equal("target-1", annotator.Targets[0].Selector.AutomationId);
        Assert.Equal("Save", annotator.Targets[1].Selector.Name);
        Assert.Equal(1, annotator.Targets[2].Selector.Nth);

        var shot = new Screenshot(
            "png",
            400,
            240,
            MinimalPng,
            pixelWidth: 400,
            pixelHeight: 240,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "target-1",
                    AutomationId = "target-1",
                    X = 10,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "target-2",
                    X = 110,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "target-3",
                    AutomationId = "target-1",
                    X = 210,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
            ]
        );
        var builder = new AnnotatedScreenshotBuilder(shot);
        foreach (var apply in annotator.PendingActions)
        {
            apply(builder);
        }

        var built = builder.Build();
        Assert.Equal(5, built.Annotations.Count);
        Assert.Equal("target-1", built.Annotations[0].TargetId);
        Assert.Equal("target-1", built.Annotations[1].TargetId);
        Assert.Equal("target-2", built.Annotations[2].TargetId);
        Assert.Equal("target-3", built.Annotations[3].TargetId);
        Assert.Equal("target-1", built.Annotations[4].FromTargetId);
        Assert.Equal("target-2", built.Annotations[4].ToTargetId);
    }

    /// <summary>
    /// Selector overloads reject null, empty, and Has/HasText filtered selectors with ArgumentException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Empty SessionScreenshotAnnotator
    /// - Filtered selectors using Has and HasText, an empty Selector, a Nth-only Selector, and null
    ///
    /// Steps:
    /// - Invoke Highlight, Callout, NumberedStep, Arrow (both from and to), and Redact with invalid selectors
    ///
    /// Expected:
    /// - Every invalid call throws ArgumentException (or ArgumentNullException for null)
    /// </remarks>
    [Fact]
    public void SelectorOverloads_HasFilterEmptyOrNull_ThrowsArgumentException()
    {
        var annotator = new SessionScreenshotAnnotator();
        var valid = Selector.ByAutomationId("Valid");
        Selector[] invalidSelectors =
        [
            Selector.ByAutomationId("Item").Filter(hasText: "Save"),
            Selector.ByControlType("Row").Filter(has: Selector.ByName("Edit")),
            new Selector { AutomationId = "Row", Child = Selector.ByName("Edit") },
            new Selector { AutomationId = "Row", Descendant = Selector.ByName("Edit") },
            new Selector(),
            new Selector { Nth = 0 },
        ];

        foreach (var bad in invalidSelectors)
        {
            Assert.Throws<ArgumentException>(() => annotator.Highlight(bad));
            Assert.Throws<ArgumentException>(() => annotator.Callout(bad, "Label"));
            Assert.Throws<ArgumentException>(() => annotator.NumberedStep(bad, 1));
            Assert.Throws<ArgumentException>(() => annotator.Arrow(bad, valid));
            Assert.Throws<ArgumentException>(() => annotator.Arrow(valid, bad));
            Assert.Throws<ArgumentException>(() => annotator.Redact(bad));
        }

        Assert.Throws<ArgumentNullException>(() => annotator.Highlight((Selector)null!));
        Assert.Throws<ArgumentNullException>(() => annotator.Callout((Selector)null!, "Label"));
        Assert.Throws<ArgumentNullException>(() => annotator.NumberedStep((Selector)null!, 1));
        Assert.Throws<ArgumentNullException>(() => annotator.Arrow(null!, valid));
        Assert.Throws<ArgumentNullException>(() => annotator.Arrow(valid, null!));
        Assert.Throws<ArgumentNullException>(() => annotator.Redact((Selector)null!));
        Assert.Empty(annotator.Targets);
    }

    /// <summary>
    /// WithPaddingPx accepts null, zero, and positive values and rejects negative values with ArgumentOutOfRangeException.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SessionScreenshotAnnotator instance
    ///
    /// Steps:
    /// - Call WithPaddingPx with null, 0, and 12
    /// - Call WithPaddingPx with -1 and -25
    ///
    /// Expected:
    /// - Non-negative and null values update PaddingPx
    /// - Negative values throw ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(12)]
    public void WithPaddingPx_ValidValues_SetsPadding(int? paddingPx)
    {
        var annotator = new SessionScreenshotAnnotator().WithPaddingPx(paddingPx);
        Assert.Equal(paddingPx, annotator.PaddingPx);
    }

    /// <summary>
    /// WithPaddingPx throws ArgumentOutOfRangeException for negative pixel padding values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - SessionScreenshotAnnotator instance
    /// - Theory cases -1 and -25
    ///
    /// Steps:
    /// - Call WithPaddingPx with each negative value
    ///
    /// Expected:
    /// - ArgumentOutOfRangeException is thrown
    /// </remarks>
    [Theory]
    [InlineData(-1)]
    [InlineData(-25)]
    public void WithPaddingPx_NegativeValue_ThrowsArgumentOutOfRangeException(int paddingPx)
    {
        var annotator = new SessionScreenshotAnnotator();
        Assert.Throws<ArgumentOutOfRangeException>(() => annotator.WithPaddingPx(paddingPx));
    }

    /// <summary>
    /// CaptureAnnotatedScreenshotAsync forwards PaddingPx, Background, and deduplicated Selector targets over the screenshot RPC.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - In-memory named-pipe fake agent capturing the incoming screenshot RPC params
    /// - Annotator configured with WithPaddingPx(8), WithBackground("white"), and duplicate plus non-AutomationId selectors
    ///
    /// Steps:
    /// - Call session.CaptureAnnotatedScreenshotAsync
    ///
    /// Expected:
    /// - RPC params contain paddingPx=8, background="white", and deduplicated targets ["SaveButton", "target-1"]
    /// - Returned AnnotatedScreenshot contains both annotations bound to the returned bounds
    /// </remarks>
    [Fact]
    public async Task CaptureAnnotatedScreenshotAsync_ForwardsPaddingPxBackgroundAndDeduplicatedTargets()
    {
        var pipeName = "graft-docs-annot-" + Guid.NewGuid().ToString("N");
        int? receivedPaddingPx = null;
        string? receivedBackground = null;
        List<string> receivedTargetIds = [];

        var agentTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();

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

            var shotRequest = await JsonMessageCodec.ReadRequestAsync(server);
            var bounds = new List<ScreenshotElementBounds>();
            if (shotRequest.Params is { } paramsEl)
            {
                if (paramsEl.TryGetProperty("paddingPx", out var paddingEl))
                {
                    receivedPaddingPx = paddingEl.GetInt32();
                }

                if (paramsEl.TryGetProperty("background", out var bgEl))
                {
                    receivedBackground = bgEl.GetString();
                }

                if (paramsEl.TryGetProperty("targets", out var targetsEl))
                {
                    var x = 10;
                    foreach (var target in targetsEl.EnumerateArray())
                    {
                        var id = target.GetProperty("id").GetString()!;
                        receivedTargetIds.Add(id);
                        bounds.Add(
                            new ScreenshotElementBounds
                            {
                                Id = id,
                                X = x,
                                Y = 20,
                                Width = 80,
                                Height = 30,
                            }
                        );
                        x += 100;
                    }
                }
            }

            var result = new ScreenshotResult
            {
                Format = "png",
                Width = 300,
                Height = 120,
                PixelWidth = 300,
                PixelHeight = 120,
                ByteLength = MinimalPng.Length,
                Bounds = bounds,
            };
            await JsonMessageCodec.WriteResponseAsync(
                server,
                new ResponseMessage
                {
                    V = ProtocolVersion.Current,
                    Id = shotRequest.Id,
                    Ok = true,
                    Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                }
            );
            await FrameIO.WriteAsync(server, MinimalPng);
        });

        await using var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5));
        using var process = new Process();
        var session = new GraftSession(process, connection);

        var annotated = await session.CaptureAnnotatedScreenshotAsync(a =>
            a.WithPaddingPx(8)
                .WithBackground("white")
                .Highlight(Selector.ByAutomationId("SaveButton"), spotlight: true)
                .Callout("SaveButton", "Save", CalloutPlacement.Top)
                .Redact(new Selector { Name = "ApiToken", ControlType = "Edit" }, RedactionMode.Solid)
        );

        await agentTask;

        Assert.Equal(8, receivedPaddingPx);
        Assert.Equal("white", receivedBackground);
        Assert.Equal(["SaveButton", "target-1"], receivedTargetIds);
        Assert.Equal("white", annotated.Background);
        Assert.Equal(3, annotated.Annotations.Count);
        Assert.Equal(2, annotated.Bounds.Count);
    }

    /// <summary>
    /// CaptureAnnotatedScreenshotAsync forwards WithDpi alongside WithPaddingPx, WithBackground, and Selector overloads.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - In-memory named-pipe fake agent recording incoming screenshot RPC params and echoing dpiX/dpiY
    /// - Annotator configured with WithPaddingPx(6), WithBackground("white"), WithDpi(144.0), and Selector overloads
    ///
    /// Steps:
    /// - Call session.CaptureAnnotatedScreenshotAsync
    /// - Build sidecar metadata from the returned AnnotatedScreenshot
    ///
    /// Expected:
    /// - RPC params contain paddingPx=6, background="white", dpi=144.0, and deduplicated targets ["SaveButton", "target-1"]
    /// - Returned AnnotatedScreenshot and ToSidecar() preserve DpiX=144.0 and DpiY=144.0
    /// </remarks>
    [Fact]
    public async Task CaptureAnnotatedScreenshotAsync_ForwardsWithDpiAlongsidePaddingPxAndSelectorOverloads()
    {
        var pipeName = "graft-docs-annot-dpi-" + Guid.NewGuid().ToString("N");
        int? receivedPaddingPx = null;
        string? receivedBackground = null;
        double? receivedDpi = null;
        List<string> receivedTargetIds = [];

        var agentTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();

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

            var shotRequest = await JsonMessageCodec.ReadRequestAsync(server);
            var bounds = new List<ScreenshotElementBounds>();
            if (shotRequest.Params is { } paramsEl)
            {
                if (paramsEl.TryGetProperty("paddingPx", out var paddingEl))
                {
                    receivedPaddingPx = paddingEl.GetInt32();
                }

                if (paramsEl.TryGetProperty("background", out var bgEl))
                {
                    receivedBackground = bgEl.GetString();
                }

                if (paramsEl.TryGetProperty("dpi", out var dpiEl))
                {
                    receivedDpi = dpiEl.GetDouble();
                }

                if (paramsEl.TryGetProperty("targets", out var targetsEl))
                {
                    var x = 10;
                    foreach (var target in targetsEl.EnumerateArray())
                    {
                        var id = target.GetProperty("id").GetString()!;
                        receivedTargetIds.Add(id);
                        bounds.Add(
                            new ScreenshotElementBounds
                            {
                                Id = id,
                                X = x,
                                Y = 20,
                                Width = 80,
                                Height = 30,
                            }
                        );
                        x += 100;
                    }
                }
            }

            var result = new ScreenshotResult
            {
                Format = "png",
                Width = 300,
                Height = 120,
                PixelWidth = 300,
                PixelHeight = 120,
                DpiX = receivedDpi,
                DpiY = receivedDpi,
                ByteLength = MinimalPng.Length,
                Bounds = bounds,
            };
            await JsonMessageCodec.WriteResponseAsync(
                server,
                new ResponseMessage
                {
                    V = ProtocolVersion.Current,
                    Id = shotRequest.Id,
                    Ok = true,
                    Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                }
            );
            await FrameIO.WriteAsync(server, MinimalPng);
        });

        await using var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5));
        using var process = new Process();
        var session = new GraftSession(process, connection);

        var annotated = await session.CaptureAnnotatedScreenshotAsync(a =>
            a.WithPaddingPx(6)
                .WithBackground("white")
                .WithDpi(144.0)
                .Highlight(Selector.ByAutomationId("SaveButton"), spotlight: true)
                .Callout(new Selector { Name = "Submit", ControlType = "Button" }, "Submit form", CalloutPlacement.Bottom)
        );

        await agentTask;

        Assert.Equal(6, receivedPaddingPx);
        Assert.Equal("white", receivedBackground);
        Assert.Equal(144.0, receivedDpi);
        Assert.Equal(["SaveButton", "target-1"], receivedTargetIds);
        Assert.Equal(144.0, annotated.Screenshot.DpiX);
        Assert.Equal(144.0, annotated.Screenshot.DpiY);
        var sidecar = annotated.ToSidecar();
        Assert.Equal(144.0, sidecar.Image.DpiX);
        Assert.Equal(144.0, sidecar.Image.DpiY);
    }

    /// <summary>
    /// CaptureTarget and HighlightOptions overloads register deduplicated union selectors, skip wire targets for explicit rects,
    /// and fail fast on invalid selectors, empty unions, invalid rects, or invalid highlight options.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh SessionScreenshotAnnotator
    /// - Valid CaptureTarget instances covering FromAutomationId, FromSelector, Union(string[]), Union(IReadOnlyList&lt;Selector&gt;), and FromRect
    /// - Invalid inputs covering Has/HasText filters, empty unions, negative/zero rects, default CaptureTarget, and invalid HighlightOptions
    ///
    /// Steps:
    /// - Configure all five annotation types using CaptureTarget and HighlightOptions and apply pending actions onto an AnnotatedScreenshotBuilder
    /// - Exercise invalid factory and annotator calls expecting ArgumentException or ArgumentOutOfRangeException
    ///
    /// Expected:
    /// - Duplicate selectors across single and union targets share one wire target entry and FromRect registers zero wire targets
    /// - Built AnnotatedScreenshot preserves TargetIds, Rect, FromTargetIds, ToRect, BorderPlacement, and BorderOffsetPx
    /// - Every invalid call throws immediately without adding targets
    /// </remarks>
    [Fact]
    public void CaptureTargetAndHighlightOptions_DeduplicateRegisterAndValidateEagerly()
    {
        var rect = new ScreenshotRect(15, 25, 60, 30);
        var annotator = new SessionScreenshotAnnotator()
            .Highlight("FieldA", new HighlightOptions(Spotlight: true, BorderPlacement: HighlightBorderPlacement.Outside, BorderOffsetPx: 4))
            .Highlight(
                CaptureTarget.Union("FieldA", "FieldB"),
                new HighlightOptions(BorderPlacement: HighlightBorderPlacement.Inside, BorderOffsetPx: 2)
            )
            .Callout(CaptureTarget.Union([Selector.ByAutomationId("FieldB"), Selector.ByName("Submit")]), "Group", CalloutPlacement.Bottom)
            .NumberedStep(CaptureTarget.FromRect(rect), 1)
            .Arrow(CaptureTarget.FromSelector(Selector.ByName("Submit")), CaptureTarget.FromRect(rect), "To area")
            .Redact(CaptureTarget.FromRect(new ScreenshotRect(5, 5, 20, 15)), RedactionMode.Pixelate);

        Assert.Equal(["FieldA", "FieldB", "target-2"], annotator.Targets.Select(t => t.Id));

        var shot = new Screenshot(
            "png",
            400,
            240,
            MinimalPng,
            pixelWidth: 400,
            pixelHeight: 240,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "FieldA",
                    AutomationId = "FieldA",
                    X = 10,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "FieldB",
                    AutomationId = "FieldB",
                    X = 110,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
                new ScreenshotElementBounds
                {
                    Id = "target-2",
                    X = 210,
                    Y = 10,
                    Width = 80,
                    Height = 30,
                },
            ]
        );
        var builder = new AnnotatedScreenshotBuilder(shot);
        foreach (var apply in annotator.PendingActions)
        {
            apply(builder);
        }

        var built = builder.Build();
        Assert.Equal(6, built.Annotations.Count);
        Assert.Equal(HighlightBorderPlacement.Outside, built.Annotations[0].BorderPlacement);
        Assert.Equal(4, built.Annotations[0].BorderOffsetPx);
        Assert.Equal(["FieldA", "FieldB"], built.Annotations[1].TargetIds);
        Assert.Equal(HighlightBorderPlacement.Inside, built.Annotations[1].BorderPlacement);
        Assert.Equal(["FieldB", "target-2"], built.Annotations[2].TargetIds);
        Assert.Equal(rect, built.Annotations[3].Rect);
        Assert.Equal("target-2", built.Annotations[4].FromTargetId);
        Assert.Equal(rect, built.Annotations[4].ToRect);
        Assert.Equal(new ScreenshotRect(5, 5, 20, 15), built.Annotations[5].Rect);

        var rectOnly = new SessionScreenshotAnnotator().Highlight(CaptureTarget.FromRect(rect));
        Assert.Empty(rectOnly.Targets);

        var badAnnotator = new SessionScreenshotAnnotator();
        Assert.Throws<ArgumentException>(() => CaptureTarget.Union());
        Assert.Throws<ArgumentException>(() => CaptureTarget.Union(Array.Empty<Selector>()));
        Assert.Throws<ArgumentException>(() => CaptureTarget.Union([Selector.ByAutomationId("A").Filter(hasText: "x")]));
        Assert.Throws<ArgumentException>(() => CaptureTarget.FromSelector(Selector.ByControlType("Row").Filter(has: Selector.ByName("Edit"))));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureTarget.FromRect(new ScreenshotRect(-1, 0, 10, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureTarget.FromRect(new ScreenshotRect(0, 0, 10, 0)));
        Assert.Throws<ArgumentException>(() => badAnnotator.Highlight(default(CaptureTarget)));
        Assert.Throws<ArgumentException>(() => badAnnotator.Arrow(default(CaptureTarget), CaptureTarget.FromRect(rect)));
        Assert.Throws<ArgumentOutOfRangeException>(() => badAnnotator.Highlight("FieldA", new HighlightOptions(BorderOffsetPx: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            badAnnotator.Highlight(CaptureTarget.FromRect(rect), new HighlightOptions(BorderPlacement: (HighlightBorderPlacement)99))
        );
        Assert.Empty(badAnnotator.Targets);
        Assert.True(new SessionScreenshotAnnotator().Callout(CaptureTarget.FromRect(rect), "Area").ResolveIncludeObstacles());
        Assert.True(new SessionScreenshotAnnotator().NumberedStep(CaptureTarget.FromRect(rect), 1).ResolveIncludeObstacles());
    }

    /// <summary>
    /// SessionScreenshotAnnotator defaults includeObstacles to true for callout/badge, false for highlight-only, and forwards WithAutoObstacles, WithLayoutMode, and Avoid.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh SessionScreenshotAnnotator instances testing highlight-only, callout, badge, WithAutoObstacles, WithLayoutMode, and Avoid overloads
    /// - In-memory named-pipe fake agent recording includeObstacles and targets on screenshot requests
    ///
    /// Steps:
    /// - Inspect ResolveIncludeObstacles across highlight-only, callout, badge, and explicit WithAutoObstacles overrides
    /// - Validate argument guards on WithLayoutMode and Avoid
    /// - Run CaptureAnnotatedScreenshotAsync with Callout, Avoid(automationId), Avoid(Selector), Avoid(ScreenshotRect), and WithLayoutMode(BestEffort)
    ///
    /// Expected:
    /// - IncludeObstacles defaults to false for highlight-only and true for callout or badge, overridden by WithAutoObstacles
    /// - Wire screenshot RPC receives includeObstacles=true and deduplicated targets including Avoid selectors
    /// - Resulting AnnotatedScreenshot carries BestEffort layout mode and all three explicit AvoidObstacles
    /// </remarks>
    [Fact]
    public async Task SessionScreenshotAnnotator_AutoObstaclesLayoutModeAndAvoid_WireContractMatchesSpec()
    {
        var highlightOnly = new SessionScreenshotAnnotator().Highlight("Btn");
        Assert.False(highlightOnly.ResolveIncludeObstacles());
        Assert.True(highlightOnly.WithAutoObstacles(true).ResolveIncludeObstacles());

        var withCallout = new SessionScreenshotAnnotator().Callout("Btn", "Click");
        Assert.True(withCallout.ResolveIncludeObstacles());
        Assert.False(withCallout.WithAutoObstacles(false).ResolveIncludeObstacles());

        var withBadge = new SessionScreenshotAnnotator().NumberedStep("Btn", 1);
        Assert.True(withBadge.ResolveIncludeObstacles());

        Assert.Throws<ArgumentOutOfRangeException>(() => new SessionScreenshotAnnotator().WithLayoutMode((AnnotationLayoutMode)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SessionScreenshotAnnotator().Avoid(new ScreenshotRect(-1, 0, 10, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SessionScreenshotAnnotator().Avoid(new ScreenshotRect(0, 0, 0, 10)));
        Assert.Throws<ArgumentException>(() => new SessionScreenshotAnnotator().Avoid(Selector.ByAutomationId("X").Filter(hasText: "Y")));

        var pipeName = "graft-docs-annot-avoid-" + Guid.NewGuid().ToString("N");
        bool? receivedIncludeObstacles = null;
        List<string> receivedTargetIds = [];

        var agentTask = Task.Run(async () =>
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await server.WaitForConnectionAsync();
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

            var req = await JsonMessageCodec.ReadRequestAsync(server);
            var bounds = new List<ScreenshotElementBounds>();
            if (req.Params is { } p)
            {
                if (p.TryGetProperty("includeObstacles", out var inc))
                {
                    receivedIncludeObstacles = inc.GetBoolean();
                }

                if (p.TryGetProperty("targets", out var targets))
                {
                    var x = 10;
                    foreach (var t in targets.EnumerateArray())
                    {
                        var id = t.GetProperty("id").GetString()!;
                        receivedTargetIds.Add(id);
                        bounds.Add(
                            new ScreenshotElementBounds
                            {
                                Id = id,
                                X = x,
                                Y = 20,
                                Width = 60,
                                Height = 24,
                            }
                        );
                        x += 80;
                    }
                }
            }

            var result = new ScreenshotResult
            {
                Format = "png",
                Width = 400,
                Height = 200,
                PixelWidth = 400,
                PixelHeight = 200,
                ByteLength = MinimalPng.Length,
                Bounds = bounds,
                Obstacles =
                [
                    new ScreenshotElementBounds
                    {
                        AutomationId = "OtherLeaf",
                        X = 300,
                        Y = 150,
                        Width = 50,
                        Height = 20,
                    },
                ],
            };
            await JsonMessageCodec.WriteResponseAsync(
                server,
                new ResponseMessage
                {
                    V = ProtocolVersion.Current,
                    Id = req.Id,
                    Ok = true,
                    Result = JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options),
                }
            );
            await FrameIO.WriteAsync(server, MinimalPng);
        });

        await using var connection = await AgentConnection.ConnectAsync(pipeName, "test-token", TimeSpan.FromSeconds(5));
        using var process = new Process();
        var session = new GraftSession(process, connection);

        var annotated = await session.CaptureAnnotatedScreenshotAsync(a =>
            a.WithLayoutMode(AnnotationLayoutMode.BestEffort)
                .Callout("SaveButton", "Save")
                .Avoid("HeaderBanner")
                .Avoid(Selector.ByName("StatusText"))
                .Avoid(new ScreenshotRect(5, 5, 40, 20))
        );

        await agentTask;

        Assert.True(receivedIncludeObstacles);
        Assert.Equal(["SaveButton", "HeaderBanner", "target-2"], receivedTargetIds);
        Assert.Equal(AnnotationLayoutMode.BestEffort, annotated.LayoutMode);
        Assert.Equal(3, annotated.AvoidObstacles.Count);
        Assert.Single(annotated.Screenshot.Obstacles);
    }

    /// <summary>
    /// Badge(CaptureTarget, string, AnnotationStyle?) supports single, union, and pixel-rect targets with optional style and enables automatic obstacle capture.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fresh SessionScreenshotAnnotator instances
    /// - Screenshot bounds for "single", "u1", and "u2" on a 400x240 image
    ///
    /// Steps:
    /// - Call Badge with CaptureTarget.FromAutomationId, CaptureTarget.Union, and CaptureTarget.FromRect (with and without AnnotationStyle)
    /// - Inspect ResolveIncludeObstacles() and apply PendingActions to an AnnotatedScreenshotBuilder
    /// - Call Badge with an empty label, a label containing a control character, and an uninitialized CaptureTarget
    ///
    /// Expected:
    /// - ResolveIncludeObstacles() returns true when only Badge(CaptureTarget, ...) is configured
    /// - Built annotations preserve TargetId, TargetIds, Rect, Label, and Style
    /// - Invalid label and uninitialized CaptureTarget throw ArgumentException without registering targets
    /// </remarks>
    [Fact]
    public void Badge_CaptureTargetOverloads_SupportsSingleUnionRectStyleAndSetsAutoObstacles()
    {
        var customStyle = new AnnotationStyle
        {
            FillColor = "#112233",
            TextColor = "#FFFFFF",
            StrokeWidth = 2.0,
        };
        var explicitRect = new ScreenshotRect(20, 30, 80, 40);

        var annotator = new SessionScreenshotAnnotator()
            .Badge(CaptureTarget.FromAutomationId("single"), "1-a")
            .Badge(CaptureTarget.Union("u1", "u2"), "2-b", customStyle)
            .Badge(CaptureTarget.FromRect(explicitRect), "3-c", customStyle);

        Assert.True(annotator.ResolveIncludeObstacles());
        Assert.Equal(["single", "u1", "u2"], annotator.Targets.Select(t => t.Id));

        var shot = new Screenshot(
            "png",
            400,
            240,
            MinimalPng,
            pixelWidth: 400,
            pixelHeight: 240,
            dpiX: 96,
            dpiY: 96,
            bounds:
            [
                new ScreenshotElementBounds
                {
                    Id = "single",
                    AutomationId = "single",
                    X = 10,
                    Y = 10,
                    Width = 50,
                    Height = 24,
                },
                new ScreenshotElementBounds
                {
                    Id = "u1",
                    AutomationId = "u1",
                    X = 120,
                    Y = 20,
                    Width = 40,
                    Height = 20,
                },
                new ScreenshotElementBounds
                {
                    Id = "u2",
                    AutomationId = "u2",
                    X = 170,
                    Y = 25,
                    Width = 40,
                    Height = 20,
                },
            ]
        );
        var builder = new AnnotatedScreenshotBuilder(shot);
        foreach (var apply in annotator.PendingActions)
        {
            apply(builder);
        }

        var built = builder.Build();
        Assert.Equal(3, built.Annotations.Count);

        Assert.Equal(AnnotationSpec.BadgeType, built.Annotations[0].Type);
        Assert.Equal("single", built.Annotations[0].TargetId);
        Assert.Equal("1-a", built.Annotations[0].Label);
        Assert.Null(built.Annotations[0].Style);

        Assert.Equal(AnnotationSpec.BadgeType, built.Annotations[1].Type);
        Assert.Equal(["u1", "u2"], built.Annotations[1].TargetIds);
        Assert.Equal("2-b", built.Annotations[1].Label);
        Assert.Equal("#112233", built.Annotations[1].Style?.FillColor);

        Assert.Equal(AnnotationSpec.BadgeType, built.Annotations[2].Type);
        Assert.Equal(explicitRect, built.Annotations[2].Rect);
        Assert.Equal("3-c", built.Annotations[2].Label);
        Assert.Equal("#FFFFFF", built.Annotations[2].Style?.TextColor);

        var guardAnnotator = new SessionScreenshotAnnotator();
        Assert.Throws<ArgumentException>(() => guardAnnotator.Badge(CaptureTarget.FromAutomationId("single"), string.Empty));
        Assert.Throws<ArgumentException>(() => guardAnnotator.Badge(CaptureTarget.FromAutomationId("single"), "bad\u0001label"));
        Assert.Throws<ArgumentException>(() => guardAnnotator.Badge(default(CaptureTarget), "1-a"));
        Assert.Empty(guardAnnotator.Targets);
    }
}
