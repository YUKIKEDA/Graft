using System.Globalization;
using Graft.Core;
using Graft.Core.Imaging;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol.Messages;

namespace Graft.Docs;

/// <summary>
/// Fluent configurator used with <see cref="ScreenshotAnnotationExtensions.CaptureAnnotatedScreenshotAsync"/>.
/// </summary>
public sealed class SessionScreenshotAnnotator
{
    private readonly ScreenshotTargetRegistry _registry = new();
    private readonly List<Action<AnnotatedScreenshotBuilder>> _pendingActions = [];

    internal IReadOnlyList<ScreenshotTarget> Targets => _registry.Targets;

    internal IReadOnlyList<Action<AnnotatedScreenshotBuilder>> PendingActions => _pendingActions;

    internal AnnotationTheme Theme { get; private set; } = AnnotationTheme.Default;

    internal string? ImagePath { get; private set; }

    internal int? PaddingPx { get; private set; }

    internal string? Background { get; private set; } = "transparent";

    internal double? Dpi { get; private set; }

    internal AnnotationLayoutMode LayoutMode { get; private set; } = AnnotationLayoutMode.Strict;

    internal bool? AutoObstacles { get; private set; }

    internal bool HasAutoPlacedAnnotations { get; private set; }

    internal ScreenshotCropSpec? Crop { get; private set; }

    internal IReadOnlyList<string>? CropTargetIds { get; private set; }

    internal CanvasPadding? CanvasPadding { get; private set; }

    internal string? CanvasBackground { get; private set; }

    /// <summary>
    /// Sets the visual theme tokens.
    /// </summary>
    /// <param name="theme">Theme tokens.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator WithTheme(AnnotationTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        Theme = theme;
        return this;
    }

    /// <summary>
    /// Sets the relative or display PNG path written to linked SVGs and sidecar JSON.
    /// </summary>
    /// <param name="imagePath">PNG path.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator WithImagePath(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ImagePath = imagePath;
        return this;
    }

    /// <summary>
    /// Sets optional non-negative pixel padding around an element clip.
    /// </summary>
    /// <param name="paddingPx">Padding in pixels, or <see langword="null"/> for default behavior.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public SessionScreenshotAnnotator WithPaddingPx(int? paddingPx)
    {
        if (paddingPx is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Padding must be non-negative.");
        }

        PaddingPx = paddingPx;
        return this;
    }

    /// <summary>
    /// Sets the capture background mode (<c>transparent</c>, <c>theme</c>, or <c>white</c>).
    /// </summary>
    /// <param name="background">Background mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator WithBackground(string? background)
    {
        Background = background;
        return this;
    }

    /// <summary>
    /// Sets the fixed capture DPI override (<c>24.0</c>–<c>960.0</c>), or <see langword="null"/> to preserve monitor DPI.
    /// </summary>
    /// <param name="dpi">Fixed capture DPI override, or <see langword="null"/> to use the monitor DPI.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> is non-finite or outside [<see cref="ScreenshotDpi.MinDpi"/>, <see cref="ScreenshotDpi.MaxDpi"/>].</exception>
    public SessionScreenshotAnnotator WithDpi(double? dpi)
    {
        if (!ScreenshotDpi.IsValid(dpi))
        {
            throw new ArgumentOutOfRangeException(
                nameof(dpi),
                dpi,
                string.Create(CultureInfo.InvariantCulture, $"dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}.")
            );
        }

        Dpi = dpi;
        return this;
    }

    /// <summary>
    /// Sets the annotation auto-layout mode (<see cref="AnnotationLayoutMode.Strict"/> by default, or <see cref="AnnotationLayoutMode.BestEffort"/>).
    /// </summary>
    /// <param name="layoutMode">Desired annotation auto-layout mode.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layoutMode"/> is not a defined <see cref="AnnotationLayoutMode"/> value.</exception>
    public SessionScreenshotAnnotator WithLayoutMode(AnnotationLayoutMode layoutMode)
    {
        if (!Enum.IsDefined(layoutMode))
        {
            throw new ArgumentOutOfRangeException(nameof(layoutMode), layoutMode, "Unsupported annotation layout mode.");
        }

        LayoutMode = layoutMode;
        return this;
    }

    /// <summary>
    /// Overrides whether same-frame leaf UI obstacles are captured automatically (defaults to <see langword="true"/> when callouts or badges are present).
    /// </summary>
    /// <param name="enabled"><see langword="true"/> to request leaf UI obstacles; <see langword="false"/> to disable automatic obstacle capture.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator WithAutoObstacles(bool enabled = true)
    {
        AutoObstacles = enabled;
        return this;
    }

    /// <summary>
    /// Registers an element matched by <paramref name="automationId"/> as an explicit obstacle avoided during annotation auto-layout.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Avoid(string automationId) => Avoid(Selector.ByAutomationId(automationId));

    /// <summary>
    /// Registers an element matched by <paramref name="selector"/> as an explicit obstacle avoided during annotation auto-layout.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Avoid(Selector selector)
    {
        var id = _registry.Register(selector);
        _pendingActions.Add(builder => builder.Avoid(id));
        return this;
    }

    /// <summary>
    /// Registers an explicit pixel-space rectangle as an obstacle avoided during annotation auto-layout.
    /// </summary>
    /// <param name="rect">Pixel-space rectangle with non-negative origin and positive dimensions.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has negative origin or non-positive dimensions.</exception>
    public SessionScreenshotAnnotator Avoid(ScreenshotRect rect)
    {
        if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "Avoid rectangle requires x >= 0, y >= 0, width > 0, and height > 0.");
        }

        _pendingActions.Add(builder => builder.Avoid(rect));
        return this;
    }

    /// <summary>
    /// Configures post-capture cropping using a <see cref="ScreenshotCropSpec"/>.
    /// </summary>
    /// <param name="crop">Crop specification (explicit pixel rect, element union, or annotation auto-crop).</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="crop"/> is <see langword="null"/>.</exception>
    public SessionScreenshotAnnotator WithCrop(ScreenshotCropSpec crop)
    {
        ArgumentNullException.ThrowIfNull(crop);
        if (crop.Kind == ScreenshotCropKind.Targets)
        {
            var ids = new string[crop.Targets!.Count];
            for (var i = 0; i < crop.Targets.Count; i++)
            {
                ids[i] = _registry.Register(crop.Targets[i], nameof(crop));
            }

            CropTargetIds = ids;
        }
        else
        {
            CropTargetIds = null;
        }

        Crop = crop;
        return this;
    }

    /// <summary>
    /// Configures an explicit pixel-space crop rectangle applied after capture.
    /// </summary>
    /// <param name="rect">Crop rectangle in captured PNG pixel coordinates.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rect"/> has negative origin or non-positive size.</exception>
    public SessionScreenshotAnnotator WithCrop(ScreenshotRect rect) => WithCrop(ScreenshotCropSpec.FromRect(rect));

    /// <summary>
    /// Configures an explicit pixel-space crop rectangle applied after capture.
    /// </summary>
    /// <param name="x">Zero-based left coordinate in captured PNG pixels.</param>
    /// <param name="y">Zero-based top coordinate in captured PNG pixels.</param>
    /// <param name="width">Crop width in PNG pixels.</param>
    /// <param name="height">Crop height in PNG pixels.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Origin is negative or size is non-positive.</exception>
    public SessionScreenshotAnnotator WithCrop(int x, int y, int width, int height) => WithCrop(ScreenshotCropSpec.FromRect(x, y, width, height));

    /// <summary>
    /// Configures cropping to the union bounding box of one or more wire-compatible selectors measured in the same UI dispatcher frame.
    /// </summary>
    /// <param name="targets">Non-empty list of wire-compatible element selectors.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the union before clamping to captured bounds.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="targets"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="targets"/> is empty or contains an invalid or filtered selector.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public SessionScreenshotAnnotator WithCropTargets(IReadOnlyList<Selector> targets, int paddingPx = 0) =>
        WithCrop(ScreenshotCropSpec.FromTargets(targets, paddingPx));

    /// <summary>
    /// Configures cropping to the union bounding box of one or more automation ids measured in the same UI dispatcher frame.
    /// </summary>
    /// <param name="automationIds">Non-empty list of element automation ids.</param>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the union before clamping to captured bounds.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="automationIds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="automationIds"/> is empty or contains a null or whitespace entry.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public SessionScreenshotAnnotator WithCropTargets(IReadOnlyList<string> automationIds, int paddingPx = 0)
    {
        ArgumentNullException.ThrowIfNull(automationIds);
        if (automationIds.Count == 0)
        {
            throw new ArgumentException("Crop target list must contain at least one automation id.", nameof(automationIds));
        }

        var selectors = new Selector[automationIds.Count];
        for (var i = 0; i < automationIds.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(automationIds[i]))
            {
                throw new ArgumentException($"Crop automationIds[{i}] must not be null or whitespace.", nameof(automationIds));
            }

            selectors[i] = Selector.ByAutomationId(automationIds[i]);
        }

        return WithCropTargets(selectors, paddingPx);
    }

    /// <summary>
    /// Configures automatic cropping to the minimal bounding box enclosing all annotations.
    /// </summary>
    /// <param name="paddingPx">Optional non-negative pixel padding expanded around the annotation bounding box before clamping to captured bounds.</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="paddingPx"/> is negative.</exception>
    public SessionScreenshotAnnotator WithCropToAnnotations(int paddingPx = 0) => WithCrop(ScreenshotCropSpec.FromAnnotations(paddingPx));

    /// <summary>
    /// Configures outer canvas padding added around the screenshot after cropping.
    /// </summary>
    /// <param name="padding">Non-negative per-side padding in pixels.</param>
    /// <param name="canvasBackground">Optional CSS background color (defaults to <c>"transparent"</c>).</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentException"><paramref name="canvasBackground"/> is not a valid CSS color.</exception>
    public SessionScreenshotAnnotator WithCanvasPadding(CanvasPadding padding, string? canvasBackground = null)
    {
        if (canvasBackground is not null)
        {
            _ = CssColorParser.ParseCanvasBackground(canvasBackground, nameof(canvasBackground));
        }

        CanvasPadding = padding;
        CanvasBackground = canvasBackground?.Trim();
        return this;
    }

    /// <summary>
    /// Configures uniform outer canvas padding added on all four sides after cropping.
    /// </summary>
    /// <param name="padding">Non-negative uniform padding in pixels.</param>
    /// <param name="canvasBackground">Optional CSS background color (defaults to <c>"transparent"</c>).</param>
    /// <returns>This configurator instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="padding"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="canvasBackground"/> is not a valid CSS color.</exception>
    public SessionScreenshotAnnotator WithCanvasPadding(int padding, string? canvasBackground = null) =>
        WithCanvasPadding(Graft.Core.CanvasPadding.Uniform(padding), canvasBackground);

    /// <summary>
    /// Highlights the element matching <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, bool spotlight = false) =>
        Highlight(Selector.ByAutomationId(automationId), spotlight);

    /// <summary>
    /// Highlights the element matching <paramref name="automationId"/> with custom highlight options.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, HighlightOptions options) =>
        Highlight(Selector.ByAutomationId(automationId), options);

    /// <summary>
    /// Highlights the element matching <paramref name="automationId"/> with style overrides.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, AnnotationStyle? style) =>
        Highlight(Selector.ByAutomationId(automationId), spotlight: false, style);

    /// <summary>
    /// Highlights the element matching <paramref name="automationId"/> with spotlight and style overrides.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, bool spotlight, AnnotationStyle? style) =>
        Highlight(Selector.ByAutomationId(automationId), spotlight, style);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, bool spotlight = false) =>
        Highlight(selector, new HighlightOptions(Spotlight: spotlight), style: null);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/> with custom highlight options.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, HighlightOptions options) => Highlight(selector, options, style: null);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/> with style overrides.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, AnnotationStyle? style) => Highlight(selector, new HighlightOptions(), style);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/> with spotlight and style overrides.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, bool spotlight, AnnotationStyle? style) =>
        Highlight(selector, new HighlightOptions(Spotlight: spotlight), style);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/> with custom highlight options and style overrides.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, HighlightOptions options, AnnotationStyle? style)
    {
        HighlightGeometry.ValidateHighlightOptions(options, nameof(options));
        var id = _registry.Register(selector);
        _pendingActions.Add(builder => builder.Highlight(id, options, style));
        return this;
    }

    /// <summary>
    /// Highlights a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(CaptureTarget target, bool spotlight = false) =>
        Highlight(target, new HighlightOptions(Spotlight: spotlight), style: null);

    /// <summary>
    /// Highlights a single element, multi-element union, or explicit pixel rectangle with custom highlight options.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(CaptureTarget target, HighlightOptions options) => Highlight(target, options, style: null);

    /// <summary>
    /// Highlights a single element, multi-element union, or explicit pixel rectangle with custom highlight options and style overrides.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="options">Highlight options including spotlight and border placement/offset overrides.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(CaptureTarget target, HighlightOptions options, AnnotationStyle? style)
    {
        HighlightGeometry.ValidateHighlightOptions(options, nameof(options));
        var annotationTarget = RegisterCaptureTarget(target, nameof(target));
        _pendingActions.Add(builder => builder.Highlight(annotationTarget, options, style));
        return this;
    }

    /// <summary>
    /// Adds a callout label pointing to <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(string automationId, string text, CalloutPlacement placement = CalloutPlacement.Auto) =>
        Callout(Selector.ByAutomationId(automationId), text, placement);

    /// <summary>
    /// Adds a callout label pointing to <paramref name="automationId"/> with a specific <paramref name="calloutStyle"/> and optional <paramref name="style"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="calloutStyle">Callout shape variant.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(string automationId, string text, CalloutStyle calloutStyle, AnnotationStyle? style = null) =>
        Callout(Selector.ByAutomationId(automationId), text, CalloutPlacement.Auto, calloutStyle, style);

    /// <summary>
    /// Adds a callout label pointing to <paramref name="automationId"/> with custom shape and style overrides.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="calloutStyle">Optional callout shape variant.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(
        string automationId,
        string text,
        CalloutPlacement placement,
        CalloutStyle? calloutStyle,
        AnnotationStyle? style = null
    ) => Callout(Selector.ByAutomationId(automationId), text, placement, calloutStyle, style);

    /// <summary>
    /// Adds a callout label pointing to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(Selector selector, string text, CalloutPlacement placement = CalloutPlacement.Auto) =>
        Callout(selector, text, placement, calloutStyle: null, style: null);

    /// <summary>
    /// Adds a callout label pointing to <paramref name="selector"/> with a specific <paramref name="calloutStyle"/> and optional <paramref name="style"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="calloutStyle">Callout shape variant.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(Selector selector, string text, CalloutStyle calloutStyle, AnnotationStyle? style = null) =>
        Callout(selector, text, CalloutPlacement.Auto, calloutStyle, style);

    /// <summary>
    /// Adds a callout label pointing to <paramref name="selector"/> with custom shape and style overrides.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <param name="calloutStyle">Optional callout shape variant.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(
        Selector selector,
        string text,
        CalloutPlacement placement,
        CalloutStyle? calloutStyle,
        AnnotationStyle? style = null
    )
    {
        ScreenshotTargetRegistry.Validate(selector, nameof(selector));
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (calloutStyle is { } cs && !Enum.IsDefined(cs))
        {
            throw new ArgumentOutOfRangeException(nameof(calloutStyle), cs, "Unsupported callout style.");
        }

        var id = _registry.Register(selector);
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.Callout(id, text, placement, calloutStyle, style));
        return this;
    }

    /// <summary>
    /// Adds a callout label pointing to a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(CaptureTarget target, string text, CalloutPlacement placement = CalloutPlacement.Auto)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var annotationTarget = RegisterCaptureTarget(target, nameof(target));
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.Callout(annotationTarget, text, placement));
        return this;
    }

    /// <summary>
    /// Adds a numbered step badge anchored to <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(string automationId, int step) => NumberedStep(Selector.ByAutomationId(automationId), step);

    /// <summary>
    /// Adds a styled numbered step badge anchored to <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="step">Positive step number.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(string automationId, int step, AnnotationStyle? style) =>
        NumberedStep(Selector.ByAutomationId(automationId), step, style);

    /// <summary>
    /// Adds a numbered step badge anchored to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(Selector selector, int step) => NumberedStep(selector, step, style: null);

    /// <summary>
    /// Adds a styled numbered step badge anchored to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="step">Positive step number.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(Selector selector, int step, AnnotationStyle? style)
    {
        ScreenshotTargetRegistry.Validate(selector, nameof(selector));
        if (step <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "Step number must be positive.");
        }

        var id = _registry.Register(selector);
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.NumberedStep(id, step, style));
        return this;
    }

    /// <summary>
    /// Adds a string-labeled badge (such as <c>"7-1"</c> or <c>"1-a"</c>) anchored to <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="label">Non-empty badge label without XML control characters.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Badge(string automationId, string label, AnnotationStyle? style = null) =>
        Badge(Selector.ByAutomationId(automationId), label, style);

    /// <summary>
    /// Adds a string-labeled badge (such as <c>"7-1"</c> or <c>"1-a"</c>) anchored to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="label">Non-empty badge label without XML control characters.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Badge(Selector selector, string label, AnnotationStyle? style = null)
    {
        ScreenshotTargetRegistry.Validate(selector, nameof(selector));
        AnnotationStyleResolver.ValidateBadgeLabel(label, nameof(label));
        var id = _registry.Register(selector);
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.Badge(id, label, style));
        return this;
    }

    /// <summary>
    /// Adds a string-labeled badge (such as <c>"7-1"</c> or <c>"1-a"</c>) anchored to a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="label">Non-empty badge label without XML control characters.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Badge(CaptureTarget target, string label, AnnotationStyle? style = null)
    {
        AnnotationStyleResolver.ValidateBadgeLabel(label, nameof(label));
        var annotationTarget = RegisterCaptureTarget(target, nameof(target));
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.Badge(annotationTarget, label, style));
        return this;
    }

    /// <summary>
    /// Adds a numbered step badge anchored to a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(CaptureTarget target, int step)
    {
        if (step <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "Step number must be positive.");
        }

        var annotationTarget = RegisterCaptureTarget(target, nameof(target));
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.NumberedStep(annotationTarget, step));
        return this;
    }

    /// <summary>
    /// Adds an arrow connecting <paramref name="fromAutomationId"/> to <paramref name="toAutomationId"/>.
    /// </summary>
    /// <param name="fromAutomationId">Source element automation id.</param>
    /// <param name="toAutomationId">Destination element automation id.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(string fromAutomationId, string toAutomationId, string? label = null) =>
        Arrow(Selector.ByAutomationId(fromAutomationId), Selector.ByAutomationId(toAutomationId), label);

    /// <summary>
    /// Adds a styled arrow connecting <paramref name="fromAutomationId"/> to <paramref name="toAutomationId"/>.
    /// </summary>
    /// <param name="fromAutomationId">Source element automation id.</param>
    /// <param name="toAutomationId">Destination element automation id.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(string fromAutomationId, string toAutomationId, string? label, AnnotationStyle? style) =>
        Arrow(Selector.ByAutomationId(fromAutomationId), Selector.ByAutomationId(toAutomationId), label, style);

    /// <summary>
    /// Adds an arrow connecting <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    /// <param name="from">Wire-compatible source element selector.</param>
    /// <param name="to">Wire-compatible destination element selector.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(Selector from, Selector to, string? label = null) => Arrow(from, to, label, style: null);

    /// <summary>
    /// Adds a styled arrow connecting <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    /// <param name="from">Wire-compatible source element selector.</param>
    /// <param name="to">Wire-compatible destination element selector.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(Selector from, Selector to, string? label, AnnotationStyle? style)
    {
        ScreenshotTargetRegistry.Validate(from, nameof(from));
        ScreenshotTargetRegistry.Validate(to, nameof(to));
        var fromId = _registry.Register(from, nameof(from));
        var toId = _registry.Register(to, nameof(to));
        _pendingActions.Add(builder => builder.Arrow(fromId, toId, label, style));
        return this;
    }

    /// <summary>
    /// Adds an arrow connecting <paramref name="from"/> to <paramref name="to"/>, where each side may independently be
    /// a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="from">Discriminated source capture target.</param>
    /// <param name="to">Discriminated destination capture target.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(CaptureTarget from, CaptureTarget to, string? label = null)
    {
        from.EnsureInitialized(nameof(from));
        to.EnsureInitialized(nameof(to));
        var fromTarget = RegisterCaptureTarget(from, nameof(from));
        var toTarget = RegisterCaptureTarget(to, nameof(to));
        _pendingActions.Add(builder => builder.Arrow(fromTarget, toTarget, label));
        return this;
    }

    /// <summary>
    /// Redacts the region matching <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(string automationId, RedactionMode mode = RedactionMode.Solid) =>
        Redact(Selector.ByAutomationId(automationId), mode);

    /// <summary>
    /// Redacts the region matching <paramref name="automationId"/> with style overrides.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(string automationId, RedactionMode mode, AnnotationStyle? style) =>
        Redact(Selector.ByAutomationId(automationId), mode, style);

    /// <summary>
    /// Redacts the region matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(Selector selector, RedactionMode mode = RedactionMode.Solid) => Redact(selector, mode, style: null);

    /// <summary>
    /// Redacts the region matching <paramref name="selector"/> with style overrides.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <param name="style">Optional per-annotation visual style overrides.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(Selector selector, RedactionMode mode, AnnotationStyle? style)
    {
        var id = _registry.Register(selector);
        _pendingActions.Add(builder => builder.Redact(id, mode, style));
        return this;
    }

    /// <summary>
    /// Redacts a single element, multi-element union, or explicit pixel rectangle.
    /// </summary>
    /// <param name="target">Discriminated capture target.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(CaptureTarget target, RedactionMode mode = RedactionMode.Solid)
    {
        var annotationTarget = RegisterCaptureTarget(target, nameof(target));
        _pendingActions.Add(builder => builder.Redact(annotationTarget, mode));
        return this;
    }

    internal bool ResolveIncludeObstacles() => AutoObstacles ?? HasAutoPlacedAnnotations;

    private AnnotationTarget RegisterCaptureTarget(CaptureTarget target, string paramName)
    {
        target.EnsureInitialized(paramName);

        if (target.Selector is not null)
        {
            var id = _registry.Register(target.Selector, paramName);
            return AnnotationTarget.FromId(id);
        }

        if (target.Selectors is not null)
        {
            var ids = new string[target.Selectors.Count];
            for (var i = 0; i < target.Selectors.Count; i++)
            {
                ids[i] = _registry.Register(target.Selectors[i], paramName);
            }

            return AnnotationTarget.Union(ids);
        }

        var rect = target.Rect!.Value;
        rect.ValidateBasic(paramName);
        return AnnotationTarget.FromRect(rect);
    }
}
