using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Extracts visible display text from WPF control subtrees and static tooltips with safety guards.
/// </summary>
internal static class WpfVisibleText
{
    /// <summary>
    /// Maximum traversal depth per element for visible-text extraction.
    /// </summary>
    internal const int MaxDepth = WpfDisplayText.MaxTraversalDepth;

    /// <summary>
    /// Maximum visited nodes per element for visible-text extraction.
    /// </summary>
    internal const int MaxNodes = WpfDisplayText.MaxVisitedNodes;

    /// <summary>
    /// Strips WPF access-key underscores, turning doubled underscores into literal underscores and omitting the first single underscore.
    /// </summary>
    /// <param name="text">Raw text that may contain WPF access-key underscores.</param>
    /// <returns>The text with access-key underscores stripped, or an empty string when <paramref name="text"/> is <see langword="null"/> or empty.</returns>
    internal static string StripAccessKey(string? text) => WpfDisplayText.StripAccessKey(text);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="type"/> overrides <see cref="object.ToString"/> beyond <see cref="object"/> and <see cref="ValueType"/>.
    /// </summary>
    /// <param name="type">Runtime type to inspect.</param>
    /// <returns><see langword="true"/> if <see cref="object.ToString"/> has a custom override; otherwise <see langword="false"/>.</returns>
    internal static bool HasCustomToString(Type type) => WpfDisplayText.HasOverriddenToString(type);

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
