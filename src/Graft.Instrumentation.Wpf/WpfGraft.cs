using Graft.Instrumentation;
using Graft.Instrumentation.Wpf.Dialogs;
using Graft.Instrumentation.Wpf.WebView2;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Registration entry point for the WPF instrumentation adapter.
/// </summary>
public static class WpfGraft
{
    private static readonly object Gate = new();
    private static bool _registered;
    private static WpfAppDiagnostics? _diagnostics;

    /// <summary>
    /// Registers WPF providers for tree, screenshot, resolve, windows, diagnostics, and element actions.
    /// </summary>
    /// <remarks>
    /// Call once before <see cref="Agent.Start"/> (typically from <c>OnStartup</c>).
    /// Also installs CommonItemDialog and MessageBox seams (Harmony) once per process.
    /// The patches are intentionally never removed (there is no <c>Unuse()</c>, and
    /// <see cref="Agent.Stop"/> does not unpatch): the agent targets one test process per app
    /// launch, and an un-armed seam falls through to the original dialog.
    /// </remarks>
    public static void Use()
    {
        lock (Gate)
        {
            CommonItemDialogPatch.Apply();
            MessageBoxPatch.Apply();

            if (_registered)
            {
                return;
            }

            var windows = new WpfWindowHost();
            var resolver = new WpfElementResolver(windows);
            var diagnostics = new WpfAppDiagnostics();
            var cdpBridge = ReflectionWebView2CdpBridge.Instance;
            var domRegistry = new WebView2DomRegistry();
            var treeProvider = new WpfUiTreeProvider(windows, cdpBridge, domRegistry);
            _diagnostics = diagnostics;
            Agent.Use(
                new AgentBackend
                {
                    WindowCatalog = windows,
                    AppDiagnostics = diagnostics,
                    TreeProvider = treeProvider,
                    ScreenshotProvider = new WpfScreenshotProvider(windows),
                    ElementResolver = resolver,
                    ElementInvoker = new WpfElementInvoker(resolver, treeProvider, cdpBridge, domRegistry),
                    ElementValueSetter = new WpfElementValueSetter(resolver, treeProvider, cdpBridge, domRegistry),
                    ElementToggler = new WpfElementToggler(resolver),
                    ElementKeySender = new WpfElementKeySender(resolver),
                    ElementPaster = new WpfElementPaster(resolver),
                    ElementScroller = new WpfElementScroller(resolver),
                    ElementChooser = new WpfElementChooser(resolver),
                    MenuSelector = new WpfMenuSelector(resolver),
                    TreeSelector = new WpfTreeSelector(resolver),
                    ElementExpander = new WpfElementExpander(resolver),
                    ElementCellAccessor = new WpfDataGridCellAccessor(resolver),
                    DataGridOperator = new WpfDataGridOperator(resolver),
                    ActionabilityChecker = new WpfActionabilityChecker(resolver),
                    ElementHighlighter = new WpfElementHighlighter(resolver),
                    FileDropper = new WpfFileDropper(resolver),
                }
            );
            _registered = true;
        }
    }

    /// <summary>
    /// Clears registration state (tests).
    /// </summary>
    public static void ResetForTests()
    {
        lock (Gate)
        {
            _registered = false;
            _diagnostics?.Dispose();
            _diagnostics = null;
            WpfControlActions.Clear();
        }

        // Clear highlights outside Gate so UI-thread marshaling cannot deadlock with WpfGraft.Use.
        Agent.Reset();
    }
}
