using Graft.Protocol.Messages;

namespace Graft.Core.Tests;

public sealed class ScreenshotSaveTests
{
    /// <summary>
    /// Screenshot preserves DPI, exact pixel dimensions, and defensively copied bounds metadata.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - PNG bytes and a mutable list containing one ScreenshotElementBounds entry
    ///
    /// Steps:
    /// - Construct Screenshot with atomic metadata and mutate the input bounds list
    ///
    /// Expected:
    /// - PixelWidth, PixelHeight, DpiX, DpiY, and Bounds reflect the original values
    /// </remarks>
    [Fact]
    public void Screenshot_AtomicMetadata_IsPreservedAndDefensivelyCopied()
    {
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0, 1, 2, 3 };
        var bounds = new List<ScreenshotElementBounds>
        {
            new()
            {
                Id = "save",
                AutomationId = "SaveButton",
                X = 10,
                Y = 20,
                Width = 100,
                Height = 32,
            },
        };

        var shot = new Screenshot("png", 200, 100, png, pixelWidth: 300, pixelHeight: 150, dpiX: 144, dpiY: 144, bounds: bounds);
        bounds.Clear();

        Assert.Equal(300, shot.PixelWidth);
        Assert.Equal(150, shot.PixelHeight);
        Assert.Equal(144, shot.DpiX);
        Assert.Equal(144, shot.DpiY);
        var box = Assert.Single(shot.Bounds);
        Assert.Equal("save", box.Id);
        Assert.Equal("SaveButton", box.AutomationId);
        Assert.Equal(10, box.X);
        Assert.Equal(20, box.Y);
        Assert.Equal(100, box.Width);
        Assert.Equal(32, box.Height);
    }

    /// <summary>
    /// SaveAsync writes PNG bytes to the destination path (creating directories).
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A Screenshot instance with known bytes
    ///
    /// Steps:
    /// - SaveAsync to a nested temp path
    ///
    /// Expected:
    /// - File exists with the same bytes
    /// </remarks>
    [Fact]
    public async Task SaveAsync_WritesBytesAndCreatesDirectory()
    {
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0, 1, 2, 3 };
        var shot = new Screenshot("png", 10, 20, png);
        var path = Path.Combine(Path.GetTempPath(), "graft-screenshot-tests", Guid.NewGuid().ToString("N"), "shot.png");

        try
        {
            await shot.SaveAsync(path);
            Assert.True(File.Exists(path));
            Assert.Equal(png, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            var dir = Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
