using Graft.Core;
using Graft.Protocol;

namespace Graft.Docs;

/// <summary>
/// Fluent extension methods attaching <c>Graft.Docs</c> annotations to <see cref="Screenshot"/> and <see cref="GraftSession"/>.
/// </summary>
public static class ScreenshotAnnotationExtensions
{
    /// <summary>
    /// Starts a fluent annotation builder over a captured <paramref name="screenshot"/>.
    /// </summary>
    /// <param name="screenshot">Captured screenshot with atomic element bounds.</param>
    /// <param name="theme">Optional theme tokens.</param>
    /// <param name="imagePath">Optional relative or display PNG path.</param>
    /// <param name="background">Optional background mode used during capture.</param>
    /// <returns>A new <see cref="AnnotatedScreenshotBuilder"/>.</returns>
    public static AnnotatedScreenshotBuilder Annotate(
        this Screenshot screenshot,
        AnnotationTheme? theme = null,
        string? imagePath = null,
        string? background = null
    ) => new(screenshot, theme, imagePath, background);

    /// <summary>
    /// Captures a window screenshot with all configured target selectors measured atomically in the same UI dispatcher frame,
    /// then returns the resulting <see cref="AnnotatedScreenshot"/>.
    /// </summary>
    /// <param name="session">Active Graft session.</param>
    /// <param name="configure">Callback defining targets, annotations, theme, and capture options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ready-to-render annotated screenshot.</returns>
    public static async Task<AnnotatedScreenshot> CaptureAnnotatedScreenshotAsync(
        this GraftSession session,
        Action<SessionScreenshotAnnotator> configure,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(configure);

        var annotator = new SessionScreenshotAnnotator();
        configure(annotator);

        var options = new ScreenshotCaptureOptions { Background = annotator.Background, Targets = annotator.Targets };

        var screenshot = await session.ScreenshotAsync(options, cancellationToken).ConfigureAwait(false);
        var builder = new AnnotatedScreenshotBuilder(screenshot, annotator.Theme, annotator.ImagePath, annotator.Background);
        foreach (var apply in annotator.PendingActions)
        {
            apply(builder);
        }

        return builder.Build();
    }
}

/// <summary>
/// Fluent configurator used with <see cref="ScreenshotAnnotationExtensions.CaptureAnnotatedScreenshotAsync"/>.
/// </summary>
public sealed class SessionScreenshotAnnotator
{
    private readonly List<ScreenshotTarget> _targets = [];
    private readonly Dictionary<string, string> _idsByKey = new(StringComparer.Ordinal);
    private readonly List<Action<AnnotatedScreenshotBuilder>> _pendingActions = [];

    internal IReadOnlyList<ScreenshotTarget> Targets => _targets;

    internal IReadOnlyList<Action<AnnotatedScreenshotBuilder>> PendingActions => _pendingActions;

    internal AnnotationTheme Theme { get; private set; } = AnnotationTheme.Default;

    internal string? ImagePath { get; private set; }

    internal string? Background { get; private set; } = "transparent";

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
    /// Highlights the element matching <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="spotlight"><see langword="true"/> to dim the rest of the image outside the highlight.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Highlight(string automationId, bool spotlight = false)
    {
        var id = EnsureTarget(new SelectorQuery { AutomationId = automationId });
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
    public SessionScreenshotAnnotator Callout(string automationId, string text, CalloutPlacement placement = CalloutPlacement.Auto)
    {
        var id = EnsureTarget(new SelectorQuery { AutomationId = automationId });
        _pendingActions.Add(builder => builder.Callout(id, text, placement));
        return this;
    }

    /// <summary>
    /// Adds a numbered step badge anchored to <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="step">Positive step number.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator NumberedStep(string automationId, int step)
    {
        var id = EnsureTarget(new SelectorQuery { AutomationId = automationId });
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
    public SessionScreenshotAnnotator Arrow(string fromAutomationId, string toAutomationId, string? label = null)
    {
        var fromId = EnsureTarget(new SelectorQuery { AutomationId = fromAutomationId });
        var toId = EnsureTarget(new SelectorQuery { AutomationId = toAutomationId });
        _pendingActions.Add(builder => builder.Arrow(fromId, toId, label));
        return this;
    }

    /// <summary>
    /// Redacts the region matching <paramref name="automationId"/>.
    /// </summary>
    /// <param name="automationId">Element automation id.</param>
    /// <param name="mode">Redaction mode.</param>
    /// <returns>This configurator instance.</returns>
    public SessionScreenshotAnnotator Redact(string automationId, RedactionMode mode = RedactionMode.Solid)
    {
        var id = EnsureTarget(new SelectorQuery { AutomationId = automationId });
        _pendingActions.Add(builder => builder.Redact(id, mode));
        return this;
    }

    private string EnsureTarget(SelectorQuery selector)
    {
        var key = selector.AutomationId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Selector must specify an automation id.", nameof(selector));
        }

        if (_idsByKey.TryGetValue(key, out var existing))
        {
            return existing;
        }

        _idsByKey[key] = key;
        _targets.Add(new ScreenshotTarget { Id = key, Selector = selector });
        return key;
    }
}
