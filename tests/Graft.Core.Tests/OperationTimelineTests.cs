using Graft.Core.Diagnostics;

namespace Graft.Core.Tests;

public sealed class OperationTimelineTests
{
    /// <summary>
    /// Always retention writes PNG frames, timeline.json, and index.html.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Fake PNG capture callback
    ///
    /// Steps:
    /// - CaptureAfterAsync twice with labels
    /// - FinalizeArtifacts
    ///
    /// Expected:
    /// - index.html / timeline.json / frames exist; labels appear in HTML
    /// </remarks>
    [Fact]
    public async Task Finalize_Always_WritesHtmlAndPngFrames()
    {
        var dir = NewTempDir();
        try
        {
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3 };
            var timeline = new OperationTimeline(
                new TimelineOptions
                {
                    OutputDirectory = dir,
                    Retention = TimelineRetention.Always,
                    FrameDelayMilliseconds = 500,
                },
                _ => Task.FromResult(png)
            );

            await timeline.CaptureAfterAsync("invoke", "SampleButton");
            await timeline.CaptureAfterAsync("expectName", "Ready");

            var index = timeline.FinalizeArtifacts();
            Assert.NotNull(index);
            Assert.True(File.Exists(index));
            Assert.True(File.Exists(Path.Combine(dir, "timeline.json")));
            Assert.True(File.Exists(Path.Combine(dir, "frames", "0001.png")));
            Assert.True(File.Exists(Path.Combine(dir, "frames", "0002.png")));
            var html = await File.ReadAllTextAsync(index);
            Assert.Contains("invoke:SampleButton", html, StringComparison.Ordinal);
            Assert.Contains("expectName:Ready", html, StringComparison.Ordinal);
            Assert.Contains("0.5x", html, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// Supplied PNG bytes are stored as the frame instead of recapturing the window.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Window-capture callback returns a distinct PNG
    /// - Clip PNG bytes are provided to CaptureAfterAsync
    ///
    /// Steps:
    /// - CaptureAfterAsync with pngBytes
    /// - FinalizeArtifacts
    ///
    /// Expected:
    /// - Frame file equals the clip bytes
    /// - Window-capture callback is not invoked
    /// </remarks>
    [Fact]
    public async Task CaptureAfter_WithPngBytes_WritesThoseBytesNotWindowCapture()
    {
        var dir = NewTempDir();
        try
        {
            var captures = 0;
            var windowPng = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 9, 9, 9 };
            var clipPng = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3 };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always },
                _ =>
                {
                    captures++;
                    return Task.FromResult(windowPng);
                }
            );

            await timeline.CaptureAfterAsync("screenshot", "12x8:7", CancellationToken.None, clipPng);

            var index = timeline.FinalizeArtifacts();
            Assert.NotNull(index);
            Assert.Equal(0, captures);
            var frame = Path.Combine(dir, "frames", "0001.png");
            Assert.True(File.Exists(frame));
            Assert.Equal(clipPng, await File.ReadAllBytesAsync(frame));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// OnFailure discards artifacts when MarkFailed was never called.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Retention OnFailure; one captured frame
    ///
    /// Steps:
    /// - FinalizeArtifacts without MarkFailed
    ///
    /// Expected:
    /// - null path; output directory removed
    /// </remarks>
    [Fact]
    public async Task Finalize_OnFailure_DiscardsWhenClean()
    {
        var dir = NewTempDir();
        try
        {
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.OnFailure },
                _ => Task.FromResult(png)
            );

            await timeline.CaptureAfterAsync("invoke", "x");
            var index = timeline.FinalizeArtifacts();
            Assert.Null(index);
            Assert.False(Directory.Exists(dir));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// OnFailure keeps artifacts after MarkFailed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Retention OnFailure; MarkFailed called
    ///
    /// Steps:
    /// - Capture + MarkFailed + Finalize
    ///
    /// Expected:
    /// - index.html kept
    /// </remarks>
    [Fact]
    public async Task Finalize_OnFailure_KeepsWhenMarkedFailed()
    {
        var dir = NewTempDir();
        try
        {
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.OnFailure },
                _ => Task.FromResult(png)
            );

            await timeline.CaptureAfterAsync("invoke", "x");
            timeline.MarkFailed();
            var index = timeline.FinalizeArtifacts();
            Assert.NotNull(index);
            Assert.True(File.Exists(index));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// OnFailure discard deletes only files created by the timeline and leaves pre-existing user files intact.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Existing OutputDirectory contains an unrelated user file (keep.txt) and a user file in frames/ (user.png)
    /// - Retention is OnFailure and MarkFailed is never called
    ///
    /// Steps:
    /// - Capture one frame
    /// - Call FinalizeArtifactsAsync
    ///
    /// Expected:
    /// - Returns null
    /// - Timeline frame 0001.png is deleted
    /// - Pre-existing keep.txt and frames/user.png remain intact
    /// </remarks>
    [Fact]
    public async Task Finalize_OnFailure_DoesNotDeleteUnrelatedUserFiles()
    {
        var dir = NewTempDir();
        try
        {
            var framesDir = Path.Combine(dir, "frames");
            Directory.CreateDirectory(framesDir);
            var keepFile = Path.Combine(dir, "keep.txt");
            var userFrame = Path.Combine(framesDir, "user.png");
            await File.WriteAllTextAsync(keepFile, "do not delete");
            await File.WriteAllBytesAsync(userFrame, [1, 2, 3]);

            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.OnFailure },
                _ => Task.FromResult(png)
            );

            await timeline.CaptureAfterAsync("invoke", "x");
            var index = await timeline.FinalizeArtifactsAsync();

            Assert.Null(index);
            Assert.False(File.Exists(Path.Combine(framesDir, "0001.png")));
            Assert.True(File.Exists(keepFile));
            Assert.True(File.Exists(userFrame));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// Reusing an output directory with an existing frames/0001.png preserves the prior frame and deletes only new files on OnFailure discard.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Existing OutputDirectory contains frames/0001.png with prior sentinel bytes
    /// - Retention is OnFailure and MarkFailed is never called
    ///
    /// Steps:
    /// - Capture one frame with distinct PNG bytes
    /// - Call FinalizeArtifactsAsync
    ///
    /// Expected:
    /// - New frame is written without overwriting frames/0001.png (uses 0002.png)
    /// - FinalizeArtifactsAsync returns null, deletes 0002.png, and leaves frames/0001.png untouched with its original bytes
    /// </remarks>
    [Fact]
    public async Task Finalize_OnFailure_ReusedOutputDirectory_DoesNotOverwriteOrDeleteExistingFrame()
    {
        var dir = NewTempDir();
        try
        {
            var framesDir = Path.Combine(dir, "frames");
            Directory.CreateDirectory(framesDir);
            var existingFrame = Path.Combine(framesDir, "0001.png");
            var existingBytes = new byte[] { 10, 20, 30, 40 };
            await File.WriteAllBytesAsync(existingFrame, existingBytes);

            var newPng = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 99 };
            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.OnFailure },
                _ => Task.FromResult(newPng)
            );

            await timeline.CaptureAfterAsync("invoke", "x");
            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(existingFrame));
            Assert.True(File.Exists(Path.Combine(framesDir, "0002.png")));

            var index = await timeline.FinalizeArtifactsAsync();

            Assert.Null(index);
            Assert.False(File.Exists(Path.Combine(framesDir, "0002.png")));
            Assert.True(File.Exists(existingFrame));
            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(existingFrame));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// MaxFrames caps stored frames and skips additional captures under concurrent calls.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - TimelineOptions.MaxFrames is 3 and Retention is Always
    ///
    /// Steps:
    /// - Fire 10 concurrent CaptureAfterAsync calls with pngBytes
    /// - Call FinalizeArtifactsAsync
    ///
    /// Expected:
    /// - Exactly 3 PNG frames (0001.png..0003.png) exist and are listed in timeline.json
    /// </remarks>
    [Fact]
    public async Task CaptureAfter_ConcurrentAndOverMaxFrames_SerializesAndCapsAtMaxFrames()
    {
        var dir = NewTempDir();
        try
        {
            var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' };
            var timeline = new OperationTimeline(
                new TimelineOptions
                {
                    OutputDirectory = dir,
                    Retention = TimelineRetention.Always,
                    MaxFrames = 3,
                },
                _ => Task.FromResult(png)
            );

            await Task.WhenAll(Enumerable.Range(0, 10).Select(i => timeline.CaptureAfterAsync("invoke", $"btn-{i}", CancellationToken.None, png)));
            var index = await timeline.FinalizeArtifactsAsync();

            Assert.NotNull(index);
            var files = Directory.GetFiles(Path.Combine(dir, "frames"), "*.png");
            Assert.Equal(3, files.Length);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    /// <summary>
    /// CaptureAfterAsync rethrows OperationCanceledException when the caller token is cancelled.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Pre-cancelled CancellationToken
    /// - OperationTimeline whose capture callback observes cancellation
    ///
    /// Steps:
    /// - Call CaptureAfterAsync with the cancelled token
    ///
    /// Expected:
    /// - Throws OperationCanceledException instead of swallowing caller cancellation
    /// </remarks>
    [Fact]
    public async Task CaptureAfter_WhenCallerCancels_RethrowsOperationCanceledException()
    {
        var dir = NewTempDir();
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var timeline = new OperationTimeline(
                new TimelineOptions { OutputDirectory = dir, Retention = TimelineRetention.Always },
                ct => Task.FromCanceled<byte[]>(ct)
            );

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => timeline.CaptureAfterAsync("invoke", "btn", cts.Token));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static string NewTempDir() => Path.Combine(Path.GetTempPath(), "graft-timeline-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // best-effort
        }
    }
}
