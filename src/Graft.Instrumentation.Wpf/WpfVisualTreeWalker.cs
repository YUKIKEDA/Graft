using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Instrumentation.Wpf.WebView2;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Walks the WPF visual tree into Protocol <see cref="TreeNode"/> graphs or live element matches.
/// </summary>
internal static class WpfVisualTreeWalker
{
    private const int ResolveMaxDepth = 512;
    private const int ResolveMaxNodes = 100_000;

    private static readonly GetTreeOptions ResolveWalkOptions = new() { MaxDepth = ResolveMaxDepth, MaxNodes = ResolveMaxNodes };

    private static readonly ConditionalWeakTable<Window, CaptureState> LastCaptures = new();

    /// <summary>
    /// Gets the walk options used for selector resolution across merged WPF + WebView2 trees.
    /// </summary>
    public static GetTreeOptions ResolveOptions => ResolveWalkOptions;

    /// <summary>
    /// Captures <paramref name="root"/> and descendants with depth/node limits.
    /// </summary>
    /// <remarks>
    /// Element bounds are reported in DIP relative to <paramref name="root"/>'s visual origin, matching <see cref="WpfScreenshotProvider"/>.
    /// </remarks>
    /// <param name="root">Window used as tree root and bounds origin.</param>
    /// <param name="options">Capture limits.</param>
    /// <returns>Tree result including truncation flag.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="GetTreeOptions.MaxDepth"/> is negative or <see cref="GetTreeOptions.MaxNodes"/> is not positive.</exception>
    public static GetTreeResult Capture(Window root, GetTreeOptions options)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxDepth, "MaxDepth must be zero or positive.");
        }

        if (options.MaxNodes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxNodes, "MaxNodes must be positive.");
        }

        var state = new WalkState(options) { LiveByRuntimeId = new Dictionary<int, object>() };
        var treeRoot = BuildNode(root, root, boundsOrigin: root, depth: 0, state);

        var handles = new Dictionary<int, WeakReference<object>>(state.LiveByRuntimeId.Count);
        foreach (var (id, obj) in state.LiveByRuntimeId)
        {
            handles[id] = new WeakReference<object>(obj);
        }

        LastCaptures.AddOrUpdate(root, new CaptureState(options, handles));
        return new GetTreeResult { Root = treeRoot, Truncated = state.Truncated };
    }

    /// <summary>
    /// Captures the WPF visual tree and records any discovered WebView2 hosts for off-dispatcher CDP merging.
    /// </summary>
    /// <param name="root">Window used as tree root and bounds origin.</param>
    /// <param name="options">Capture limits.</param>
    /// <param name="bridge">WebView2 CDP bridge used to identify hosts and check readiness on the UI thread.</param>
    /// <returns>The captured WPF tree, running node count/truncation state, and discovered WebView2 hosts.</returns>
    public static WpfTreeCapture CaptureWithWebView2Hosts(Window root, GetTreeOptions options, IWebView2CdpBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(bridge);
        if (options.MaxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxDepth, "MaxDepth must be zero or positive.");
        }

        if (options.MaxNodes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxNodes, "MaxNodes must be positive.");
        }

        var hosts = new List<WebView2HostCapture>();
        var state = new WalkState(options)
        {
            LiveByRuntimeId = new Dictionary<int, object>(),
            WebView2Bridge = bridge,
            WebView2Hosts = hosts,
        };
        var treeRoot = BuildNode(root, root, boundsOrigin: root, depth: 0, state);

        var handles = new Dictionary<int, WeakReference<object>>(state.LiveByRuntimeId.Count);
        foreach (var (id, obj) in state.LiveByRuntimeId)
        {
            handles[id] = new WeakReference<object>(obj);
        }

        LastCaptures.AddOrUpdate(root, new CaptureState(options, handles));
        return new WpfTreeCapture(treeRoot, state.NodeCount, state.Truncated, hosts);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="root"/> contains at least one WebView2 host control.
    /// </summary>
    /// <param name="root">Window to scan.</param>
    /// <param name="bridge">WebView2 bridge used to identify controls.</param>
    /// <returns><see langword="true"/> if a WebView2 host is present in the visual tree.</returns>
    public static bool HasWebView2Host(Window root, IWebView2CdpBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(bridge);

        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (bridge.IsWebView2Control(current))
            {
                return true;
            }

            if (current is Popup { IsOpen: true, Child: DependencyObject popupChild })
            {
                stack.Push(popupChild);
            }

            if (current is Visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(current);
                for (var i = 0; i < count; i++)
                {
                    stack.Push(VisualTreeHelper.GetChild(current, i));
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves <paramref name="selector"/> against a merged WPF + WebView2 <see cref="TreeNode"/> graph
    /// using the same scoring rules and hard gates as <see cref="Resolve"/>.
    /// </summary>
    /// <param name="mergedRoot">Root of the merged tree.</param>
    /// <param name="truncated">Whether the tree capture was truncated.</param>
    /// <param name="options">Walk options used during capture.</param>
    /// <param name="selector">Target element selector.</param>
    /// <returns>The uniquely matched <see cref="TreeNode"/>.</returns>
    /// <exception cref="ElementResolveException">Selector is invalid, not found, or ambiguous.</exception>
    public static TreeNode ResolveFromMergedTree(TreeNode mergedRoot, bool truncated, GetTreeOptions options, ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(mergedRoot);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(selector);

        if (selector.HasScoringField)
        {
            try
            {
                return SelectorScoring.Resolve(
                    mergedRoot,
                    new SelectorQuery
                    {
                        AutomationId = selector.AutomationId,
                        Name = selector.Name,
                        ControlType = selector.ControlType,
                        NearAutomationId = selector.NearAutomationId,
                        Nth = selector.Nth,
                    }
                );
            }
            catch (SelectorMatchException ex)
            {
                var message = truncated ? $"{ex.Message} {FormatTruncationSuffix(options)}" : ex.Message;
                throw new ElementResolveException(ex.Code, message);
            }
        }

        var automationId = string.IsNullOrWhiteSpace(selector.AutomationId) ? null : selector.AutomationId.Trim();
        if (automationId is null && selector.RuntimeId is null)
        {
            throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "params.automationId is required.");
        }

        var matches = new List<TreeNode>();
        CollectMergedMatches(mergedRoot, automationId, selector.RuntimeId, matches);
        if (matches.Count == 0)
        {
            var detail = automationId is not null ? $"automationId '{automationId}'" : $"runtimeId {selector.RuntimeId}";
            var message = truncated ? $"No element matched {detail}. {FormatTruncationSuffix(options)}" : $"No element matched {detail}.";
            throw new ElementResolveException(GraftErrorCodes.ElementNotFound, message);
        }

        if (matches.Count > 1)
        {
            var detail = automationId is not null ? $"automationId '{automationId}'" : $"runtimeId {selector.RuntimeId}";
            throw new ElementResolveException(GraftErrorCodes.ElementAmbiguous, $"Multiple elements matched {detail} ({matches.Count}).");
        }

        return matches[0];
    }

    /// <summary>
    /// Resolves a live element using the same visual-tree walk as <see cref="Capture"/>.
    /// </summary>
    /// <param name="root">Window to search.</param>
    /// <param name="selector">automationId required; runtimeId optional.</param>
    /// <returns>The unique match.</returns>
    /// <exception cref="ElementResolveException">Invalid selector, not found, or ambiguous.</exception>
    public static ResolvedElement Resolve(Window root, ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (selector.HasScoringField)
        {
            return ResolveScored(root, selector);
        }

        return ResolveCore(root, selector, requireAutomationId: true);
    }

    /// <summary>
    /// Resolves a live element for screenshot: <c>automationId</c> and/or <c>runtimeId</c>.
    /// </summary>
    /// <param name="root">Window to search.</param>
    /// <param name="selector">automationId and/or runtimeId.</param>
    /// <returns>The unique match.</returns>
    /// <exception cref="ElementResolveException">Invalid selector, not found, or ambiguous.</exception>
    public static ResolvedElement ResolveForScreenshot(Window root, ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (selector.HasScoringField)
        {
            return ResolveScored(root, selector);
        }

        return ResolveCore(root, selector, requireAutomationId: false);
    }

    /// <summary>
    /// Returns the <c>runtimeId</c> that <c>getTree</c> (default depth / maxNodes) assigns to <paramref name="target"/>.
    /// </summary>
    /// <param name="root">Window that <c>getTree</c> walks.</param>
    /// <param name="target">Live element or hyperlink.</param>
    /// <returns>The runtime id, or <see langword="null"/> when the target is outside the default walk.</returns>
    public static int? FindRuntimeId(Window root, object target)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(target);

        var walkOptions = LastCaptures.TryGetValue(root, out var lastCapture) ? lastCapture.Options : new GetTreeOptions();
        var state = new WalkState(walkOptions);
        var matches = new List<(object Target, int RuntimeId, string ControlType)>();
        CollectMatches(root, depth: 0, state, automationId: null, runtimeIdFilter: null, matches);
        foreach (var (candidate, runtimeId, _) in matches)
        {
            if (ReferenceEquals(candidate, target))
            {
                return runtimeId;
            }
        }

        return null;
    }

    private static void CollectMergedMatches(TreeNode node, string? automationId, int? runtimeIdFilter, List<TreeNode> matches)
    {
        if (IsMatch(node.AutomationId, automationId, node.RuntimeId, runtimeIdFilter))
        {
            matches.Add(node);
        }

        foreach (var child in node.Children)
        {
            CollectMergedMatches(child, automationId, runtimeIdFilter, matches);
        }
    }

    private static ResolvedElement ResolveScored(Window root, ElementSelector selector)
    {
        ArgumentNullException.ThrowIfNull(root);
        var state = new WalkState(ResolveWalkOptions) { LiveByRuntimeId = new Dictionary<int, object>() };
        var tree = BuildNode(root, root, boundsOrigin: root, depth: 0, state);
        TreeNode node;
        try
        {
            node = SelectorScoring.Resolve(
                tree,
                new SelectorQuery
                {
                    AutomationId = selector.AutomationId,
                    Name = selector.Name,
                    ControlType = selector.ControlType,
                    NearAutomationId = selector.NearAutomationId,
                    Nth = selector.Nth,
                }
            );
        }
        catch (SelectorMatchException ex)
        {
            var message = state.Truncated ? $"{ex.Message} {FormatTruncationSuffix(state.Options)}" : ex.Message;
            throw new ElementResolveException(ex.Code, message);
        }

        if (state.LiveByRuntimeId is null || !state.LiveByRuntimeId.TryGetValue(node.RuntimeId, out var target))
        {
            var message = state.Truncated
                ? $"No element scored at or above the selector threshold. {FormatTruncationSuffix(state.Options)}"
                : "No element scored at or above the selector threshold.";
            throw new ElementResolveException(GraftErrorCodes.ElementNotFound, message);
        }

        return new ResolvedElement
        {
            Target = target,
            AutomationId = node.AutomationId,
            RuntimeId = node.RuntimeId,
            ControlType = node.ControlType,
        };
    }

    private static ResolvedElement ResolveCore(Window root, ElementSelector selector, bool requireAutomationId)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(selector);

        var automationId = string.IsNullOrWhiteSpace(selector.AutomationId) ? null : selector.AutomationId.Trim();

        if (requireAutomationId && automationId is null)
        {
            throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "params.automationId is required.");
        }

        if (!requireAutomationId && automationId is null && selector.RuntimeId is null)
        {
            throw new ElementResolveException(GraftErrorCodes.SelectorInvalid, "params.automationId or params.runtimeId is required.");
        }

        if (selector.RuntimeId is int requestedRuntimeId && LastCaptures.TryGetValue(root, out var lastCapture))
        {
            if (lastCapture.Handles.TryGetValue(requestedRuntimeId, out var weakTarget))
            {
                if (weakTarget.TryGetTarget(out var cachedTarget))
                {
                    var isLoaded = cachedTarget is not (FrameworkElement { IsLoaded: false } or FrameworkContentElement { IsLoaded: false });
                    var isAttached = IsAttachedLiveToRoot(root, cachedTarget);
                    if (isLoaded && isAttached)
                    {
                        var cachedAutomationId = cachedTarget is DependencyObject dep
                            ? AutomationProperties.GetAutomationId(dep) ?? string.Empty
                            : string.Empty;
                        if (automationId is null || string.Equals(cachedAutomationId, automationId, StringComparison.Ordinal))
                        {
                            return new ResolvedElement
                            {
                                Target = cachedTarget,
                                AutomationId = automationId ?? cachedAutomationId,
                                RuntimeId = requestedRuntimeId,
                                ControlType = cachedTarget.GetType().Name,
                            };
                        }
                    }
                    else if (!isAttached && automationId is null)
                    {
                        // Do not fall back to a renumbered walk that could bind a closed/detached runtimeId to a different element.
                        throw new ElementResolveException(GraftErrorCodes.ElementNotFound, $"No element matched runtimeId {requestedRuntimeId}.");
                    }
                }
                else if (automationId is null)
                {
                    throw new ElementResolveException(GraftErrorCodes.ElementNotFound, $"No element matched runtimeId {requestedRuntimeId}.");
                }
            }
        }

        // runtimeId is assigned by the latest getTree walk for this window (default limits when none ran yet).
        // Walking with ResolveWalkOptions would renumber nodes and could target the wrong element.
        var walkOptions = selector.RuntimeId is not null
            ? (LastCaptures.TryGetValue(root, out var captureForWalk) ? captureForWalk.Options : new GetTreeOptions())
            : ResolveWalkOptions;
        var state = new WalkState(walkOptions);
        var matches = new List<(object Target, int RuntimeId, string ControlType)>();
        CollectMatches(root, depth: 0, state, automationId, selector.RuntimeId, matches);

        if (matches.Count == 0)
        {
            var detail = automationId is not null ? $"automationId '{automationId}'" : $"runtimeId {selector.RuntimeId}";
            var message = state.Truncated ? $"No element matched {detail}. {FormatTruncationSuffix(state.Options)}" : $"No element matched {detail}.";
            throw new ElementResolveException(GraftErrorCodes.ElementNotFound, message);
        }

        if (matches.Count > 1)
        {
            var detail = automationId is not null ? $"automationId '{automationId}'" : $"runtimeId {selector.RuntimeId}";
            throw new ElementResolveException(GraftErrorCodes.ElementAmbiguous, $"Multiple elements matched {detail} ({matches.Count}).");
        }

        var (target, runtimeId, controlType) = matches[0];
        var resolvedAutomationId =
            automationId ?? (target is DependencyObject depTarget ? AutomationProperties.GetAutomationId(depTarget) ?? string.Empty : string.Empty);
        return new ResolvedElement
        {
            Target = target,
            AutomationId = resolvedAutomationId,
            RuntimeId = runtimeId,
            ControlType = controlType,
        };
    }

    private static bool IsAttachedLiveToRoot(Window root, object cachedTarget)
    {
        if (cachedTarget is not DependencyObject dependency)
        {
            return false;
        }

        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        DependencyObject? current = dependency;
        while (current is not null && visited.Add(current))
        {
            if (ReferenceEquals(current, root))
            {
                return true;
            }

            if (current is ToolTip { IsOpen: false } or ContextMenu { IsOpen: false } or Popup { IsOpen: false })
            {
                return false;
            }

            if (current is ToolTip { IsOpen: true } openTip)
            {
                current = openTip.PlacementTarget ?? FindOverlayOwner(root, openTip) ?? GetLogicalOrVisualParent(openTip);
                continue;
            }

            if (current is ContextMenu { IsOpen: true } openMenu)
            {
                current = openMenu.PlacementTarget ?? FindOverlayOwner(root, openMenu) ?? GetLogicalOrVisualParent(openMenu);
                continue;
            }

            var parent = GetLogicalOrVisualParent(current);
            if (parent is MenuItem parentMenu && !parentMenu.IsSubmenuOpen && IsMenuSubmenuChild(parentMenu, current))
            {
                return false;
            }

            if (parent is null && current is Popup { IsOpen: true } openPopup)
            {
                parent = openPopup.PlacementTarget;
            }

            current = parent;
        }

        return false;
    }

    private static DependencyObject? GetLogicalOrVisualParent(DependencyObject current)
    {
        var parent = (current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null) ?? LogicalTreeHelper.GetParent(current);
        if (parent is null && current is FrameworkElement fe)
        {
            parent = fe.Parent;
        }

        return parent;
    }

    private static bool IsMenuSubmenuChild(MenuItem menuItem, DependencyObject child) =>
        menuItem.Items.Contains(child) || menuItem.ItemContainerGenerator.IndexFromContainer(child) >= 0;

    private static DependencyObject? FindOverlayOwner(DependencyObject root, DependencyObject overlay)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            if (node is FrameworkElement fe && (ReferenceEquals(fe.ToolTip, overlay) || ReferenceEquals(fe.ContextMenu, overlay)))
            {
                return fe;
            }

            if (node is ToolTip { IsOpen: false } or ContextMenu { IsOpen: false } or Popup { IsOpen: false })
            {
                continue;
            }

            if (node is Popup { IsOpen: true, Child: DependencyObject popupChild })
            {
                stack.Push(popupChild);
            }

            if (node is FrameworkElement owner)
            {
                if (owner.ContextMenu is { IsOpen: true } openMenu)
                {
                    stack.Push(openMenu);
                }

                if (owner.ToolTip is ToolTip { IsOpen: true } openTip)
                {
                    stack.Push(openTip);
                }
            }

            if (node is ContextMenu { IsOpen: true } menu)
            {
                PushMenuItemContainers(menu, stack);
            }
            else if (node is MenuItem { IsSubmenuOpen: true } menuItem)
            {
                PushMenuItemContainers(menuItem, stack);
            }

            if (node is Visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++)
                {
                    stack.Push(VisualTreeHelper.GetChild(node, i));
                }
            }
        }

        return null;
    }

    private static void PushMenuItemContainers(ItemsControl menu, Stack<DependencyObject> stack)
    {
        foreach (var item in menu.Items)
        {
            var container = item as DependencyObject ?? menu.ItemContainerGenerator.ContainerFromItem(item);
            if (container is not null)
            {
                stack.Push(container);
            }
        }
    }

    private static void CollectMatches(
        FrameworkElement element,
        int depth,
        WalkState state,
        string? automationId,
        int? runtimeIdFilter,
        List<(object Target, int RuntimeId, string ControlType)> matches
    )
    {
        if (!state.Visited.Add(element))
        {
            return;
        }

        state.NodeCount++;
        var runtimeId = state.NextRuntimeId++;
        var elementAutomationId = AutomationProperties.GetAutomationId(element) ?? string.Empty;
        if (IsMatch(elementAutomationId, automationId, runtimeId, runtimeIdFilter))
        {
            matches.Add((element, runtimeId, element.GetType().Name));
        }

        CollectFrameworkChildren(element, depth + 1, state, child => CollectMatches(child, depth + 1, state, automationId, runtimeIdFilter, matches));

        CollectHyperlinkMatches(element, depth, state, automationId, runtimeIdFilter, matches);
        CollectOpenToolTipMatches(element, depth, state, automationId, runtimeIdFilter, matches);
    }

    private static void CollectHyperlinkMatches(
        FrameworkElement element,
        int depth,
        WalkState state,
        string? automationId,
        int? runtimeIdFilter,
        List<(object Target, int RuntimeId, string ControlType)> matches
    )
    {
        if (element is not TextBlock textBlock)
        {
            return;
        }

        foreach (var hyperlink in EnumerateHyperlinks(textBlock.Inlines))
        {
            if (depth + 1 > state.Options.MaxDepth)
            {
                state.Truncated = true;
                return;
            }

            if (state.NodeCount >= state.Options.MaxNodes)
            {
                state.Truncated = true;
                return;
            }

            state.NodeCount++;
            var runtimeId = state.NextRuntimeId++;
            var linkId = AutomationProperties.GetAutomationId(hyperlink) ?? string.Empty;
            if (IsMatch(linkId, automationId, runtimeId, runtimeIdFilter))
            {
                matches.Add((hyperlink, runtimeId, nameof(Hyperlink)));
            }
        }
    }

    private static void CollectOpenToolTipMatches(
        FrameworkElement element,
        int depth,
        WalkState state,
        string? automationId,
        int? runtimeIdFilter,
        List<(object Target, int RuntimeId, string ControlType)> matches
    )
    {
        if (element.ToolTip is not ToolTip { IsOpen: true } toolTip || state.Visited.Contains(toolTip))
        {
            return;
        }

        if (depth + 1 > state.Options.MaxDepth)
        {
            state.Truncated = true;
            return;
        }

        // Same MaxNodes gate as AppendOpenToolTipChild so runtimeId matches getTree.
        if (state.NodeCount >= state.Options.MaxNodes)
        {
            state.Truncated = true;
            return;
        }

        CollectMatches(toolTip, depth + 1, state, automationId, runtimeIdFilter, matches);
    }

    private static bool IsMatch(string elementAutomationId, string? automationId, int runtimeId, int? runtimeIdFilter)
    {
        var idMatches = automationId is null || string.Equals(elementAutomationId, automationId, StringComparison.Ordinal);
        var runtimeMatches = runtimeIdFilter is null || runtimeIdFilter == runtimeId;
        return idMatches && runtimeMatches;
    }

    private static TreeNode BuildNode(FrameworkElement element, Window window, Visual boundsOrigin, int depth, WalkState state)
    {
        state.Visited.Add(element);
        state.NodeCount++;
        var runtimeId = state.NextRuntimeId++;
        state.LiveByRuntimeId?.Add(runtimeId, element);
        var children = new List<TreeNode>();
        CollectFrameworkChildren(element, depth + 1, state, child => children.Add(BuildNode(child, window, boundsOrigin, depth + 1, state)));

        AppendHyperlinkChildren(element, window, boundsOrigin, children, state, depth);
        AppendOpenToolTipChild(element, window, boundsOrigin, children, state, depth);

        var bounds = ResolveBounds(element, window, boundsOrigin);
        if (state.WebView2Bridge is not null && state.WebView2Hosts is not null && state.WebView2Bridge.IsWebView2Control(element))
        {
            var isReady = state.WebView2Bridge.IsReady(element);
            state.WebView2Hosts.Add(new WebView2HostCapture(element, children, bounds, depth, isReady));
        }

        return new TreeNode
        {
            RuntimeId = runtimeId,
            ControlType = element.GetType().Name,
            Name = ResolveName(element),
            AutomationId = AutomationProperties.GetAutomationId(element) ?? string.Empty,
            Bounds = bounds,
            Enabled = element.IsEnabled,
            Visible = WpfElementResolve.IsEffectivelyVisible(element),
            Focused = element.IsFocused,
            Selected = ResolveSelected(element),
            Expanded = ResolveExpanded(element),
            Checked = ResolveChecked(element),
            Value = ResolveValue(element),
            ToolTip = ResolveToolTip(element),
            Children = children,
        };
    }

    private static void AppendHyperlinkChildren(
        FrameworkElement element,
        Window window,
        Visual boundsOrigin,
        List<TreeNode> children,
        WalkState state,
        int depth
    )
    {
        if (element is not TextBlock textBlock)
        {
            return;
        }

        var parentBounds = ResolveBounds(element, window, boundsOrigin);
        foreach (var hyperlink in EnumerateHyperlinks(textBlock.Inlines))
        {
            if (depth + 1 > state.Options.MaxDepth)
            {
                state.Truncated = true;
                return;
            }

            if (state.NodeCount >= state.Options.MaxNodes)
            {
                state.Truncated = true;
                return;
            }

            state.NodeCount++;
            var runtimeId = state.NextRuntimeId++;
            state.LiveByRuntimeId?.Add(runtimeId, hyperlink);
            children.Add(
                new TreeNode
                {
                    RuntimeId = runtimeId,
                    ControlType = nameof(Hyperlink),
                    Name = ResolveHyperlinkName(hyperlink),
                    AutomationId = AutomationProperties.GetAutomationId(hyperlink) ?? string.Empty,
                    Bounds = parentBounds,
                    Enabled = hyperlink.IsEnabled,
                    Visible = WpfElementResolve.IsEffectivelyVisible(textBlock),
                    Focused = false,
                    Children = Array.Empty<TreeNode>(),
                }
            );
        }
    }

    private static void AppendOpenToolTipChild(
        FrameworkElement element,
        Window window,
        Visual boundsOrigin,
        List<TreeNode> children,
        WalkState state,
        int depth
    )
    {
        if (element.ToolTip is not ToolTip { IsOpen: true } toolTip || state.Visited.Contains(toolTip))
        {
            return;
        }

        if (depth + 1 > state.Options.MaxDepth)
        {
            state.Truncated = true;
            return;
        }

        if (state.NodeCount >= state.Options.MaxNodes)
        {
            state.Truncated = true;
            return;
        }

        children.Add(BuildNode(toolTip, window, boundsOrigin, depth + 1, state));
    }

    private static IEnumerable<Hyperlink> EnumerateHyperlinks(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Hyperlink hyperlink:
                    yield return hyperlink;
                    break;
                case Span span:
                    foreach (var nested in EnumerateHyperlinks(span.Inlines))
                    {
                        yield return nested;
                    }

                    break;
            }
        }
    }

    private static string ResolveHyperlinkName(Hyperlink hyperlink)
    {
        var automationName = AutomationProperties.GetName(hyperlink);
        if (!string.IsNullOrEmpty(automationName))
        {
            return automationName;
        }

        var builder = new StringBuilder();
        foreach (var inline in hyperlink.Inlines)
        {
            if (inline is Run run)
            {
                builder.Append(run.Text);
            }
        }

        return builder.ToString();
    }

    private static bool? ResolveSelected(FrameworkElement element) =>
        element switch
        {
            // ComboBoxItem inherits ListBoxItem — one arm covers both.
            ListBoxItem listItem => listItem.IsSelected,
            TreeViewItem treeItem => treeItem.IsSelected,
            TabItem tabItem => tabItem.IsSelected,
            DataGridRow row => row.IsSelected,
            _ => null,
        };

    private static bool? ResolveExpanded(FrameworkElement element) =>
        element switch
        {
            TreeViewItem treeItem => treeItem.IsExpanded,
            Expander expander => expander.IsExpanded,
            ComboBox comboBox => comboBox.IsDropDownOpen,
            _ => null,
        };

    private static bool? ResolveChecked(FrameworkElement element) =>
        element switch
        {
            // CheckBox / RadioButton / ToggleButton
            ToggleButton toggle => toggle.IsChecked,
            _ => null,
        };

    private static string? ResolveValue(FrameworkElement element) =>
        element switch
        {
            RangeBase range => range.Value.ToString("G", CultureInfo.InvariantCulture),
            RichTextBox richTextBox => ReadRichTextPlain(richTextBox),
            DatePicker { SelectedDate: { } date } => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),

            // PasswordBox intentionally omitted (Phase 29a: do not expose Password over the tree).
            _ => null,
        };

    private static string? ResolveToolTip(FrameworkElement element)
    {
        if (element.ToolTip is ToolTip { IsOpen: true } toolTip)
        {
            return ReadToolTipContent(toolTip.Content);
        }

        return null;
    }

    private static string ReadToolTipContent(object? content) =>
        content switch
        {
            null => string.Empty,
            string text => text,
            TextBlock textBlock => textBlock.Text ?? string.Empty,
            TextBox textBox => textBox.Text ?? string.Empty,
            ContentControl { Content: string text } => text,
            ContentControl contentControl => ReadToolTipContent(contentControl.Content),
            _ => Convert.ToString(content, CultureInfo.InvariantCulture) ?? string.Empty,
        };

    private static string ReadRichTextPlain(RichTextBox richTextBox)
    {
        var text = new TextRange(richTextBox.Document.ContentStart, richTextBox.Document.ContentEnd).Text;
        return text.TrimEnd('\r', '\n');
    }

    private static void CollectFrameworkChildren(DependencyObject parent, int childDepth, WalkState state, Action<FrameworkElement> onFrameworkChild)
    {
        // Apply before FE / non-FE branching so non-FrameworkElement chains cannot
        // recurse past MaxDepth (they are flattened at the same childDepth).
        if (childDepth > state.Options.MaxDepth)
        {
            state.Truncated = true;
            return;
        }

        // Open ContextMenu: walk MenuItem containers via Items (Popup is outside owner visuals).
        // Avoid VisualTreeHelper here — it often rediscovers the same MenuItem instances.
        if (parent is ContextMenu { IsOpen: true } openMenu)
        {
            WalkMenuItems(openMenu, state, onFrameworkChild);
            return;
        }

        // Open Menu bar submenu: same idea — Items walk only. Visual/Popup walk would
        // duplicate MenuItem nodes (Phase 20 + Phase 29b open-Popup merge).
        if (parent is MenuItem { IsSubmenuOpen: true } openSubmenu)
        {
            WalkMenuItems(openSubmenu, state, onFrameworkChild);
            return;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < childCount; i++)
        {
            if (state.NodeCount >= state.Options.MaxNodes)
            {
                state.Truncated = true;
                return;
            }

            var child = VisualTreeHelper.GetChild(parent, i);

            // Closed Popup skipped; open Popup Child is merged (Phase 29b C05).
            // ContextMenu / Menu submenu content still walked via owner paths below.
            if (child is Popup popup)
            {
                if (
                    popup.IsOpen
                    && popup.Child is FrameworkElement popupChild
                    && !state.Visited.Contains(popupChild)
                    && state.NodeCount < state.Options.MaxNodes
                )
                {
                    onFrameworkChild(popupChild);
                }

                continue;
            }

            if (child is FrameworkElement frameworkChild)
            {
                if (!state.Visited.Contains(frameworkChild))
                {
                    onFrameworkChild(frameworkChild);
                }
            }
            else if (state.Visited.Add(child))
            {
                // Non-FrameworkElement visuals are skipped as nodes but children are flattened.
                CollectFrameworkChildren(child, childDepth, state, onFrameworkChild);
            }
        }

        // Open ContextMenu lives in a Popup (not under the owner's visual children).
        if (
            parent is FrameworkElement { ContextMenu: { IsOpen: true } menu }
            && !state.Visited.Contains(menu)
            && state.NodeCount < state.Options.MaxNodes
        )
        {
            onFrameworkChild(menu);
        }
        else if (
            parent is FrameworkElement { ContextMenu: { IsOpen: true } pendingMenu }
            && !state.Visited.Contains(pendingMenu)
            && state.NodeCount >= state.Options.MaxNodes
        )
        {
            state.Truncated = true;
        }

        // Walk adorners attached to this element (e.g. Validation.ErrorTemplate visuals).
        if (parent is FrameworkElement adornedElement && (VisualTreeHelper.GetParent(adornedElement) is not null || adornedElement is Window))
        {
            var adornerLayer = AdornerLayer.GetAdornerLayer(adornedElement);
            var adorners = adornerLayer?.GetAdorners(adornedElement);
            if (adorners is not null)
            {
                foreach (var adorner in adorners)
                {
                    if (state.NodeCount >= state.Options.MaxNodes)
                    {
                        state.Truncated = true;
                        return;
                    }

                    if (adorner is not null && !state.Visited.Contains(adorner))
                    {
                        onFrameworkChild(adorner);
                    }
                }
            }
        }
    }

    private static void WalkMenuItems(ItemsControl menu, WalkState state, Action<FrameworkElement> onFrameworkChild)
    {
        foreach (var item in menu.Items)
        {
            if (state.NodeCount >= state.Options.MaxNodes)
            {
                state.Truncated = true;
                return;
            }

            var container = item as FrameworkElement ?? menu.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
            if (container is not null && !state.Visited.Contains(container))
            {
                onFrameworkChild(container);
            }
        }
    }

    private static string ResolveName(FrameworkElement element)
    {
        var automationName = AutomationProperties.GetName(element);
        if (!string.IsNullOrEmpty(automationName))
        {
            return automationName;
        }

        return element switch
        {
            Window window => window.Title ?? string.Empty,
            AccessText accessText => WpfVisibleText.StripAccessKey(accessText.Text),
            TextBlock textBlock => textBlock.Text ?? string.Empty,
            TextBox textBox => textBox.Text ?? string.Empty,

            // Only controls whose default templates set RecognizesAccessKey=True strip single underscores.
            MenuItem menuItem => ResolveHeaderedName(menuItem, menuItem.Header, stripAccessKey: true),
            TabItem tabItem => ResolveHeaderedName(tabItem, tabItem.Header, stripAccessKey: true),
            GroupBox groupBox => ResolveHeaderedName(groupBox, groupBox.Header, stripAccessKey: true),
            Expander expander => ResolveHeaderedName(expander, expander.Header, stripAccessKey: true),
            ButtonBase button => ResolveButtonBaseName(button),
            Label { Content: string labelContent } => WpfVisibleText.StripAccessKey(labelContent),
            HeaderedItemsControl headeredItems => ResolveHeaderedName(headeredItems, headeredItems.Header, stripAccessKey: false),
            HeaderedContentControl headeredContent => ResolveHeaderedName(headeredContent, headeredContent.Header, stripAccessKey: false),
            ContentControl { Content: AccessText accessText } when accessText.Visibility == Visibility.Visible => WpfVisibleText.StripAccessKey(
                accessText.Text
            ),
            ContentControl { Content: string content } => content,
            _ => element.Name ?? string.Empty,
        };
    }

    private static string ResolveButtonBaseName(ButtonBase button)
    {
        if (button.Content is string buttonContent)
        {
            var stripped = WpfVisibleText.StripAccessKey(buttonContent);
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                return stripped;
            }
        }
        else if (button.Content is AccessText accessText && accessText.Visibility == Visibility.Visible)
        {
            var stripped = WpfVisibleText.StripAccessKey(accessText.Text);
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                return stripped;
            }
        }

        var visibleText = WpfVisibleText.ExtractControlText(button, button.Content);
        if (!string.IsNullOrWhiteSpace(visibleText))
        {
            return visibleText;
        }

        var toolTipText = WpfVisibleText.ExtractStaticToolTipText(button.ToolTip);
        if (!string.IsNullOrWhiteSpace(toolTipText))
        {
            return toolTipText;
        }

        return button.Name ?? string.Empty;
    }

    private static string ResolveHeaderedName(FrameworkElement control, object? header, bool stripAccessKey)
    {
        if (header is string headerText)
        {
            var resolved = stripAccessKey ? WpfVisibleText.StripAccessKey(headerText) : headerText;
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }
        else if (header is AccessText accessText && accessText.Visibility == Visibility.Visible)
        {
            var resolved = WpfVisibleText.StripAccessKey(accessText.Text);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        var extracted = WpfVisibleText.ExtractHeaderText(control, header);
        if (!string.IsNullOrWhiteSpace(extracted))
        {
            return extracted;
        }

        return control.Name ?? string.Empty;
    }

    private static ElementBounds ResolveBounds(FrameworkElement element, Window window, Visual boundsOrigin)
    {
        if (ReferenceEquals(element, window))
        {
            return new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = window.ActualWidth,
                Height = window.ActualHeight,
            };
        }

        if (!element.IsLoaded || (element.ActualWidth <= 0 && element.ActualHeight <= 0))
        {
            return new ElementBounds();
        }

        try
        {
            var transform = element.TransformToVisual(boundsOrigin);
            var rect = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            return new ElementBounds
            {
                X = rect.X,
                Y = rect.Y,
                Width = rect.Width,
                Height = rect.Height,
            };
        }
        catch (InvalidOperationException)
        {
            return new ElementBounds();
        }
    }

    private static string FormatTruncationSuffix(GetTreeOptions options) =>
        $"(visual tree walk truncated at maxDepth={options.MaxDepth}, maxNodes={options.MaxNodes}).";

    private sealed class CaptureState(GetTreeOptions options, Dictionary<int, WeakReference<object>> handles)
    {
        public GetTreeOptions Options { get; } = options;

        public Dictionary<int, WeakReference<object>> Handles { get; } = handles;
    }

    private sealed class WalkState(GetTreeOptions options)
    {
        public GetTreeOptions Options { get; } = options;

        public HashSet<DependencyObject> Visited { get; } = new(ReferenceEqualityComparer.Instance);

        public int NextRuntimeId { get; set; } = 1;

        public int NodeCount { get; set; }

        public bool Truncated { get; set; }

        public Dictionary<int, object>? LiveByRuntimeId { get; init; }

        public IWebView2CdpBridge? WebView2Bridge { get; init; }

        public List<WebView2HostCapture>? WebView2Hosts { get; init; }
    }

    internal sealed record WpfTreeCapture(TreeNode Root, int NodeCount, bool Truncated, List<WebView2HostCapture> WebView2Hosts);

    internal sealed record WebView2HostCapture(
        object HostControl,
        List<TreeNode> HostChildren,
        ElementBounds HostBounds,
        int HostDepth,
        bool IsReady
    );
}
