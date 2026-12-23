using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
    }
}
