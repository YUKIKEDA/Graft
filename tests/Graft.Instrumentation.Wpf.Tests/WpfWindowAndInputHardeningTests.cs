using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Graft.Instrumentation;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf.Tests;

/// <summary>
/// Guards closed-target-window errors, non-blocking UI-thread delays/off-thread dispatch, and keyboard focus checks.
/// </summary>
internal static class WpfWindowAndInputHardeningTests
{
    /// <summary>
    /// Runs closed-window, non-blocking dispatch, and focus-guard checks on the single WPF <see cref="Application"/>.
    /// </summary>
    /// <param name="window">Shown main window whose content is a <see cref="StackPanel"/>.</param>
    internal static void Exercise(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var panel = (StackPanel)window.Content;

        ExerciseClosedTargetWindowThrowsWindowNotFound();
        ExerciseDelayAndRunOffUiThreadKeepDispatcherAlive(window.Dispatcher);
        ExerciseTypeIntoFocusedRequiresFocus(panel, window);
        ExerciseTypeHumanNormalizesCrLf();
    }

    private static void ExerciseClosedTargetWindowThrowsWindowNotFound()
    {
        var windowsCatalog = Agent.Backend?.WindowCatalog ?? throw new InvalidOperationException("Window catalog was not registered.");
        var treeProvider = Agent.Backend?.TreeProvider ?? throw new InvalidOperationException("Tree provider was not registered.");
        var resolver = Agent.Backend?.ElementResolver ?? throw new InvalidOperationException("Element resolver was not registered.");

        var secondary = new Window
        {
            Title = "SecondaryTestWindow",
            Width = 120,
            Height = 80,
        };
        secondary.Show();
        try
        {
            var windows = windowsCatalog.ListWindows().Windows;
            var secondaryInfo = windows.Single(w => string.Equals(w.Title, "SecondaryTestWindow", StringComparison.Ordinal));
            var mainInfo = windows.Single(w => !string.Equals(w.Title, "SecondaryTestWindow", StringComparison.Ordinal));

            windowsCatalog.SwitchWindow(secondaryInfo.WindowId);
            Assert.Equal("SecondaryTestWindow", treeProvider.GetTree(new GetTreeOptions()).Root.Name);

            secondary.Close();

            var treeEx = Assert.Throws<ElementResolveException>(() => treeProvider.GetTree(new GetTreeOptions()));
            Assert.Equal(GraftErrorCodes.WindowNotFound, treeEx.Code);

            var resolveEx = Assert.Throws<ElementResolveException>(() => resolver.Resolve(new ElementSelector { AutomationId = "SampleButton" }));
            Assert.Equal(GraftErrorCodes.WindowNotFound, resolveEx.Code);

            // Explicitly switching back to the main window restores targeting.
            windowsCatalog.SwitchWindow(mainInfo.WindowId);
            Assert.NotNull(resolver.Resolve(new ElementSelector { AutomationId = "SampleButton" }));
        }
        finally
        {
            if (secondary.IsVisible)
            {
                secondary.Close();
            }
        }
    }

    private static void ExerciseDelayAndRunOffUiThreadKeepDispatcherAlive(Dispatcher dispatcher)
    {
        var dispatchType = typeof(WpfGraft).Assembly.GetType("Graft.Instrumentation.Wpf.WpfDispatch", throwOnError: true)!;
        var delayMethod = dispatchType.GetMethod("Delay", BindingFlags.Static | BindingFlags.NonPublic)!;
        var runOffUiMethod = dispatchType.GetMethod("RunOffUiThread", BindingFlags.Static | BindingFlags.NonPublic)!;

        var delayCallbackRan = false;
        _ = dispatcher.BeginInvoke(() => delayCallbackRan = true, DispatcherPriority.Normal);
        delayMethod.Invoke(null, [dispatcher, TimeSpan.FromMilliseconds(25), CancellationToken.None]);
        Assert.True(delayCallbackRan);

        var uiCallbackRan = false;
        var workerThreadId = 0;
        var uiThreadId = Thread.CurrentThread.ManagedThreadId;
        _ = dispatcher.BeginInvoke(() => uiCallbackRan = true, DispatcherPriority.Normal);
        Action work = () =>
        {
            workerThreadId = Thread.CurrentThread.ManagedThreadId;
            Thread.Sleep(20);
        };
        runOffUiMethod.Invoke(null, [dispatcher, work]);

        Assert.NotEqual(uiThreadId, workerThreadId);
        Assert.True(uiCallbackRan);
    }

    private static void ExerciseTypeIntoFocusedRequiresFocus(StackPanel panel, Window window)
    {
        var textA = new TextBox { Width = 80 };
        AutomationProperties.SetAutomationId(textA, "FocusGuardA");
        var textB = new TextBox { Width = 80 };
        AutomationProperties.SetAutomationId(textB, "FocusGuardB");
        panel.Children.Add(textA);
        panel.Children.Add(textB);
        window.UpdateLayout();

        textB.Focus();
        Keyboard.Focus(textB);
        window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

        var injectionType = typeof(WpfGraft).Assembly.GetType("Graft.Instrumentation.Wpf.WpfInputInjection", throwOnError: true)!;
        var typeIntoFocused = injectionType.GetMethod("TypeIntoFocused", BindingFlags.Static | BindingFlags.Public)!;
        var ensureFocus = injectionType.GetMethod("EnsureKeyboardFocus", BindingFlags.Static | BindingFlags.NonPublic)!;

        var typeTie = Assert.Throws<TargetInvocationException>(() => typeIntoFocused.Invoke(null, [textA, "x"]));
        var typeEx = Assert.IsType<ElementActionException>(typeTie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, typeEx.Code);

        var focusTie = Assert.Throws<TargetInvocationException>(() => ensureFocus.Invoke(null, [textA, "type text"]));
        var focusEx = Assert.IsType<ElementActionException>(focusTie.InnerException);
        Assert.Equal(GraftErrorCodes.ElementNotActionable, focusEx.Code);
    }

    private static void ExerciseTypeHumanNormalizesCrLf()
    {
        var keySenderType = typeof(WpfGraft).Assembly.GetType("Graft.Instrumentation.Wpf.WpfElementKeySender", throwOnError: true)!;
        var enumeratePieces = keySenderType.GetMethod("EnumerateTypeHumanPieces", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pieces = ((IEnumerable<string>)enumeratePieces.Invoke(null, ["a\r\nb\nc\rd"])!).ToArray();
        Assert.Equal(["a", "\n", "b", "\n", "c", "\r", "d"], pieces);

        var emojiPieces = ((IEnumerable<string>)enumeratePieces.Invoke(null, ["\U0001F600\r\n!"])!).ToArray();
        Assert.Equal(["\U0001F600", "\n", "!"], emojiPieces);

        var crCrLfPieces = ((IEnumerable<string>)enumeratePieces.Invoke(null, ["\r\r\n"])!).ToArray();
        Assert.Equal(["\r", "\n"], crCrLfPieces);
    }
}
