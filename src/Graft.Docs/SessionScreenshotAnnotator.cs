using System.Globalization;
using Graft.Core;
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
    /// Highlights the element matching <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, bool spotlight = false) =>
        Highlight(Selector.ByAutomationId(automationId), spotlight);

    /// <summary>
    /// Highlights the element matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(Selector selector, bool spotlight = false)
    {
        var id = _registry.Register(selector);
        _pendingActions.Add(builder => builder.Highlight(id, spotlight));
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
    /// Adds a callout label pointing to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="text">Callout label text.</param>
    /// <param name="placement">Preferred placement or <see cref="CalloutPlacement.Auto"/>.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Callout(Selector selector, string text, CalloutPlacement placement = CalloutPlacement.Auto)
    {
        var id = _registry.Register(selector);
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.Callout(id, text, placement));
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
    /// Adds a numbered step badge anchored to <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(Selector selector, int step)
    {
        var id = _registry.Register(selector);
        HasAutoPlacedAnnotations = true;
        _pendingActions.Add(builder => builder.NumberedStep(id, step));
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
    /// Adds an arrow connecting <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    /// <param name="from">Wire-compatible source element selector.</param>
    /// <param name="to">Wire-compatible destination element selector.</param>
    /// <param name="label">Optional arrow label.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Arrow(Selector from, Selector to, string? label = null)
    {
        ScreenshotTargetRegistry.Validate(from, nameof(from));
        ScreenshotTargetRegistry.Validate(to, nameof(to));
        var fromId = _registry.Register(from, nameof(from));
        var toId = _registry.Register(to, nameof(to));
        _pendingActions.Add(builder => builder.Arrow(fromId, toId, label));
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
    /// Redacts the region matching <paramref name="selector"/>.
    /// </summary>
    /// <param name="selector">Wire-compatible element selector.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(Selector selector, RedactionMode mode = RedactionMode.Solid)
    {
        var id = _registry.Register(selector);
        _pendingActions.Add(builder => builder.Redact(id, mode));
        return this;
    }

    internal bool ResolveIncludeObstacles() => AutoObstacles ?? HasAutoPlacedAnnotations;
}
