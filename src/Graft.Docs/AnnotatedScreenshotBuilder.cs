using Graft.Core;
using Graft.Core.Imaging;
using Graft.Protocol.Messages;

namespace Graft.Docs;

/// <summary>
/// Fluent builder for attaching vector highlights, callouts, numbered steps, arrows, and redactions to a <see cref="Screenshot"/>.
/// </summary>
public sealed class AnnotatedScreenshotBuilder
{
    private readonly Screenshot _screenshot;
    private readonly List<SidecarBounds> _bounds = [];
    private readonly Dictionary<string, SidecarBounds> _boundsById = new(StringComparer.Ordinal);
    private readonly List<AnnotationSpec> _annotations = [];
    private readonly List<PixelRect> _avoidObstacles = [];
    private AnnotationTheme _theme;
    private string? _imagePath;
    private string? _background;
    private AnnotationLayoutMode _layoutMode = AnnotationLayoutMode.Strict;
    private BuilderCropConfig? _crop;
    private CanvasPadding? _canvasPadding;
    private string? _canvasBackground;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotatedScreenshotBuilder"/> class.
    /// </summary>
    /// <param name="screenshot">Captured screenshot carrying optional atomic bounds.</param>
    /// <param name="theme">Optional initial theme tokens.</param>
    /// <param name="imagePath">Optional relative or display PNG path.</param>
    /// <param name="background">Optional background mode used during capture.</param>
    public AnnotatedScreenshotBuilder(Screenshot screenshot, AnnotationTheme? theme = null, string? imagePath = null, string? background = null)
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        _screenshot = screenshot;
        _theme = theme ?? AnnotationTheme.Default;
        _imagePath = imagePath;
        _background = background;

        for (var i = 0; i < screenshot.Bounds.Count; i++)
        {
            var entry = screenshot.Bounds[i];
            if (!string.IsNullOrWhiteSpace(entry.Id))
            {
                RegisterExplicitBounds(entry.Id, entry, nameof(screenshot));
            }
            else if (!string.IsNullOrWhiteSpace(entry.AutomationId))
            {
                var uniqueId = AllocateUniqueAutomationId(entry.AutomationId);
                AddBounds(uniqueId, entry);
            }
            else
            {
                var uniqueId = AllocateFallbackId();
                AddBounds(uniqueId, entry);
            }
        }
    }

    /// <summary>
    /// Sets the visual theme tokens used by renderers and sidecar JSON.
    /// </summary>
    /// <param name="theme">Theme tokens.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder WithTheme(AnnotationTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _theme = theme;
        return this;
    }

    /// <summary>
    /// Sets the relative or display PNG path referenced by linked SVGs and sidecar JSON.
    /// </summary>
    /// <param name="imagePath">PNG path.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder WithImagePath(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        _imagePath = imagePath;
        return this;
    }

    /// <summary>
    /// Records the capture background mode in sidecar metadata.
    /// </summary>
    /// <param name="background">Background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder WithBackground(string? background)
    {
        _background = background;
        return this;
    }

    /// <summary>
    /// Sets the auto-layout mode (<see cref="AnnotationLayoutMode.Strict"/> by default, or <see cref="AnnotationLayoutMode.BestEffort"/>).
    /// </summary>
    /// <param name="layoutMode">Desired annotation auto-layout mode.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layoutMode"/> is not a defined <see cref="AnnotationLayoutMode"/> value.</exception>
    public AnnotatedScreenshotBuilder WithLayoutMode(AnnotationLayoutMode layoutMode)
    {
        if (!Enum.IsDefined(layoutMode))
        {
            throw new ArgumentOutOfRangeException(nameof(layoutMode), layoutMode, "Unsupported annotation layout mode.");
        }

        _layoutMode = layoutMode;
        return this;
    }

    /// <summary>
    /// Registers an existing bound target as an explicit obstacle avoided by auto-placed badges and callouts.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Avoid(string targetOrAutomationId)
    {
        var id = ResolveTargetId(targetOrAutomationId);
        var bounds = _boundsById[id];
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            _avoidObstacles.Add(new PixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        }

        return this;
    }

    /// <summary>
    /// Registers an explicit pixel-space rectangle as an obstacle avoided by auto-placed badges and callouts.
    /// </summary>
    /// <param name="rect">Pixel-space rectangle with non-negative origin and positive dimensions.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has negative origin or non-positive dimensions.</exception>
    public AnnotatedScreenshotBuilder Avoid(ScreenshotRect rect)
    {
        if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "Avoid rectangle requires x >= 0, y >= 0, width > 0, and height > 0.");
        }

        _avoidObstacles.Add(new PixelRect(rect.X, rect.Y, rect.Width, rect.Height));
        return this;
    }

    /// <summary>
    /// Configures an explicit pixel-space crop rectangle applied before outer canvas padding and annotation rendering.
    /// </summary>
    /// <param name="rect">Crop rectangle within the captured screenshot's pixel bounds.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has non-positive size or extends outside captured bounds.</exception>
    public AnnotatedScreenshotBuilder WithCrop(ScreenshotRect rect)
    {
        ScreenshotImageProcessor.ValidateCropRect(rect, _screenshot.PixelWidth, _screenshot.PixelHeight, nameof(rect));
        _crop = BuilderCropConfig.FromRect(rect);
        return this;
    }

    /// <summary>
    /// Configures an explicit pixel-space crop rectangle applied before outer canvas padding and annotation rendering.
    /// </summary>
    /// <param name="x">Zero-based left coordinate in captured PNG pixels.</param>
    /// <param name="y">Zero-based top coordinate in captured PNG pixels.</param>
    /// <param name="width">Crop width in PNG pixels.</param>
    /// <param name="height">Crop height in PNG pixels.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The rectangle has non-positive size or extends outside captured bounds.</exception>
    public AnnotatedScreenshotBuilder WithCrop(int x, int y, int width, int height) => WithCrop(new ScreenshotRect(x, y, width, height));

    /// <summary>
    /// Configures cropping to the union bounding box of one or more captured targets, optionally expanded by <paramref name="paddingPx"/>.
    /// </summary>
    /// <param name="targetOrAutomationIds">Non-empty list of target ids or automation ids present in screenshot bounds.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the union before clamping to captured bounds.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="targetOrAutomationIds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="targetOrAutomationIds"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">Any target is missing from captured screenshot bounds.</exception>
    public AnnotatedScreenshotBuilder WithCropTargets(IReadOnlyList<string> targetOrAutomationIds, int paddingPx = 0)
    {
        ArgumentNullException.ThrowIfNull(targetOrAutomationIds);
        if (targetOrAutomationIds.Count == 0)
        {
            throw new ArgumentException("Crop target list must contain at least one target id.", nameof(targetOrAutomationIds));
        }

        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Crop paddingPx must be non-negative.");
        }

        var resolvedIds = new string[targetOrAutomationIds.Count];
        for (var i = 0; i < targetOrAutomationIds.Count; i++)
        {
            resolvedIds[i] = ResolveTargetId(targetOrAutomationIds[i]);
        }

        _crop = BuilderCropConfig.FromTargetIds(resolvedIds, paddingPx);
        return this;
    }

    /// <summary>
    /// Configures automatic cropping to the minimal bounding box enclosing all annotations, optionally expanded by <paramref name="paddingPx"/>.
    /// </summary>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the annotation bounding box before clamping to captured bounds.</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public AnnotatedScreenshotBuilder WithCropToAnnotations(int paddingPx = 0)
    {
        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Crop paddingPx must be non-negative.");
        }

        _crop = BuilderCropConfig.FromAnnotations(paddingPx);
        return this;
    }

    /// <summary>
    /// Configures outer canvas padding added around the screenshot after cropping.
    /// </summary>
    /// <param name="padding">Non-negative per-side padding in pixels.</param>
    /// <param name="canvasBackground">Optional CSS background color (defaults to <c>"transparent"</c>).</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentException"><paramref name="canvasBackground"/> is not a valid CSS color.</exception>
    public AnnotatedScreenshotBuilder WithCanvasPadding(CanvasPadding padding, string? canvasBackground = null)
    {
        if (canvasBackground is not null)
        {
            _ = CssColorParser.ParseCanvasBackground(canvasBackground, nameof(canvasBackground));
        }

        _canvasPadding = padding;
        _canvasBackground = canvasBackground?.Trim();
        return this;
    }

    /// <summary>
    /// Configures uniform outer canvas padding added on all four sides after cropping.
    /// </summary>
    /// <param name="padding">Non-negative uniform padding in pixels.</param>
    /// <param name="canvasBackground">Optional CSS background color (defaults to <c>"transparent"</c>).</param>
    /// <returns>This builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="padding"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="canvasBackground"/> is not a valid CSS color.</exception>
    public AnnotatedScreenshotBuilder WithCanvasPadding(int padding, string? canvasBackground = null) =>
        WithCanvasPadding(CanvasPadding.Uniform(padding), canvasBackground);

    /// <summary>
    /// Adds a highlight rectangle around the target identified by <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(string targetOrAutomationId, bool spotlight = false) =>
        Highlight(AnnotationTarget.FromId(targetOrAutomationId), new HighlightOptions(Spotlight: spotlight), style: null);

    /// <summary>
    /// Adds a highlight rectangle around the target identified by <paramref name="targetOrAutomationId"/> with custom highlight options.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(string targetOrAutomationId, HighlightOptions options) =>
        Highlight(AnnotationTarget.FromId(targetOrAutomationId), options, style: null);

    /// <summary>
    /// Adds a styled highlight rectangle around the target identified by <paramref name="targetOrAutomationId"/> with custom highlight options.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(string targetOrAutomationId, HighlightOptions options, AnnotationStyle? style) =>
        Highlight(AnnotationTarget.FromId(targetOrAutomationId), options, style);

    /// <summary>
    /// Adds a styled highlight rectangle around the target identified by <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(string targetOrAutomationId, AnnotationStyle? style) =>
        Highlight(AnnotationTarget.FromId(targetOrAutomationId), new HighlightOptions(), style);

    /// <summary>
    /// Adds a styled highlight rectangle around the target identified by <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Caller target id or element automation id present in screenshot bounds.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(string targetOrAutomationId, bool spotlight, AnnotationStyle? style) =>
        Highlight(AnnotationTarget.FromId(targetOrAutomationId), new HighlightOptions(Spotlight: spotlight), style);

    /// <summary>
    /// Adds a highlight rectangle around a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(AnnotationTarget target, bool spotlight = false) =>
        Highlight(target, new HighlightOptions(Spotlight: spotlight), style: null);

    /// <summary>
    /// Adds a highlight rectangle around a single target, multi-target union, or explicit pixel rectangle with custom highlight options.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(AnnotationTarget target, HighlightOptions options) => Highlight(target, options, style: null);

    /// <summary>
    /// Adds a styled highlight rectangle around a single target, multi-target union, or explicit pixel rectangle with custom highlight options.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(AnnotationTarget target, HighlightOptions options, AnnotationStyle? style)
    {
        HighlightGeometry.ValidateHighlightOptions(options, nameof(options));
        var (targetId, targetIds, rect) = ResolveAnnotationTarget(target, nameof(target));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.HighlightType,
                TargetId = targetId,
                TargetIds = targetIds,
                Rect = rect,
                Spotlight = options.Spotlight,
                BorderPlacement = options.BorderPlacement,
                BorderOffsetPx = options.BorderOffsetPx,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds a highlight rectangle for an explicit pixel-space <paramref name="bounds"/> entry.
    /// </summary>
    /// <param name="bounds">Pixel-space bounding box.</param>
    /// <param name="id">Optional explicit target identifier.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(ScreenshotElementBounds bounds, string? id = null, bool spotlight = false) =>
        Highlight(bounds, id, spotlight, style: null);

    /// <summary>
    /// Adds a styled highlight rectangle for an explicit pixel-space <paramref name="bounds"/> entry.
    /// </summary>
    /// <param name="bounds">Pixel-space bounding box.</param>
    /// <param name="id">Optional explicit target identifier.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Highlight(ScreenshotElementBounds bounds, string? id, bool spotlight, AnnotationStyle? style)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        var resolvedId = RegisterExternalBounds(bounds, id);
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.HighlightType,
                TargetId = resolvedId,
                Spotlight = spotlight,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds a callout label bubble pointing at <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Callout(string targetOrAutomationId, string text, CalloutPlacement placement = CalloutPlacement.Auto) =>
        Callout(AnnotationTarget.FromId(targetOrAutomationId), text, placement, calloutStyle: null, style: null);

    /// <summary>
    /// Adds a callout label bubble pointing at a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Callout(AnnotationTarget target, string text, CalloutPlacement placement = CalloutPlacement.Auto) =>
        Callout(target, text, placement, calloutStyle: null, style: null);

    /// <summary>
    /// Adds a callout label bubble with a specific <paramref name="calloutStyle"/> and optional <paramref name="style"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="calloutStyle">Callout shape variant (<see cref="CalloutStyle.Leader"/>, <see cref="CalloutStyle.Speech"/>, <see cref="CalloutStyle.Tag"/>, or <see cref="CalloutStyle.Plain"/>).</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Callout(string targetOrAutomationId, string text, CalloutStyle calloutStyle, AnnotationStyle? style = null) =>
        Callout(AnnotationTarget.FromId(targetOrAutomationId), text, CalloutPlacement.Auto, calloutStyle, style);

    /// <summary>
    /// Adds a callout label bubble pointing at <paramref name="targetOrAutomationId"/> with custom shape and style overrides.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="calloutStyle">Optional callout shape variant overriding <see cref="AnnotationTheme.CalloutStyle"/>.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Callout(
        string targetOrAutomationId,
        string text,
        CalloutPlacement placement,
        CalloutStyle? calloutStyle,
        AnnotationStyle? style = null
    ) => Callout(AnnotationTarget.FromId(targetOrAutomationId), text, placement, calloutStyle, style);

    /// <summary>
    /// Adds a callout label bubble pointing at a single target, multi-target union, or explicit pixel rectangle with custom shape and style overrides.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="calloutStyle">Optional callout shape variant overriding <see cref="AnnotationTheme.CalloutStyle"/>.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Callout(
        AnnotationTarget target,
        string text,
        CalloutPlacement placement,
        CalloutStyle? calloutStyle,
        AnnotationStyle? style = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (calloutStyle is { } cs && !Enum.IsDefined(cs))
        {
            throw new ArgumentOutOfRangeException(nameof(calloutStyle), cs, "Unsupported callout style.");
        }

        var (targetId, targetIds, rect) = ResolveAnnotationTarget(target, nameof(target));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.CalloutType,
                TargetId = targetId,
                TargetIds = targetIds,
                Rect = rect,
                Label = text,
                Placement = placement,
                CalloutStyle = calloutStyle,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds a numbered step badge anchored to <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder NumberedStep(string targetOrAutomationId, int step) =>
        NumberedStep(AnnotationTarget.FromId(targetOrAutomationId), step, style: null);

    /// <summary>
    /// Adds a styled numbered step badge anchored to <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="step">Positive step number.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder NumberedStep(string targetOrAutomationId, int step, AnnotationStyle? style) =>
        NumberedStep(AnnotationTarget.FromId(targetOrAutomationId), step, style);

    /// <summary>
    /// Adds a numbered step badge anchored to a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder NumberedStep(AnnotationTarget target, int step) => NumberedStep(target, step, style: null);

    /// <summary>
    /// Adds a styled numbered step badge anchored to a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="step">Positive step number.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder NumberedStep(AnnotationTarget target, int step, AnnotationStyle? style)
    {
        if (step <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "Step number must be positive.");
        }

        var (targetId, targetIds, rect) = ResolveAnnotationTarget(target, nameof(target));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.BadgeType,
                TargetId = targetId,
                TargetIds = targetIds,
                Rect = rect,
                Step = step,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds a string-labeled badge (such as <c>"7-1"</c> or <c>"1-a"</c>) anchored to <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="label">Non-empty badge label without XML control characters.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Badge(string targetOrAutomationId, string label, AnnotationStyle? style = null) =>
        Badge(AnnotationTarget.FromId(targetOrAutomationId), label, style);

    /// <summary>
    /// Adds a string-labeled badge (such as <c>"7-1"</c> or <c>"1-a"</c>) anchored to a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="label">Non-empty badge label without XML control characters.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Badge(AnnotationTarget target, string label, AnnotationStyle? style = null)
    {
        AnnotationStyleResolver.ValidateBadgeLabel(label, nameof(label));
        var (targetId, targetIds, rect) = ResolveAnnotationTarget(target, nameof(target));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.BadgeType,
                TargetId = targetId,
                TargetIds = targetIds,
                Rect = rect,
                Label = label,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds an arrow connecting <paramref name="fromTargetOrAutomationId"/> to <paramref name="toTargetOrAutomationId"/>.
    /// </summary>
    /// <param name="fromTargetOrAutomationId">Source target id or automation id.</param>
    /// <param name="toTargetOrAutomationId">Destination target id or automation id.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Arrow(string fromTargetOrAutomationId, string toTargetOrAutomationId, string? label = null) =>
        Arrow(AnnotationTarget.FromId(fromTargetOrAutomationId), AnnotationTarget.FromId(toTargetOrAutomationId), label, style: null);

    /// <summary>
    /// Adds a styled arrow connecting <paramref name="fromTargetOrAutomationId"/> to <paramref name="toTargetOrAutomationId"/>.
    /// </summary>
    /// <param name="fromTargetOrAutomationId">Source target id or automation id.</param>
    /// <param name="toTargetOrAutomationId">Destination target id or automation id.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Arrow(string fromTargetOrAutomationId, string toTargetOrAutomationId, string? label, AnnotationStyle? style) =>
        Arrow(AnnotationTarget.FromId(fromTargetOrAutomationId), AnnotationTarget.FromId(toTargetOrAutomationId), label, style);

    /// <summary>
    /// Adds an arrow connecting <paramref name="from"/> to <paramref name="to"/>, where each side may independently be
    /// a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="from">Discriminated source annotation target.</param>
    /// <param name="to">Discriminated destination annotation target.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Arrow(AnnotationTarget from, AnnotationTarget to, string? label = null) => Arrow(from, to, label, style: null);

    /// <summary>
    /// Adds a styled arrow connecting <paramref name="from"/> to <paramref name="to"/>, where each side may independently be
    /// a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="from">Discriminated source annotation target.</param>
    /// <param name="to">Discriminated destination annotation target.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Arrow(AnnotationTarget from, AnnotationTarget to, string? label, AnnotationStyle? style)
    {
        var (fromId, fromIds, fromRect) = ResolveAnnotationTarget(from, nameof(from));
        var (toId, toIds, toRect) = ResolveAnnotationTarget(to, nameof(to));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.ArrowType,
                FromTargetId = fromId,
                FromTargetIds = fromIds,
                FromRect = fromRect,
                ToTargetId = toId,
                ToTargetIds = toIds,
                ToRect = toRect,
                Label = label,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Adds a redaction box covering <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="mode">Redaction mode (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>, or <see cref="RedactionMode.Pixelate"/>).</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Redact(string targetOrAutomationId, RedactionMode mode = RedactionMode.Solid) =>
        Redact(AnnotationTarget.FromId(targetOrAutomationId), mode, style: null);

    /// <summary>
    /// Adds a styled redaction box covering <paramref name="targetOrAutomationId"/>.
    /// </summary>
    /// <param name="targetOrAutomationId">Target id or element automation id.</param>
    /// <param name="mode">Redaction mode (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>, or <see cref="RedactionMode.Pixelate"/>).</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Redact(string targetOrAutomationId, RedactionMode mode, AnnotationStyle? style) =>
        Redact(AnnotationTarget.FromId(targetOrAutomationId), mode, style);

    /// <summary>
    /// Adds a redaction box covering a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="mode">Redaction mode (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>, or <see cref="RedactionMode.Pixelate"/>).</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Redact(AnnotationTarget target, RedactionMode mode = RedactionMode.Solid) => Redact(target, mode, style: null);

    /// <summary>
    /// Adds a styled redaction box covering a single target, multi-target union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated annotation target.</param>
    /// <param name="mode">Redaction mode (<see cref="RedactionMode.Solid"/>, <see cref="RedactionMode.Blur"/>, or <see cref="RedactionMode.Pixelate"/>).</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This builder instance.</returns>
    public AnnotatedScreenshotBuilder Redact(AnnotationTarget target, RedactionMode mode, AnnotationStyle? style)
    {
        var (targetId, targetIds, rect) = ResolveAnnotationTarget(target, nameof(target));
        _annotations.Add(
            new AnnotationSpec
            {
                Type = AnnotationSpec.RedactType,
                TargetId = targetId,
                TargetIds = targetIds,
                Rect = rect,
                Mode = mode,
                Style = style,
            }
        );
        return this;
    }

    /// <summary>
    /// Builds the immutable <see cref="AnnotatedScreenshot"/> instance, applying any configured crop and outer canvas padding.
    /// </summary>
    /// <returns>Annotated screenshot document.</returns>
    public AnnotatedScreenshot Build()
    {
        var padding = _canvasPadding ?? CanvasPadding.Zero;
        var resolvedCrop = ResolveCropRect();

        if (resolvedCrop is null && padding.IsZero)
        {
            return new AnnotatedScreenshot(_screenshot, _bounds, _annotations, _theme, _imagePath, _background, _layoutMode, _avoidObstacles);
        }

        var referencedIds = CollectReferencedBoundIds();
        var shiftedSidecarBounds = new List<SidecarBounds>(_bounds.Count);
        var shiftedElementBounds = new List<ScreenshotElementBounds>(_bounds.Count);

        foreach (var entry in _bounds)
        {
            if (ScreenshotImageProcessor.TryTransformBounds(entry.X, entry.Y, entry.Width, entry.Height, resolvedCrop, padding, out var shifted))
            {
                shiftedSidecarBounds.Add(
                    new SidecarBounds
                    {
                        Id = entry.Id,
                        AutomationId = entry.AutomationId,
                        X = shifted.X,
                        Y = shifted.Y,
                        Width = shifted.Width,
                        Height = shifted.Height,
                    }
                );
                shiftedElementBounds.Add(
                    new ScreenshotElementBounds
                    {
                        Id = entry.Id,
                        AutomationId = entry.AutomationId,
                        X = shifted.X,
                        Y = shifted.Y,
                        Width = shifted.Width,
                        Height = shifted.Height,
                    }
                );
            }
            else if (referencedIds.Contains(entry.Id))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(_crop),
                    $"Annotation target '{entry.Id}' ({entry.X}, {entry.Y}, {entry.Width}x{entry.Height}) does not intersect the crop rectangle ({resolvedCrop!.Value.X}, {resolvedCrop.Value.Y}, {resolvedCrop.Value.Width}x{resolvedCrop.Value.Height})."
                );
            }
        }

        var shiftedAvoid = TransformAvoidObstacles(_avoidObstacles, resolvedCrop, padding);
        var transformedScreenshot = ScreenshotImageProcessor.TransformPixels(
            _screenshot,
            resolvedCrop,
            padding,
            _canvasBackground,
            shiftedElementBounds
        );

        var shiftedAnnotations = ShiftAnnotationRects(_annotations, resolvedCrop, padding);

        return new AnnotatedScreenshot(
            transformedScreenshot,
            shiftedSidecarBounds,
            shiftedAnnotations,
            _theme,
            _imagePath,
            _background,
            _layoutMode,
            shiftedAvoid,
            crop: resolvedCrop,
            canvasPadding: padding.IsZero ? null : padding,
            canvasBackground: padding.IsZero ? null : (_canvasBackground ?? CssColorParser.DefaultCanvasBackground)
        );
    }

    /// <summary>
    /// Builds the annotated screenshot and renders a standalone SVG overlay.
    /// </summary>
    /// <param name="embedPng"><see langword="true"/> to embed PNG bytes inside the SVG.</param>
    /// <param name="version">Target SVG specification version.</param>
    /// <returns>SVG XML document string.</returns>
    public string ToSvg(bool embedPng = false, SvgVersion version = SvgVersion.Svg11) => Build().ToSvg(embedPng, version);

    /// <summary>
    /// Builds the annotated screenshot and returns its <c>v: 1</c> sidecar model.
    /// </summary>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <returns>Sidecar document model.</returns>
    public SidecarDocument ToSidecar(string? imagePath = null) => Build().ToSidecar(imagePath);

    /// <summary>
    /// Builds the annotated screenshot and serializes its <c>v: 1</c> sidecar JSON.
    /// </summary>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <returns>Sidecar JSON string.</returns>
    public string ToSidecarJson(string? imagePath = null) => Build().ToSidecarJson(imagePath);

    /// <summary>
    /// Builds and writes the SVG overlay plus an optional sidecar JSON file.
    /// </summary>
    /// <param name="svgPath">Destination SVG path.</param>
    /// <param name="embedPng"><see langword="true"/> to embed PNG bytes inside the SVG.</param>
    /// <param name="sidecarPath">Optional sidecar JSON path.</param>
    /// <param name="version">Target SVG specification version.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all files are written.</returns>
    public Task SaveSvgAsync(
        string svgPath,
        bool embedPng = false,
        string? sidecarPath = null,
        SvgVersion version = SvgVersion.Svg11,
        CancellationToken cancellationToken = default
    ) => Build().SaveSvgAsync(svgPath, embedPng, sidecarPath, version, cancellationToken);

    /// <summary>
    /// Builds and writes the sidecar JSON file.
    /// </summary>
    /// <param name="sidecarPath">Destination sidecar JSON path.</param>
    /// <param name="imagePath">Optional override for <see cref="SidecarImage.Path"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public Task SaveSidecarAsync(string sidecarPath, string? imagePath = null, CancellationToken cancellationToken = default) =>
        Build().SaveSidecarAsync(sidecarPath, imagePath, cancellationToken);

    /// <summary>
    /// Builds and saves a baked PNG using <paramref name="renderer"/>, plus an optional sidecar JSON file.
    /// </summary>
    /// <param name="renderer">Baked PNG renderer implementation.</param>
    /// <param name="path">Destination PNG path.</param>
    /// <param name="sidecarPath">Optional sidecar JSON path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all files are written.</returns>
    public Task SaveBakedPngAsync(
        IAnnotationRenderer renderer,
        string path,
        string? sidecarPath = null,
        CancellationToken cancellationToken = default
    ) => Build().SaveBakedPngAsync(renderer, path, sidecarPath, cancellationToken);

    private (string? TargetId, IReadOnlyList<string>? TargetIds, ScreenshotRect? Rect) ResolveAnnotationTarget(
        AnnotationTarget target,
        string paramName
    )
    {
        target.EnsureInitialized(paramName);

        if (target.TargetId is not null)
        {
            return (ResolveTargetId(target.TargetId), null, null);
        }

        if (target.TargetIds is not null)
        {
            var resolved = new string[target.TargetIds.Count];
            for (var i = 0; i < target.TargetIds.Count; i++)
            {
                resolved[i] = ResolveTargetId(target.TargetIds[i]);
            }

            return (null, Array.AsReadOnly(resolved), null);
        }

        var rect = target.Rect!.Value;
        rect.ValidateWithin(_screenshot.PixelWidth, _screenshot.PixelHeight, paramName);
        return (null, null, rect);
    }

    private string ResolveTargetId(string targetOrAutomationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetOrAutomationId);
        if (_boundsById.ContainsKey(targetOrAutomationId))
        {
            return targetOrAutomationId;
        }

        foreach (var entry in _bounds)
        {
            if (string.Equals(entry.AutomationId, targetOrAutomationId, StringComparison.Ordinal))
            {
                return entry.Id;
            }
        }

        throw new InvalidOperationException(
            $"Target '{targetOrAutomationId}' is not present in the captured screenshot bounds. Pass it in ScreenshotCaptureOptions.Targets."
        );
    }

    private string RegisterExternalBounds(ScreenshotElementBounds bounds, string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            return RegisterExplicitBounds(id, bounds, nameof(id));
        }

        if (!string.IsNullOrWhiteSpace(bounds.Id))
        {
            return RegisterExplicitBounds(bounds.Id, bounds, nameof(bounds));
        }

        var uniqueId = !string.IsNullOrWhiteSpace(bounds.AutomationId) ? AllocateUniqueAutomationId(bounds.AutomationId) : AllocateFallbackId();
        AddBounds(uniqueId, bounds);
        return uniqueId;
    }

    private string RegisterExplicitBounds(string id, ScreenshotElementBounds bounds, string paramName)
    {
        if (_boundsById.TryGetValue(id, out var existing))
        {
            if (existing.X == bounds.X && existing.Y == bounds.Y && existing.Width == bounds.Width && existing.Height == bounds.Height)
            {
                return id;
            }

            throw new ArgumentException($"Target id '{id}' is already registered with different bounds.", paramName);
        }

        AddBounds(id, bounds);
        return id;
    }

    private string AllocateUniqueAutomationId(string automationId)
    {
        if (!_boundsById.ContainsKey(automationId))
        {
            return automationId;
        }

        var suffix = 2;
        while (true)
        {
            var candidate = $"{automationId}-{suffix++}";
            if (!_boundsById.ContainsKey(candidate))
            {
                return candidate;
            }
        }
    }

    private string AllocateFallbackId()
    {
        var index = _bounds.Count;
        while (true)
        {
            var candidate = $"target-{index++}";
            if (!_boundsById.ContainsKey(candidate))
            {
                return candidate;
            }
        }
    }

    private void AddBounds(string id, ScreenshotElementBounds entry)
    {
        var sidecar = new SidecarBounds
        {
            Id = id,
            AutomationId = entry.AutomationId,
            X = entry.X,
            Y = entry.Y,
            Width = entry.Width,
            Height = entry.Height,
        };
        _boundsById[id] = sidecar;
        _bounds.Add(sidecar);
    }

    private ScreenshotRect? ResolveCropRect()
    {
        if (_crop is null)
        {
            return null;
        }

        switch (_crop.Kind)
        {
            case ScreenshotCropKind.Rect:
            {
                var rect = _crop.Rect!.Value;
                ScreenshotImageProcessor.ValidateCropRect(rect, _screenshot.PixelWidth, _screenshot.PixelHeight, "crop");
                return rect;
            }

            case ScreenshotCropKind.Targets:
            {
                var rects = _crop.TargetIds!.Select(id =>
                {
                    var b = _boundsById[id];
                    return (b.X, b.Y, b.Width, b.Height);
                });
                return ScreenshotImageProcessor.ResolveClampedUnion(rects, _crop.PaddingPx, _screenshot.PixelWidth, _screenshot.PixelHeight, "crop");
            }

            case ScreenshotCropKind.Annotations:
            {
                if (_annotations.Count == 0)
                {
                    throw new InvalidOperationException("Annotation auto-crop requires at least one annotation.");
                }

                var rects = new List<(int X, int Y, int Width, int Height)>(_annotations.Count);
                foreach (var annotation in _annotations)
                {
                    CollectAnnotationAutoCropBounds(annotation, rects);
                }

                return ScreenshotImageProcessor.ResolveClampedUnion(rects, _crop.PaddingPx, _screenshot.PixelWidth, _screenshot.PixelHeight, "crop");
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(_crop), _crop.Kind, "Unsupported crop kind.");
        }
    }

    private void CollectAnnotationAutoCropBounds(AnnotationSpec annotation, List<(int X, int Y, int Width, int Height)> output)
    {
        if (string.Equals(annotation.Type, AnnotationSpec.ArrowType, StringComparison.Ordinal))
        {
            CollectSlotAutoCropBounds(annotation.FromTargetId, annotation.FromTargetIds, annotation.FromRect, output);
            CollectSlotAutoCropBounds(annotation.ToTargetId, annotation.ToTargetIds, annotation.ToRect, output);
            return;
        }

        if (string.Equals(annotation.Type, AnnotationSpec.HighlightType, StringComparison.Ordinal))
        {
            var placement = annotation.BorderPlacement ?? _theme.HighlightBorderPlacement ?? HighlightBorderPlacement.Center;
            var offsetPx = annotation.BorderOffsetPx ?? _theme.HighlightBorderOffsetPx ?? 0.0;
            if (placement == HighlightBorderPlacement.Outside || (placement == HighlightBorderPlacement.Center && offsetPx > 0.0))
            {
                var targetRect = ResolveSlotPixelRect(annotation.TargetId, annotation.TargetIds, annotation.Rect);
                var resolvedStyle = AnnotationStyleResolver.ResolveHighlight(_theme, annotation.Style);
                var geometry = HighlightGeometry.Compute(targetRect, resolvedStyle.StrokeWidth, resolvedStyle.CornerRadius, placement, offsetPx);
                output.Add(ToEnclosingIntRect(geometry.OuterFootprint));
                return;
            }
        }

        CollectSlotAutoCropBounds(annotation.TargetId, annotation.TargetIds, annotation.Rect, output);
    }

    private void CollectSlotAutoCropBounds(
        string? targetId,
        IReadOnlyList<string>? targetIds,
        ScreenshotRect? rect,
        List<(int X, int Y, int Width, int Height)> output
    )
    {
        if (targetId is not null)
        {
            var b = _boundsById[targetId];
            output.Add((b.X, b.Y, b.Width, b.Height));
            return;
        }

        if (targetIds is not null)
        {
            for (var i = 0; i < targetIds.Count; i++)
            {
                var b = _boundsById[targetIds[i]];
                output.Add((b.X, b.Y, b.Width, b.Height));
            }

            return;
        }

        var r = rect!.Value;
        output.Add((r.X, r.Y, r.Width, r.Height));
    }

    private PixelRect ResolveSlotPixelRect(string? targetId, IReadOnlyList<string>? targetIds, ScreenshotRect? rect)
    {
        if (targetId is not null)
        {
            var b = _boundsById[targetId];
            return new PixelRect(b.X, b.Y, b.Width, b.Height);
        }

        if (targetIds is not null)
        {
            var minX = long.MaxValue;
            var minY = long.MaxValue;
            var maxRight = long.MinValue;
            var maxBottom = long.MinValue;
            for (var i = 0; i < targetIds.Count; i++)
            {
                var b = _boundsById[targetIds[i]];
                var left = (long)b.X;
                var top = (long)b.Y;
                minX = Math.Min(minX, left);
                minY = Math.Min(minY, top);
                maxRight = Math.Max(maxRight, left + b.Width);
                maxBottom = Math.Max(maxBottom, top + b.Height);
            }

            return new PixelRect(minX, minY, maxRight - minX, maxBottom - minY);
        }

        var r = rect!.Value;
        return new PixelRect(r.X, r.Y, r.Width, r.Height);
    }

    private static (int X, int Y, int Width, int Height) ToEnclosingIntRect(PixelRect rect)
    {
        var left = ClampToEnclosingInt(Math.Floor(rect.X));
        var top = ClampToEnclosingInt(Math.Floor(rect.Y));
        var right = ClampToEnclosingInt(Math.Ceiling(rect.X + rect.Width));
        var bottom = ClampToEnclosingInt(Math.Ceiling(rect.Y + rect.Height));
        return (left, top, (int)Math.Max(0L, (long)right - left), (int)Math.Max(0L, (long)bottom - top));
    }

    private static int ClampToEnclosingInt(double value)
    {
        const int min = int.MinValue / 2;
        const int max = int.MaxValue / 2;
        if (!double.IsFinite(value))
        {
            return value > 0.0 ? max : (value < 0.0 ? min : 0);
        }

        return (int)Math.Clamp(value, min, max);
    }

    private static List<AnnotationSpec> ShiftAnnotationRects(
        IReadOnlyList<AnnotationSpec> annotations,
        ScreenshotRect? resolvedCrop,
        CanvasPadding padding
    )
    {
        var shifted = new List<AnnotationSpec>(annotations.Count);
        foreach (var annotation in annotations)
        {
            var rect = ShiftExplicitRect(annotation.Rect, "rect", resolvedCrop, padding);
            var fromRect = ShiftExplicitRect(annotation.FromRect, "fromRect", resolvedCrop, padding);
            var toRect = ShiftExplicitRect(annotation.ToRect, "toRect", resolvedCrop, padding);

            if (rect == annotation.Rect && fromRect == annotation.FromRect && toRect == annotation.ToRect)
            {
                shifted.Add(annotation);
                continue;
            }

            shifted.Add(
                new AnnotationSpec
                {
                    Type = annotation.Type,
                    TargetId = annotation.TargetId,
                    TargetIds = annotation.TargetIds,
                    Rect = rect,
                    FromTargetId = annotation.FromTargetId,
                    FromTargetIds = annotation.FromTargetIds,
                    FromRect = fromRect,
                    ToTargetId = annotation.ToTargetId,
                    ToTargetIds = annotation.ToTargetIds,
                    ToRect = toRect,
                    Label = annotation.Label,
                    Placement = annotation.Placement,
                    CalloutStyle = annotation.CalloutStyle,
                    Step = annotation.Step,
                    Spotlight = annotation.Spotlight,
                    BorderPlacement = annotation.BorderPlacement,
                    BorderOffsetPx = annotation.BorderOffsetPx,
                    Mode = annotation.Mode,
                    Style = annotation.Style,
                }
            );
        }

        return shifted;
    }

    private static ScreenshotRect? ShiftExplicitRect(ScreenshotRect? rect, string slotName, ScreenshotRect? resolvedCrop, CanvasPadding padding)
    {
        if (rect is not { } r)
        {
            return null;
        }

        if (!ScreenshotImageProcessor.TryTransformBounds(r.X, r.Y, r.Width, r.Height, resolvedCrop, padding, out var shifted))
        {
            throw new ArgumentOutOfRangeException(
                nameof(_crop),
                $"Annotation explicit {slotName} ({r.X}, {r.Y}, {r.Width}x{r.Height}) does not intersect the crop rectangle ({resolvedCrop!.Value.X}, {resolvedCrop.Value.Y}, {resolvedCrop.Value.Width}x{resolvedCrop.Value.Height})."
            );
        }

        return new ScreenshotRect(shifted.X, shifted.Y, shifted.Width, shifted.Height);
    }

    private HashSet<string> CollectReferencedBoundIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var annotation in _annotations)
        {
            AddBoundId(ids, annotation.TargetId);
            AddBoundIds(ids, annotation.TargetIds);
            AddBoundId(ids, annotation.FromTargetId);
            AddBoundIds(ids, annotation.FromTargetIds);
            AddBoundId(ids, annotation.ToTargetId);
            AddBoundIds(ids, annotation.ToTargetIds);
        }

        return ids;
    }

    private static void AddBoundId(HashSet<string> ids, string? id)
    {
        if (id is not null)
        {
            ids.Add(id);
        }
    }

    private static void AddBoundIds(HashSet<string> ids, IReadOnlyList<string>? targetIds)
    {
        if (targetIds is null)
        {
            return;
        }

        for (var i = 0; i < targetIds.Count; i++)
        {
            ids.Add(targetIds[i]);
        }
    }

    private static List<PixelRect> TransformAvoidObstacles(IReadOnlyList<PixelRect> avoidObstacles, ScreenshotRect? crop, CanvasPadding padding)
    {
        if (avoidObstacles.Count == 0)
        {
            return [];
        }

        var result = new List<PixelRect>(avoidObstacles.Count);
        foreach (var rect in avoidObstacles)
        {
            if (crop is { } cropRect)
            {
                var left = Math.Max(rect.X, cropRect.X);
                var top = Math.Max(rect.Y, cropRect.Y);
                var right = Math.Min(rect.Right, (double)cropRect.X + cropRect.Width);
                var bottom = Math.Min(rect.Bottom, (double)cropRect.Y + cropRect.Height);
                if (right <= left || bottom <= top)
                {
                    continue;
                }

                result.Add(new PixelRect(left - cropRect.X + padding.Left, top - cropRect.Y + padding.Top, right - left, bottom - top));
            }
            else
            {
                result.Add(new PixelRect(rect.X + padding.Left, rect.Y + padding.Top, rect.Width, rect.Height));
            }
        }

        return result;
    }

    private sealed record BuilderCropConfig(ScreenshotCropKind Kind, ScreenshotRect? Rect, IReadOnlyList<string>? TargetIds, int PaddingPx)
    {
        public static BuilderCropConfig FromRect(ScreenshotRect rect) => new(ScreenshotCropKind.Rect, rect, TargetIds: null, PaddingPx: 0);

        public static BuilderCropConfig FromTargetIds(IReadOnlyList<string> targetIds, int paddingPx) =>
            new(ScreenshotCropKind.Targets, Rect: null, targetIds, paddingPx);

        public static BuilderCropConfig FromAnnotations(int paddingPx) => new(ScreenshotCropKind.Annotations, Rect: null, TargetIds: null, paddingPx);
    }
}
