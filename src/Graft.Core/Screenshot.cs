using Graft.Protocol.Messages;

namespace Graft.Core;

/// <summary>
/// A captured PNG screenshot (window or element clip) plus size, DPI, and optional atomic pixel-space element bounds metadata.
/// </summary>
public sealed class Screenshot
{
    private readonly byte[] _pngBytes;
    private readonly IReadOnlyList<ScreenshotElementBounds> _bounds;
    private readonly IReadOnlyList<ScreenshotElementBounds> _obstacles;

    /// <summary>
    /// Initializes a new instance of the <see cref="Screenshot"/> class.
    /// </summary>
    /// <param name="format">Image format (for example, <c>png</c>).</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="pngBytes">PNG payload.</param>
    public Screenshot(string format, int width, int height, byte[] pngBytes)
        : this(format, width, height, pngBytes, pixelWidth: null, pixelHeight: null, dpiX: null, dpiY: null, bounds: null, obstacles: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="Screenshot"/> class with atomic DPI and element bounds metadata.
    /// </summary>
    /// <param name="format">Image format (<c>png</c>).</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="pngBytes">PNG payload.</param>
    /// <param name="pixelWidth">Exact integer pixel width of the encoded PNG, when reported by the agent.</param>
    /// <param name="pixelHeight">Exact integer pixel height of the encoded PNG, when reported by the agent.</param>
    /// <param name="dpiX">Horizontal DPI of the captured visual, when reported by the agent.</param>
    /// <param name="dpiY">Vertical DPI of the captured visual, when reported by the agent.</param>
    /// <param name="bounds">Optional element bounds in exact output PNG pixel coordinates.</param>
    public Screenshot(
        string format,
        int width,
        int height,
        byte[] pngBytes,
        int? pixelWidth,
        int? pixelHeight,
        double? dpiX,
        double? dpiY,
        IReadOnlyList<ScreenshotElementBounds>? bounds = null
    )
        : this(format, width, height, pngBytes, pixelWidth, pixelHeight, dpiX, dpiY, bounds, obstacles: null) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="Screenshot"/> class with atomic DPI, element bounds, and leaf UI obstacle metadata.
    /// </summary>
    /// <param name="format">Image format (<c>png</c>).</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="pngBytes">PNG payload.</param>
    /// <param name="pixelWidth">Exact integer pixel width of the encoded PNG, when reported by the agent.</param>
    /// <param name="pixelHeight">Exact integer pixel height of the encoded PNG, when reported by the agent.</param>
    /// <param name="dpiX">Horizontal DPI of the captured visual, when reported by the agent.</param>
    /// <param name="dpiY">Vertical DPI of the captured visual, when reported by the agent.</param>
    /// <param name="bounds">Optional element bounds in exact output PNG pixel coordinates.</param>
    /// <param name="obstacles">Optional visible leaf UI obstacle bounds in exact output PNG pixel coordinates.</param>
    public Screenshot(
        string format,
        int width,
        int height,
        byte[] pngBytes,
        int? pixelWidth,
        int? pixelHeight,
        double? dpiX,
        double? dpiY,
        IReadOnlyList<ScreenshotElementBounds>? bounds,
        IReadOnlyList<ScreenshotElementBounds>? obstacles
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentNullException.ThrowIfNull(pngBytes);
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");
        }

        if (pixelWidth is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelWidth), pixelWidth, "PixelWidth must be positive.");
        }

        if (pixelHeight is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelHeight), pixelHeight, "PixelHeight must be positive.");
        }

        if (dpiX is { } dx && (!double.IsFinite(dx) || dx <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(dpiX), dpiX, "DpiX must be a positive finite number.");
        }

        if (dpiY is { } dy && (!double.IsFinite(dy) || dy <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(dpiY), dpiY, "DpiY must be a positive finite number.");
        }

        Format = format;
        Width = width;
        Height = height;
        _pngBytes = pngBytes.ToArray();
        PixelWidth = pixelWidth ?? width;
        PixelHeight = pixelHeight ?? height;
        DpiX = dpiX;
        DpiY = dpiY;
        _bounds = Array.AsReadOnly(bounds is null ? [] : bounds.ToArray());
        _obstacles = Array.AsReadOnly(obstacles is null ? [] : obstacles.ToArray());
    }

    /// <summary>
    /// Gets the image format (for example, <c>png</c>).
    /// </summary>
    public string Format { get; }

    /// <summary>
    /// Gets the image width in pixels.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the image height in pixels.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the exact integer pixel width of the encoded PNG.
    /// </summary>
    public int PixelWidth { get; }

    /// <summary>
    /// Gets the exact integer pixel height of the encoded PNG.
    /// </summary>
    public int PixelHeight { get; }

    /// <summary>
    /// Gets the horizontal DPI of the captured visual, or <see langword="null"/> when omitted by an older agent.
    /// </summary>
    public double? DpiX { get; }

    /// <summary>
    /// Gets the vertical DPI of the captured visual, or <see langword="null"/> when omitted by an older agent.
    /// </summary>
    public double? DpiY { get; }

    /// <summary>
    /// Gets element bounding boxes measured atomically in exact output PNG pixel coordinates.
    /// </summary>
    public IReadOnlyList<ScreenshotElementBounds> Bounds => _bounds;

    /// <summary>
    /// Gets visible leaf UI element bounding boxes collected atomically in exact output PNG pixel coordinates.
    /// </summary>
    public IReadOnlyList<ScreenshotElementBounds> Obstacles => _obstacles;

    /// <summary>
    /// Gets a copy of the PNG payload bytes.
    /// </summary>
    public byte[] PngBytes => _pngBytes.ToArray();

    /// <summary>
    /// Writes <see cref="PngBytes"/> to <paramref name="path"/> (creates parent directories as needed).
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(full, _pngBytes, cancellationToken).ConfigureAwait(false);
    }
}
