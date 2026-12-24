using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

public sealed class WpfScreenshotGeometryTests
{
    /// <summary>
    /// ComputePaddedCropRect expands element clips by paddingPx and clamps to bitmap bounds across DPI scales.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - DIP bounds near the top-left corner and DPI scales 100%, 125%, 150%, and 200%
    ///
    /// Steps:
    /// - Call WpfScreenshotProvider.ComputePaddedCropRect with paddingPx=10 and a 400x300 bitmap
    ///
    /// Expected:
    /// - Left and top clamp to 0 when padding exceeds the origin
    /// - Right and bottom expand by paddingPx and clamp to the bitmap size
    /// </remarks>
    [Theory]
    [InlineData(1.0, 4, 4, 100, 50, 10, 400, 300, 0, 0, 114, 64)]
    [InlineData(1.25, 8, 8, 100, 40, 10, 400, 300, 0, 0, 145, 70)]
    [InlineData(1.5, 20, 10, 100, 40, 10, 400, 300, 20, 5, 170, 80)]
    [InlineData(2.0, 180, 120, 50, 50, 10, 400, 300, 350, 230, 50, 70)]
    public void ComputePaddedCropRect_AcrossDpiScales_ClampsToBitmapBounds(
        double dpiScale,
        double xDip,
        double yDip,
        double wDip,
        double hDip,
        int paddingPx,
        int bitmapWidth,
        int bitmapHeight,
        int expectedX,
        int expectedY,
        int expectedW,
        int expectedH
    )
    {
        var rect = WpfScreenshotProvider.ComputePaddedCropRect(
            new Rect(xDip, yDip, wDip, hDip),
            dpiScale,
            dpiScale,
            paddingPx,
            bitmapWidth,
            bitmapHeight
        );

        Assert.Equal(expectedX, rect.X);
        Assert.Equal(expectedY, rect.Y);
        Assert.Equal(expectedW, rect.Width);
        Assert.Equal(expectedH, rect.Height);
    }

    /// <summary>
    /// MapDipBoundsToOutput shifts element bounds by crop origin and stays within 1px across DPI scales.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Element DIP rect and a padded crop origin across 100%, 125%, 150%, and 200% DPI scales
    ///
    /// Steps:
    /// - Compute the padded crop rect and map the element DIP rect into output pixel coordinates
    ///
    /// Expected:
    /// - Returned box aligns to within 1px of the scaled element rect relative to the crop origin
    /// </remarks>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void MapDipBoundsToOutput_AcrossDpiScales_AlignsWithinOnePixel(double dpiScale)
    {
        var dipBounds = new Rect(40, 30, 100, 32);
        var crop = WpfScreenshotProvider.ComputePaddedCropRect(dipBounds, dpiScale, dpiScale, paddingPx: 12, bitmapWidth: 800, bitmapHeight: 600);
        var mapped = WpfScreenshotProvider.MapDipBoundsToOutput(
            dipBounds,
            dpiScale,
            dpiScale,
            crop.X,
            crop.Y,
            crop.Width,
            crop.Height,
            id: "target",
            automationId: "SaveButton"
        );

        Assert.NotNull(mapped);
        Assert.Equal("target", mapped.Id);
        Assert.Equal("SaveButton", mapped.AutomationId);
        Assert.InRange(Math.Abs(mapped.X - ((dipBounds.X * dpiScale) - crop.X)), 0, 1);
        Assert.InRange(Math.Abs(mapped.Y - ((dipBounds.Y * dpiScale) - crop.Y)), 0, 1);
        Assert.InRange(Math.Abs(mapped.Width - (dipBounds.Width * dpiScale)), 0, 1);
        Assert.InRange(Math.Abs(mapped.Height - (dipBounds.Height * dpiScale)), 0, 1);
    }

    /// <summary>
    /// ComputePaddedCropRect clamps huge paddingPx values in double instead of overflowing int32 to empty.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Element rect (50, 40, 100, 36) inside a 400x300 bitmap at 100% DPI with paddingPx=int.MaxValue
    ///
    /// Steps:
    /// - Call WpfScreenshotProvider.ComputePaddedCropRect
    ///
    /// Expected:
    /// - Result clamps to the full bitmap (0, 0, 400, 300) instead of Int32Rect.Empty
    /// </remarks>
    [Fact]
    public void ComputePaddedCropRect_MaxPadding_ClampsWithoutOverflow()
    {
        var rect = WpfScreenshotProvider.ComputePaddedCropRect(
            new Rect(50, 40, 100, 36),
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            paddingPx: int.MaxValue,
            bitmapWidth: 400,
            bitmapHeight: 300
        );

        Assert.Equal(new Int32Rect(0, 0, 400, 300), rect);
    }

    /// <summary>
    /// ComputePaddedCropRect returns empty for off-screen elements even when paddingPx reaches into the bitmap, and for non-finite coordinates.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Off-screen element rect beyond right edge with paddingPx=20, and rects with NaN or Infinity coordinates
    ///
    /// Steps:
    /// - Call WpfScreenshotProvider.ComputePaddedCropRect for each case
    ///
    /// Expected:
    /// - Every call returns Int32Rect.Empty
    /// </remarks>
    [Theory]
    [InlineData(405, 50, 100, 30, 20)]
    [InlineData(-120, 50, 100, 30, 40)]
    [InlineData(double.NaN, 50, 100, 30, 0)]
    [InlineData(50, double.PositiveInfinity, 100, 30, 0)]
    public void ComputePaddedCropRect_OffScreenOrNonFinite_ReturnsEmpty(double x, double y, double w, double h, int paddingPx)
    {
        var rect = WpfScreenshotProvider.ComputePaddedCropRect(
            new Rect(x, y, w, h),
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            paddingPx: paddingPx,
            bitmapWidth: 400,
            bitmapHeight: 300
        );

        Assert.Equal(Int32Rect.Empty, rect);
    }

    /// <summary>
    /// MapDipBoundsToOutput clamps coordinates exceeding int.MaxValue without signed int32 overflow.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Huge DIP bounds extending far past int.MinValue and int.MaxValue relative to a 400x300 output
    ///
    /// Steps:
    /// - Call WpfScreenshotProvider.MapDipBoundsToOutput
    ///
    /// Expected:
    /// - Returns clamped box (0, 0, 400, 300)
    /// </remarks>
    [Fact]
    public void MapDipBoundsToOutput_HugeCoordinates_ClampsWithoutOverflow()
    {
        var mapped = WpfScreenshotProvider.MapDipBoundsToOutput(
            new Rect(-1e12, -1e12, 2e12, 2e12),
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            cropX: 0,
            cropY: 0,
            outputWidth: 400,
            outputHeight: 300,
            id: "huge",
            automationId: "HugeBox"
        );

        Assert.NotNull(mapped);
        Assert.Equal(0, mapped.X);
        Assert.Equal(0, mapped.Y);
        Assert.Equal(400, mapped.Width);
        Assert.Equal(300, mapped.Height);
    }

    /// <summary>
    /// MapDipBoundsToOutput omits elements that lie outside the cropped output PNG.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Element rect located entirely beyond the cropped output right edge
    ///
    /// Steps:
    /// - Call MapDipBoundsToOutput with crop origin (100, 100) and output size 80x60
    ///
    /// Expected:
    /// - Returns null
    /// </remarks>
    [Fact]
    public void MapDipBoundsToOutput_OutsideCrop_ReturnsNull()
    {
        var mapped = WpfScreenshotProvider.MapDipBoundsToOutput(
            new Rect(300, 120, 40, 20),
            dpiScaleX: 1.0,
            dpiScaleY: 1.0,
            cropX: 100,
            cropY: 100,
            outputWidth: 80,
            outputHeight: 60,
            id: "outside",
            automationId: "OutsideButton"
        );

        Assert.Null(mapped);
    }

    /// <summary>
    /// WpfScreenshotProvider.Capture throws ElementActionException(action.failed) for invalid direct DPI overrides.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A WpfScreenshotProvider instance called directly in-process
    /// - Invalid DPI values covering NaN, infinities, below 24.0, above 960.0, zero, and negative
    ///
    /// Steps:
    /// - Call provider.Capture with each invalid ScreenshotOptions.Dpi value
    ///
    /// Expected:
    /// - Throws ElementActionException with code GraftErrorCodes.ActionFailed
    /// </remarks>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(23.9)]
    [InlineData(960.1)]
    [InlineData(0.0)]
    [InlineData(-96.0)]
    public void Capture_InvalidDpi_ThrowsElementActionExceptionWithActionFailed(double invalidDpi)
    {
        var provider = new WpfScreenshotProvider(new WpfWindowHost());
        var ex = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            provider.Capture(new ScreenshotOptions { Dpi = invalidDpi })
        );
        Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ValidateBitmapSize still rejects pixel dimensions exceeding MaxBitmapDimensionPx when scaled by high DPI.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Logical width 1700 DIPs at the maximum allowed 960 DPI (scale 10.0, producing 17000px > 16384px)
    ///
    /// Steps:
    /// - Call WpfScreenshotProvider.ValidateBitmapSize with the effective-DPI pixel dimensions
    ///
    /// Expected:
    /// - Throws ElementActionException with code GraftErrorCodes.ActionFailed
    /// </remarks>
    [Fact]
    public void ValidateBitmapSize_AtHighEffectiveDpi_EnforcesDimensionLimit()
    {
        var scale = ScreenshotDpi.MaxDpi / ScreenshotDpi.DefaultDpi;
        var ex = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
            WpfScreenshotProvider.ValidateBitmapSize(1700 * scale, 100 * scale, "Screenshot")
        );
        Assert.Equal(Graft.Protocol.GraftErrorCodes.ActionFailed, ex.Code);
    }

    internal static void Exercise()
    {
        var windows = new WpfWindowHost();
        var provider = new WpfScreenshotProvider(windows);
        var originalId = windows.ListWindows().Windows[0].WindowId;

        var host = new Window
        {
            Title = "Atomic Bounds Test Window",
            Width = 320,
            Height = 220,
            Left = 80,
            Top = 80,
            Background = Brushes.DarkSlateBlue,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
        };

        var panel = new Canvas
        {
            Width = 320,
            Height = 220,
            Background = Brushes.Transparent,
        };
        var button = new Button
        {
            Width = 100,
            Height = 36,
            Content = "Save",
            Background = Brushes.OrangeRed,
        };
        AutomationProperties.SetAutomationId(button, "AtomicSaveButton");
        Canvas.SetLeft(button, 50);
        Canvas.SetTop(button, 40);
        panel.Children.Add(button);
        host.Content = panel;

        try
        {
            host.Show();
            host.UpdateLayout();
            var hostId = windows.ListWindows().Windows.Single(w => w.Title == host.Title).WindowId;
            windows.SwitchWindow(hostId);

            var windowShot = provider.Capture(
                new ScreenshotOptions
                {
                    Background = ScreenshotBackground.Theme,
                    Targets =
                    [
                        new ScreenshotTargetSpec
                        {
                            Id = "save",
                            Selector = new ElementSelector { AutomationId = "AtomicSaveButton" },
                        },
                    ],
                }
            );

            Assert.NotNull(windowShot.Meta.DpiX);
            Assert.NotNull(windowShot.Meta.DpiY);
            Assert.True(windowShot.Meta.DpiX > 0);
            Assert.Equal(windowShot.Meta.Width, windowShot.Meta.PixelWidth);
            Assert.Equal(windowShot.Meta.Height, windowShot.Meta.PixelHeight);
            Assert.NotNull(windowShot.Meta.Bounds);
            var saveBounds = Assert.Single(windowShot.Meta.Bounds);
            Assert.Equal("save", saveBounds.Id);
            Assert.Equal("AtomicSaveButton", saveBounds.AutomationId);

            var dpi = VisualTreeHelper.GetDpi(host);
            Assert.InRange(Math.Abs(saveBounds.X - (50 * dpi.DpiScaleX)), 0, 1);
            Assert.InRange(Math.Abs(saveBounds.Y - (40 * dpi.DpiScaleY)), 0, 1);

            var transparentCorner = new byte[4];
            host.Background = Brushes.Transparent;
            host.UpdateLayout();

            var transparentClip = provider.Capture(
                new ScreenshotOptions
                {
                    Selector = new ElementSelector { AutomationId = "AtomicSaveButton" },
                    PaddingPx = 10,
                    Background = ScreenshotBackground.Transparent,
                }
            );
            using (var transparentStream = new MemoryStream(transparentClip.PngBytes))
            {
                var transparentFrame = BitmapDecoder
                    .Create(transparentStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
                    .Frames[0];
                transparentFrame.CopyPixels(new Int32Rect(0, 0, 1, 1), transparentCorner, 4, 0);
            }

            Assert.Equal(0, transparentCorner[3]);

            var paddedClip = provider.Capture(
                new ScreenshotOptions
                {
                    Selector = new ElementSelector { AutomationId = "AtomicSaveButton" },
                    PaddingPx = 10,
                    Background = ScreenshotBackground.White,
                }
            );

            var expectedCrop = WpfScreenshotProvider.ComputePaddedCropRect(
                new Rect(50, 40, 100, 36),
                dpi.DpiScaleX,
                dpi.DpiScaleY,
                paddingPx: 10,
                windowShot.Meta.PixelWidth!.Value,
                windowShot.Meta.PixelHeight!.Value
            );
            Assert.Equal(expectedCrop.Width, paddedClip.Meta.PixelWidth);
            Assert.Equal(expectedCrop.Height, paddedClip.Meta.PixelHeight);
            Assert.NotNull(paddedClip.Meta.Bounds);
            var clipBounds = Assert.Single(paddedClip.Meta.Bounds);
            Assert.Equal("AtomicSaveButton", clipBounds.AutomationId);
            Assert.InRange(Math.Abs(clipBounds.X - 10), 0, 1);
            Assert.InRange(Math.Abs(clipBounds.Y - 10), 0, 1);

            using var stream = new MemoryStream(paddedClip.PngBytes);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var corner = new byte[4];
            frame.CopyPixels(new Int32Rect(0, 0, 1, 1), corner, 4, 0);
            Assert.Equal(255, corner[0]);
            Assert.Equal(255, corner[1]);
            Assert.Equal(255, corner[2]);
            Assert.Equal(255, corner[3]);
        }
        finally
        {
            windows.SwitchWindow(originalId);
            host.Close();
        }

        ExerciseCompositeAlignmentLogicalAncestorsAndTargets(windows, provider, originalId);
        ExerciseFixedCaptureDpi(windows, provider, originalId);
    }

    private static void ExerciseFixedCaptureDpi(WpfWindowHost windows, WpfScreenshotProvider provider, int originalId)
    {
        var host = new Window
        {
            Title = "Fixed Capture DPI Test Window",
            Width = 320,
            Height = 220,
            Left = 80,
            Top = 80,
            Background = Brushes.White,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
        };

        var panel = new Canvas
        {
            Width = 320,
            Height = 220,
            Background = Brushes.Transparent,
        };
        var button = new Button
        {
            Width = 100,
            Height = 36,
            Content = "DpiTarget",
            Background = Brushes.SteelBlue,
        };
        AutomationProperties.SetAutomationId(button, "FixedDpiButton");
        Canvas.SetLeft(button, 50);
        Canvas.SetTop(button, 40);
        panel.Children.Add(button);

        var popupChild = new Border
        {
            Width = 80,
            Height = 40,
            Background = Brushes.MediumSeaGreen,
        };
        AutomationProperties.SetAutomationId(popupChild, "FixedDpiPopup");
        var popup = new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.Bottom,
            StaysOpen = true,
            Child = popupChild,
        };
        panel.Children.Add(popup);
        host.Content = panel;

        try
        {
            host.Show();
            host.UpdateLayout();
            var hostId = windows.ListWindows().Windows.Single(w => w.Title == host.Title).WindowId;
            windows.SwitchWindow(hostId);

            // Omitted DPI preserves VisualTreeHelper.GetDpi.
            var nativeDpi = VisualTreeHelper.GetDpi(host);
            var nativeShot = provider.Capture(ScreenshotOptions.Default);
            Assert.Equal(nativeDpi.PixelsPerInchX, nativeShot.Meta.DpiX);
            Assert.Equal(nativeDpi.PixelsPerInchY, nativeShot.Meta.DpiY);

            // Lower boundary (24 DPI) and common fixed values (96, 144) scale dimensions, metadata, and bounds together.
            foreach (var targetDpi in new[] { ScreenshotDpi.MinDpi, 96.0, 144.0 })
            {
                var scale = targetDpi / ScreenshotDpi.DefaultDpi;
                var shot = provider.Capture(
                    new ScreenshotOptions
                    {
                        Dpi = targetDpi,
                        Targets =
                        [
                            new ScreenshotTargetSpec
                            {
                                Id = "btn",
                                Selector = new ElementSelector { AutomationId = "FixedDpiButton" },
                            },
                        ],
                    }
                );

                var expectedW = (int)Math.Ceiling(Math.Max(host.ActualWidth * scale, 1));
                var expectedH = (int)Math.Ceiling(Math.Max(host.ActualHeight * scale, 1));
                Assert.Equal(expectedW, shot.Meta.PixelWidth);
                Assert.Equal(expectedH, shot.Meta.PixelHeight);
                Assert.Equal(targetDpi, shot.Meta.DpiX);
                Assert.Equal(targetDpi, shot.Meta.DpiY);

                using (var stream = new MemoryStream(shot.PngBytes))
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                    Assert.Equal(expectedW, frame.PixelWidth);
                    Assert.Equal(expectedH, frame.PixelHeight);

                    // PNG pHYs stores pixels per meter as an integer, so allow small rounding error.
                    Assert.InRange(Math.Abs(frame.DpiX - targetDpi), 0, 0.5);
                    Assert.InRange(Math.Abs(frame.DpiY - targetDpi), 0, 0.5);
                }

                var btnBounds = Assert.Single(shot.Meta.Bounds!);
                Assert.InRange(Math.Abs(btnBounds.X - (50 * scale)), 0, 1);
                Assert.InRange(Math.Abs(btnBounds.Y - (40 * scale)), 0, 1);
                Assert.InRange(Math.Abs(btnBounds.Width - (100 * scale)), 0, 1);
                Assert.InRange(Math.Abs(btnBounds.Height - (36 * scale)), 0, 1);
            }

            // Element clip + paddingPx + white background at 192 DPI (2.0x).
            var clipDpi = 192.0;
            var clipScale = clipDpi / ScreenshotDpi.DefaultDpi;
            var clipShot = provider.Capture(
                new ScreenshotOptions
                {
                    Selector = new ElementSelector { AutomationId = "FixedDpiButton" },
                    PaddingPx = 10,
                    Background = ScreenshotBackground.White,
                    Dpi = clipDpi,
                }
            );
            Assert.Equal(clipDpi, clipShot.Meta.DpiX);
            Assert.Equal(clipDpi, clipShot.Meta.DpiY);
            Assert.Equal(220, clipShot.Meta.PixelWidth);
            Assert.Equal(92, clipShot.Meta.PixelHeight);
            var clipBounds = Assert.Single(clipShot.Meta.Bounds!);
            Assert.InRange(Math.Abs(clipBounds.X - 10), 0, 1);
            Assert.InRange(Math.Abs(clipBounds.Y - 10), 0, 1);
            Assert.InRange(Math.Abs(clipBounds.Width - (100 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(clipBounds.Height - (36 * clipScale)), 0, 1);

            using (var clipStream = new MemoryStream(clipShot.PngBytes))
            {
                var clipFrame = BitmapDecoder.Create(clipStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                var corner = new byte[4];
                clipFrame.CopyPixels(new Int32Rect(0, 0, 1, 1), corner, 4, 0);
                Assert.Equal(255, corner[0]);
                Assert.Equal(255, corner[1]);
                Assert.Equal(255, corner[2]);
                Assert.Equal(255, corner[3]);
            }

            // Composite window + open Popup at fixed 192 DPI stays in the shared effective-DPI coordinate space.
            popup.IsOpen = true;
            host.UpdateLayout();
            var compositeShot = provider.Capture(
                new ScreenshotOptions
                {
                    Dpi = clipDpi,
                    Background = ScreenshotBackground.White,
                    Targets =
                    [
                        new ScreenshotTargetSpec
                        {
                            Id = "btn",
                            Selector = new ElementSelector { AutomationId = "FixedDpiButton" },
                        },
                        new ScreenshotTargetSpec
                        {
                            Id = "pop",
                            Selector = new ElementSelector { AutomationId = "FixedDpiPopup" },
                        },
                    ],
                }
            );
            Assert.Equal(clipDpi, compositeShot.Meta.DpiX);
            Assert.Equal(clipDpi, compositeShot.Meta.DpiY);
            Assert.Equal((int)Math.Ceiling(host.ActualWidth * clipScale), compositeShot.Meta.PixelWidth);
            Assert.Equal((int)Math.Ceiling(host.ActualHeight * clipScale), compositeShot.Meta.PixelHeight);
            Assert.NotNull(compositeShot.Meta.Bounds);
            var compBtn = compositeShot.Meta.Bounds.Single(b => b.Id == "btn");
            var compPop = compositeShot.Meta.Bounds.Single(b => b.Id == "pop");
            Assert.InRange(Math.Abs(compBtn.X - (50 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(compBtn.Y - (40 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(compBtn.Width - (100 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(compBtn.Height - (36 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(compPop.Width - (80 * clipScale)), 0, 1);
            Assert.InRange(Math.Abs(compPop.Height - (40 * clipScale)), 0, 1);

            // Composite window + open Popup at 96 DPI also uses 96 DPI consistently.
            var lowComposite = provider.Capture(
                new ScreenshotOptions
                {
                    Dpi = 96.0,
                    Targets =
                    [
                        new ScreenshotTargetSpec
                        {
                            Id = "btn",
                            Selector = new ElementSelector { AutomationId = "FixedDpiButton" },
                        },
                    ],
                }
            );
            Assert.Equal(96.0, lowComposite.Meta.DpiX);
            Assert.Equal(96.0, lowComposite.Meta.DpiY);
            Assert.Equal((int)Math.Ceiling(host.ActualWidth), lowComposite.Meta.PixelWidth);
            Assert.Equal((int)Math.Ceiling(host.ActualHeight), lowComposite.Meta.PixelHeight);
            var lowBtn = Assert.Single(lowComposite.Meta.Bounds!);
            Assert.InRange(Math.Abs(lowBtn.X - 50), 0, 1);
            Assert.InRange(Math.Abs(lowBtn.Y - 40), 0, 1);
        }
        finally
        {
            popup.IsOpen = false;
            windows.SwitchWindow(originalId);
            host.Close();
        }
    }

    private static void ExerciseCompositeAlignmentLogicalAncestorsAndTargets(WpfWindowHost windows, WpfScreenshotProvider provider, int originalId)
    {
        var host = new Window
        {
            Title = "Composite Alignment And Guard Test Window",
            Width = 500,
            Height = 320,
            Left = 60,
            Top = 60,
            Background = Brushes.White,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
        };

        var panel = new Canvas { Width = 500, Height = 320 };
        var rtlButton = new Button
        {
            Width = 100,
            Height = 30,
            Content = "RTL",
            FlowDirection = FlowDirection.RightToLeft,
        };
        AutomationProperties.SetAutomationId(rtlButton, "RtlTarget");
        Canvas.SetLeft(rtlButton, 140);
        Canvas.SetTop(rtlButton, 40);

        var scaledButton = new Button
        {
            Width = 100,
            Height = 30,
            Content = "Scaled",
            RenderTransform = new ScaleTransform(2, 2),
        };
        AutomationProperties.SetAutomationId(scaledButton, "ScaledTarget");
        Canvas.SetLeft(scaledButton, 140);
        Canvas.SetTop(scaledButton, 100);

        var link = new Hyperlink(new Run("Docs"));
        AutomationProperties.SetAutomationId(link, "TargetHyperlink");
        var textBlock = new TextBlock(link);
        Canvas.SetLeft(textBlock, 20);
        Canvas.SetTop(textBlock, 190);

        var popupChild = new Border
        {
            Width = 40,
            Height = 20,
            Background = Brushes.Green,
        };
        var popup = new Popup
        {
            PlacementTarget = host,
            Placement = PlacementMode.Bottom,
            StaysOpen = true,
            Child = popupChild,
        };

        var inlineHost = new Button
        {
            Width = 60,
            Height = 24,
            Content = "Inline",
        };
        AutomationProperties.SetAutomationId(inlineHost, "InlineContentButton");
        var richTextBox = new RichTextBox
        {
            Width = 120,
            Height = 40,
            Document = new FlowDocument(new Paragraph(new InlineUIContainer(inlineHost))),
        };
        AutomationProperties.SetAutomationId(richTextBox, "InlineHostRichTextBox");
        var inlinePopup = new Popup
        {
            PlacementTarget = inlineHost,
            Placement = PlacementMode.Bottom,
            StaysOpen = true,
            Child = new Border
            {
                Width = 30,
                Height = 16,
                Background = Brushes.Blue,
            },
        };
        Canvas.SetLeft(richTextBox, 20);
        Canvas.SetTop(richTextBox, 230);

        panel.Children.Add(rtlButton);
        panel.Children.Add(scaledButton);
        panel.Children.Add(textBlock);
        panel.Children.Add(richTextBox);
        panel.Children.Add(popup);
        panel.Children.Add(inlinePopup);
        host.Content = panel;

        try
        {
            host.Show();
            popup.IsOpen = true;
            inlinePopup.IsOpen = true;
            host.UpdateLayout();
            var hostId = windows.ListWindows().Windows.Single(w => w.Title == host.Title).WindowId;
            windows.SwitchWindow(hostId);

            var dpi = VisualTreeHelper.GetDpi(host);
            var compositeShot = provider.Capture(
                new ScreenshotOptions
                {
                    Targets =
                    [
                        new ScreenshotTargetSpec
                        {
                            Id = "rtl",
                            Selector = new ElementSelector { AutomationId = "RtlTarget" },
                        },
                        new ScreenshotTargetSpec
                        {
                            Id = "scaled",
                            Selector = new ElementSelector { AutomationId = "ScaledTarget" },
                        },
                    ],
                }
            );

            Assert.NotNull(compositeShot.Meta.Bounds);
            var rtlBounds = compositeShot.Meta.Bounds.Single(b => b.Id == "rtl");
            var scaledBounds = compositeShot.Meta.Bounds.Single(b => b.Id == "scaled");
            var rtlExpected = rtlButton.TransformToVisual(host).TransformBounds(new Rect(0, 0, rtlButton.ActualWidth, rtlButton.ActualHeight));
            var scaledExpected = scaledButton
                .TransformToVisual(host)
                .TransformBounds(new Rect(0, 0, scaledButton.ActualWidth, scaledButton.ActualHeight));

            Assert.InRange(Math.Abs(rtlBounds.X - (rtlExpected.X * dpi.DpiScaleX)), 0, 1);
            Assert.InRange(Math.Abs(rtlBounds.Width - (rtlExpected.Width * dpi.DpiScaleX)), 0, 1);
            Assert.InRange(Math.Abs(scaledBounds.Width - (scaledExpected.Width * dpi.DpiScaleX)), 0, 1);
            Assert.InRange(Math.Abs(scaledBounds.Height - (scaledExpected.Height * dpi.DpiScaleY)), 0, 1);

            // Button inside InlineUIContainer traverses a FrameworkContentElement logical ancestor in FindHostingPopup and IsSelfOrAncestor.
            var inlineShot = provider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "InlineContentButton" } });
            Assert.True(inlineShot.Meta.Width > 0);
            Assert.True(inlineShot.Meta.Height > 0);

            var richTextShot = provider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "InlineHostRichTextBox" } });
            Assert.True(richTextShot.Meta.Width > 0);
            Assert.True(richTextShot.Meta.Height > 0);

            // Non-FrameworkElement target in options.Targets rejects with element.notActionable just like options.Selector.
            var hyperlinkEx = Assert.Throws<Graft.Instrumentation.Actions.ElementActionException>(() =>
                provider.Capture(
                    new ScreenshotOptions
                    {
                        Targets =
                        [
                            new ScreenshotTargetSpec
                            {
                                Id = "link",
                                Selector = new ElementSelector { AutomationId = "TargetHyperlink" },
                            },
                        ],
                    }
                )
            );
            Assert.Equal(Graft.Protocol.GraftErrorCodes.ElementNotActionable, hyperlinkEx.Code);

            // Failing ancillary overlay (shifted outside its PopupRoot bitmap) must not abort the primary element clip.
            var offscreenOverlay = new Border
            {
                Width = 50,
                Height = 20,
                Background = Brushes.Red,
                RenderTransform = new TranslateTransform(500, 0),
            };
            var badPopup = new Popup
            {
                PlacementTarget = rtlButton,
                Placement = PlacementMode.Right,
                StaysOpen = true,
                Child = offscreenOverlay,
            };
            panel.Children.Add(badPopup);
            badPopup.IsOpen = true;
            host.UpdateLayout();
            try
            {
                var rtlShot = provider.Capture(new ScreenshotOptions { Selector = new ElementSelector { AutomationId = "RtlTarget" } });
                Assert.True(rtlShot.Meta.Width > 0);
                Assert.True(rtlShot.Meta.Height > 0);
            }
            finally
            {
                badPopup.IsOpen = false;
            }
        }
        finally
        {
            inlinePopup.IsOpen = false;
            popup.IsOpen = false;
            windows.SwitchWindow(originalId);
            host.Close();
        }
    }
}
