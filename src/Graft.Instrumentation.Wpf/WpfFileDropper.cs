using System.Reflection;
using System.Windows;
using System.Windows.Media;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Protocol;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Simulates WPF file drag-and-drop (<see cref="DataFormats.FileDrop"/>) by raising routed drag/drop events on the UI thread.
/// </summary>
internal sealed class WpfFileDropper : IFileDropper
{
    private static readonly ConstructorInfo DragEventArgsCtor =
        typeof(DragEventArgs).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)],
            modifiers: null
        ) ?? throw new InvalidOperationException("Could not locate WPF DragEventArgs constructor.");

    private readonly IElementResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="WpfFileDropper"/> class.
    /// </summary>
    /// <param name="resolver">Element resolver from the agent backend.</param>
    public WpfFileDropper(IElementResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <inheritdoc />
    public void DropFiles(ElementSelector selector, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "dropFiles requires at least one file path.");
        }

        var pathArray = new string[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(paths[i]))
            {
                throw new ElementActionException(GraftErrorCodes.ActionFailed, $"dropFiles paths[{i}] must be a non-empty file path.");
            }

            pathArray[i] = paths[i];
        }

        var dispatcher =
            Application.Current?.Dispatcher
            ?? throw new ElementActionException(GraftErrorCodes.ActionFailed, "WPF Application.Current is not available; cannot dropFiles.");

        void Perform()
        {
            var (element, automationId) = WpfElementResolve.ResolveActionable(_resolver, selector);
            var dropTarget = FindDropTarget(element);
            if (dropTarget is null)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{automationId}' and its visual ancestors do not have AllowDrop enabled."
                );
            }

            RaiseFileDropEvents(dropTarget, pathArray);
            WpfDispatch.Idle(dropTarget);
        }

        if (dispatcher.CheckAccess())
        {
            Perform();
            return;
        }

        dispatcher.InvokeWithTimeout(Perform);
    }

    /// <summary>
    /// Finds the nearest visual ancestor (including <paramref name="element"/>) with <see cref="UIElement.AllowDrop"/> enabled.
    /// </summary>
    /// <param name="element">Starting element.</param>
    /// <returns>The drop-accepting element, or <see langword="null"/> if none accepts drops.</returns>
    internal static UIElement? FindDropTarget(DependencyObject element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is UIElement ui && ui.AllowDrop)
            {
                return ui;
            }

            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    /// <summary>
    /// Constructs a <see cref="DataFormats.FileDrop"/> <see cref="DataObject"/> and raises PreviewDragEnter/DragEnter,
    /// PreviewDragOver/DragOver, and PreviewDrop/Drop on <paramref name="dropTarget"/>, preserving <c>Handled</c>
    /// within each tunnel/bubble pair and carrying <c>Effects</c> across stages. If enter or over leaves
    /// <see cref="DragDropEffects.None"/>, remaining stages are skipped and PreviewDragLeave/DragLeave are raised.
    /// </summary>
    /// <param name="dropTarget">Element accepting drops.</param>
    /// <param name="paths">File paths to attach to <see cref="DataFormats.FileDrop"/>.</param>
    internal static void RaiseFileDropEvents(UIElement dropTarget, string[] paths)
    {
        var data = new DataObject(DataFormats.FileDrop, paths);
        var center = dropTarget is FrameworkElement fe ? new Point(fe.ActualWidth / 2.0, fe.ActualHeight / 2.0) : new Point(0, 0);

        var effects = RaisePair(dropTarget, DragDrop.PreviewDragEnterEvent, DragDrop.DragEnterEvent, data, center, DragDropEffects.All);
        if (effects == DragDropEffects.None)
        {
            RaisePair(dropTarget, DragDrop.PreviewDragLeaveEvent, DragDrop.DragLeaveEvent, data, center, effects);
            return;
        }

        effects = RaisePair(dropTarget, DragDrop.PreviewDragOverEvent, DragDrop.DragOverEvent, data, center, effects);
        if (effects == DragDropEffects.None)
        {
            RaisePair(dropTarget, DragDrop.PreviewDragLeaveEvent, DragDrop.DragLeaveEvent, data, center, effects);
            return;
        }

        RaisePair(dropTarget, DragDrop.PreviewDropEvent, DragDrop.DropEvent, data, center, effects);
    }

    private static DragDropEffects RaisePair(
        UIElement target,
        RoutedEvent previewEvent,
        RoutedEvent bubbleEvent,
        IDataObject data,
        Point point,
        DragDropEffects effects
    )
    {
        var args = (DragEventArgs)DragEventArgsCtor.Invoke([data, DragDropKeyStates.None, effects, target, point]);
        args.RoutedEvent = previewEvent;
        args.Source = target;
        target.RaiseEvent(args);

        // Reuse args without resetting Handled so normal bubble handlers are skipped while handledEventsToo handlers observe it,
        // and any Effects change made by the preview handler carries into the bubble handler.
        args.RoutedEvent = bubbleEvent;
        target.RaiseEvent(args);
        return args.Effects;
    }
}
