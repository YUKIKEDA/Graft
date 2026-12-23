using System.Windows;
using System.Windows.Controls;
using Graft.Instrumentation.Wpf;

namespace Graft.Instrumentation.Wpf.Tests;

public sealed class WpfFileDropTests
{
    /// <summary>
    /// RaiseFileDropEvents invokes a WPF element's Drop handler with the exact DataFormats.FileDrop paths.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true and a Drop event handler
    /// - Two file paths supplied
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - The Drop event fires once and e.Data.GetData(DataFormats.FileDrop) equals the exact supplied paths
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_InvokesDropHandlerWithExactPaths()
    {
        string[] expected = [@"C:\temp\first.txt", @"C:\temp\second.png"];
        string[]? received = null;
        var events = new List<string>();

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.PreviewDragEnter += (_, _) => events.Add("PreviewDragEnter");
            border.DragEnter += (_, _) => events.Add("DragEnter");
            border.PreviewDragOver += (_, _) => events.Add("PreviewDragOver");
            border.DragOver += (_, _) => events.Add("DragOver");
            border.PreviewDrop += (_, _) => events.Add("PreviewDrop");
            border.Drop += (_, e) =>
            {
                events.Add("Drop");
                received = e.Data.GetData(DataFormats.FileDrop) as string[];
            };

            WpfFileDropper.RaiseFileDropEvents(border, expected);
        });

        Assert.Equal(expected, received);
        Assert.Equal(["PreviewDragEnter", "DragEnter", "PreviewDragOver", "DragOver", "PreviewDrop", "Drop"], events);
    }

    /// <summary>
    /// FindDropTarget returns the element when AllowDrop is enabled directly or inherited, and null when disabled.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A Border with AllowDrop=true containing a TextBlock, and a standalone Border with AllowDrop=false
    ///
    /// Steps:
    /// - Call WpfFileDropper.FindDropTarget for the child TextBlock, raise Drop events on it, and call FindDropTarget on the disabled Border
    ///
    /// Expected:
    /// - Returns the TextBlock (AllowDrop inherits in WPF) and bubbling reaches the parent Border Drop handler
    /// - Returns null for the Border with AllowDrop=false
    /// </remarks>
    [Fact]
    public void FindDropTarget_RespectsInheritedAllowDropAndReturnsNullWhenDisabled()
    {
        RunOnSta(() =>
        {
            var outer = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            var inner = new TextBlock();
            outer.Child = inner;
            outer.Measure(new Size(100, 50));
            outer.Arrange(new Rect(0, 0, 100, 50));

            string[]? bubbledPaths = null;
            outer.Drop += (_, e) => bubbledPaths = e.Data.GetData(DataFormats.FileDrop) as string[];

            var found = WpfFileDropper.FindDropTarget(inner);
            Assert.NotNull(found);
            WpfFileDropper.RaiseFileDropEvents(found, [@"C:\temp\bubbled.txt"]);
            Assert.NotNull(bubbledPaths);
            Assert.Equal([@"C:\temp\bubbled.txt"], bubbledPaths);

            var plain = new Border { AllowDrop = false };
            Assert.Null(WpfFileDropper.FindDropTarget(plain));
        });
    }

    /// <summary>
    /// Setting e.Handled = true in PreviewDrop suppresses normal Drop handlers while handledEventsToo handlers still observe it.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true
    /// - PreviewDrop marks e.Handled = true; normal and handledEventsToo Drop handlers are attached
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - Normal Drop handler is not invoked
    /// - handledEventsToo Drop handler is invoked with e.Handled == true
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_PreviewDropHandled_SuppressesNormalDropHandler()
    {
        var events = new List<string>();
        bool? observedHandled = null;

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.PreviewDrop += (_, e) =>
            {
                events.Add("PreviewDrop");
                e.Handled = true;
            };
            border.Drop += (_, _) => events.Add("Drop");
            border.AddHandler(
                DragDrop.DropEvent,
                new DragEventHandler(
                    (_, e) =>
                    {
                        events.Add("DropHandledToo");
                        observedHandled = e.Handled;
                    }
                ),
                handledEventsToo: true
            );

            WpfFileDropper.RaiseFileDropEvents(border, [@"C:\temp\handled.txt"]);
        });

        Assert.Equal(["PreviewDrop", "DropHandledToo"], events);
        Assert.True(observedHandled);
    }

    /// <summary>
    /// Setting e.Effects = DragDropEffects.None in DragOver skips PreviewDrop/Drop and raises PreviewDragLeave and DragLeave.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true
    /// - Handlers for all drag/drop lifecycle events; DragOver sets e.Effects = DragDropEffects.None and e.Handled = true
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - Event order is PreviewDragEnter, DragEnter, PreviewDragOver, DragOver, PreviewDragLeave, DragLeave
    /// - PreviewDrop and Drop do not run
    /// - PreviewDragLeave and DragLeave observe DragDropEffects.None
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_DragOverNone_SkipsDropAndRaisesDragLeave()
    {
        var events = new List<string>();
        DragDropEffects? previewLeaveEffects = null;
        DragDropEffects? leaveEffects = null;

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.PreviewDragEnter += (_, _) => events.Add("PreviewDragEnter");
            border.DragEnter += (_, _) => events.Add("DragEnter");
            border.PreviewDragOver += (_, _) => events.Add("PreviewDragOver");
            border.DragOver += (_, e) =>
            {
                events.Add("DragOver");
                e.Effects = DragDropEffects.None;
                e.Handled = true;
            };
            border.PreviewDrop += (_, _) => events.Add("PreviewDrop");
            border.Drop += (_, _) => events.Add("Drop");
            border.PreviewDragLeave += (_, e) =>
            {
                events.Add("PreviewDragLeave");
                previewLeaveEffects = e.Effects;
            };
            border.DragLeave += (_, e) =>
            {
                events.Add("DragLeave");
                leaveEffects = e.Effects;
            };

            WpfFileDropper.RaiseFileDropEvents(border, [@"C:\temp\rejected.txt"]);
        });

        Assert.Equal(["PreviewDragEnter", "DragEnter", "PreviewDragOver", "DragOver", "PreviewDragLeave", "DragLeave"], events);
        Assert.Equal(DragDropEffects.None, previewLeaveEffects);
        Assert.Equal(DragDropEffects.None, leaveEffects);
    }

    /// <summary>
    /// Setting e.Effects = DragDropEffects.Copy in DragOver propagates Copy to PreviewDrop and Drop.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true
    /// - DragOver sets e.Effects = DragDropEffects.Copy and e.Handled = true
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - PreviewDrop and Drop both receive e.Effects == DragDropEffects.Copy
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_DragOverCopy_PropagatesEffectsToDrop()
    {
        DragDropEffects? previewDropEffects = null;
        DragDropEffects? dropEffects = null;

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.DragOver += (_, e) =>
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            };
            border.PreviewDrop += (_, e) => previewDropEffects = e.Effects;
            border.Drop += (_, e) => dropEffects = e.Effects;

            WpfFileDropper.RaiseFileDropEvents(border, [@"C:\temp\copy.txt"]);
        });

        Assert.Equal(DragDropEffects.Copy, previewDropEffects);
        Assert.Equal(DragDropEffects.Copy, dropEffects);
    }

    /// <summary>
    /// Setting e.Effects = DragDropEffects.Move in DragEnter propagates Move through DragOver to Drop.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true
    /// - DragEnter sets e.Effects = DragDropEffects.Move and leaves DragOver unmodified
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - PreviewDragOver, DragOver, PreviewDrop, and Drop all receive e.Effects == DragDropEffects.Move
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_DragEnterMove_PropagatesEffectsToOverAndDrop()
    {
        var seenEffects = new List<(string Event, DragDropEffects Effects)>();

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.DragEnter += (_, e) => e.Effects = DragDropEffects.Move;
            border.PreviewDragOver += (_, e) => seenEffects.Add(("PreviewDragOver", e.Effects));
            border.DragOver += (_, e) => seenEffects.Add(("DragOver", e.Effects));
            border.PreviewDrop += (_, e) => seenEffects.Add(("PreviewDrop", e.Effects));
            border.Drop += (_, e) => seenEffects.Add(("Drop", e.Effects));

            WpfFileDropper.RaiseFileDropEvents(border, [@"C:\temp\move.txt"]);
        });

        Assert.Equal(
            [
                ("PreviewDragOver", DragDropEffects.Move),
                ("DragOver", DragDropEffects.Move),
                ("PreviewDrop", DragDropEffects.Move),
                ("Drop", DragDropEffects.Move),
            ],
            seenEffects
        );
    }

    /// <summary>
    /// Setting e.Effects = DragDropEffects.None and e.Handled = true in PreviewDragEnter suppresses the remaining enter/over/drop events and raises DragLeave.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - STA thread hosting a Border with AllowDrop=true
    /// - PreviewDragEnter sets e.Effects = DragDropEffects.None and e.Handled = true
    ///
    /// Steps:
    /// - Call WpfFileDropper.RaiseFileDropEvents
    ///
    /// Expected:
    /// - DragEnter, PreviewDragOver, DragOver, PreviewDrop, and Drop normal handlers do not run
    /// - PreviewDragLeave and DragLeave run with DragDropEffects.None
    /// </remarks>
    [Fact]
    public void RaiseFileDropEvents_PreviewDragEnterNoneAndHandled_SuppressesRemainingAndRaisesDragLeave()
    {
        var events = new List<string>();
        DragDropEffects? previewLeaveEffects = null;
        DragDropEffects? leaveEffects = null;

        RunOnSta(() =>
        {
            var border = new Border
            {
                AllowDrop = true,
                Width = 100,
                Height = 50,
            };
            border.PreviewDragEnter += (_, e) =>
            {
                events.Add("PreviewDragEnter");
                e.Effects = DragDropEffects.None;
                e.Handled = true;
            };
            border.DragEnter += (_, _) => events.Add("DragEnter");
            border.PreviewDragOver += (_, _) => events.Add("PreviewDragOver");
            border.DragOver += (_, _) => events.Add("DragOver");
            border.PreviewDrop += (_, _) => events.Add("PreviewDrop");
            border.Drop += (_, _) => events.Add("Drop");
            border.PreviewDragLeave += (_, e) =>
            {
                events.Add("PreviewDragLeave");
                previewLeaveEffects = e.Effects;
            };
            border.DragLeave += (_, e) =>
            {
                events.Add("DragLeave");
                leaveEffects = e.Effects;
            };

            WpfFileDropper.RaiseFileDropEvents(border, [@"C:\temp\blocked-enter.txt"]);
        });

        Assert.Equal(["PreviewDragEnter", "PreviewDragLeave", "DragLeave"], events);
        Assert.Equal(DragDropEffects.None, previewLeaveEffects);
        Assert.Equal(DragDropEffects.None, leaveEffects);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
