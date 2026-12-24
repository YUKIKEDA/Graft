using Graft.Protocol.Messages;

namespace Graft.Protocol;

/// <summary>
/// Pairs each <see cref="ProtocolMethods"/> name with the params type on the wire.
/// </summary>
public static class ProtocolMethodCatalog
{
    /// <summary>
    /// Gets the params type for every wire method, keyed by <see cref="ProtocolMethods"/> value.
    /// </summary>
    public static IReadOnlyDictionary<string, Type> ParamTypes { get; } =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            [ProtocolMethods.Handshake] = typeof(HandshakeParams),
            [ProtocolMethods.GetTree] = typeof(GetTreeParams),
            [ProtocolMethods.ListWindows] = typeof(EmptyParams),
            [ProtocolMethods.SwitchWindow] = typeof(WindowIdParams),
            [ProtocolMethods.ActivateWindow] = typeof(WindowIdParams),
            [ProtocolMethods.ResizeWindow] = typeof(ResizeWindowParams),
            [ProtocolMethods.MoveWindow] = typeof(MoveWindowParams),
            [ProtocolMethods.SetWindowState] = typeof(SetWindowStateParams),
            [ProtocolMethods.InvokeOpeningWindow] = typeof(ElementTargetParams),
            [ProtocolMethods.Screenshot] = typeof(ScreenshotParams),
            [ProtocolMethods.Invoke] = typeof(ElementTargetParams),
            [ProtocolMethods.RightClick] = typeof(ElementTargetParams),
            [ProtocolMethods.DoubleClick] = typeof(ElementTargetParams),
            [ProtocolMethods.Hover] = typeof(ElementTargetParams),
            [ProtocolMethods.Drag] = typeof(DragParams),
            [ProtocolMethods.ClickAt] = typeof(ClickAtParams),
            [ProtocolMethods.Wheel] = typeof(WheelParams),
            [ProtocolMethods.MoveHuman] = typeof(MoveHumanParams),
            [ProtocolMethods.ClickHuman] = typeof(ClickHumanParams),
            [ProtocolMethods.DoubleClickHuman] = typeof(DoubleClickHumanParams),
            [ProtocolMethods.DragHuman] = typeof(DragHumanParams),
            [ProtocolMethods.WheelHuman] = typeof(WheelHumanParams),
            [ProtocolMethods.WaitForStable] = typeof(WaitForStableParams),
            [ProtocolMethods.Highlight] = typeof(HighlightParams),
            [ProtocolMethods.ClearHighlight] = typeof(EmptyParams),
            [ProtocolMethods.DropFiles] = typeof(DropFilesParams),
            [ProtocolMethods.SetValue] = typeof(SetValueParams),
            [ProtocolMethods.Toggle] = typeof(ElementTargetParams),
            [ProtocolMethods.SendKeys] = typeof(SendKeysParams),
            [ProtocolMethods.TypeHuman] = typeof(TypeHumanParams),
            [ProtocolMethods.PressKeys] = typeof(PressKeysParams),
            [ProtocolMethods.Paste] = typeof(PasteParams),
            [ProtocolMethods.ScrollIntoView] = typeof(ScrollIntoViewParams),
            [ProtocolMethods.Select] = typeof(SelectParams),
            [ProtocolMethods.SelectMany] = typeof(SelectManyParams),
            [ProtocolMethods.SelectMenu] = typeof(ElementPathParams),
            [ProtocolMethods.SelectTree] = typeof(ElementPathParams),
            [ProtocolMethods.Expand] = typeof(ElementTargetParams),
            [ProtocolMethods.Collapse] = typeof(ElementTargetParams),
            [ProtocolMethods.GetCellText] = typeof(CellParams),
            [ProtocolMethods.SetCellValue] = typeof(CellParams),
            [ProtocolMethods.SelectCell] = typeof(CellParams),
            [ProtocolMethods.SelectRow] = typeof(SelectRowParams),
            [ProtocolMethods.ClickColumnHeader] = typeof(ColumnKeyParams),
            [ProtocolMethods.AddRow] = typeof(ElementTargetParams),
            [ProtocolMethods.DeleteSelectedRows] = typeof(ElementTargetParams),
            [ProtocolMethods.ArmOpenFile] = typeof(DialogPathParams),
            [ProtocolMethods.ArmOpenFileCancel] = typeof(EmptyParams),
            [ProtocolMethods.ArmSaveFile] = typeof(DialogPathParams),
            [ProtocolMethods.ArmSaveFileCancel] = typeof(EmptyParams),
            [ProtocolMethods.ArmOpenFolder] = typeof(DialogPathParams),
            [ProtocolMethods.ArmOpenFolderCancel] = typeof(EmptyParams),
            [ProtocolMethods.ArmMessageBox] = typeof(MessageBoxArmParams),
            [ProtocolMethods.GetLastMessageBox] = typeof(EmptyParams),
            [ProtocolMethods.GetDialogArms] = typeof(EmptyParams),
            [ProtocolMethods.GetDiagnostics] = typeof(EmptyParams),
            [ProtocolMethods.ClearDiagnostics] = typeof(EmptyParams),
            [ProtocolMethods.SetFixedTime] = typeof(SetFixedTimeParams),
            [ProtocolMethods.AdvanceTime] = typeof(AdvanceTimeParams),
            [ProtocolMethods.ResetClock] = typeof(EmptyParams),
            [ProtocolMethods.Shutdown] = typeof(EmptyParams),
        };
}
