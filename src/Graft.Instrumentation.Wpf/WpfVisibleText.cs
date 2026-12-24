using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Extracts visible display text from WPF visual subtrees, headers, and static tooltips with safety guards.
/// </summary>
internal static class WpfVisibleText
{
    /// <summary>
    /// Maximum traversal depth per element for visible-text extraction.
    /// </summary>
    internal const int MaxDepth = 16;

    /// <summary>
    /// Maximum visited nodes per element for visible-text extraction.
    /// </summary>
    internal const int MaxNodes = 128;

    /// <summary>
    /// Strips WPF access-key underscores, turning doubled underscores into literal underscores and omitting the first single underscore.
    /// </summary>
    /// <param name="text">Raw text that may contain WPF access-key underscores.</param>
    /// <returns>The text with access-key underscores stripped, or an empty string when <paramref name="text"/> is <see langword="null"/> or empty.</returns>
    internal static string StripAccessKey(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('_', StringComparison.Ordinal))
        {
            return text ?? string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var accessKeyConsumed = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '_' && i + 1 < text.Length)
            {
                if (text[i + 1] == '_')
                {
                    builder.Append('_');
                    i++;
                    continue;
                }

                if (!accessKeyConsumed)
                {
                    accessKeyConsumed = true;
                    continue;
                }
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="type"/> overrides <see cref="object.ToString"/> beyond <see cref="object"/> and <see cref="ValueType"/>.
    /// </summary>
    /// <param name="type">Runtime type to inspect.</param>
    /// <returns><see langword="true"/> if <see cref="object.ToString"/> has a custom override; otherwise <see langword="false"/>.</returns>
    internal static bool HasCustomToString(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var method = type.GetMethod(
            nameof(object.ToString),
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null
        );
        return method is not null
            && method.DeclaringType != typeof(object)
            && method.DeclaringType != typeof(ValueType)
            && method.GetBaseDefinition().DeclaringType == typeof(object);
    }

    /// <summary>
    /// Extracts visible descendant <see cref="TextBlock"/> and <see cref="AccessText"/> text from <paramref name="element"/>.
    /// </summary>
    /// <param name="element">Control whose visual subtree is inspected.</param>
    /// <param name="content">Control content value used to filter un-overridden CLR type names and fall back when no visual tree exists yet.</param>
    /// <returns>Joined distinct trimmed segments, or an empty string when no visible text is found.</returns>
    internal static string ExtractControlText(FrameworkElement element, object? content = null)
    {
        ArgumentNullException.ThrowIfNull(element);

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var visitedCount = 0;
        string extracted;

        if (VisualTreeHelper.GetChildrenCount(element) > 0)
        {
            visited.Add(element);
            extracted = ExtractVisibleTextFromChildren(element, startDepth: 1, visited, ref visitedCount);
        }
        else if (content is DependencyObject contentDep)
        {
            extracted = ExtractVisibleTextFromNode(contentDep, startDepth: 0, visited, ref visitedCount);
        }
        else
        {
            return string.Empty;
        }

        return IsDefaultClrTypeName(content, extracted) ? string.Empty : extracted;
    }

    /// <summary>
    /// Extracts visible header text from a <see cref="HeaderedContentControl"/> or <see cref="HeaderedItemsControl"/> without reading body content or child items.
    /// </summary>
    /// <param name="control">Headered control to inspect.</param>
    /// <param name="header">Header property value of <paramref name="control"/>.</param>
    /// <returns>Joined distinct trimmed header segments, or an empty string when none exist.</returns>
    internal static string ExtractHeaderText(FrameworkElement control, object? header)
    {
        ArgumentNullException.ThrowIfNull(control);

        if (header is null)
        {
            return string.Empty;
        }

        if (header is DependencyObject headerDep)
        {
            if (HasNonVisibleIntermediateAncestor(headerDep, control))
            {
                return string.Empty;
            }

            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var visitedCount = 0;
            return ExtractVisibleTextFromNode(headerDep, startDepth: 0, visited, ref visitedCount);
        }

        var presenter = FindHeaderPresenter(control, header);
        if (presenter is null)
        {
            return string.Empty;
        }

        var presenterVisited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        presenterVisited.Add(presenter);
        var presenterVisitedCount = 0;
        var extracted = ExtractVisibleTextFromChildren(presenter, startDepth: 1, presenterVisited, ref presenterVisitedCount);
        return IsDefaultClrTypeName(header, extracted) ? string.Empty : extracted;
    }

    /// <summary>
    /// Extracts static text from a <see cref="FrameworkElement.ToolTip"/> value for icon-only <see cref="ButtonBase"/> fallback.
    /// </summary>
    /// <param name="toolTip">ToolTip property value.</param>
    /// <returns>Trimmed tooltip text, or an empty string when unavailable or excluded by safety guards.</returns>
    internal static string ExtractStaticToolTipText(object? toolTip)
    {
        if (toolTip is null)
        {
            return string.Empty;
        }

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var visitedCount = 0;
        return ExtractStaticToolTipTextCore(toolTip, depth: 0, visited, ref visitedCount);
    }

    private static bool IsDefaultClrTypeName(object? value, string text) =>
        value is not null and not string and not DependencyObject
        && !HasCustomToString(value.GetType())
        && string.Equals(text, value.GetType().ToString(), StringComparison.Ordinal);

    private static string ExtractStaticToolTipTextCore(object? current, int depth, HashSet<object> visited, ref int visitedCount)
    {
        if (current is null || depth > MaxDepth || visitedCount >= MaxNodes)
        {
            return string.Empty;
        }

        if (current is string text)
        {
            return text.Trim();
        }

        if (!current.GetType().IsValueType && !visited.Add(current))
        {
            return string.Empty;
        }

        visitedCount++;

        if (current is PasswordBox)
        {
            return string.Empty;
        }

        if (current is UIElement ui && ui.Visibility != Visibility.Visible)
        {
            return string.Empty;
        }

        if (current is AccessText accessText)
        {
            return StripAccessKey(accessText.Text).Trim();
        }

        if (current is TextBlock textBlock)
        {
            return ReadTextBlockText(textBlock).Trim();
        }

        if (current is ContentControl contentControl and not HeaderedContentControl)
        {
            var unwrapped = ExtractStaticToolTipTextCore(contentControl.Content, depth + 1, visited, ref visitedCount);
            if (!string.IsNullOrEmpty(unwrapped))
            {
                return unwrapped;
            }

            if (VisualTreeHelper.GetChildrenCount(contentControl) > 0)
            {
                var visualText = ExtractVisibleTextFromChildren(contentControl, depth + 1, visited, ref visitedCount);
                if (!string.IsNullOrEmpty(visualText) && !IsDefaultClrTypeName(contentControl.Content, visualText))
                {
                    return visualText;
                }
            }

            return string.Empty;
        }

        if (current is DependencyObject dependencyObject)
        {
            return ExtractVisibleTextFromChildren(dependencyObject, depth + 1, visited, ref visitedCount);
        }

        if (HasCustomToString(current.GetType()))
        {
            return (current.ToString() ?? string.Empty).Trim();
        }

        return string.Empty;
    }

    private static string ExtractVisibleTextFromNode(DependencyObject startNode, int startDepth, HashSet<object> visited, ref int visitedCount)
    {
        if (startDepth > MaxDepth || visitedCount >= MaxNodes)
        {
            return string.Empty;
        }

        var stack = new Stack<(DependencyObject Node, int Depth)>();
        stack.Push((startNode, startDepth));
        return DrainVisibleTextStack(stack, visited, ref visitedCount);
    }

    private static string ExtractVisibleTextFromChildren(DependencyObject parent, int startDepth, HashSet<object> visited, ref int visitedCount)
    {
        if (startDepth > MaxDepth || visitedCount >= MaxNodes)
        {
            return string.Empty;
        }

        var stack = new Stack<(DependencyObject Node, int Depth)>();
        PushChildren(parent, startDepth, stack);
        return DrainVisibleTextStack(stack, visited, ref visitedCount);
    }

    private static string DrainVisibleTextStack(Stack<(DependencyObject Node, int Depth)> stack, HashSet<object> visited, ref int visitedCount)
    {
        var segments = new List<string>();
        var seenSegments = new HashSet<string>(StringComparer.Ordinal);

        while (stack.Count > 0 && visitedCount < MaxNodes)
        {
            var (current, depth) = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            visitedCount++;

            if (current is PasswordBox)
            {
                continue;
            }

            if (current is UIElement ui && ui.Visibility != Visibility.Visible)
            {
                continue;
            }

            if (current is AccessText accessText)
            {
                // AccessText creates an internal visual TextBlock; stop descending to avoid duplicating its text.
                AddSegment(StripAccessKey(accessText.Text), segments, seenSegments);
                continue;
            }

            if (current is TextBlock textBlock)
            {
                AddSegment(ReadTextBlockText(textBlock), segments, seenSegments);
                continue;
            }

            if (depth >= MaxDepth)
            {
                continue;
            }

            PushChildren(current, depth + 1, stack);
        }

        return segments.Count == 0 ? string.Empty : string.Join(" ", segments);
    }

    private static void PushChildren(DependencyObject parent, int childDepth, Stack<(DependencyObject Node, int Depth)> stack)
    {
        if (parent is Visual or Visual3D)
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            if (count > 0)
            {
                for (var i = count - 1; i >= 0; i--)
                {
                    stack.Push((VisualTreeHelper.GetChild(parent, i), childDepth));
                }

                return;
            }
        }

        if (parent is ContentControl contentControl and not HeaderedContentControl && contentControl.Content is DependencyObject contentDep)
        {
            stack.Push((contentDep, childDepth));
        }
    }

    private static FrameworkElement? FindHeaderPresenter(FrameworkElement control, object header)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { control };
        var visitedCount = 0;
        var stack = new Stack<(DependencyObject Node, int Depth)>();
        PushVisualChildrenOnly(control, childDepth: 1, stack);

        FrameworkElement? namedCandidate = null;
        ContentPresenter? fallbackCandidate = null;

        while (stack.Count > 0 && visitedCount < MaxNodes)
        {
            var (current, depth) = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            visitedCount++;

            if (current is PasswordBox or Popup or ItemsPresenter || current is Panel { IsItemsHost: true })
            {
                continue;
            }

            if (current is UIElement ui && ui.Visibility != Visibility.Visible)
            {
                continue;
            }

            if (current is ContentPresenter presenter && ReferenceEquals(presenter.TemplatedParent, control))
            {
                if (string.Equals(presenter.ContentSource, "Header", StringComparison.Ordinal))
                {
                    return presenter;
                }

                if (string.Equals(presenter.Name, "ExpandSite", StringComparison.Ordinal))
                {
                    continue;
                }

                if (
                    string.Equals(presenter.Name, "PART_Header", StringComparison.Ordinal)
                    || string.Equals(presenter.Name, "HeaderSite", StringComparison.Ordinal)
                )
                {
                    namedCandidate ??= presenter;
                    continue;
                }

                if (fallbackCandidate is null && MatchesHeaderValue(control, presenter, header))
                {
                    fallbackCandidate = presenter;
                }

                continue;
            }

            if (
                current is FrameworkElement frameworkElement
                && ReferenceEquals(frameworkElement.TemplatedParent, control)
                && (
                    string.Equals(frameworkElement.Name, "PART_Header", StringComparison.Ordinal)
                    || string.Equals(frameworkElement.Name, "HeaderSite", StringComparison.Ordinal)
                )
            )
            {
                namedCandidate ??= frameworkElement;
                continue;
            }

            if (depth >= MaxDepth)
            {
                continue;
            }

            PushVisualChildrenOnly(current, depth + 1, stack);
        }

        return namedCandidate ?? fallbackCandidate;
    }

    private static bool MatchesHeaderValue(FrameworkElement control, ContentPresenter presenter, object header)
    {
        if (string.Equals(presenter.ContentSource, "Icon", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Equals(presenter.Content, header))
        {
            return false;
        }

        if (control is HeaderedContentControl headeredContent && Equals(headeredContent.Content, header))
        {
            return false;
        }

        return true;
    }

    private static bool HasNonVisibleIntermediateAncestor(DependencyObject child, DependencyObject stopAt)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        DependencyObject? current = child is Visual or Visual3D ? VisualTreeHelper.GetParent(child) : null;
        var steps = 0;

        while (current is not null && !ReferenceEquals(current, stopAt) && steps < MaxDepth && visited.Add(current))
        {
            if (current is UIElement ui && ui.Visibility != Visibility.Visible)
            {
                return true;
            }

            current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null;
            steps++;
        }

        return false;
    }

    private static void PushVisualChildrenOnly(DependencyObject parent, int childDepth, Stack<(DependencyObject Node, int Depth)> stack)
    {
        if (parent is not (Visual or Visual3D))
        {
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = count - 1; i >= 0; i--)
        {
            stack.Push((VisualTreeHelper.GetChild(parent, i), childDepth));
        }
    }

    private static string ReadTextBlockText(TextBlock textBlock)
    {
        if (!string.IsNullOrEmpty(textBlock.Text))
        {
            return textBlock.Text;
        }

        if (textBlock.Inlines.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        AppendInlineRuns(textBlock.Inlines, builder, depth: 0);
        return builder.ToString();
    }

    private static void AppendInlineRuns(InlineCollection inlines, StringBuilder builder, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run when !string.IsNullOrEmpty(run.Text):
                    builder.Append(run.Text);
                    break;
                case Span span:
                    AppendInlineRuns(span.Inlines, builder, depth + 1);
                    break;
            }
        }
    }

    private static void AddSegment(string? raw, List<string> segments, HashSet<string> seenSegments)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var trimmed = raw.Trim();
        if (seenSegments.Add(trimmed))
        {
            segments.Add(trimmed);
        }
    }
}
