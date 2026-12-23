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
