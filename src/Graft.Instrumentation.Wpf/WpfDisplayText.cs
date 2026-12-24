using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Resolves visible display text for WPF item containers and headered controls.
/// </summary>
internal static class WpfDisplayText
{
    internal const int MaxTraversalDepth = 16;
    internal const int MaxVisitedNodes = 128;

    /// <summary>
    /// Resolves display text for an item container and its backing data item using the shared Graft precedence order.
    /// </summary>
    /// <param name="owner">Owning <see cref="ItemsControl"/>, or <see langword="null"/> when unavailable.</param>
    /// <param name="container">Realized item container, or <see langword="null"/> when unrealized.</param>
    /// <param name="item">Backing data item, or <see langword="null"/>.</param>
    /// <returns>The resolved display text, or <see cref="string.Empty"/> when none is available.</returns>
    internal static string ResolveItemDisplayText(ItemsControl? owner, FrameworkElement? container, object? item)
    {
        if (container is not null)
        {
            var automationName = AutomationProperties.GetName(container);
            if (!string.IsNullOrEmpty(automationName))
            {
                return automationName;
            }

            var directText = ResolveDirectContainerText(container);
            if (!string.IsNullOrEmpty(directText))
            {
                return directText;
            }
        }
        else if (item is DependencyObject itemDependency)
        {
            var automationName = AutomationProperties.GetName(itemDependency);
            if (!string.IsNullOrEmpty(automationName))
            {
                return automationName;
            }
        }

        var effectiveOwner = owner ?? (container is not null ? ItemsControl.ItemsControlFromItemContainer(container) : null);
        var displayMemberResolvedNonOverridden = false;
        if (effectiveOwner is not null && !string.IsNullOrEmpty(effectiveOwner.DisplayMemberPath))
        {
            if (TryResolveDisplayMemberPath(item, effectiveOwner.DisplayMemberPath, out var memberValue))
            {
                var memberText = TryFormatOverriddenValue(memberValue);
                if (!string.IsNullOrEmpty(memberText))
                {
                    return memberText;
                }

                // A resolved non-null value that fails the ToString() override check causes WPF's DisplayMemberPath
                // binding to render its raw CLR type name into an internal TextBlock; skip Step 4 so that type name is not surfaced.
                if (memberText is null)
                {
                    displayMemberResolvedNonOverridden = true;
                }
            }
        }

        if (!displayMemberResolvedNonOverridden)
        {
            var visualText = ExtractContainerVisibleText(container, item);
            if (!string.IsNullOrEmpty(visualText))
            {
                return visualText;
            }
        }

        var itemText = TryFormatOverriddenValue(item);
        if (!string.IsNullOrEmpty(itemText))
        {
            return itemText;
        }

        if (container is not null)
        {
            var payload = container switch
            {
                HeaderedItemsControl hic => hic.Header,
                HeaderedContentControl hcc => hcc.Header,
                ContentControl cc => cc.Content,
                _ => null,
            };
            var payloadText = TryFormatOverriddenValue(payload);
            if (!string.IsNullOrEmpty(payloadText))
            {
                return payloadText;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Resolves display text for a realized item container (<see cref="ListBoxItem"/>, <see cref="ListViewItem"/>,
    /// <see cref="ComboBoxItem"/>, <see cref="TabItem"/>, or <see cref="TreeViewItem"/>).
    /// </summary>
    /// <param name="container">Realized item container.</param>
    /// <returns>The resolved display text, or <see cref="string.Empty"/>.</returns>
    internal static string ResolveContainerDisplayText(FrameworkElement container)
    {
        ArgumentNullException.ThrowIfNull(container);

        var owner = ItemsControl.ItemsControlFromItemContainer(container);
        object? item = null;
        var resolvedFromOwner = false;
        if (owner is not null)
        {
            var fromContainer = owner.ItemContainerGenerator.ItemFromContainer(container);
            if (!ReferenceEquals(fromContainer, DependencyProperty.UnsetValue))
            {
                item = fromContainer;
                resolvedFromOwner = true;
            }
        }

        if (!resolvedFromOwner)
        {
            item = container.DataContext;
        }

        return ResolveItemDisplayText(owner, container, item);
    }

    /// <summary>
    /// Resolves header display text for a non-item-container <see cref="HeaderedContentControl"/> or
    /// <see cref="HeaderedItemsControl"/> without walking body content or child items.
    /// </summary>
    /// <param name="container">Headered control.</param>
    /// <returns>The resolved header display text, or <see cref="string.Empty"/>.</returns>
    internal static string ResolveHeaderedDisplayText(FrameworkElement container)
    {
        ArgumentNullException.ThrowIfNull(container);

        var owner = ItemsControl.ItemsControlFromItemContainer(container);
        object? item = null;
        if (owner is not null)
        {
            var fromContainer = owner.ItemContainerGenerator.ItemFromContainer(container);
            if (!ReferenceEquals(fromContainer, DependencyProperty.UnsetValue))
            {
                item = fromContainer;
            }
        }

        item ??= container switch
        {
            HeaderedContentControl hcc => hcc.Header,
            HeaderedItemsControl hic => hic.Header,
            _ => null,
        };

        return ResolveItemDisplayText(owner, container, item);
    }

    /// <summary>
    /// Extracts trimmed visible <see cref="TextBlock"/> and <see cref="AccessText"/> segments under <paramref name="root"/>,
    /// enforcing visibility, <see cref="PasswordBox"/>, cycle, depth, and node-count guards.
    /// </summary>
    /// <param name="root">Visual root to inspect.</param>
    /// <returns>The joined visible text segments, or <see cref="string.Empty"/>.</returns>
    internal static string ExtractVisibleText(DependencyObject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(DependencyObject Node, int Depth)>();
        stack.Push((root, 0));

        var segments = new List<string>();
        var visitedCount = 0;

        while (stack.Count > 0 && visitedCount < MaxVisitedNodes)
        {
            var (current, depth) = stack.Pop();
            if (depth > MaxTraversalDepth || !visited.Add(current))
            {
                continue;
            }

            visitedCount++;

            if (current is PasswordBox)
            {
                continue;
            }

            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                continue;
            }

            if (current is ContentPresenter presenter && IsDefaultClrTypeNamePresenter(presenter))
            {
                continue;
            }

            if (current is AccessText accessText)
            {
                AddSegment(segments, StripAccessKey(accessText.Text));
                continue;
            }

            if (current is TextBlock textBlock)
            {
                AddSegment(segments, ReadTextBlockText(textBlock));
                continue;
            }

            if (depth >= MaxTraversalDepth || current is not (Visual or Visual3D))
            {
                continue;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = childCount - 1; i >= 0; i--)
            {
                stack.Push((VisualTreeHelper.GetChild(current, i), depth + 1));
            }
        }

        return segments.Count switch
        {
            0 => string.Empty,
            1 => segments[0],
            _ => string.Join(" ", segments),
        };
    }

    /// <summary>
    /// Strips WPF access-key underscore syntax (unescaping <c>__</c> and removing the first single <c>_</c>).
    /// </summary>
    /// <param name="text">Raw text.</param>
    /// <returns>The display string with access-key markers removed.</returns>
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
    /// Returns <see langword="true"/> when <paramref name="type"/> overrides <see cref="object.ToString"/>
    /// beyond both <see cref="object"/> and <see cref="ValueType"/>.
    /// </summary>
    /// <param name="type">Runtime type to check.</param>
    /// <returns><see langword="true"/> if <see cref="object.ToString"/> is overridden; otherwise <see langword="false"/>.</returns>
    internal static bool HasOverriddenToString(Type type)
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
    /// Resolves a dotted <c>DisplayMemberPath</c> property chain on <paramref name="item"/> via reflection.
    /// </summary>
    /// <param name="item">Root item object.</param>
    /// <param name="displayMemberPath">Dotted property path.</param>
    /// <param name="value">Resolved non-null, non-sentinel property value when returning <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when every path segment resolved to a non-null, non-sentinel value; otherwise <see langword="false"/>.</returns>
    internal static bool TryResolveDisplayMemberPath(object? item, string? displayMemberPath, out object? value)
    {
        value = null;
        if (IsUnsetOrSentinel(item) || string.IsNullOrWhiteSpace(displayMemberPath))
        {
            return false;
        }

        object? current = item;
        foreach (var rawSegment in displayMemberPath.Split('.'))
        {
            var segment = rawSegment.Trim();
            if (segment.Length == 0 || IsUnsetOrSentinel(current))
            {
                return false;
            }

            var property = FindReadableProperty(current!.GetType(), segment);
            if (property is null)
            {
                return false;
            }

            try
            {
                current = property.GetValue(current);
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

        if (IsUnsetOrSentinel(current))
        {
            return false;
        }

        value = current;
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="value"/> is <see langword="null"/> or a WPF unset/disconnected/placeholder sentinel.
    /// </summary>
    /// <param name="value">Value to test.</param>
    /// <returns><see langword="true"/> if the value is null or a WPF sentinel; otherwise <see langword="false"/>.</returns>
    internal static bool IsUnsetOrSentinel(object? value) =>
        value is null
        || ReferenceEquals(value, DependencyProperty.UnsetValue)
        || ReferenceEquals(value, BindingOperations.DisconnectedSource)
        || ReferenceEquals(value, CollectionView.NewItemPlaceholder);

    /// <summary>
    /// Formats <paramref name="value"/> as text only if it is a <see cref="string"/> or a non-UI type with an overridden <see cref="object.ToString"/>.
    /// </summary>
    /// <param name="value">Candidate value.</param>
    /// <returns>The formatted text, or <see langword="null"/> when the value should not be formatted.</returns>
    internal static string? TryFormatOverriddenValue(object? value)
    {
        if (IsUnsetOrSentinel(value) || value is Visual or Visual3D or FrameworkContentElement)
        {
            return null;
        }

        if (value is string text)
        {
            return text;
        }

        if (!HasOverriddenToString(value!.GetType()))
        {
            return null;
        }

        return value.ToString();
    }

    private static bool IsDefaultClrTypeNamePresenter(ContentPresenter presenter)
    {
        var content = presenter.Content;
        if (IsUnsetOrSentinel(content) || content is string or UIElement or System.Xml.XmlNode || HasOverriddenToString(content!.GetType()))
        {
            return false;
        }

        if (presenter.ContentTemplate is not null)
        {
            return false;
        }

        if (presenter.ContentTemplateSelector is not null && presenter.ContentTemplateSelector.SelectTemplate(content, presenter) is not null)
        {
            return false;
        }

        if (presenter.TryFindResource(new DataTemplateKey(content.GetType())) is DataTemplate)
        {
            return false;
        }

        return true;
    }

    private static string? ResolveDirectContainerText(FrameworkElement container) =>
        container switch
        {
            HeaderedItemsControl { Header: AccessText accessText } => StripAccessKey(accessText.Text),
            MenuItem { Header: string menuHeader } => StripAccessKey(menuHeader),
            HeaderedItemsControl { Header: string itemsHeader } => itemsHeader,
            HeaderedContentControl { Header: AccessText accessText } => StripAccessKey(accessText.Text),
            TabItem { Header: string tabHeader } => StripAccessKey(tabHeader),
            GroupBox { Header: string groupHeader } => StripAccessKey(groupHeader),
            Expander { Header: string expanderHeader } => StripAccessKey(expanderHeader),
            HeaderedContentControl { Header: string header } => header,
            HeaderedContentControl => null,
            ContentControl { Content: AccessText accessText } => StripAccessKey(accessText.Text),
            ButtonBase { Content: string buttonContent } => StripAccessKey(buttonContent),
            Label { Content: string labelContent } => StripAccessKey(labelContent),
            ContentControl { Content: string content } => content,
            _ => null,
        };

    private static string ExtractContainerVisibleText(FrameworkElement? container, object? item)
    {
        if (container is not null)
        {
            if (container.Visibility != Visibility.Visible)
            {
                return string.Empty;
            }

            if (container is HeaderedContentControl or HeaderedItemsControl)
            {
                var headerRoot = FindHeaderRoot(container);
                return headerRoot is not null ? ExtractVisibleText(headerRoot) : string.Empty;
            }

            var containerText = ExtractVisibleText(container);
            if (!string.IsNullOrEmpty(containerText))
            {
                return containerText;
            }

            if (VisualTreeHelper.GetChildrenCount(container) == 0 && container is ContentControl { Content: DependencyObject contentVisual })
            {
                return ExtractVisibleText(contentVisual);
            }

            return string.Empty;
        }

        if (item is DependencyObject itemDependency && item is not HeaderedContentControl and not HeaderedItemsControl)
        {
            return ExtractVisibleText(itemDependency);
        }

        return string.Empty;
    }

    private static DependencyObject? FindHeaderRoot(FrameworkElement container)
    {
        var (headerValue, headerTemplate, bodyContent, bodyTemplate, hasBodyContent) = container switch
        {
            HeaderedContentControl hcc => (hcc.Header, hcc.HeaderTemplate, hcc.Content, hcc.ContentTemplate, true),
            HeaderedItemsControl hic => (hic.Header, hic.HeaderTemplate, (object?)null, (DataTemplate?)null, false),
            _ => (null, null, null, null, false),
        };

        if (VisualTreeHelper.GetChildrenCount(container) == 0)
        {
            return headerValue is DependencyObject unmountedHeader ? unmountedHeader : null;
        }

        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(DependencyObject Node, int Depth)>();
        stack.Push((container, 0));
        var visitedCount = 0;

        DependencyObject? namedCandidate = null;
        DependencyObject? matchedCandidate = null;

        while (stack.Count > 0 && visitedCount < MaxVisitedNodes)
        {
            var (current, depth) = stack.Pop();
            if (depth > MaxTraversalDepth || !visited.Add(current))
            {
                continue;
            }

            visitedCount++;

            if (!ReferenceEquals(current, container))
            {
                if (current is PasswordBox or ItemsPresenter or ItemsControl)
                {
                    continue;
                }

                if (current is UIElement { Visibility: not Visibility.Visible })
                {
                    continue;
                }

                var isOwnedByContainer = current is FrameworkElement fe && ReferenceEquals(fe.TemplatedParent, container);
                if (isOwnedByContainer)
                {
                    if (current is ContentPresenter cp)
                    {
                        if (string.Equals(cp.ContentSource, "Header", StringComparison.Ordinal))
                        {
                            return cp;
                        }

                        if (string.Equals(cp.Name, "PART_Header", StringComparison.Ordinal))
                        {
                            namedCandidate ??= cp;
                            continue;
                        }

                        if (
                            !string.Equals(cp.ContentSource, "Icon", StringComparison.Ordinal)
                            && !string.Equals(cp.Name, "ExpandSite", StringComparison.Ordinal)
                            && MatchesHeaderPresenter(
                                cp.Content,
                                cp.ContentTemplate,
                                headerValue,
                                headerTemplate,
                                bodyContent,
                                bodyTemplate,
                                hasBodyContent
                            )
                        )
                        {
                            matchedCandidate ??= cp;
                        }

                        // Do not descend into a ContentPresenter owned by container (may present body Content or Icon).
                        continue;
                    }

                    if (current is ContentControl cc)
                    {
                        if (
                            string.Equals(cc.Name, "HeaderSite", StringComparison.Ordinal)
                            || string.Equals(cc.Name, "PART_Header", StringComparison.Ordinal)
                        )
                        {
                            namedCandidate ??= UnwrapContentControlPresenter(cc);
                            continue;
                        }

                        if (
                            MatchesHeaderPresenter(
                                cc.Content,
                                cc.ContentTemplate,
                                headerValue,
                                headerTemplate,
                                bodyContent,
                                bodyTemplate,
                                hasBodyContent
                            )
                        )
                        {
                            matchedCandidate ??= UnwrapContentControlPresenter(cc);
                            continue;
                        }
                    }
                }
            }

            if (depth >= MaxTraversalDepth || current is not (Visual or Visual3D))
            {
                continue;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = childCount - 1; i >= 0; i--)
            {
                stack.Push((VisualTreeHelper.GetChild(current, i), depth + 1));
            }
        }

        return namedCandidate ?? matchedCandidate;
    }

    private static DependencyObject? UnwrapContentControlPresenter(ContentControl contentControl)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(DependencyObject Node, int Depth)>();
        stack.Push((contentControl, 0));
        var visitedCount = 0;
        var sawHiddenOwnedPresenter = false;

        while (stack.Count > 0 && visitedCount < MaxVisitedNodes)
        {
            var (current, depth) = stack.Pop();
            if (depth > MaxTraversalDepth || !visited.Add(current))
            {
                continue;
            }

            visitedCount++;

            if (!ReferenceEquals(current, contentControl))
            {
                if (current is PasswordBox or ItemsPresenter or ItemsControl)
                {
                    continue;
                }

                if (current is ContentPresenter cp && ReferenceEquals(cp.TemplatedParent, contentControl))
                {
                    if (cp.Visibility == Visibility.Visible)
                    {
                        return cp;
                    }

                    sawHiddenOwnedPresenter = true;
                    continue;
                }

                if (current is UIElement { Visibility: not Visibility.Visible })
                {
                    continue;
                }
            }

            if (depth >= MaxTraversalDepth || current is not (Visual or Visual3D))
            {
                continue;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = childCount - 1; i >= 0; i--)
            {
                stack.Push((VisualTreeHelper.GetChild(current, i), depth + 1));
            }
        }

        return sawHiddenOwnedPresenter ? null : contentControl;
    }

    private static bool MatchesHeaderPresenter(
        object? presentedContent,
        DataTemplate? presentedTemplate,
        object? headerValue,
        DataTemplate? headerTemplate,
        object? bodyContent,
        DataTemplate? bodyTemplate,
        bool hasBodyContent
    )
    {
        if (headerTemplate is not null)
        {
            if (ReferenceEquals(presentedTemplate, headerTemplate))
            {
                return true;
            }

            if (presentedTemplate is not null)
            {
                return false;
            }
        }

        if (hasBodyContent && bodyTemplate is not null && ReferenceEquals(presentedTemplate, bodyTemplate))
        {
            return false;
        }

        if (IsUnsetOrSentinel(headerValue))
        {
            return false;
        }

        if (hasBodyContent && !ReferenceEquals(headerValue, bodyContent) && ReferenceEquals(presentedContent, bodyContent))
        {
            return false;
        }

        return Equals(presentedContent, headerValue);
    }

    private static PropertyInfo? FindReadableProperty(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            var properties = current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (var property in properties)
            {
                if (
                    string.Equals(property.Name, name, StringComparison.Ordinal)
                    && property.GetMethod is { IsPublic: true }
                    && property.GetIndexParameters().Length == 0
                )
                {
                    return property;
                }
            }
        }

        return null;
    }

    private static string ReadTextBlockText(TextBlock textBlock)
    {
        var text = textBlock.Text;
        if (!string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (textBlock.Inlines.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        CollectInlineRuns(textBlock.Inlines, builder, depth: 0);
        return builder.ToString();
    }

    private static void CollectInlineRuns(InlineCollection inlines, StringBuilder builder, int depth)
    {
        if (depth > MaxTraversalDepth)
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
                    CollectInlineRuns(span.Inlines, builder, depth + 1);
                    break;
            }
        }
    }

    private static void AddSegment(List<string> segments, string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        segments.Add(rawText.Trim());
    }
}
