using Graft.Core;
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
    private AnnotationTheme _theme;
    private string? _imagePath;
    private string? _background;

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
    /// Builds the immutable <see cref="AnnotatedScreenshot"/> instance.
    /// </summary>
    /// <returns>Annotated screenshot document.</returns>
    public AnnotatedScreenshot Build() => new(_screenshot, _bounds, _annotations, _theme, _imagePath, _background);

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
}
