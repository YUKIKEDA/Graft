using Graft.Instrumentation.Actions;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Windows;

#if GRAFT_TEST

/// <summary>
/// Lists and selects the agent target window.
/// </summary>
public interface IWindowCatalog
{
    /// <summary>
    /// Lists open windows with session-local ids.
    /// </summary>
    /// <returns>Window list result.</returns>
    ListWindowsResult ListWindows();

    /// <summary>
    /// Sets the target window for subsequent getTree / resolve / screenshot / actions.
    /// </summary>
    /// <param name="windowId">Session-local window id from <see cref="ListWindows"/>.</param>
    void SwitchWindow(int windowId);

    /// <summary>
    /// Performs best-effort activation on a window without changing the current target window.
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    void ActivateWindow(int? windowId = null) =>
        throw new ElementActionException(GraftErrorCodes.ActionFailed, "Window activation is not supported by this window catalog.");

    /// <summary>
    /// Resizes a window to the specified dimensions in device-independent pixels.
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="width">Positive target width in DIP.</param>
    /// <param name="height">Positive target height in DIP.</param>
    void ResizeWindow(int? windowId, double width, double height);

    /// <summary>
    /// Moves a window to the specified coordinates in device-independent pixels.
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="left">Target left edge coordinate in DIP.</param>
    /// <param name="top">Target top edge coordinate in DIP.</param>
    void MoveWindow(int? windowId, double left, double top);

    /// <summary>
    /// Sets a window's state (<c>"normal"</c>, <c>"minimized"</c>, or <c>"maximized"</c>).
    /// </summary>
    /// <param name="windowId">Optional session-local window id; defaults to the current target window when <see langword="null"/>.</param>
    /// <param name="state">Target window state name from <see cref="WindowStates"/>.</param>
    void SetWindowState(int? windowId, string state);
}

#endif
