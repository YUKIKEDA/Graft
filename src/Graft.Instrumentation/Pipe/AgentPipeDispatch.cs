using System.Text.Json;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Dialogs;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;
using DispatchResult = (Graft.Protocol.Messages.ResponseMessage Response, bool CloseAfterWrite, byte[]? BinaryFollowUp);

namespace Graft.Instrumentation.Pipe;

#if GRAFT_TEST

internal sealed partial class AgentPipeServer
{
    private static readonly Dictionary<string, Func<AgentPipeServer, RequestMessage, DispatchResult>> Handlers = BuildHandlers();
    private static readonly Dictionary<string, Func<AgentPipeServer, RequestMessage, CancellationToken, Task<DispatchResult>>> AsyncHandlers =
        BuildAsyncHandlers();

    /// <summary>
    /// Gets the wire method names this agent dispatches.
    /// </summary>
    internal static IReadOnlyCollection<string> DispatchedMethods => [.. Handlers.Keys, .. AsyncHandlers.Keys];

    private async Task<DispatchResult> DispatchAsync(RequestMessage request, bool handshaken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return (Error(string.Empty, GraftErrorCodes.SelectorInvalid, "Request id must be a non-empty string."), !handshaken, null);
        }

        if (string.IsNullOrWhiteSpace(request.Method))
        {
            return (Error(request.Id, GraftErrorCodes.SelectorInvalid, "Request method must be a non-empty string."), !handshaken, null);
        }

        if (request.V != ProtocolVersion.Current)
        {
            var message =
                $"Protocol version mismatch: the client sent v={request.V}, but this agent (Graft.Instrumentation {AgentVersion}) speaks v={ProtocolVersion.Current}. "
                + "Update Graft.Core and Graft.Instrumentation / Graft.Instrumentation.Wpf to the same Graft release.";
            return (Error(request.Id, GraftErrorCodes.ProtocolVersionMismatch, message), true, null);
        }

        if (!handshaken && request.Method != ProtocolMethods.Handshake)
        {
            return (Error(request.Id, GraftErrorCodes.HandshakeRejected, "Handshake is required before other methods."), true, null);
        }

        if (AsyncHandlers.TryGetValue(request.Method, out var asyncHandler))
        {
            return await asyncHandler(this, request, cancellationToken).ConfigureAwait(false);
        }

        if (!Handlers.TryGetValue(request.Method, out var handler))
        {
            return (Error(request.Id, GraftErrorCodes.ActionFailed, $"Method '{request.Method}' is not implemented."), false, null);
        }

        return handler(this, request);
    }

    private DispatchResult Handshake(RequestMessage request)
    {
        var token = RequestParamsReader.ReadHandshakeToken(request.Params);
        if (!IsTokenValid(token))
        {
            return (Error(request.Id, GraftErrorCodes.HandshakeRejected, "Connect token rejected."), true, null);
        }

        return (Ok(request.Id), false, null);
    }

    private DispatchResult Screenshot(RequestMessage request)
    {
        var provider = Backend?.ScreenshotProvider;
        if (provider is null)
        {
            return (
                Error(request.Id, GraftErrorCodes.ActionFailed, "No screenshot provider is registered. Call WpfGraft.Use() before Agent.Start()."),
                false,
                null
            );
        }

        try
        {
            var options = RequestParamsReader.ReadScreenshotOptions(request.Params);
            var capture = provider.Capture(options);
            if (capture.PngBytes is not { Length: > 0 })
            {
                return (Error(request.Id, GraftErrorCodes.ActionFailed, "Screenshot capture returned empty image data."), false, null);
            }

            if (capture.Meta.ByteLength != capture.PngBytes.Length)
            {
                return (
                    Error(
                        request.Id,
                        GraftErrorCodes.ActionFailed,
                        $"Screenshot byteLength mismatch: meta={capture.Meta.ByteLength}, frame={capture.PngBytes.Length}."
                    ),
                    false,
                    null
                );
            }

            if (capture.PngBytes.Length > FrameIO.DefaultMaxPayloadBytes)
            {
                return (
                    Error(
                        request.Id,
                        GraftErrorCodes.ActionFailed,
                        $"Screenshot PNG size {capture.PngBytes.Length} bytes exceeds maximum frame payload {FrameIO.DefaultMaxPayloadBytes} bytes."
                    ),
                    false,
                    null
                );
            }

            var resultJson = JsonSerializer.SerializeToElement(capture.Meta, JsonMessageCodec.Options);
            return (Ok(request.Id, resultJson), false, capture.PngBytes);
        }
        catch (Exception ex)
        {
            return (MapStandard(request, ex), false, null);
        }
    }

    private static Dictionary<string, Func<AgentPipeServer, RequestMessage, DispatchResult>> BuildHandlers()
    {
        const string use = "Call WpfGraft.Use() before Agent.Start().";
        const string invokerMissing = "No element invoker is registered. " + use;
        const string togglerMissing = "No element toggler is registered. " + use;
        const string keysMissing = "No element key sender is registered. " + use;
        const string pasterMissing = "No element paster is registered. " + use;
        const string scrollerMissing = "No element scroller is registered. " + use;
        const string chooserMissing = "No element chooser is registered. " + use;
        const string menuMissing = "No menu selector is registered. " + use;
        const string treeSelectorMissing = "No tree selector is registered. " + use;
        const string cellMissing = "No element cell accessor is registered. " + use;
        const string gridMissing = "No DataGrid operator is registered. " + use;
        const string windowsMissing = "No window catalog is registered. " + use;
        const string diagnosticsMissing = "No app diagnostics collector is registered. " + use;
        const string actionabilityMissing = "No actionability checker is registered. " + use;
        const string highlighterMissing = "No element highlighter is registered. " + use;
        const string fileDropperMissing = "No file dropper is registered. " + use;

        return new Dictionary<string, Func<AgentPipeServer, RequestMessage, DispatchResult>>(StringComparer.Ordinal)
        {
            [ProtocolMethods.Handshake] = (server, request) => server.Handshake(request),
            [ProtocolMethods.ListWindows] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog => Ok(request.Id, JsonSerializer.SerializeToElement(catalog.ListWindows(), JsonMessageCodec.Options)),
                    MapAllFailed
                ),
            [ProtocolMethods.SwitchWindow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog => catalog.SwitchWindow(RequestParamsReader.ReadWindowId(request.Params)),
                    MapResolveOnly
                ),
            [ProtocolMethods.ActivateWindow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog => catalog.ActivateWindow(RequestParamsReader.ReadOptionalWindowId(request.Params))
                ),
            [ProtocolMethods.ResizeWindow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog =>
                    {
                        var (windowId, width, height) = RequestParamsReader.ReadResizeWindow(request.Params);
                        catalog.ResizeWindow(windowId, width, height);
                    }
                ),
            [ProtocolMethods.MoveWindow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog =>
                    {
                        var (windowId, left, top) = RequestParamsReader.ReadMoveWindow(request.Params);
                        catalog.MoveWindow(windowId, left, top);
                    }
                ),
            [ProtocolMethods.SetWindowState] = (server, request) =>
                Call(
                    request,
                    server.Backend?.WindowCatalog,
                    windowsMissing,
                    catalog =>
                    {
                        var (windowId, state) = RequestParamsReader.ReadSetWindowState(request.Params);
                        catalog.SetWindowState(windowId, state);
                    }
                ),
            [ProtocolMethods.InvokeOpeningWindow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker => invoker.BeginInvoke(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.Screenshot] = (server, request) => server.Screenshot(request),
            [ProtocolMethods.RightClick] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker => invoker.RightClick(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.DoubleClick] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker => invoker.DoubleClick(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.Hover] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker => invoker.Hover(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.Drag] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (from, to, options) = RequestParamsReader.ReadDrag(request.Params);
                        invoker.Drag(from, to, options);
                    }
                ),
            [ProtocolMethods.ClickAt] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, offsetX, offsetY) = RequestParamsReader.ReadClickAt(request.Params);
                        invoker.ClickAt(selector, offsetX, offsetY);
                    }
                ),
            [ProtocolMethods.Wheel] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, delta) = RequestParamsReader.ReadWheel(request.Params);
                        invoker.Wheel(selector, delta);
                    }
                ),
            [ProtocolMethods.MoveHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, motion) = RequestParamsReader.ReadMoveHuman(request.Params);
                        invoker.MoveHuman(selector, motion);
                    }
                ),
            [ProtocolMethods.ClickHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, motion, button, pressMs) = RequestParamsReader.ReadClickHuman(request.Params);
                        invoker.ClickHuman(selector, motion, button, pressMs);
                    }
                ),
            [ProtocolMethods.DoubleClickHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, motion, pressMs, intervalMs) = RequestParamsReader.ReadDoubleClickHuman(request.Params);
                        invoker.DoubleClickHuman(selector, motion, pressMs, intervalMs);
                    }
                ),
            [ProtocolMethods.DragHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (from, to, motion, moveDurationMs, holdMs, options) = RequestParamsReader.ReadDragHuman(request.Params);
                        invoker.DragHuman(from, to, motion, moveDurationMs, holdMs, options);
                    }
                ),
            [ProtocolMethods.WheelHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker =>
                    {
                        var (selector, delta, steps, intervalMs, moveDurationMs) = RequestParamsReader.ReadWheelHuman(request.Params);
                        invoker.WheelHuman(selector, delta, steps, intervalMs, moveDurationMs);
                    }
                ),
            [ProtocolMethods.WaitForStable] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ActionabilityChecker,
                    actionabilityMissing,
                    checker =>
                    {
                        var (selector, options) = RequestParamsReader.ReadWaitForStable(request.Params);
                        checker.WaitForStable(selector, options);
                    }
                ),
            [ProtocolMethods.Highlight] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementHighlighter,
                    highlighterMissing,
                    highlighter =>
                    {
                        var (selector, durationMs, label, color) = RequestParamsReader.ReadHighlight(request.Params);
                        highlighter.Highlight(selector, durationMs, label, color);
                    }
                ),
            [ProtocolMethods.ClearHighlight] = (server, request) =>
                Call(request, server.Backend?.ElementHighlighter, highlighterMissing, highlighter => highlighter.ClearHighlight()),
            [ProtocolMethods.DropFiles] = (server, request) =>
                Call(
                    request,
                    server.Backend?.FileDropper,
                    fileDropperMissing,
                    dropper =>
                    {
                        var (selector, paths) = RequestParamsReader.ReadDropFiles(request.Params);
                        dropper.DropFiles(selector, paths);
                    }
                ),
            [ProtocolMethods.Toggle] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementToggler,
                    togglerMissing,
                    toggler => toggler.Toggle(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.SendKeys] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementKeySender,
                    keysMissing,
                    sender =>
                    {
                        var (selector, text) = RequestParamsReader.ReadSendKeys(request.Params);
                        sender.SendKeys(selector, text);
                    }
                ),
            [ProtocolMethods.TypeHuman] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementKeySender,
                    keysMissing,
                    sender =>
                    {
                        var (selector, text, delay) = RequestParamsReader.ReadTypeHuman(request.Params);
                        sender.TypeHuman(selector, text, delay);
                    }
                ),
            [ProtocolMethods.PressKeys] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementKeySender,
                    keysMissing,
                    sender =>
                    {
                        var (selector, keys) = RequestParamsReader.ReadPressKeys(request.Params);
                        sender.PressKeys(selector, keys);
                    }
                ),
            [ProtocolMethods.Paste] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementPaster,
                    pasterMissing,
                    paster =>
                    {
                        var (selector, text, restoreClipboard) = RequestParamsReader.ReadPaste(request.Params);
                        paster.Paste(selector, text, restoreClipboard);
                    }
                ),
            [ProtocolMethods.ScrollIntoView] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementScroller,
                    scrollerMissing,
                    scroller =>
                    {
                        var (selector, index) = RequestParamsReader.ReadScrollIntoView(request.Params);
                        var identity = scroller.ScrollIntoView(selector, index);
                        return Ok(request.Id, JsonSerializer.SerializeToElement(identity, JsonMessageCodec.Options));
                    }
                ),
            [ProtocolMethods.Select] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementChooser,
                    chooserMissing,
                    chooser =>
                    {
                        var (selector, index, key) = RequestParamsReader.ReadSelect(request.Params);
                        if (index is not null)
                        {
                            chooser.Select(selector, index.Value);
                        }
                        else
                        {
                            chooser.Select(selector, key!);
                        }
                    }
                ),
            [ProtocolMethods.SelectMany] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementChooser,
                    chooserMissing,
                    chooser =>
                    {
                        var (selector, indexes) = RequestParamsReader.ReadSelectMany(request.Params);
                        chooser.SelectMany(selector, indexes);
                    }
                ),
            [ProtocolMethods.SelectMenu] = (server, request) =>
                Call(
                    request,
                    server.Backend?.MenuSelector,
                    menuMissing,
                    menu =>
                    {
                        var (selector, path) = RequestParamsReader.ReadElementPath(request.Params);
                        menu.SelectMenu(selector, path);
                    }
                ),
            [ProtocolMethods.SelectTree] = (server, request) =>
                Call(
                    request,
                    server.Backend?.TreeSelector,
                    treeSelectorMissing,
                    tree =>
                    {
                        var (selector, path) = RequestParamsReader.ReadElementPath(request.Params);
                        tree.SelectTree(selector, path);
                    }
                ),
            [ProtocolMethods.Expand] = (server, request) => Expand(server, request, expand: true),
            [ProtocolMethods.Collapse] = (server, request) => Expand(server, request, expand: false),
            [ProtocolMethods.GetCellText] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementCellAccessor,
                    cellMissing,
                    accessor =>
                    {
                        var (selector, row, rowWhere, column, columnKey) = RequestParamsReader.ReadCell(request.Params);
                        var text = rowWhere is not null
                            ? accessor.GetCellText(selector, rowWhere, column, columnKey)
                            : accessor.GetCellText(selector, row!.Value, column, columnKey);
                        return Ok(request.Id, JsonSerializer.SerializeToElement(new CellTextResult { Text = text }, JsonMessageCodec.Options));
                    }
                ),
            [ProtocolMethods.SetCellValue] = (server, request) =>
                Call(
                    request,
                    server.Backend?.ElementCellAccessor,
                    cellMissing,
                    accessor =>
                    {
                        var (selector, row, rowWhere, column, columnKey, value) = RequestParamsReader.ReadSetCellValue(request.Params);
                        if (rowWhere is not null)
                        {
                            accessor.SetCellValue(selector, rowWhere, column, columnKey, value);
                        }
                        else
                        {
                            accessor.SetCellValue(selector, row!.Value, column, columnKey, value);
                        }
                    }
                ),
            [ProtocolMethods.SelectCell] = (server, request) =>
                Call(
                    request,
                    server.Backend?.DataGridOperator,
                    gridMissing,
                    grid =>
                    {
                        var (selector, row, rowWhere, column, columnKey) = RequestParamsReader.ReadCell(request.Params);
                        if (rowWhere is not null)
                        {
                            grid.SelectCell(selector, rowWhere, column, columnKey);
                        }
                        else
                        {
                            grid.SelectCell(selector, row!.Value, column, columnKey);
                        }
                    }
                ),
            [ProtocolMethods.SelectRow] = (server, request) =>
                Call(
                    request,
                    server.Backend?.DataGridOperator,
                    gridMissing,
                    grid =>
                    {
                        var (selector, columnKey, value, matchMode) = RequestParamsReader.ReadSelectRow(request.Params);
                        grid.SelectRow(selector, columnKey, value, matchMode);
                    }
                ),
            [ProtocolMethods.ClickColumnHeader] = (server, request) =>
                Call(
                    request,
                    server.Backend?.DataGridOperator,
                    gridMissing,
                    grid =>
                    {
                        var (selector, columnKey) = RequestParamsReader.ReadColumnKey(request.Params);
                        grid.ClickColumnHeader(selector, columnKey);
                    }
                ),
            [ProtocolMethods.AddRow] = (server, request) =>
                Call(request, server.Backend?.DataGridOperator, gridMissing, grid => grid.AddRow(RequestParamsReader.ReadSelector(request.Params))),
            [ProtocolMethods.DeleteSelectedRows] = (server, request) =>
                Call(
                    request,
                    server.Backend?.DataGridOperator,
                    gridMissing,
                    grid => grid.DeleteSelectedRows(RequestParamsReader.ReadSelector(request.Params))
                ),
            [ProtocolMethods.ArmOpenFile] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var paths = RequestParamsReader.ReadDialogPaths(request.Params);
                        if (paths.Length == 1)
                        {
                            DialogArm.OpenFile.ArmPath(paths[0]);
                        }
                        else
                        {
                            DialogArm.OpenFile.ArmPaths(paths);
                        }

                        return Ok(request.Id);
                    },
                    MapResolveOnly
                ),
            [ProtocolMethods.ArmOpenFileCancel] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        DialogArm.OpenFile.ArmCancel();
                        return Ok(request.Id);
                    },
                    MapAllFailed
                ),
            [ProtocolMethods.ArmSaveFile] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        DialogArm.SaveFile.ArmPath(RequestParamsReader.ReadDialogPath(request.Params));
                        return Ok(request.Id);
                    },
                    MapResolveOnly
                ),
            [ProtocolMethods.ArmSaveFileCancel] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        DialogArm.SaveFile.ArmCancel();
                        return Ok(request.Id);
                    },
                    MapAllFailed
                ),
            [ProtocolMethods.ArmOpenFolder] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        DialogArm.OpenFolder.ArmPath(RequestParamsReader.ReadDialogPath(request.Params));
                        return Ok(request.Id);
                    },
                    MapResolveOnly
                ),
            [ProtocolMethods.ArmOpenFolderCancel] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        DialogArm.OpenFolder.ArmCancel();
                        return Ok(request.Id);
                    },
                    MapAllFailed
                ),
            [ProtocolMethods.ArmMessageBox] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        MessageBoxArm.ArmResult(RequestParamsReader.ReadMessageBoxResult(request.Params));
                        return Ok(request.Id);
                    },
                    MapMessageBox
                ),
            [ProtocolMethods.GetLastMessageBox] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var capture = MessageBoxArm.LastCapture;
                        return Ok(request.Id, capture is null ? null : JsonMessageCodec.SerializeParams(capture));
                    },
                    MapAllFailed
                ),
            [ProtocolMethods.GetDialogArms] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var result = new PendingDialogArmsResult
                        {
                            OpenFile = DialogArm.OpenFile.HasPendingArm,
                            SaveFile = DialogArm.SaveFile.HasPendingArm,
                            OpenFolder = DialogArm.OpenFolder.HasPendingArm,
                            MessageBox = MessageBoxArm.HasPendingArm,
                        };
                        return Ok(request.Id, JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options));
                    },
                    MapAllFailed
                ),
            [ProtocolMethods.GetDiagnostics] = (server, request) =>
                Call(
                    request,
                    server.Backend?.AppDiagnostics,
                    diagnosticsMissing,
                    diagnostics => Ok(request.Id, JsonSerializer.SerializeToElement(diagnostics.GetDiagnostics(), JsonMessageCodec.Options)),
                    MapAllFailed
                ),
            [ProtocolMethods.ClearDiagnostics] = (server, request) =>
                Call(request, server.Backend?.AppDiagnostics, diagnosticsMissing, diagnostics => diagnostics.ClearDiagnostics(), MapAllFailed),
            [ProtocolMethods.SetFixedTime] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var utcTime = RequestParamsReader.ReadSetFixedTime(request.Params);
                        var clock = RequireRegisteredClock();
                        clock.SetFixedTime(utcTime);
                        return Ok(request.Id);
                    }
                ),
            [ProtocolMethods.AdvanceTime] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var delta = RequestParamsReader.ReadAdvanceTime(request.Params);
                        var clock = RequireRegisteredClock();
                        clock.AdvanceTime(delta);
                        return Ok(request.Id);
                    }
                ),
            [ProtocolMethods.ResetClock] = (server, request) =>
                Guard(
                    request,
                    () =>
                    {
                        var clock = RequireRegisteredClock();
                        clock.Reset();
                        return Ok(request.Id);
                    }
                ),
            [ProtocolMethods.Shutdown] = (server, request) =>
                Call(request, server.Backend?.WindowCatalog, windowsMissing, catalog => catalog.RequestShutdown(), MapAllFailed),
        };
    }

    private static Dictionary<string, Func<AgentPipeServer, RequestMessage, CancellationToken, Task<DispatchResult>>> BuildAsyncHandlers()
    {
        const string use = "Call WpfGraft.Use() before Agent.Start().";
        const string treeMissing = "No UI tree provider is registered. " + use;
        const string invokerMissing = "No element invoker is registered. " + use;
        const string valueMissing = "No element value setter is registered. " + use;

        return new Dictionary<string, Func<AgentPipeServer, RequestMessage, CancellationToken, Task<DispatchResult>>>(StringComparer.Ordinal)
        {
            [ProtocolMethods.GetTree] = (server, request, cancellationToken) =>
                CallAsync(
                    request,
                    server.Backend?.TreeProvider,
                    treeMissing,
                    async provider =>
                    {
                        var result = await provider
                            .GetTreeAsync(RequestParamsReader.ReadGetTreeOptions(request.Params), cancellationToken)
                            .ConfigureAwait(false);
                        return Ok(request.Id, JsonSerializer.SerializeToElement(result, JsonMessageCodec.Options));
                    },
                    MapActionOnly
                ),
            [ProtocolMethods.Invoke] = (server, request, cancellationToken) =>
                CallAsync(
                    request,
                    server.Backend?.ElementInvoker,
                    invokerMissing,
                    invoker => invoker.InvokeAsync(RequestParamsReader.ReadSelector(request.Params), cancellationToken)
                ),
            [ProtocolMethods.SetValue] = (server, request, cancellationToken) =>
                CallAsync(
                    request,
                    server.Backend?.ElementValueSetter,
                    valueMissing,
                    setter =>
                    {
                        var (selector, value) = RequestParamsReader.ReadSetValue(request.Params);
                        return setter.SetValueAsync(selector, value, cancellationToken);
                    }
                ),
        };
    }

    private static Task<DispatchResult> CallAsync<TService>(
        RequestMessage request,
        TService? service,
        string missing,
        Func<TService, Task> body,
        Func<RequestMessage, Exception, ResponseMessage>? map = null
    )
        where TService : class =>
        CallAsync(
            request,
            service,
            missing,
            async svc =>
            {
                await body(svc).ConfigureAwait(false);
                return Ok(request.Id);
            },
            map
        );

    private static async Task<DispatchResult> CallAsync<TService>(
        RequestMessage request,
        TService? service,
        string missing,
        Func<TService, Task<ResponseMessage>> body,
        Func<RequestMessage, Exception, ResponseMessage>? map = null
    )
        where TService : class
    {
        if (service is null)
        {
            return (Error(request.Id, GraftErrorCodes.ActionFailed, missing), false, null);
        }

        try
        {
            return (await body(service).ConfigureAwait(false), false, null);
        }
        catch (Exception ex)
        {
            return ((map ?? MapStandard)(request, ex), false, null);
        }
    }

    private static GraftClock RequireRegisteredClock() =>
        GraftClock.Registered
        ?? throw new ElementActionException(
            GraftErrorCodes.ActionFailed,
            "No GraftClock is registered. Inject GraftClock.Current or call GraftClock.Register() before using clock commands."
        );

    private static DispatchResult Expand(AgentPipeServer server, RequestMessage request, bool expand)
    {
        const string missing = "No element expander is registered. Call WpfGraft.Use() before Agent.Start().";
        return Call(
            request,
            server.Backend?.ElementExpander,
            missing,
            expander =>
            {
                var selector = RequestParamsReader.ReadSelector(request.Params);
                if (expand)
                {
                    expander.Expand(selector);
                }
                else
                {
                    expander.Collapse(selector);
                }
            }
        );
    }

    private static DispatchResult Call<TService>(
        RequestMessage request,
        TService? service,
        string missing,
        Action<TService> body,
        Func<RequestMessage, Exception, ResponseMessage>? map = null
    )
        where TService : class =>
        Call(
            request,
            service,
            missing,
            service =>
            {
                body(service);
                return Ok(request.Id);
            },
            map
        );

    private static DispatchResult Call<TService>(
        RequestMessage request,
        TService? service,
        string missing,
        Func<TService, ResponseMessage> body,
        Func<RequestMessage, Exception, ResponseMessage>? map = null
    )
        where TService : class
    {
        if (service is null)
        {
            return (Error(request.Id, GraftErrorCodes.ActionFailed, missing), false, null);
        }

        return Guard(request, () => body(service), map);
    }

    private static DispatchResult Guard(
        RequestMessage request,
        Func<ResponseMessage> body,
        Func<RequestMessage, Exception, ResponseMessage>? map = null
    )
    {
        try
        {
            return (body(), false, null);
        }
        catch (Exception ex)
        {
            return ((map ?? MapStandard)(request, ex), false, null);
        }
    }

    private static ResponseMessage MapStandard(RequestMessage request, Exception ex) =>
        ex switch
        {
            InvalidParamsException invalid => Error(request.Id, GraftErrorCodes.SelectorInvalid, invalid.Message),
            ElementResolveException resolve => Error(request.Id, resolve.Code, resolve.Message),
            ElementActionException action => Error(request.Id, action.Code, action.Message),
            _ => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message),
        };

    // getTree reports resolve failures as action.failed, except invalid params (selector.invalid) and a closed/missing target window (window.notFound).
    private static ResponseMessage MapActionOnly(RequestMessage request, Exception ex) =>
        ex switch
        {
            InvalidParamsException invalid => Error(request.Id, GraftErrorCodes.SelectorInvalid, invalid.Message),
            ElementResolveException resolve when resolve.Code == GraftErrorCodes.WindowNotFound => Error(request.Id, resolve.Code, resolve.Message),
            ElementActionException action => Error(request.Id, action.Code, action.Message),
            _ => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message),
        };

    // switchWindow and dialog arms report action failures as action.failed.
    private static ResponseMessage MapResolveOnly(RequestMessage request, Exception ex) =>
        ex switch
        {
            InvalidParamsException invalid => Error(request.Id, GraftErrorCodes.SelectorInvalid, invalid.Message),
            ElementResolveException resolve => Error(request.Id, resolve.Code, resolve.Message),
            _ => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message),
        };

    // listWindows and arm-cancel report every failure as action.failed.
    private static ResponseMessage MapAllFailed(RequestMessage request, Exception ex) => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message);

    private static ResponseMessage MapMessageBox(RequestMessage request, Exception ex) =>
        ex switch
        {
            ArgumentException => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message),
            InvalidParamsException invalid => Error(request.Id, GraftErrorCodes.SelectorInvalid, invalid.Message),
            ElementResolveException resolve => Error(request.Id, resolve.Code, resolve.Message),
            _ => Error(request.Id, GraftErrorCodes.ActionFailed, ex.Message),
        };
}

#endif
