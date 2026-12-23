using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Unit and WPF STA tests for <see cref="HighlightAdorner"/> and <see cref="WpfElementHighlighter"/>.
/// </summary>
public sealed class WpfElementHighlighterTests
{
    /// <summary>
    /// ParseColor returns DefaultColor for null/empty/whitespace strings and parses valid hex, named, and scRGB colors.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Valid color inputs including null, empty, whitespace, #RRGGBB, #AARRGGBB, named color, and scRGB syntax
    ///
    /// Steps:
    /// - Call WpfElementHighlighter.ParseColor for each input
    ///
    /// Expected:
    /// - Returned Color matches the expected RGBA components
    /// </remarks>
    [Theory]
    [InlineData(null, 255, 255, 59, 48)]
    [InlineData("", 255, 255, 59, 48)]
    [InlineData("   ", 255, 255, 59, 48)]
    [InlineData("#00FF00", 255, 0, 255, 0)]
    [InlineData("#80112233", 128, 0x11, 0x22, 0x33)]
    [InlineData("DodgerBlue", 255, 30, 144, 255)]
    public void ParseColor_ValidInputs_ReturnsExpectedColor(string? input, byte a, byte r, byte g, byte b)
    {
        var parsed = WpfElementHighlighter.ParseColor(input);

        Assert.Equal(Color.FromArgb(a, r, g, b), parsed);
    }

    /// <summary>
    /// ParseColor parses valid scRGB color strings without throwing.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A valid 4-component scRGB color string
    ///
    /// Steps:
    /// - Call WpfElementHighlighter.ParseColor with "sc#1, 0, 0.5, 0.25"
    ///
    /// Expected:
    /// - Returned Color has expected scRGB channel values
    /// </remarks>
    [Fact]
    public void ParseColor_ValidScRgb_ReturnsExpectedColor()
    {
        var parsed = WpfElementHighlighter.ParseColor("sc#1, 0, 0.5, 0.25");

        Assert.Equal(1.0f, parsed.ScA, 3);
        Assert.Equal(0.0f, parsed.ScR, 3);
        Assert.Equal(0.5f, parsed.ScG, 3);
        Assert.Equal(0.25f, parsed.ScB, 3);
    }

    /// <summary>
    /// ParseColor throws ElementActionException with action.failed for malformed hex, unknown names, and truncated scRGB strings.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Invalid color inputs including "not-a-color", "#12345", and "sc#1,2"
    ///
    /// Steps:
    /// - Call WpfElementHighlighter.ParseColor for each input
    ///
    /// Expected:
    /// - Every input throws ElementActionException with GraftErrorCodes.ActionFailed
    /// </remarks>
    [Theory]
    [InlineData("not-a-color")]
    [InlineData("#12345")]
    [InlineData("sc#1,2")]
    public void ParseColor_InvalidInputs_ThrowsElementActionFailed(string input)
    {
        var ex = Assert.Throws<ElementActionException>(() => WpfElementHighlighter.ParseColor(input));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// Highlight rejects negative durationMs before touching the WPF dispatcher.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A WpfElementHighlighter backed by a throwing resolver stub
    ///
    /// Steps:
    /// - Call Highlight with durationMs=-1
    ///
    /// Expected:
    /// - Throws ElementActionException with GraftErrorCodes.ActionFailed without calling the resolver
    /// </remarks>
    [Fact]
    public void Highlight_NegativeDuration_ThrowsElementActionFailed()
    {
        var highlighter = new WpfElementHighlighter(new ThrowingResolver());

        var ex = Assert.Throws<ElementActionException>(() => highlighter.Highlight(new ElementSelector { AutomationId = "Btn" }, -1, "x", null));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    internal static void Exercise(Window ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(ownerWindow);

        ExerciseAttachClearAndHitTestPassThrough();
        ExerciseBadgePlacementAndEdgeClamping();
        ExerciseRtlBadgeIsNotMirrored();
        ExerciseScreenshotShowsOverlayUntilCleared();
        ExerciseTimerExpiry();
        ExerciseWindowClosedAndUnloadedCleanup();
        ExerciseDisconnectStopAndResetCleanup(ownerWindow);
    }

    private static void ExerciseAttachClearAndHitTestPassThrough()
    {
        var (window, canvas, button) = CreateCanvasWindow("HighlightAttachTest", width: 320, height: 220, buttonLeft: 60, buttonTop: 60);
        try
        {
            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "TargetBtn"));
            var selector = new ElementSelector { AutomationId = "TargetBtn" };

            highlighter.Highlight(selector, durationMs: 0, label: "Save", color: "#0000FF");
            Assert.Equal(1, highlighter.ActiveCount);

            var layer = AdornerLayer.GetAdornerLayer(button)!;
            var adorners = layer.GetAdorners(button);
            Assert.NotNull(adorners);
            Assert.Contains(adorners, a => a is HighlightAdorner);

            // Point hit-test must pass straight through HighlightAdorner to the button.
            var centerInWindow = button.TransformToAncestor(window).Transform(new Point(button.ActualWidth / 2.0, button.ActualHeight / 2.0));
            var pointHit = VisualTreeHelper.HitTest(window, centerInWindow);
            Assert.NotNull(pointHit?.VisualHit);
            Assert.False(pointHit.VisualHit is HighlightAdorner, "Point hit-test must ignore HighlightAdorner.");
            Assert.True(WpfActionabilityChecker.IsSameOrDescendant(pointHit.VisualHit, button));

            // Geometry hit-test must also skip HighlightAdorner.
            var hitGeometry = new RectangleGeometry(new Rect(centerInWindow.X - 2, centerInWindow.Y - 2, 4, 4));
            var sawAdorner = false;
            VisualTreeHelper.HitTest(
                window,
                null,
                result =>
                {
                    if (result.VisualHit is HighlightAdorner)
                    {
                        sawAdorner = true;
                    }

                    return HitTestResultBehavior.Continue;
                },
                new GeometryHitTestParameters(hitGeometry)
            );
            Assert.False(sawAdorner, "Geometry hit-test must ignore HighlightAdorner.");

            // DetectOccluder and WaitForStable(checkOcclusion: true) must succeed while highlighted.
            Assert.Null(WpfActionabilityChecker.DetectOccluder(button, "TargetBtn"));
            var checker = new WpfActionabilityChecker(new FixedResolver(button, "TargetBtn"));
            checker.WaitForStable(
                selector,
                new ActionabilityCheckOptions
                {
                    CheckStability = false,
                    CheckOcclusion = true,
                    TimeoutMs = 500,
                }
            );

            // Highlighting a second element replaces the first overlay.
            var second = new Button
            {
                Width = 80,
                Height = 28,
                Content = "Two",
            };
            Canvas.SetLeft(second, 180);
            Canvas.SetTop(second, 60);
            canvas.Children.Add(second);
            window.UpdateLayout();
            var secondHighlighter = highlighter;
            var multiResolver = new DictionaryResolver(new Dictionary<string, object> { ["TargetBtn"] = button, ["SecondBtn"] = second });
            secondHighlighter.ClearHighlight();
            Assert.Equal(0, secondHighlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(button) ?? []);

            var pairHighlighter = new WpfElementHighlighter(multiResolver);
            pairHighlighter.Highlight(selector, durationMs: 0, label: "One", color: "#00FF00");
            pairHighlighter.Highlight(new ElementSelector { AutomationId = "SecondBtn" }, durationMs: 0, label: "Two", color: "#0000FF");
            Assert.Equal(1, pairHighlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(button) ?? []);
            Assert.Single((layer.GetAdorners(second) ?? []).OfType<HighlightAdorner>());

            pairHighlighter.ClearHighlight();
            Assert.Equal(0, pairHighlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(second) ?? []);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseBadgePlacementAndEdgeClamping()
    {
        var (window, canvas, button) = CreateCanvasWindow("HighlightBadgeTest", width: 320, height: 220, buttonLeft: 60, buttonTop: 60);
        try
        {
            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "BadgeBtn"));
            var selector = new ElementSelector { AutomationId = "BadgeBtn" };
            var before = RenderToPixels(window);

            highlighter.Highlight(selector, durationMs: 0, label: "Save", color: "#0000FF");
            var after = RenderToPixels(window);
            var dpi = VisualTreeHelper.GetDpi(window);
            var btnOrigin = button.TransformToAncestor(window).Transform(new Point(0, 0));
            var bx = (int)Math.Round(btnOrigin.X * dpi.DpiScaleX);
            var by = (int)Math.Round(btnOrigin.Y * dpi.DpiScaleY);

            var aboveChanged = CountBlueBadgePixels(after, before, bx - 5, by - 35, bx + 90, by - 1);
            Assert.True(aboveChanged > 20, $"Expected caption badge pixels above the button, found {aboveChanged}.");

            var interiorTopLeftBadge = CountSolidColorPixels(after, bx + 6, by + 6, bx + 35, by + 16, r: 0, g: 0, b: 255);
            Assert.Equal(0, interiorTopLeftBadge);

            highlighter.ClearHighlight();

            // When the element touches the top edge of the AdornerLayer, clamp the badge inside the top edge.
            Canvas.SetTop(button, 0);
            window.UpdateLayout();
            var beforeTop = RenderToPixels(window);
            highlighter.Highlight(selector, durationMs: 0, label: "Top", color: "#0000FF");
            var afterTop = RenderToPixels(window);
            var topOrigin = button.TransformToAncestor(window).Transform(new Point(0, 0));
            var tx = (int)Math.Round(topOrigin.X * dpi.DpiScaleX);
            var ty = (int)Math.Round(topOrigin.Y * dpi.DpiScaleY);

            var insideTopChanged = CountBlueBadgePixels(afterTop, beforeTop, tx + 2, ty + 2, tx + 60, ty + 22);
            Assert.True(insideTopChanged > 20, $"Expected clamped caption badge inside top edge, found {insideTopChanged}.");
            highlighter.ClearHighlight();

            // When near the right edge, keep the badge horizontally within AdornerLayer bounds.
            Canvas.SetLeft(button, 270);
            Canvas.SetTop(button, 60);
            button.Width = 40;
            window.UpdateLayout();
            var beforeRight = RenderToPixels(window);
            highlighter.Highlight(selector, durationMs: 0, label: "WideLabel", color: "#0000FF");
            var afterRight = RenderToPixels(window);
            var rightOrigin = button.TransformToAncestor(window).Transform(new Point(0, 0));
            var rx = (int)Math.Round(rightOrigin.X * dpi.DpiScaleX);
            var ry = (int)Math.Round(rightOrigin.Y * dpi.DpiScaleY);
            var clampedLeftOfButton = CountBlueBadgePixels(afterRight, beforeRight, rx - 70, ry - 35, rx - 1, ry - 1);
            Assert.True(clampedLeftOfButton > 20, $"Expected right-edge clamped badge extending left of button, found {clampedLeftOfButton}.");
            highlighter.ClearHighlight();
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseRtlBadgeIsNotMirrored()
    {
        var ltr = CaptureGlyphOrientation(windowFlowDirection: FlowDirection.LeftToRight, containerFlowDirection: FlowDirection.LeftToRight);
        var rtlContainer = CaptureGlyphOrientation(windowFlowDirection: FlowDirection.LeftToRight, containerFlowDirection: FlowDirection.RightToLeft);
        var rtlWindow = CaptureGlyphOrientation(windowFlowDirection: FlowDirection.RightToLeft, containerFlowDirection: FlowDirection.RightToLeft);

        // An un-mirrored uppercase "F" keeps its full vertical stem on the left edge and only bar ends on the right edge.
        AssertUprightF("LTR", ltr);
        AssertUprightF("RTL container", rtlContainer);
        AssertUprightF("RTL window", rtlWindow);
    }

    private static void AssertUprightF(string label, (int Width, int Height, int LeftColInk, int RightColInk, string Diag) glyph)
    {
        Assert.True(glyph.Width >= 4 && glyph.Height >= 8, $"{label}: expected readable 'F' glyph, got {glyph.Width}x{glyph.Height} ({glyph.Diag}).");
        Assert.True(
            glyph.LeftColInk >= glyph.Height - 1 && glyph.RightColInk <= glyph.Height / 2,
            $"{label}: glyph 'F' appears mirrored (leftColInk={glyph.LeftColInk}, rightColInk={glyph.RightColInk}, height={glyph.Height}, {glyph.Diag})."
        );
    }

    private static (int Width, int Height, int LeftColInk, int RightColInk, string Diag) CaptureGlyphOrientation(
        FlowDirection windowFlowDirection,
        FlowDirection containerFlowDirection
    )
    {
        var (window, canvas, button) = CreateCanvasWindow(
            $"Highlight{windowFlowDirection}_{containerFlowDirection}Test",
            width: 300,
            height: 200,
            buttonLeft: 80,
            buttonTop: 60,
            flowDirection: windowFlowDirection
        );
        canvas.FlowDirection = containerFlowDirection;
        window.UpdateLayout();
        try
        {
            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "RtlBtn"));
            var before = RenderToPixels(window);
            highlighter.Highlight(new ElementSelector { AutomationId = "RtlBtn" }, durationMs: 0, label: "F", color: "#0000FF");
            var layer = AdornerLayer.GetAdornerLayer(button)!;
            var adorner = layer.GetAdorners(button)!.OfType<HighlightAdorner>().Single();
            var toWindow =
                adorner.TransformToAncestor(window).Transform(new Point(1, 0)) - adorner.TransformToAncestor(window).Transform(new Point(0, 0));
            var diag =
                $"winFD={window.FlowDirection} layerFD={layer.FlowDirection} btnFD={button.FlowDirection} adFD={adorner.FlowDirection} toWinX={toWindow.X:0.##}";
            var after = RenderToPixels(window);
            highlighter.ClearHighlight();

            var dpi = VisualTreeHelper.GetDpi(window);
            var buttonTopLeftInWindow = button.TransformToAncestor(window).Transform(new Point(0, 0));
            var buttonTopRightInWindow = button.TransformToAncestor(window).Transform(new Point(button.ActualWidth, 0));
            var minX = Math.Max(0, (int)Math.Floor(Math.Min(buttonTopLeftInWindow.X, buttonTopRightInWindow.X) * dpi.DpiScaleX) - 30);
            var maxX = Math.Min(after.Width, (int)Math.Ceiling(Math.Max(buttonTopLeftInWindow.X, buttonTopRightInWindow.X) * dpi.DpiScaleX) + 30);
            var minY = Math.Max(0, (int)Math.Floor(buttonTopLeftInWindow.Y * dpi.DpiScaleY) - 40);

            // Skip the protruding top border stroke right at buttonTop so only the caption badge is cropped.
            var maxY = Math.Min(after.Height, (int)Math.Floor(buttonTopLeftInWindow.Y * dpi.DpiScaleY) - 3);

            var badgeLeft = int.MaxValue;
            var badgeRight = -1;
            var badgeTop = int.MaxValue;
            var badgeBottom = -1;
            for (var y = minY; y < maxY; y++)
            {
                for (var x = minX; x < maxX; x++)
                {
                    if (IsBadgePixel(after, before, x, y))
                    {
                        badgeLeft = Math.Min(badgeLeft, x);
                        badgeRight = Math.Max(badgeRight, x);
                        badgeTop = Math.Min(badgeTop, y);
                        badgeBottom = Math.Max(badgeBottom, y);
                    }
                }
            }

            Assert.True(badgeRight >= badgeLeft && badgeBottom >= badgeTop, $"Expected caption badge pixels above button ({diag}).");

            // Exclude the outer badge corner pixels and crop strictly to the bright white glyph pixels inside the blue badge.
            var glyphLeft = int.MaxValue;
            var glyphRight = -1;
            var glyphTop = int.MaxValue;
            var glyphBottom = -1;
            for (var y = badgeTop + 3; y <= badgeBottom - 3; y++)
            {
                for (var x = badgeLeft + 3; x <= badgeRight - 3; x++)
                {
                    var idx = ((y * after.Width) + x) * 4;
                    if (after.Pixels[idx + 2] > 100 && after.Pixels[idx + 1] > 100)
                    {
                        glyphLeft = Math.Min(glyphLeft, x);
                        glyphRight = Math.Max(glyphRight, x);
                        glyphTop = Math.Min(glyphTop, y);
                        glyphBottom = Math.Max(glyphBottom, y);
                    }
                }
            }

            Assert.True(glyphRight >= glyphLeft && glyphBottom >= glyphTop, $"Expected white glyph pixels inside badge ({diag}).");

            var leftColInk = 0;
            var rightColInk = 0;
            for (var y = glyphTop; y <= glyphBottom; y++)
            {
                var leftIdx = ((y * after.Width) + glyphLeft) * 4;
                if (after.Pixels[leftIdx + 2] > 100 && after.Pixels[leftIdx + 1] > 100)
                {
                    leftColInk++;
                }

                var rightIdx = ((y * after.Width) + glyphRight) * 4;
                if (after.Pixels[rightIdx + 2] > 100 && after.Pixels[rightIdx + 1] > 100)
                {
                    rightColInk++;
                }
            }

            return (glyphRight - glyphLeft + 1, glyphBottom - glyphTop + 1, leftColInk, rightColInk, diag);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseScreenshotShowsOverlayUntilCleared()
    {
        var (window, _, button) = CreateCanvasWindow("HighlightScreenshotTest", width: 260, height: 180, buttonLeft: 60, buttonTop: 60);
        var windows = new WpfWindowHost();
        var originalId = windows.ListWindows().Windows[0].WindowId;
        try
        {
            var hostId = windows.ListWindows().Windows.Single(w => w.Title == window.Title).WindowId;
            windows.SwitchWindow(hostId);

            var provider = new WpfScreenshotProvider(windows);
            var baseline = provider.Capture(ScreenshotOptions.Default);

            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "ShotBtn"));
            highlighter.Highlight(new ElementSelector { AutomationId = "ShotBtn" }, durationMs: 0, label: "Shot", color: "#0000FF");
            var withOverlay = provider.Capture(ScreenshotOptions.Default);
            Assert.False(baseline.PngBytes.AsSpan().SequenceEqual(withOverlay.PngBytes), "Screenshot must include active highlight overlay.");

            highlighter.ClearHighlight();
            var afterClear = provider.Capture(ScreenshotOptions.Default);
            Assert.True(baseline.PngBytes.AsSpan().SequenceEqual(afterClear.PngBytes), "Screenshot after ClearHighlight must match baseline.");
        }
        finally
        {
            windows.SwitchWindow(originalId);
            window.Close();
        }
    }

    private static void ExerciseTimerExpiry()
    {
        var (window, _, button) = CreateCanvasWindow("HighlightTimerTest", width: 240, height: 160, buttonLeft: 40, buttonTop: 50);
        try
        {
            var layer = AdornerLayer.GetAdornerLayer(button)!;
            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "TimerBtn"));
            highlighter.Highlight(new ElementSelector { AutomationId = "TimerBtn" }, durationMs: 40, label: "Temp", color: "#00AA00");
            Assert.Equal(1, highlighter.ActiveCount);
            Assert.Single((layer.GetAdorners(button) ?? []).OfType<HighlightAdorner>());

            WpfDispatch.Delay(window.Dispatcher, TimeSpan.FromMilliseconds(250));
            WpfDispatch.Idle(window.Dispatcher, TimeSpan.FromMilliseconds(100));

            Assert.Equal(0, highlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(button) ?? []);
        }
        finally
        {
            window.Close();
        }
    }

    private static void ExerciseWindowClosedAndUnloadedCleanup()
    {
        // Window.Closed cleanup
        var (childWindow, _, childButton) = CreateCanvasWindow("HighlightCloseTest", width: 240, height: 160, buttonLeft: 40, buttonTop: 50);
        var childLayer = AdornerLayer.GetAdornerLayer(childButton)!;
        var closeHighlighter = new WpfElementHighlighter(new FixedResolver(childButton, "CloseBtn"));
        closeHighlighter.Highlight(new ElementSelector { AutomationId = "CloseBtn" }, durationMs: 0, label: "Close", color: "#FF0000");
        Assert.Equal(1, closeHighlighter.ActiveCount);
        Assert.Single((childLayer.GetAdorners(childButton) ?? []).OfType<HighlightAdorner>());

        childWindow.Close();
        WpfDispatch.Idle(childWindow.Dispatcher, TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, closeHighlighter.ActiveCount);
        Assert.Empty(childLayer.GetAdorners(childButton) ?? []);

        // Adorner.Unloaded cleanup when element is detached from a live window
        var (liveWindow, liveCanvas, liveButton) = CreateCanvasWindow("HighlightUnloadTest", width: 240, height: 160, buttonLeft: 40, buttonTop: 50);
        try
        {
            var liveLayer = AdornerLayer.GetAdornerLayer(liveButton)!;
            var unloadHighlighter = new WpfElementHighlighter(new FixedResolver(liveButton, "UnloadBtn"));
            unloadHighlighter.Highlight(new ElementSelector { AutomationId = "UnloadBtn" }, durationMs: 0, label: "Unload", color: "#FF0000");
            Assert.Equal(1, unloadHighlighter.ActiveCount);

            liveCanvas.Children.Remove(liveButton);
            liveWindow.UpdateLayout();
            WpfDispatch.Idle(liveWindow.Dispatcher, TimeSpan.FromMilliseconds(100));

            Assert.Equal(0, unloadHighlighter.ActiveCount);
            Assert.Empty(liveLayer.GetAdorners(liveButton) ?? []);
        }
        finally
        {
            liveWindow.Close();
        }
    }

    private static void ExerciseDisconnectStopAndResetCleanup(Window ownerWindow)
    {
        var previousEnable = Environment.GetEnvironmentVariable(GraftEnvironment.Enable);
        var previousPipe = Environment.GetEnvironmentVariable(GraftEnvironment.PipeName);
        var previousToken = Environment.GetEnvironmentVariable(GraftEnvironment.ConnectToken);
        var (window, _, button) = CreateCanvasWindow("HighlightLifecycleTest", width: 240, height: 160, buttonLeft: 40, buttonTop: 50);
        try
        {
            var layer = AdornerLayer.GetAdornerLayer(button)!;
            var highlighter = new WpfElementHighlighter(new FixedResolver(button, "LifeBtn"));
            var selector = new ElementSelector { AutomationId = "TargetBtn" };
            var pipeName = "graft-highlight-test-" + Guid.NewGuid().ToString("N");
            const string token = "secret-token";

            Environment.SetEnvironmentVariable(GraftEnvironment.Enable, "1");
            Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, pipeName);
            Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, token);

            Agent.Use(new AgentBackend { ElementHighlighter = highlighter });
            Agent.Start();

            // Client disconnect cleanup
            using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                client.Connect(5000);
                JsonMessageCodec
                    .WriteRequestAsync(
                        client,
                        new RequestMessage
                        {
                            V = ProtocolVersion.Current,
                            Id = "1",
                            Method = ProtocolMethods.Handshake,
                            Params = System.Text.Json.JsonSerializer.SerializeToElement(
                                new HandshakeParams { Token = token },
                                JsonMessageCodec.Options
                            ),
                        }
                    )
                    .GetAwaiter()
                    .GetResult();
                var handshakeResponse = JsonMessageCodec.ReadResponseAsync(client).GetAwaiter().GetResult();
                Assert.True(handshakeResponse.Ok);

                highlighter.Highlight(selector, durationMs: 0, label: "Disconnect", color: "#0000FF");
                Assert.Equal(1, highlighter.ActiveCount);
            }

            // Pump the UI dispatcher so AgentPipeServer's disconnect finally callback can marshal ClearHighlight onto this STA thread.
            WaitUntil(() => highlighter.ActiveCount == 0, window.Dispatcher, TimeSpan.FromSeconds(3));
            Assert.Equal(0, highlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(button) ?? []);

            // Agent.Stop() cleanup without a connected client
            highlighter.Highlight(selector, durationMs: 0, label: "Stop", color: "#0000FF");
            Assert.Equal(1, highlighter.ActiveCount);
            Agent.Stop();
            Assert.Equal(0, highlighter.ActiveCount);
            Assert.Empty(layer.GetAdorners(button) ?? []);

            // WpfGraft.ResetForTests() cleanup
            WpfGraft.ResetForTests();
            WpfGraft.Use();
            var registeredHighlighter = Assert.IsType<WpfElementHighlighter>(Agent.Backend?.ElementHighlighter);
            var sampleButton = ((StackPanel)ownerWindow.Content)
                .Children.OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "SampleButton");
            var sampleLayer = AdornerLayer.GetAdornerLayer(sampleButton)!;
            registeredHighlighter.Highlight(new ElementSelector { AutomationId = "SampleButton" }, durationMs: 0, label: "Reset", color: "#0000FF");
            Assert.Equal(1, registeredHighlighter.ActiveCount);
            Assert.Single((sampleLayer.GetAdorners(sampleButton) ?? []).OfType<HighlightAdorner>());

            WpfGraft.ResetForTests();
            Assert.Equal(0, registeredHighlighter.ActiveCount);
            Assert.Empty(sampleLayer.GetAdorners(sampleButton) ?? []);
        }
        finally
        {
            Agent.Stop();
            Agent.Reset();
            Environment.SetEnvironmentVariable(GraftEnvironment.Enable, previousEnable);
            Environment.SetEnvironmentVariable(GraftEnvironment.PipeName, previousPipe);
            Environment.SetEnvironmentVariable(GraftEnvironment.ConnectToken, previousToken);
            window.Close();
        }
    }

    private static void WaitUntil(Func<bool> predicate, System.Windows.Threading.Dispatcher dispatcher, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            WpfDispatch.Delay(dispatcher, TimeSpan.FromMilliseconds(20));
        }
    }

    private static (Window Window, Canvas Canvas, Button Button) CreateCanvasWindow(
        string title,
        double width,
        double height,
        double buttonLeft,
        double buttonTop,
        FlowDirection flowDirection = FlowDirection.LeftToRight
    )
    {
        var canvas = new Canvas
        {
            Width = width,
            Height = height,
            Background = Brushes.White,
        };
        var button = new Button
        {
            Width = 100,
            Height = 30,
            Content = "Save",
        };
        AutomationProperties.SetAutomationId(button, "TargetBtn");
        Canvas.SetLeft(button, buttonLeft);
        Canvas.SetTop(button, buttonTop);
        canvas.Children.Add(button);

        var window = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            Left = 40,
            Top = 40,
            WindowStyle = WindowStyle.None,
            Background = Brushes.White,
            FlowDirection = flowDirection,
            Content = canvas,
        };
        window.Show();
        window.UpdateLayout();
        WpfDispatch.Idle(window, TimeSpan.FromMilliseconds(50));
        return (window, canvas, button);
    }

    private static PixelBuffer RenderToPixels(FrameworkElement element)
    {
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        return new PixelBuffer(width, height, pixels);
    }

    private static int CountBlueBadgePixels(PixelBuffer after, PixelBuffer before, int minX, int minY, int maxX, int maxY)
    {
        var count = 0;
        var clampedMaxX = Math.Min(after.Width, maxX);
        var clampedMaxY = Math.Min(after.Height, maxY);
        for (var y = Math.Max(0, minY); y < clampedMaxY; y++)
        {
            for (var x = Math.Max(0, minX); x < clampedMaxX; x++)
            {
                if (IsBadgePixel(after, before, x, y))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static bool IsBadgePixel(PixelBuffer after, PixelBuffer before, int x, int y)
    {
        var idx = ((y * after.Width) + x) * 4;
        var changed =
            after.Pixels[idx] != before.Pixels[idx]
            || after.Pixels[idx + 1] != before.Pixels[idx + 1]
            || after.Pixels[idx + 2] != before.Pixels[idx + 2];
        if (!changed)
        {
            return false;
        }

        return after.Pixels[idx] > 180;
    }

    private static int CountSolidColorPixels(PixelBuffer buffer, int minX, int minY, int maxX, int maxY, byte r, byte g, byte b)
    {
        var count = 0;
        var clampedMaxX = Math.Min(buffer.Width, maxX);
        var clampedMaxY = Math.Min(buffer.Height, maxY);
        for (var y = Math.Max(0, minY); y < clampedMaxY; y++)
        {
            for (var x = Math.Max(0, minX); x < clampedMaxX; x++)
            {
                var idx = ((y * buffer.Width) + x) * 4;
                if (buffer.Pixels[idx] == b && buffer.Pixels[idx + 1] == g && buffer.Pixels[idx + 2] == r)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private readonly record struct PixelBuffer(int Width, int Height, byte[] Pixels);

    private sealed class FixedResolver(object target, string automationId) : IElementResolver
    {
        public ResolvedElement Resolve(ElementSelector selector) =>
            new()
            {
                Target = target,
                AutomationId = automationId,
                RuntimeId = 1,
                ControlType = target.GetType().Name,
            };
    }

    private sealed class DictionaryResolver(IReadOnlyDictionary<string, object> targets) : IElementResolver
    {
        public ResolvedElement Resolve(ElementSelector selector)
        {
            var id = selector.AutomationId ?? string.Empty;
            var target = targets[id];
            return new ResolvedElement
            {
                Target = target,
                AutomationId = id,
                RuntimeId = 1,
                ControlType = target.GetType().Name,
            };
        }
    }

    private sealed class ThrowingResolver : IElementResolver
    {
        public ResolvedElement Resolve(ElementSelector selector) => throw new InvalidOperationException("Resolver should not be called.");
    }
}
