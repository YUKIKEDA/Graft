using System.Text;
using Graft.Core;
using Graft.Core.Imaging;
using Graft.Core.Scenario;

namespace Graft.Docs;

/// <summary>
/// A captured screenshot paired with resolved target bounds, theme tokens, and annotation specifications.
/// </summary>
public sealed class AnnotatedScreenshot
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly Dictionary<string, SidecarBounds> _boundsById;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotatedScreenshot"/> class.
    /// </summary>
    /// <param name="screenshot">Captured screenshot and metadata.</param>
    /// <param name="bounds">Resolved target bounding boxes referenced by annotations.</param>
    /// <param name="annotations">Ordered annotation specifications.</param>
    /// <param name="theme">Optional theme tokens.</param>
    /// <param name="imagePath">Relative or display image path used in linked SVG and sidecar JSON.</param>
    /// <param name="background">Optional background mode used during capture.</param>
    /// <param name="crop">Optional resolved pixel-space crop rectangle applied to the captured screenshot.</param>
    /// <param name="canvasPadding">Optional outer canvas padding applied around the screenshot.</param>
    /// <param name="canvasBackground">Optional CSS background color used for outer canvas padding.</param>
    public AnnotatedScreenshot(
        Screenshot screenshot,
        IReadOnlyList<SidecarBounds> bounds,
        IReadOnlyList<AnnotationSpec> annotations,
        AnnotationTheme? theme = null,
        string? imagePath = null,
        string? background = null,
        ScreenshotRect? crop = null,
        CanvasPadding? canvasPadding = null,
        string? canvasBackground = null
    )
        : this(
            screenshot,
            bounds,
            annotations,
            theme,
            imagePath,
            background,
            AnnotationLayoutMode.Strict,
            avoidObstacles: null,
            crop,
            canvasPadding,
            canvasBackground
        ) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotatedScreenshot"/> class with layout mode, explicit avoid obstacles, and optional crop or canvas padding.
    /// </summary>
    /// <param name="screenshot">Captured screenshot and metadata.</param>
    /// <param name="bounds">Resolved target bounding boxes referenced by annotations.</param>
    /// <param name="annotations">Ordered annotation specifications.</param>
    /// <param name="theme">Optional theme tokens.</param>
    /// <param name="imagePath">Relative or display image path used in linked SVG and sidecar JSON.</param>
    /// <param name="background">Optional background mode used during capture.</param>
    /// <param name="layoutMode">Strict fail-fast or best-effort fallback layout mode.</param>
    /// <param name="avoidObstacles">Optional additional pixel-space obstacle rectangles to avoid during auto-layout.</param>
    /// <param name="crop">Optional resolved pixel-space crop rectangle applied to the captured screenshot.</param>
    /// <param name="canvasPadding">Optional outer canvas padding applied around the screenshot.</param>
    /// <param name="canvasBackground">Optional CSS background color used for outer canvas padding.</param>
    public AnnotatedScreenshot(
        Screenshot screenshot,
        IReadOnlyList<SidecarBounds> bounds,
        IReadOnlyList<AnnotationSpec> annotations,
        AnnotationTheme? theme,
        string? imagePath,
        string? background,
        AnnotationLayoutMode layoutMode,
        IReadOnlyList<PixelRect>? avoidObstacles = null,
        ScreenshotRect? crop = null,
        CanvasPadding? canvasPadding = null,
        string? canvasBackground = null
    )
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(annotations);
        if (!Enum.IsDefined(layoutMode))
        {
            throw new ArgumentOutOfRangeException(nameof(layoutMode), layoutMode, "Unsupported annotation layout mode.");
        }

        PixelRect[] copiedAvoid = [];
        if (avoidObstacles is { Count: > 0 })
        {
            copiedAvoid = new PixelRect[avoidObstacles.Count];
            for (var i = 0; i < avoidObstacles.Count; i++)
            {
                var rect = avoidObstacles[i];
                if (
                    !double.IsFinite(rect.X)
                    || !double.IsFinite(rect.Y)
                    || !double.IsFinite(rect.Width)
                    || !double.IsFinite(rect.Height)
                    || rect.Width <= 0
                    || rect.Height <= 0
                )
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(avoidObstacles),
                        rect,
                        "Avoid obstacle coordinates must be finite with positive width and height."
                    );
                }

                copiedAvoid[i] = rect;
            }
        }

        if (crop is { } cropRect)
        {
            ScreenshotCropSpec.ValidateRectDimensions(cropRect, nameof(crop));
        }

        if (canvasBackground is not null)
        {
            _ = CssColorParser.ParseCanvasBackground(canvasBackground, nameof(canvasBackground));
        }

        Screenshot = screenshot;
        Bounds = bounds.ToArray();
        Annotations = annotations.ToArray();
        Theme = theme ?? AnnotationTheme.Default;
        ImagePath = string.IsNullOrWhiteSpace(imagePath) ? "screenshot.png" : imagePath;
        Background = background;
        LayoutMode = layoutMode;
        AvoidObstacles = Array.AsReadOnly(copiedAvoid);
        Crop = crop;
        CanvasPadding = canvasPadding is { IsZero: false } nonZeroPadding ? nonZeroPadding : null;
        CanvasBackground = CanvasPadding is not null ? (canvasBackground?.Trim() ?? CssColorParser.DefaultCanvasBackground) : null;
        _boundsById = Bounds.ToDictionary(b => b.Id, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets the underlying captured screenshot.
    /// </summary>
    public Screenshot Screenshot { get; }

    /// <summary>
    /// Gets the resolved element bounds referenced by annotations.
    /// </summary>
    public IReadOnlyList<SidecarBounds> Bounds { get; }

    /// <summary>
    /// Gets the ordered annotation specifications.
    /// </summary>
    public IReadOnlyList<AnnotationSpec> Annotations { get; }

    /// <summary>
    /// Gets the visual theme tokens.
    /// </summary>
    public AnnotationTheme Theme { get; }

    /// <summary>
    /// Gets the relative or display PNG path written to linked SVGs and sidecar JSON.
    /// </summary>
    public string ImagePath { get; }

    /// <summary>
    /// Gets the optional background mode reported for capture.
    /// </summary>
    public string? Background { get; }

    /// <summary>
    /// Gets the annotation auto-layout mode (<see cref="AnnotationLayoutMode.Strict"/> by default).
    /// </summary>
    public AnnotationLayoutMode LayoutMode { get; }

    /// <summary>
    /// Gets explicit pixel-space obstacle rectangles avoided during auto-layout in addition to auto-captured leaf UI obstacles.
    /// </summary>
    public IReadOnlyList<PixelRect> AvoidObstacles { get; }

    /// <summary>
    /// Gets the resolved pixel-space crop rectangle applied to the captured screenshot, or <see langword="null"/> when uncropped.
    /// </summary>
    public ScreenshotRect? Crop { get; }

    /// <summary>
    /// Gets the non-zero outer canvas padding applied around the screenshot, or <see langword="null"/> when unpadded.
    /// </summary>
    public CanvasPadding? CanvasPadding { get; }

    /// <summary>
    /// Gets the CSS background color used for outer canvas padding when <see cref="CanvasPadding"/> is non-zero; otherwise <see langword="null"/>.
    /// </summary>
    public string? CanvasBackground { get; }

    /// <summary>
    /// Looks up the resolved bounding box for <paramref name="targetId"/>.
    /// </summary>
    /// <param name="targetId">Target identifier.</param>
    /// <returns>The resolved bounding box.</returns>
    /// <exception cref="KeyNotFoundException">Target id was not present in <see cref="Bounds"/>.</exception>
    public SidecarBounds GetBounds(string targetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        if (_boundsById.TryGetValue(targetId, out var bounds))
        {
            return bounds;
        }

        throw new KeyNotFoundException($"Annotation target '{targetId}' was not found in resolved screenshot bounds.");
    }

    /// <summary>
    /// Generates a standalone SVG 1.1 or 2.0 overlay referencing or embedding the PNG image.
    /// </summary>
    /// <param name="embedPng"><see langword="true"/> to embed base64 PNG bytes inside the SVG; <see langword="false"/> to link <see cref="ImagePath"/>.</param>
    /// <param name="version">Target SVG specification version.</param>
    /// <returns>SVG XML document string.</returns>
    public string ToSvg(bool embedPng = false, SvgVersion version = SvgVersion.Svg11) => SvgRenderer.Render(this, embedPng, version);

    /// <summary>
    /// Builds the versioned (<c>v: 1</c>) <see cref="SidecarDocument"/> describing this annotated screenshot.
    /// </summary>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <returns>Sidecar document model.</returns>
    public SidecarDocument ToSidecar(string? imagePath = null) =>
        new()
        {
            V = SidecarDocument.CurrentVersion,
            Image = new SidecarImage
            {
                Path = string.IsNullOrWhiteSpace(imagePath) ? ImagePath : imagePath,
                Format = Screenshot.Format,
                PixelWidth = Screenshot.PixelWidth,
                PixelHeight = Screenshot.PixelHeight,
                DpiX = Screenshot.DpiX,
                DpiY = Screenshot.DpiY,
                Background = Background,
                Crop = Crop,
                CanvasPadding = CanvasPadding,
                CanvasBackground = CanvasBackground,
            },
            Bounds = Bounds,
            Theme = Theme,
            LayoutMode = LayoutMode == AnnotationLayoutMode.Strict ? null : ScreenshotLayoutModes.BestEffort,
            Annotations = Annotations
                .Select(a => new SidecarAnnotation
                {
                    Type = a.Type,
                    TargetId = a.TargetId,
                    FromTargetId = a.FromTargetId,
                    ToTargetId = a.ToTargetId,
                    Label = a.Label,
                    Placement = a.Placement?.ToString().ToLowerInvariant(),
                    CalloutStyle = a.CalloutStyle?.ToString().ToLowerInvariant(),
                    Step = a.Step,
                    Spotlight = a.Spotlight ? true : null,
                    Mode = a.Mode?.ToString(),
                    Style = a.Style,
                })
                .ToArray(),
        };

    /// <summary>
    /// Serializes <see cref="ToSidecar"/> to formatted JSON.
    /// </summary>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <returns>Sidecar JSON string.</returns>
    public string ToSidecarJson(string? imagePath = null) => SidecarJson.Serialize(ToSidecar(imagePath));

    /// <summary>
    /// Writes the SVG overlay to <paramref name="svgPath"/> and optionally writes the sidecar JSON.
    /// </summary>
    /// <param name="svgPath">Destination SVG file path.</param>
    /// <param name="embedPng"><see langword="true"/> to embed the PNG inside the SVG.</param>
    /// <param name="sidecarPath">Optional sidecar <c>.graft.json</c> output path.</param>
    /// <param name="version">Target SVG specification version.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all requested files are written.</returns>
    public async Task SaveSvgAsync(
        string svgPath,
        bool embedPng = false,
        string? sidecarPath = null,
        SvgVersion version = SvgVersion.Svg11,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgPath);
        var svg = ToSvg(embedPng, version);
        var fullSvg = Path.GetFullPath(svgPath);
        EnsureDirectory(fullSvg);
        await File.WriteAllTextAsync(fullSvg, svg, Utf8NoBom, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(sidecarPath))
        {
            await SidecarJson.WriteAsync(sidecarPath, ToSidecar(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes the sidecar JSON document to <paramref name="sidecarPath"/>.
    /// </summary>
    /// <param name="sidecarPath">Destination sidecar JSON path.</param>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public Task SaveSidecarAsync(string sidecarPath, string? imagePath = null, CancellationToken cancellationToken = default) =>
        SidecarJson.WriteAsync(sidecarPath, ToSidecar(imagePath), cancellationToken);

    /// <summary>
    /// Renders a self-contained baked PNG using <paramref name="renderer"/>.
    /// </summary>
    /// <param name="renderer">Baked PNG renderer implementation (for example from <c>Graft.Docs.Skia</c>).</param>
    /// <returns>Baked PNG bytes.</returns>
    public byte[] RenderBakedPng(IAnnotationRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.RenderPng(this);
    }

    /// <summary>
    /// Renders and saves a self-contained baked PNG using <paramref name="renderer"/>, plus an optional sidecar JSON file.
    /// </summary>
    /// <param name="renderer">Baked PNG renderer implementation.</param>
    /// <param name="path">Destination PNG path.</param>
    /// <param name="sidecarPath">Optional sidecar JSON path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all requested files are written.</returns>
    public async Task SaveBakedPngAsync(
        IAnnotationRenderer renderer,
        string path,
        string? sidecarPath = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = renderer.RenderPng(this);
        var fullPath = Path.GetFullPath(path);
        EnsureDirectory(fullPath);
        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(sidecarPath))
        {
            await SidecarJson.WriteAsync(sidecarPath, ToSidecar(Path.GetFileName(fullPath)), cancellationToken).ConfigureAwait(false);
        }
    }

    private static void EnsureDirectory(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
