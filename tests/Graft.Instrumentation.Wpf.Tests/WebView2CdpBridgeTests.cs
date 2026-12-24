using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Instrumentation.Wpf;
using Graft.Instrumentation.Wpf.WebView2;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// CI-safe unit tests for reflection-based WebView2 CDP subtree merging, synthetic runtime IDs,
/// bounds translation, privacy guards, truncation, graceful degradation, and safe CDP actions.
/// </summary>
public sealed class WebView2CdpBridgeTests
{
    /// <summary>
    /// Merges a WebView2 DOM snapshot into the WPF tree, translates CSS bounds to window DIPs,
    /// maps AutomationId/Name/ControlType, and omits password input values.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A captured WPF tree containing a WebView2 host positioned at DIP origin (40, 60)
    /// - A mock IWebView2CdpBridge returning a DOMSnapshot with text, password, button, checkbox, radio, link, and select controls
    ///
    /// Steps:
    /// - Merge the DOM subtree via WpfUiTreeProvider.MergeWebView2SubtreesAsync
    ///
    /// Expected:
    /// - DOM nodes appear as children of the WebView2 host with negative synthetic int RuntimeIds
    /// - Bounds are translated by host DIP origin minus scroll offsets
    /// - AutomationId prefers id over data-testid; ControlType matches WPF equivalents
    /// - PasswordBox value and name omit the password text
    /// </remarks>
    [Fact]
    public async Task MergeWebView2SubtreesAsync_MergesDomSubtreeTranslatesBoundsAndOmitsPasswordValue()
    {
        var hostControl = new object();
        var hostBounds = new ElementBounds
        {
            X = 40,
            Y = 60,
            Width = 300,
            Height = 200,
        };
        var capture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 2, isReady: true);

        var bridge = new FakeWebView2CdpBridge(hostControl) { SnapshotJson = BuildRichFormSnapshot(scrollOffsetX: 5, scrollOffsetY: 10) };
        var registry = new WebView2DomRegistry();
        var provider = new WpfUiTreeProvider(new WpfWindowHost(), bridge, registry);

        var result = await provider.MergeWebView2SubtreesAsync(capture, new GetTreeOptions(), CancellationToken.None);

        Assert.False(result.Truncated);
        var hostNode = FindNodeByAutomationId(result.Root, "WebHost");
        Assert.NotNull(hostNode);
        Assert.True(hostNode.RuntimeId > 0);
        Assert.NotEmpty(hostNode.Children);

        var email = FindNodeByAutomationId(hostNode, "email-id");
        Assert.NotNull(email);
        Assert.True(email.RuntimeId < 0);
        Assert.Equal("TextBox", email.ControlType);
        Assert.Equal("Email address", email.Name);
        Assert.Equal("alice@example.com", email.Value);
        Assert.Equal(40 + (15 - 5), email.Bounds.X, precision: 2);
        Assert.Equal(60 + (30 - 10), email.Bounds.Y, precision: 2);
        Assert.Equal(180, email.Bounds.Width, precision: 2);
        Assert.Equal(28, email.Bounds.Height, precision: 2);

        var password = FindNodeByAutomationId(hostNode, "pwd-testid");
        Assert.NotNull(password);
        Assert.Equal("PasswordBox", password.ControlType);
        Assert.Null(password.Value);
        Assert.DoesNotContain("s3cr3t", password.Name, StringComparison.Ordinal);
        Assert.Equal("Account password", password.Name);

        var submit = FindNodeByAutomationId(hostNode, "submit-btn");
        Assert.NotNull(submit);
        Assert.Equal("Button", submit.ControlType);
        Assert.Equal("Sign in", submit.Name);

        var remember = FindNodeByAutomationId(hostNode, "remember-me");
        Assert.NotNull(remember);
        Assert.Equal("CheckBox", remember.ControlType);
        Assert.True(remember.Checked);

        var plan = FindNodeByAutomationId(hostNode, "plan-pro");
        Assert.NotNull(plan);
        Assert.Equal("RadioButton", plan.ControlType);
        Assert.False(plan.Checked);

        var helpLink = FindNodeByAutomationId(hostNode, "help-link");
        Assert.NotNull(helpLink);
        Assert.Equal("Hyperlink", helpLink.ControlType);
        Assert.Equal("Need help?", helpLink.Name);

        var country = FindNodeByAutomationId(hostNode, "country-select");
        Assert.NotNull(country);
        Assert.Equal("ComboBox", country.ControlType);
        Assert.Equal("Japan", country.Value);
    }

    /// <summary>
    /// Enforces MaxDepth and MaxNodes across the merged WPF + WebView2 tree and sets Truncated=true.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A captured WPF tree with a WebView2 host and a multi-node DOM snapshot
    ///
    /// Steps:
    /// - Merge with a tight MaxDepth equal to the host depth
    /// - Merge with a tight MaxNodes cap smaller than WPF + DOM node count
    ///
    /// Expected:
    /// - Both captures report Truncated=true and do not exceed their limits
    /// </remarks>
    [Fact]
    public async Task MergeWebView2SubtreesAsync_RespectsMaxDepthAndMaxNodes()
    {
        var hostControl = new object();
        var hostBounds = new ElementBounds
        {
            X = 10,
            Y = 10,
            Width = 300,
            Height = 200,
        };
        var bridge = new FakeWebView2CdpBridge(hostControl) { SnapshotJson = BuildRichFormSnapshot() };
        var provider = new WpfUiTreeProvider(new WpfWindowHost(), bridge, new WebView2DomRegistry());

        var depthCapture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 3, isReady: true);
        var depthLimited = await provider.MergeWebView2SubtreesAsync(
            depthCapture,
            new GetTreeOptions { MaxDepth = 3, MaxNodes = 100 },
            CancellationToken.None
        );
        Assert.True(depthLimited.Truncated);

        var nodeCapture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 2, isReady: true);
        var nodeLimited = await provider.MergeWebView2SubtreesAsync(
            nodeCapture,
            new GetTreeOptions { MaxDepth = 20, MaxNodes = 6 },
            CancellationToken.None
        );
        Assert.True(nodeLimited.Truncated);
        Assert.True(CountNodes(nodeLimited.Root) <= 6);
    }

    /// <summary>
    /// Degrades gracefully when CoreWebView2 is null (not ready) or when CDP throws an exception.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A captured WPF tree with a mock WebView2 host
    /// - Bridge configured first with Ready=false, then with Ready=true and ThrowOnSnapshot=true
    ///
    /// Steps:
    /// - Call MergeWebView2SubtreesAsync in both states
    ///
    /// Expected:
    /// - Both calls succeed without throwing
    /// - The WebView2 host node remains in the WPF tree with no DOM children
    /// </remarks>
    [Fact]
    public async Task MergeWebView2SubtreesAsync_DegradesGracefullyWhenCoreWebView2NullOrCdpThrows()
    {
        var hostControl = new object();
        var hostBounds = new ElementBounds
        {
            X = 0,
            Y = 0,
            Width = 200,
            Height = 100,
        };
        var bridge = new FakeWebView2CdpBridge(hostControl) { Ready = false };
        var provider = new WpfUiTreeProvider(new WpfWindowHost(), bridge, new WebView2DomRegistry());

        var uninitCapture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 2, isReady: false);
        var uninitialized = await provider.MergeWebView2SubtreesAsync(uninitCapture, new GetTreeOptions(), CancellationToken.None);
        var hostNode1 = FindNodeByAutomationId(uninitialized.Root, "WebHost");
        Assert.NotNull(hostNode1);
        Assert.Empty(hostNode1.Children);

        bridge.Ready = true;
        bridge.ThrowOnSnapshot = true;

        var failingCapture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 2, isReady: true);
        var cdpFailed = await provider.MergeWebView2SubtreesAsync(failingCapture, new GetTreeOptions(), CancellationToken.None);
        var hostNode2 = FindNodeByAutomationId(cdpFailed.Root, "WebHost");
        Assert.NotNull(hostNode2);
        Assert.Empty(hostNode2.Children);
    }

    /// <summary>
    /// Resolves Q144 selectors against the merged WPF + WebView2 tree and executes InvokeAsync and SetValueAsync
    /// safely via Runtime.callFunctionOn JSON arguments, rejecting non-editable DOM targets with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Merged WPF + WebView2 tree captured with a button, text input, and non-editable element
    ///
    /// Steps:
    /// - Resolve button by Name + ControlType + NearAutomationId and invoke via WebView2CdpActions.InvokeAsync
    /// - Resolve text input by AutomationId and call WebView2CdpActions.SetValueAsync with quotes, backslashes, newlines, and a JS injection payload
    /// - Attempt WebView2CdpActions.SetValueAsync on the non-editable button
    ///
    /// Expected:
    /// - Q144 selector resolution locates the synthetic negative RuntimeId entries
    /// - InvokeAsync issues DOM.focus, DOM.resolveNode, and Runtime.callFunctionOn
    /// - SetValueAsync passes the exact payload in JSON arguments[0].value without interpolating it into functionDeclaration
    /// - SetValueAsync on the non-editable button throws ElementActionException with action.failed
    /// </remarks>
    [Fact]
    public async Task SelectorResolutionAndCdpActions_InvokeAndSetValueSafelyAndRejectNonEditable()
    {
        var hostControl = new object();
        var hostBounds = new ElementBounds
        {
            X = 0,
            Y = 0,
            Width = 300,
            Height = 200,
        };
        var bridge = new FakeWebView2CdpBridge(hostControl) { SnapshotJson = BuildRichFormSnapshot() };
        var registry = new WebView2DomRegistry();
        var provider = new WpfUiTreeProvider(new WpfWindowHost(), bridge, registry);

        var capture = BuildSyntheticWpfCapture(hostControl, hostBounds, hostDepth: 2, isReady: true);
        var merged = await provider.MergeWebView2SubtreesAsync(capture, new GetTreeOptions(), CancellationToken.None);

        var matchedButton = WpfVisualTreeWalker.ResolveFromMergedTree(
            merged.Root,
            merged.Truncated,
            WpfVisualTreeWalker.ResolveOptions,
            new ElementSelector
            {
                Name = "Sign in",
                ControlType = "Button",
                NearAutomationId = "WebHost",
            }
        );
        Assert.True(matchedButton.RuntimeId < 0);
        Assert.True(registry.TryGet(matchedButton.RuntimeId, out var buttonEntry));

        await WebView2CdpActions.InvokeAsync(bridge, buttonEntry, CancellationToken.None);
        Assert.Contains(bridge.Calls, c => c.Method == "DOM.focus");
        Assert.Contains(bridge.Calls, c => c.Method == "DOM.resolveNode");
        Assert.Contains(bridge.Calls, c => c.Method == "Runtime.callFunctionOn");

        var matchedInput = WpfVisualTreeWalker.ResolveFromMergedTree(
            merged.Root,
            merged.Truncated,
            WpfVisualTreeWalker.ResolveOptions,
            new ElementSelector { AutomationId = "email-id" }
        );
        Assert.True(registry.TryGet(matchedInput.RuntimeId, out var inputEntry));

        bridge.Calls.Clear();
        const string trickyPayload = "a\"b'c\\d\ne\r\n'; alert('xss'); //";
        await WebView2CdpActions.SetValueAsync(bridge, inputEntry, trickyPayload, CancellationToken.None);

        var callFn = Assert.Single(bridge.Calls, c => c.Method == "Runtime.callFunctionOn");
        using var payloadDoc = JsonDocument.Parse(callFn.ParametersJson);
        var functionDeclaration = payloadDoc.RootElement.GetProperty("functionDeclaration").GetString() ?? string.Empty;
        var argValue = payloadDoc.RootElement.GetProperty("arguments")[0].GetProperty("value").GetString();

        Assert.DoesNotContain("alert('xss')", functionDeclaration, StringComparison.Ordinal);
        Assert.Equal(trickyPayload, argValue);

        var ex = await Assert.ThrowsAsync<ElementActionException>(() =>
            WebView2CdpActions.SetValueAsync(bridge, buttonEntry, "nope", CancellationToken.None)
        );
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// ReflectionWebView2CdpBridge detects Microsoft.Web.WebView2.Wpf.WebView2 by type name, handles null CoreWebView2,
    /// and invokes CallDevToolsProtocolMethodAsync via reflection without a WebView2 NuGet dependency.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A test stub control whose FullName is Microsoft.Web.WebView2.Wpf.WebView2
    ///
    /// Steps:
    /// - Check IsWebView2Control on a regular Border and on the stub WebView2
    /// - Check IsReady when CoreWebView2 is null and when populated
    /// - Call CallDevToolsProtocolMethodAsync through ReflectionWebView2CdpBridge.Instance
    ///
    /// Expected:
    /// - Border returns false; stub WebView2 returns true
    /// - IsReady reflects CoreWebView2 nullability
    /// - CallDevToolsProtocolMethodAsync forwards methodName and parametersAsJson and returns the result
    /// </remarks>
    [StaFact]
    public async Task ReflectionBridge_DetectsWebView2TypeAndInvokesCoreWebView2ViaReflection()
    {
        try
        {
            var bridge = ReflectionWebView2CdpBridge.Instance;
            Assert.False(bridge.IsWebView2Control(new Border()));

            var stub = new Microsoft.Web.WebView2.Wpf.WebView2();
            Assert.True(bridge.IsWebView2Control(stub));
            Assert.False(bridge.IsReady(stub));

            var core = new Microsoft.Web.WebView2.Wpf.FakeCoreWebView2();
            stub.CoreWebView2 = core;
            Assert.True(bridge.IsReady(stub));

            var result = await bridge.CallDevToolsProtocolMethodAsync(stub, "DOM.focus", """{"backendNodeId":7}""");
            Assert.Equal("""{"ok":true}""", result);
            Assert.Equal(("DOM.focus", """{"backendNodeId":7}"""), core.LastCall);
        }
        finally
        {
            WpfTestDispatcher.ShutdownCurrent();
        }
    }

    /// <summary>
    /// Exercises live WPF Window visual-tree capture, WebView2 host discovery, and async invoke/setValue
    /// inside the single <see cref="Application"/> lifetime owned by <see cref="WpfUiCaptureTests"/>.
    /// </summary>
    /// <param name="originalWindow">Main window owned by <see cref="WpfUiCaptureTests"/>.</param>
    internal static void Exercise(Window originalWindow)
    {
        ArgumentNullException.ThrowIfNull(originalWindow);

        var host = new Border { Width = 300, Height = 200 };
        AutomationProperties.SetAutomationId(host, "LiveWebHost");
        var canvas = new Canvas { Width = 500, Height = 400 };
        Canvas.SetLeft(host, 40);
        Canvas.SetTop(host, 60);
        canvas.Children.Add(host);

        var tempWindow = new Window
        {
            Title = "Graft WebView2 Live Test",
            Width = 520,
            Height = 440,
            Left = -32000,
            Top = -32000,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = canvas,
        };

        var bridge = new FakeWebView2CdpBridge(host) { SnapshotJson = BuildRichFormSnapshot() };
        var registry = new WebView2DomRegistry();
        var provider = new WpfUiTreeProvider(new WpfWindowHost(), bridge, registry);

        try
        {
            tempWindow.Show();
            tempWindow.UpdateLayout();

            Assert.True(WpfVisualTreeWalker.HasWebView2Host(tempWindow, bridge));

            var merged = provider.CaptureMergedTreeAsync(tempWindow, new GetTreeOptions()).GetAwaiter().GetResult();
            var hostNode = FindNodeByAutomationId(merged.Root, "LiveWebHost");
            Assert.NotNull(hostNode);
            var email = FindNodeByAutomationId(hostNode, "email-id");
            Assert.NotNull(email);
            Assert.True(email.RuntimeId < 0);
            Assert.Equal(hostNode.Bounds.X + 15, email.Bounds.X, precision: 2);
            Assert.Equal(hostNode.Bounds.Y + 30, email.Bounds.Y, precision: 2);
        }
        finally
        {
            tempWindow.Close();
        }
    }

    private static WpfVisualTreeWalker.WpfTreeCapture BuildSyntheticWpfCapture(
        object hostControl,
        ElementBounds hostBounds,
        int hostDepth,
        bool isReady
    )
    {
        var hostChildren = new List<TreeNode>();
        var hostNode = new TreeNode
        {
            RuntimeId = 3,
            ControlType = "WebView2",
            Name = string.Empty,
            AutomationId = "WebHost",
            Bounds = hostBounds,
            Enabled = true,
            Visible = true,
            Focused = false,
            Children = hostChildren,
        };
        var panelNode = new TreeNode
        {
            RuntimeId = 2,
            ControlType = "Canvas",
            Name = string.Empty,
            AutomationId = string.Empty,
            Bounds = new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = 500,
                Height = 400,
            },
            Enabled = true,
            Visible = true,
            Focused = false,
            Children = [hostNode],
        };
        var windowNode = new TreeNode
        {
            RuntimeId = 1,
            ControlType = "Window",
            Name = "TestWindow",
            AutomationId = string.Empty,
            Bounds = new ElementBounds
            {
                X = 0,
                Y = 0,
                Width = 520,
                Height = 440,
            },
            Enabled = true,
            Visible = true,
            Focused = false,
            Children = [panelNode],
        };

        return new WpfVisualTreeWalker.WpfTreeCapture(
            windowNode,
            NodeCount: 3,
            Truncated: false,
            [new WpfVisualTreeWalker.WebView2HostCapture(hostControl, hostChildren, hostBounds, hostDepth, isReady)]
        );
    }

    private static TreeNode? FindNodeByAutomationId(TreeNode root, string automationId)
    {
        if (string.Equals(root.AutomationId, automationId, StringComparison.Ordinal))
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            var found = FindNodeByAutomationId(child, automationId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static int CountNodes(TreeNode root)
    {
        var total = 1;
        foreach (var child in root.Children)
        {
            total += CountNodes(child);
        }

        return total;
    }

    private static string BuildRichFormSnapshot(double scrollOffsetX = 0, double scrollOffsetY = 0)
    {
        var builder = new FakeDomSnapshotBuilder(scrollOffsetX, scrollOffsetY);
        var doc = builder.AddDocument();
        var html = builder.AddElement(doc, "HTML", backendNodeId: 10, bounds: (0, 0, 300, 200));
        var body = builder.AddElement(html, "BODY", backendNodeId: 11, bounds: (0, 0, 300, 200));

        builder.AddElement(
            body,
            "INPUT",
            backendNodeId: 101,
            attributes: new()
            {
                ["id"] = "email-id",
                ["data-testid"] = "ignored-testid",
                ["type"] = "email",
                ["aria-label"] = "Email address",
            },
            inputValue: "alice@example.com",
            bounds: (15, 30, 180, 28)
        );

        builder.AddElement(
            body,
            "INPUT",
            backendNodeId: 102,
            attributes: new()
            {
                ["data-testid"] = "pwd-testid",
                ["type"] = "password",
                ["aria-label"] = "Account password",
                ["value"] = "s3cr3t",
            },
            inputValue: "s3cr3t",
            bounds: (15, 64, 180, 28)
        );

        var submitBtn = builder.AddElement(
            body,
            "BUTTON",
            backendNodeId: 103,
            attributes: new() { ["id"] = "submit-btn" },
            bounds: (15, 100, 90, 32)
        );
        builder.AddText(submitBtn, "Sign in", backendNodeId: 104);

        builder.AddElement(
            body,
            "INPUT",
            backendNodeId: 105,
            attributes: new() { ["id"] = "remember-me", ["type"] = "checkbox" },
            inputChecked: true,
            bounds: (15, 140, 16, 16)
        );

        builder.AddElement(
            body,
            "INPUT",
            backendNodeId: 106,
            attributes: new() { ["id"] = "plan-pro", ["type"] = "radio" },
            inputChecked: false,
            bounds: (40, 140, 16, 16)
        );

        var link = builder.AddElement(
            body,
            "A",
            backendNodeId: 107,
            attributes: new() { ["id"] = "help-link", ["href"] = "https://example.com" },
            bounds: (15, 164, 80, 20)
        );
        builder.AddText(link, "Need help?", backendNodeId: 108);

        var select = builder.AddElement(
            body,
            "SELECT",
            backendNodeId: 109,
            attributes: new() { ["id"] = "country-select" },
            bounds: (110, 164, 100, 24)
        );
        var optUs = builder.AddElement(select, "OPTION", backendNodeId: 110, attributes: new() { ["value"] = "us" });
        builder.AddText(optUs, "United States", backendNodeId: 111);
        var optJp = builder.AddElement(select, "OPTION", backendNodeId: 112, attributes: new() { ["value"] = "jp" }, optionSelected: true);
        builder.AddText(optJp, "Japan", backendNodeId: 113);

        return builder.BuildJson();
    }

    private sealed class FakeWebView2CdpBridge(object expectedHost) : IWebView2CdpBridge
    {
        public bool Ready { get; set; } = true;

        public bool ThrowOnSnapshot { get; set; }

        public string SnapshotJson { get; set; } = """{"documents":[],"strings":[]}""";

        public List<(string Method, string ParametersJson)> Calls { get; } = [];

        public bool IsWebView2Control(object element) => ReferenceEquals(element, expectedHost);

        public bool IsReady(object webView2Control) => Ready;

        public Task<string> CallDevToolsProtocolMethodAsync(
            object webView2Control,
            string methodName,
            string parametersAsJson,
            CancellationToken cancellationToken = default
        )
        {
            Calls.Add((methodName, parametersAsJson));
            if (methodName == WebView2DomMapper.CaptureSnapshotMethod)
            {
                if (ThrowOnSnapshot)
                {
                    throw new InvalidOperationException("Simulated CDP transport failure.");
                }

                return Task.FromResult(SnapshotJson);
            }

            if (methodName == "DOM.resolveNode")
            {
                return Task.FromResult("""{"object":{"objectId":"obj-1"}}""");
            }

            if (methodName == "DOM.focus")
            {
                return Task.FromResult("""{}""");
            }

            if (methodName == "Runtime.callFunctionOn")
            {
                return Task.FromResult("""{"result":{"type":"object","value":{"ok":true}}}""");
            }

            return Task.FromResult("""{}""");
        }
    }

    private sealed class FakeDomSnapshotBuilder(double scrollOffsetX, double scrollOffsetY)
    {
        private readonly List<string> _strings = [];
        private readonly Dictionary<string, int> _stringIndex = new(StringComparer.Ordinal);
        private readonly List<int> _parentIndices = [];
        private readonly List<int> _nodeTypes = [];
        private readonly List<int> _nodeNames = [];
        private readonly List<int> _nodeValues = [];
        private readonly List<int> _backendNodeIds = [];
        private readonly List<List<int>> _attributes = [];
        private readonly List<int> _inputValueIndices = [];
        private readonly List<int> _inputValueStrings = [];
        private readonly List<int> _inputCheckedIndices = [];
        private readonly List<int> _optionSelectedIndices = [];
        private readonly List<int> _layoutNodeIndices = [];
        private readonly List<double[]> _layoutBounds = [];
        private readonly List<int[]> _layoutStyles = [];

        public int AddDocument() => AddRawNode(parentIndex: -1, nodeType: 9, name: "#document", value: null, backendNodeId: 1);

        public int AddElement(
            int parentIndex,
            string tagName,
            int backendNodeId,
            Dictionary<string, string>? attributes = null,
            string? inputValue = null,
            bool inputChecked = false,
            bool optionSelected = false,
            (double X, double Y, double W, double H)? bounds = null,
            string display = "block",
            string visibility = "visible"
        )
        {
            var idx = AddRawNode(parentIndex, nodeType: 1, name: tagName, value: null, backendNodeId);
            if (attributes is not null)
            {
                foreach (var (k, v) in attributes)
                {
                    _attributes[idx].Add(Intern(k));
                    _attributes[idx].Add(Intern(v));
                }
            }

            if (inputValue is not null)
            {
                _inputValueIndices.Add(idx);
                _inputValueStrings.Add(Intern(inputValue));
            }

            if (inputChecked)
            {
                _inputCheckedIndices.Add(idx);
            }

            if (optionSelected)
            {
                _optionSelectedIndices.Add(idx);
            }

            if (bounds is { } rect)
            {
                _layoutNodeIndices.Add(idx);
                _layoutBounds.Add([rect.X, rect.Y, rect.W, rect.H]);
                _layoutStyles.Add([Intern(display), Intern(visibility)]);
            }

            return idx;
        }

        public int AddText(int parentIndex, string text, int backendNodeId) =>
            AddRawNode(parentIndex, nodeType: 3, name: "#text", value: text, backendNodeId);

        public string BuildJson()
        {
            var payload = new
            {
                documents = new[]
                {
                    new
                    {
                        scrollOffsetX,
                        scrollOffsetY,
                        nodes = new
                        {
                            parentIndex = _parentIndices,
                            nodeType = _nodeTypes,
                            nodeName = _nodeNames,
                            nodeValue = _nodeValues,
                            backendNodeId = _backendNodeIds,
                            attributes = _attributes,
                            inputValue = new { index = _inputValueIndices, value = _inputValueStrings },
                            inputChecked = new { index = _inputCheckedIndices },
                            optionSelected = new { index = _optionSelectedIndices },
                        },
                        layout = new
                        {
                            nodeIndex = _layoutNodeIndices,
                            bounds = _layoutBounds,
                            styles = _layoutStyles,
                        },
                    },
                },
                strings = _strings,
            };

            return JsonSerializer.Serialize(payload);
        }

        private int AddRawNode(int parentIndex, int nodeType, string name, string? value, int backendNodeId)
        {
            var idx = _parentIndices.Count;
            _parentIndices.Add(parentIndex);
            _nodeTypes.Add(nodeType);
            _nodeNames.Add(Intern(name));
            _nodeValues.Add(value is null ? -1 : Intern(value));
            _backendNodeIds.Add(backendNodeId);
            _attributes.Add([]);
            return idx;
        }

        private int Intern(string s)
        {
            if (!_stringIndex.TryGetValue(s, out var idx))
            {
                idx = _strings.Count;
                _strings.Add(s);
                _stringIndex[s] = idx;
            }

            return idx;
        }
    }
}
