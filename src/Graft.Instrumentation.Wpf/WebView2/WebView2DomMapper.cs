using System.Text;
using System.Text.Json;
using Graft.Instrumentation.Tree;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.WebView2;

/// <summary>
/// Maps a CDP <c>DOMSnapshot.captureSnapshot</c> payload into Graft <see cref="TreeNode"/> children
/// and populates <see cref="WebView2DomRegistry"/> with negative synthetic runtime IDs.
/// </summary>
internal static class WebView2DomMapper
{
    /// <summary>
    /// CDP method name used to capture DOM structure, live values, styles, and layout bounds in one call.
    /// </summary>
    internal const string CaptureSnapshotMethod = "DOMSnapshot.captureSnapshot";

    /// <summary>
    /// CDP parameters JSON for <see cref="CaptureSnapshotMethod"/>.
    /// </summary>
    internal const string CaptureSnapshotParameters = """{"computedStyles":["display","visibility"]}""";

    private static readonly HashSet<string> SkippedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "HEAD",
        "SCRIPT",
        "STYLE",
        "META",
        "LINK",
        "NOSCRIPT",
        "TEMPLATE",
        "TITLE",
    };

    private static readonly HashSet<string> NonEditableInputTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "button",
        "submit",
        "reset",
        "checkbox",
        "radio",
        "file",
        "image",
        "hidden",
    };

    /// <summary>
    /// Parses <paramref name="snapshotJson"/> and appends mapped DOM <see cref="TreeNode"/> children
    /// to <paramref name="hostChildren"/>, respecting <paramref name="options"/> limits.
    /// </summary>
    /// <param name="snapshotJson">Raw JSON returned by <c>DOMSnapshot.captureSnapshot</c>.</param>
    /// <param name="hostControl">Owning WebView2 host control.</param>
    /// <param name="hostBounds">Host control bounds in window-relative DIPs.</param>
    /// <param name="hostDepth">Depth of the host control in the WPF tree.</param>
    /// <param name="hostChildren">Mutable children list of the host <see cref="TreeNode"/>.</param>
    /// <param name="options">Tree depth and node count limits.</param>
    /// <param name="registry">Synthetic runtime ID registry.</param>
    /// <param name="nodeCount">Running total node count across the merged tree.</param>
    /// <param name="truncated">Running truncation flag across the merged tree.</param>
    public static void MergeSnapshot(
        string snapshotJson,
        object hostControl,
        ElementBounds hostBounds,
        int hostDepth,
        List<TreeNode> hostChildren,
        GetTreeOptions options,
        WebView2DomRegistry registry,
        ref int nodeCount,
        ref bool truncated
    )
    {
        ArgumentNullException.ThrowIfNull(snapshotJson);
        ArgumentNullException.ThrowIfNull(hostControl);
        ArgumentNullException.ThrowIfNull(hostBounds);
        ArgumentNullException.ThrowIfNull(hostChildren);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(registry);

        using var document = JsonDocument.Parse(snapshotJson);
        var root = document.RootElement;
        if (!root.TryGetProperty("documents", out var documents) || documents.ValueKind != JsonValueKind.Array || documents.GetArrayLength() == 0)
        {
            return;
        }

        var strings = ReadStringTable(root);
        var doc = documents[0];
        var parsed = ParseDocument(doc, strings);
        if (parsed is null || parsed.NodeCount == 0)
        {
            return;
        }

        var childrenByParent = BuildChildrenMap(parsed.ParentIndices);
        var rootIndices = FindRootIndices(parsed.ParentIndices);
        foreach (var rootIndex in rootIndices)
        {
            AppendNodeOrFlatten(
                parsed,
                childrenByParent,
                rootIndex,
                depth: hostDepth + 1,
                hostControl,
                hostBounds,
                hostChildren,
                options,
                registry,
                ref nodeCount,
                ref truncated
            );
        }
    }

    private static string[] ReadStringTable(JsonElement root)
    {
        if (!root.TryGetProperty("strings", out var stringsEl) || stringsEl.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new string[stringsEl.GetArrayLength()];
        var i = 0;
        foreach (var item in stringsEl.EnumerateArray())
        {
            result[i++] = item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty;
        }

        return result;
    }

    private static ParsedSnapshot? ParseDocument(JsonElement doc, string[] strings)
    {
        if (!doc.TryGetProperty("nodes", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var parentIndices = ReadIntArray(nodesEl, "parentIndex");
        var nodeTypes = ReadIntArray(nodesEl, "nodeType");
        var nodeNameIndices = ReadIntArray(nodesEl, "nodeName");
        var nodeValueIndices = ReadIntArray(nodesEl, "nodeValue");
        var backendNodeIds = ReadIntArray(nodesEl, "backendNodeId");
        var count = Math.Max(parentIndices.Length, Math.Max(nodeTypes.Length, nodeNameIndices.Length));
        if (count == 0)
        {
            return null;
        }

        var attributes = ReadAttributes(nodesEl, count, strings);
        var inputValues = ReadRareStringData(nodesEl, "inputValue", strings);
        var inputChecked = ReadRareBooleanData(nodesEl, "inputChecked");
        var optionSelected = ReadRareBooleanData(nodesEl, "optionSelected");

        var scrollX = doc.TryGetProperty("scrollOffsetX", out var sx) && TryReadDouble(sx, out var sxValue) ? sxValue : 0d;
        var scrollY = doc.TryGetProperty("scrollOffsetY", out var sy) && TryReadDouble(sy, out var syValue) ? syValue : 0d;

        var layoutMap = ReadLayout(doc, strings);

        return new ParsedSnapshot(
            count,
            strings,
            parentIndices,
            nodeTypes,
            nodeNameIndices,
            nodeValueIndices,
            backendNodeIds,
            attributes,
            inputValues,
            inputChecked,
            optionSelected,
            layoutMap,
            scrollX,
            scrollY
        );
    }

    private static void AppendNodeOrFlatten(
        ParsedSnapshot snapshot,
        Dictionary<int, List<int>> childrenByParent,
        int index,
        int depth,
        object hostControl,
        ElementBounds hostBounds,
        List<TreeNode> targetList,
        GetTreeOptions options,
        WebView2DomRegistry registry,
        ref int nodeCount,
        ref bool truncated
    )
    {
        var nodeType = snapshot.GetNodeType(index);
        if (nodeType == 9)
        {
            // #document: flatten directly into host children without consuming a depth level.
            if (childrenByParent.TryGetValue(index, out var docChildren))
            {
                foreach (var childIndex in docChildren)
                {
                    AppendNodeOrFlatten(
                        snapshot,
                        childrenByParent,
                        childIndex,
                        depth,
                        hostControl,
                        hostBounds,
                        targetList,
                        options,
                        registry,
                        ref nodeCount,
                        ref truncated
                    );
                }
            }

            return;
        }

        if (nodeType != 1)
        {
            // Skip non-element nodes (text/comment/doctype); text nodes contribute to parent Name.
            return;
        }

        var tagName = snapshot.GetNodeName(index);
        if (SkippedTags.Contains(tagName))
        {
            return;
        }

        var attrs = snapshot.GetAttributes(index);
        if (
            string.Equals(tagName, "HTML", StringComparison.OrdinalIgnoreCase)
            && !HasAttribute(attrs, "id")
            && !HasAttribute(attrs, "data-testid")
            && !HasAttribute(attrs, "aria-label")
        )
        {
            if (childrenByParent.TryGetValue(index, out var htmlChildren))
            {
                foreach (var childIndex in htmlChildren)
                {
                    AppendNodeOrFlatten(
                        snapshot,
                        childrenByParent,
                        childIndex,
                        depth,
                        hostControl,
                        hostBounds,
                        targetList,
                        options,
                        registry,
                        ref nodeCount,
                        ref truncated
                    );
                }
            }

            return;
        }

        if (depth > options.MaxDepth)
        {
            truncated = true;
            return;
        }

        if (nodeCount >= options.MaxNodes)
        {
            truncated = true;
            return;
        }

        nodeCount++;
        var syntheticId = registry.AllocateRuntimeId();
        var childNodes = new List<TreeNode>();

        if (childrenByParent.TryGetValue(index, out var elementChildren))
        {
            foreach (var childIndex in elementChildren)
            {
                AppendNodeOrFlatten(
                    snapshot,
                    childrenByParent,
                    childIndex,
                    depth + 1,
                    hostControl,
                    hostBounds,
                    childNodes,
                    options,
                    registry,
                    ref nodeCount,
                    ref truncated
                );
            }
        }

        var isPassword = IsPasswordInput(tagName, attrs);
        var controlType = ResolveControlType(tagName, attrs, isPassword);
        var automationId = ResolveAutomationId(attrs);
        var value = ResolveValue(snapshot, childrenByParent, index, tagName, attrs, isPassword);
        var name = ResolveName(snapshot, childrenByParent, index, attrs, value, isPassword);
        var bounds = ResolveBounds(snapshot, index, hostBounds);
        var visible = ResolveVisible(snapshot, index, tagName, attrs, bounds);
        var enabled = ResolveEnabled(attrs);
        var isChecked = ResolveChecked(snapshot, index, tagName, attrs);
        var expanded = ResolveExpanded(attrs);
        var selected = ResolveSelected(snapshot, index, attrs);
        var isEditable = IsEditableElement(tagName, attrs);

        var treeNode = new TreeNode
        {
            RuntimeId = syntheticId,
            ControlType = controlType,
            Name = name,
            AutomationId = automationId,
            Bounds = bounds,
            Enabled = enabled,
            Visible = visible,
            Focused = false,
            Selected = selected,
            Expanded = expanded,
            Checked = isChecked,
            Value = value,
            Children = childNodes,
        };

        var backendNodeId = snapshot.GetBackendNodeId(index);
        registry.Register(syntheticId, hostControl, backendNodeId, treeNode, isEditable);
        targetList.Add(treeNode);
    }

    private static bool IsPasswordInput(string tagName, Dictionary<string, string>? attrs) =>
        string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase)
        && string.Equals(GetNormalizedInputType(attrs), "password", StringComparison.Ordinal);

    private static string GetNormalizedInputType(Dictionary<string, string>? attrs)
    {
        if (TryGetAttribute(attrs, "type", out var rawType))
        {
            var trimmed = rawType.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed.ToLowerInvariant();
            }
        }

        return "text";
    }

    private static bool IsEditableElement(string tagName, Dictionary<string, string>? attrs)
    {
        if (TryGetAttribute(attrs, "contenteditable", out var ce) && !string.Equals(ce, "false", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (
            string.Equals(tagName, "TEXTAREA", StringComparison.OrdinalIgnoreCase)
            || string.Equals(tagName, "SELECT", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        if (string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase))
        {
            return !NonEditableInputTypes.Contains(GetNormalizedInputType(attrs));
        }

        return false;
    }

    private static string ResolveControlType(string tagName, Dictionary<string, string>? attrs, bool isPassword)
    {
        if (isPassword)
        {
            return "PasswordBox";
        }

        if (TryGetAttribute(attrs, "role", out var role) && !string.IsNullOrWhiteSpace(role))
        {
            var mappedRole = role.Trim().ToLowerInvariant() switch
            {
                "button" => "Button",
                "textbox" or "searchbox" => "TextBox",
                "checkbox" or "switch" => "CheckBox",
                "radio" => "RadioButton",
                "link" => "Hyperlink",
                "combobox" or "listbox" => "ComboBox",
                "tab" => "TabItem",
                "tablist" => "TabControl",
                "menuitem" or "menuitemcheckbox" or "menuitemradio" => "MenuItem",
                "menu" or "menubar" => "Menu",
                "slider" => "Slider",
                "progressbar" => "ProgressBar",
                "treeitem" => "TreeViewItem",
                "tree" => "TreeView",
                "grid" or "table" => "DataGrid",
                "row" => "DataGridRow",
                "heading" or "status" => "TextBlock",
                "img" => "Image",
                _ => null,
            };

            if (mappedRole is not null)
            {
                return mappedRole;
            }
        }

        if (string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase))
        {
            return GetNormalizedInputType(attrs) switch
            {
                "password" => "PasswordBox",
                "checkbox" => "CheckBox",
                "radio" => "RadioButton",
                "button" or "submit" or "reset" => "Button",
                "range" => "Slider",
                "date" => "DatePicker",
                _ => "TextBox",
            };
        }

        return tagName.ToUpperInvariant() switch
        {
            "BUTTON" => "Button",
            "TEXTAREA" => "TextBox",
            "A" => "Hyperlink",
            "SELECT" => "ComboBox",
            "OPTION" => "ComboBoxItem",
            "LABEL" or "P" or "SPAN" or "H1" or "H2" or "H3" or "H4" or "H5" or "H6" => "TextBlock",
            "IMG" => "Image",
            "PROGRESS" => "ProgressBar",
            "UL" or "OL" => "ListBox",
            "LI" => "ListBoxItem",
            "TABLE" => "DataGrid",
            "TR" => "DataGridRow",
            _ => ToPascalCaseTag(tagName),
        };
    }

    private static string ToPascalCaseTag(string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return "WebElement";
        }

        var lower = tagName.ToLowerInvariant();
        return char.ToUpperInvariant(lower[0]) + lower[1..];
    }

    private static string ResolveAutomationId(Dictionary<string, string>? attrs)
    {
        if (TryGetAttribute(attrs, "id", out var id) && !string.IsNullOrWhiteSpace(id))
        {
            return id;
        }

        if (TryGetAttribute(attrs, "data-testid", out var testId) && !string.IsNullOrWhiteSpace(testId))
        {
            return testId;
        }

        return string.Empty;
    }

    private static string? ResolveValue(
        ParsedSnapshot snapshot,
        Dictionary<int, List<int>> childrenByParent,
        int index,
        string tagName,
        Dictionary<string, string>? attrs,
        bool isPassword
    )
    {
        // Password privacy: never expose <input type="password"> values in getTree (matching WpfVisualTreeWalker).
        if (isPassword)
        {
            return null;
        }

        if (string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase))
        {
            if (NonEditableInputTypes.Contains(GetNormalizedInputType(attrs)))
            {
                return null;
            }

            if (snapshot.InputValues.TryGetValue(index, out var liveValue))
            {
                return liveValue;
            }

            return TryGetAttribute(attrs, "value", out var attrValue) ? attrValue : null;
        }

        if (string.Equals(tagName, "TEXTAREA", StringComparison.OrdinalIgnoreCase))
        {
            if (snapshot.InputValues.TryGetValue(index, out var liveValue))
            {
                return liveValue;
            }

            var text = CollectTextContent(snapshot, childrenByParent, index);
            return text.Length > 0 ? text : null;
        }

        if (string.Equals(tagName, "SELECT", StringComparison.OrdinalIgnoreCase))
        {
            return FindSelectedOptionText(snapshot, childrenByParent, index);
        }

        return null;
    }

    private static string ResolveName(
        ParsedSnapshot snapshot,
        Dictionary<int, List<int>> childrenByParent,
        int index,
        Dictionary<string, string>? attrs,
        string? value,
        bool isPassword
    )
    {
        if (TryGetAttribute(attrs, "aria-label", out var ariaLabel) && !string.IsNullOrWhiteSpace(ariaLabel))
        {
            return ariaLabel.Trim();
        }

        if (!isPassword)
        {
            var text = CollectTextContent(snapshot, childrenByParent, index);
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }

            if (TryGetAttribute(attrs, "value", out var attrValue) && !string.IsNullOrWhiteSpace(attrValue))
            {
                return attrValue.Trim();
            }
        }

        if (TryGetAttribute(attrs, "alt", out var alt) && !string.IsNullOrWhiteSpace(alt))
        {
            return alt.Trim();
        }

        if (TryGetAttribute(attrs, "title", out var title) && !string.IsNullOrWhiteSpace(title))
        {
            return title.Trim();
        }

        return string.Empty;
    }

    private static string CollectTextContent(ParsedSnapshot snapshot, Dictionary<int, List<int>> childrenByParent, int index)
    {
        if (!childrenByParent.TryGetValue(index, out var children) || children.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        CollectTextRecursive(snapshot, childrenByParent, children, builder);
        return builder.ToString().Trim();
    }

    private static void CollectTextRecursive(
        ParsedSnapshot snapshot,
        Dictionary<int, List<int>> childrenByParent,
        List<int> children,
        StringBuilder builder
    )
    {
        foreach (var childIndex in children)
        {
            var nodeType = snapshot.GetNodeType(childIndex);
            if (nodeType == 3)
            {
                var raw = snapshot.GetNodeValue(childIndex);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    if (builder.Length > 0)
                    {
                        builder.Append(' ');
                    }

                    builder.Append(raw.Trim());
                }

                continue;
            }

            if (nodeType == 1)
            {
                var tagName = snapshot.GetNodeName(childIndex);
                if (SkippedTags.Contains(tagName))
                {
                    continue;
                }

                if (childrenByParent.TryGetValue(childIndex, out var nested))
                {
                    CollectTextRecursive(snapshot, childrenByParent, nested, builder);
                }
            }
        }
    }

    private static string? FindSelectedOptionText(ParsedSnapshot snapshot, Dictionary<int, List<int>> childrenByParent, int selectIndex)
    {
        if (!childrenByParent.TryGetValue(selectIndex, out var children))
        {
            return null;
        }

        foreach (var childIndex in children)
        {
            if (snapshot.GetNodeType(childIndex) != 1)
            {
                continue;
            }

            var tag = snapshot.GetNodeName(childIndex);
            if (string.Equals(tag, "OPTGROUP", StringComparison.OrdinalIgnoreCase))
            {
                var nested = FindSelectedOptionText(snapshot, childrenByParent, childIndex);
                if (nested is not null)
                {
                    return nested;
                }

                continue;
            }

            if (!string.Equals(tag, "OPTION", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var attrs = snapshot.GetAttributes(childIndex);
            if (snapshot.OptionSelected.Contains(childIndex) || HasAttribute(attrs, "selected"))
            {
                var text = CollectTextContent(snapshot, childrenByParent, childIndex);
                if (text.Length > 0)
                {
                    return text;
                }

                return TryGetAttribute(attrs, "value", out var optVal) ? optVal : string.Empty;
            }
        }

        return null;
    }

    private static ElementBounds ResolveBounds(ParsedSnapshot snapshot, int index, ElementBounds hostBounds)
    {
        if (!snapshot.LayoutByNodeIndex.TryGetValue(index, out var layout))
        {
            return new ElementBounds();
        }

        return new ElementBounds
        {
            X = hostBounds.X + (layout.X - snapshot.ScrollOffsetX),
            Y = hostBounds.Y + (layout.Y - snapshot.ScrollOffsetY),
            Width = layout.Width,
            Height = layout.Height,
        };
    }

    private static bool ResolveVisible(ParsedSnapshot snapshot, int index, string tagName, Dictionary<string, string>? attrs, ElementBounds bounds)
    {
        if (HasAttribute(attrs, "hidden"))
        {
            return false;
        }

        if (
            string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase)
            && string.Equals(GetNormalizedInputType(attrs), "hidden", StringComparison.Ordinal)
        )
        {
            return false;
        }

        if (!snapshot.LayoutByNodeIndex.TryGetValue(index, out var layout))
        {
            return false;
        }

        if (
            string.Equals(layout.Display, "none", StringComparison.OrdinalIgnoreCase)
            || string.Equals(layout.Visibility, "hidden", StringComparison.OrdinalIgnoreCase)
            || string.Equals(layout.Visibility, "collapse", StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        return bounds.Width > 0 || bounds.Height > 0;
    }

    private static bool ResolveEnabled(Dictionary<string, string>? attrs)
    {
        if (HasAttribute(attrs, "disabled"))
        {
            return false;
        }

        if (TryGetAttribute(attrs, "aria-disabled", out var ariaDisabled) && string.Equals(ariaDisabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static bool? ResolveChecked(ParsedSnapshot snapshot, int index, string tagName, Dictionary<string, string>? attrs)
    {
        if (TryGetAttribute(attrs, "aria-checked", out var ariaChecked))
        {
            return ariaChecked.Trim().ToLowerInvariant() switch
            {
                "true" => true,
                "false" => false,
                _ => null,
            };
        }

        if (string.Equals(tagName, "INPUT", StringComparison.OrdinalIgnoreCase) && GetNormalizedInputType(attrs) is "checkbox" or "radio")
        {
            if (snapshot.InputChecked.Contains(index))
            {
                return true;
            }

            return HasAttribute(attrs, "checked");
        }

        return null;
    }

    private static bool? ResolveExpanded(Dictionary<string, string>? attrs)
    {
        if (TryGetAttribute(attrs, "aria-expanded", out var ariaExpanded))
        {
            return ariaExpanded.Trim().ToLowerInvariant() switch
            {
                "true" => true,
                "false" => false,
                _ => null,
            };
        }

        return null;
    }

    private static bool? ResolveSelected(ParsedSnapshot snapshot, int index, Dictionary<string, string>? attrs)
    {
        if (snapshot.OptionSelected.Contains(index))
        {
            return true;
        }

        if (TryGetAttribute(attrs, "aria-selected", out var ariaSelected))
        {
            return ariaSelected.Trim().ToLowerInvariant() switch
            {
                "true" => true,
                "false" => false,
                _ => null,
            };
        }

        return null;
    }

    private static Dictionary<int, List<int>> BuildChildrenMap(int[] parentIndices)
    {
        var map = new Dictionary<int, List<int>>();
        for (var i = 0; i < parentIndices.Length; i++)
        {
            var parent = parentIndices[i];
            if (parent < 0)
            {
                continue;
            }

            if (!map.TryGetValue(parent, out var list))
            {
                list = [];
                map[parent] = list;
            }

            list.Add(i);
        }

        return map;
    }

    private static List<int> FindRootIndices(int[] parentIndices)
    {
        var roots = new List<int>();
        for (var i = 0; i < parentIndices.Length; i++)
        {
            if (parentIndices[i] < 0)
            {
                roots.Add(i);
            }
        }

        return roots;
    }

    private static int[] ReadIntArray(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new int[el.GetArrayLength()];
        var i = 0;
        foreach (var item in el.EnumerateArray())
        {
            result[i++] = TryReadInt32(item, out var parsed) ? parsed : -1;
        }

        return result;
    }

    private static bool TryReadInt32(JsonElement element, out int value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryReadDouble(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out value) && double.IsFinite(value))
        {
            return true;
        }

        value = 0d;
        return false;
    }

    private static Dictionary<string, string>?[] ReadAttributes(JsonElement nodesEl, int count, string[] strings)
    {
        var result = new Dictionary<string, string>?[count];
        if (!nodesEl.TryGetProperty("attributes", out var attrsEl) || attrsEl.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        var nodeIndex = 0;
        foreach (var entry in attrsEl.EnumerateArray())
        {
            if (nodeIndex >= count)
            {
                break;
            }

            if (entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() >= 2)
            {
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var len = entry.GetArrayLength();
                for (var i = 0; i + 1 < len; i += 2)
                {
                    if (!TryReadInt32(entry[i], out var keyIdx) || !TryReadInt32(entry[i + 1], out var valIdx))
                    {
                        continue;
                    }

                    var key = GetString(strings, keyIdx);
                    if (!string.IsNullOrEmpty(key))
                    {
                        dict[key] = GetString(strings, valIdx);
                    }
                }

                if (dict.Count > 0)
                {
                    result[nodeIndex] = dict;
                }
            }

            nodeIndex++;
        }

        return result;
    }

    private static Dictionary<int, string> ReadRareStringData(JsonElement nodesEl, string propertyName, string[] strings)
    {
        var result = new Dictionary<int, string>();
        if (!nodesEl.TryGetProperty(propertyName, out var rareEl) || rareEl.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        var indices = ReadIntArray(rareEl, "index");
        var values = ReadIntArray(rareEl, "value");
        var count = Math.Min(indices.Length, values.Length);
        for (var i = 0; i < count; i++)
        {
            result[indices[i]] = GetString(strings, values[i]);
        }

        return result;
    }

    private static HashSet<int> ReadRareBooleanData(JsonElement nodesEl, string propertyName)
    {
        var result = new HashSet<int>();
        if (!nodesEl.TryGetProperty(propertyName, out var rareEl) || rareEl.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var index in ReadIntArray(rareEl, "index"))
        {
            result.Add(index);
        }

        return result;
    }

    private static Dictionary<int, LayoutInfo> ReadLayout(JsonElement doc, string[] strings)
    {
        var result = new Dictionary<int, LayoutInfo>();
        if (!doc.TryGetProperty("layout", out var layoutEl) || layoutEl.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        var nodeIndices = ReadIntArray(layoutEl, "nodeIndex");
        var hasBounds = layoutEl.TryGetProperty("bounds", out var boundsEl) && boundsEl.ValueKind == JsonValueKind.Array;
        var hasStyles = layoutEl.TryGetProperty("styles", out var stylesEl) && stylesEl.ValueKind == JsonValueKind.Array;

        for (var i = 0; i < nodeIndices.Length; i++)
        {
            var nodeIndex = nodeIndices[i];
            if (nodeIndex < 0 || result.ContainsKey(nodeIndex))
            {
                continue;
            }

            double x = 0,
                y = 0,
                w = 0,
                h = 0;
            if (hasBounds && i < boundsEl.GetArrayLength())
            {
                var rect = boundsEl[i];
                if (
                    rect.ValueKind == JsonValueKind.Array
                    && rect.GetArrayLength() >= 4
                    && TryReadDouble(rect[0], out var rx)
                    && TryReadDouble(rect[1], out var ry)
                    && TryReadDouble(rect[2], out var rw)
                    && TryReadDouble(rect[3], out var rh)
                )
                {
                    x = rx;
                    y = ry;
                    w = rw;
                    h = rh;
                }
            }

            var display = string.Empty;
            var visibility = string.Empty;
            if (hasStyles && i < stylesEl.GetArrayLength())
            {
                var styleRow = stylesEl[i];
                if (styleRow.ValueKind == JsonValueKind.Array)
                {
                    if (styleRow.GetArrayLength() > 0 && TryReadInt32(styleRow[0], out var displayIdx))
                    {
                        display = GetString(strings, displayIdx);
                    }

                    if (styleRow.GetArrayLength() > 1 && TryReadInt32(styleRow[1], out var visibilityIdx))
                    {
                        visibility = GetString(strings, visibilityIdx);
                    }
                }
            }

            result[nodeIndex] = new LayoutInfo(x, y, w, h, display, visibility);
        }

        return result;
    }

    private static string GetString(string[] strings, int index) => index >= 0 && index < strings.Length ? strings[index] : string.Empty;

    private static bool HasAttribute(Dictionary<string, string>? attrs, string name) => attrs is not null && attrs.ContainsKey(name);

    private static bool TryGetAttribute(Dictionary<string, string>? attrs, string name, out string value)
    {
        if (attrs is not null && attrs.TryGetValue(name, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private readonly record struct LayoutInfo(double X, double Y, double Width, double Height, string Display, string Visibility);

    private sealed class ParsedSnapshot(
        int nodeCount,
        string[] strings,
        int[] parentIndices,
        int[] nodeTypes,
        int[] nodeNameIndices,
        int[] nodeValueIndices,
        int[] backendNodeIds,
        Dictionary<string, string>?[] attributes,
        Dictionary<int, string> inputValues,
        HashSet<int> inputChecked,
        HashSet<int> optionSelected,
        Dictionary<int, LayoutInfo> layoutByNodeIndex,
        double scrollOffsetX,
        double scrollOffsetY
    )
    {
        public int NodeCount { get; } = nodeCount;

        public int[] ParentIndices { get; } = parentIndices;

        public Dictionary<int, string> InputValues { get; } = inputValues;

        public HashSet<int> InputChecked { get; } = inputChecked;

        public HashSet<int> OptionSelected { get; } = optionSelected;

        public Dictionary<int, LayoutInfo> LayoutByNodeIndex { get; } = layoutByNodeIndex;

        public double ScrollOffsetX { get; } = scrollOffsetX;

        public double ScrollOffsetY { get; } = scrollOffsetY;

        public int GetNodeType(int index) => index >= 0 && index < nodeTypes.Length ? nodeTypes[index] : 0;

        public string GetNodeName(int index) =>
            index >= 0 && index < nodeNameIndices.Length ? GetString(strings, nodeNameIndices[index]) : string.Empty;

        public string GetNodeValue(int index) =>
            index >= 0 && index < nodeValueIndices.Length ? GetString(strings, nodeValueIndices[index]) : string.Empty;

        public int GetBackendNodeId(int index) => index >= 0 && index < backendNodeIds.Length ? backendNodeIds[index] : 0;

        public Dictionary<string, string>? GetAttributes(int index) => index >= 0 && index < attributes.Length ? attributes[index] : null;
    }
}
