using System.Globalization;
using System.Text.Json;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Instrumentation.Tree;
using Graft.Protocol;
using Graft.Protocol.Framing;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Pipe;

#if GRAFT_TEST

/// <summary>
/// Deserializes wire params into <see cref="ProtocolMethodCatalog"/> types and checks required fields.
/// </summary>
internal static class RequestParamsReader
{
    internal readonly record struct Parsed<T>(T Value, bool HadObject)
        where T : class;

    public static Parsed<T> Read<T>(JsonElement? paramsElement)
        where T : class, new()
    {
        if (paramsElement is not { } elem || elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return new Parsed<T>(new T(), false);
        }

        if (elem.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidParamsException("params must be a JSON object.");
        }

        try
        {
            var value = elem.Deserialize<T>(JsonMessageCodec.Options) ?? new T();
            return new Parsed<T>(value, true);
        }
        catch (JsonException ex)
        {
            throw new InvalidParamsException(ex.Message);
        }
    }

    public static ElementSelector ReadSelector(JsonElement? paramsElement)
    {
        var parsed = Read<ElementTargetParams>(paramsElement);
        return ToSelector(parsed.Value);
    }

    public static GetTreeOptions ReadGetTreeOptions(JsonElement? paramsElement)
    {
        var parsed = Read<GetTreeParams>(paramsElement).Value;
        var maxDepth = parsed.Depth is >= 0 ? Math.Min(parsed.Depth.Value, GetTreeOptions.MaxAllowedDepth) : GetTreeOptions.DefaultMaxDepth;
        var maxNodes = parsed.MaxNodes is > 0 ? Math.Min(parsed.MaxNodes.Value, GetTreeOptions.MaxAllowedNodes) : GetTreeOptions.DefaultMaxNodes;
        return new GetTreeOptions { MaxDepth = maxDepth, MaxNodes = maxNodes };
    }

    public static string ReadHandshakeToken(JsonElement? paramsElement)
    {
        try
        {
            return Read<HandshakeParams>(paramsElement).Value.Token ?? string.Empty;
        }
        catch (Exception ex) when (ex is ElementResolveException or InvalidParamsException)
        {
            return string.Empty;
        }
    }

    public static ScreenshotOptions ReadScreenshotOptions(JsonElement? paramsElement)
    {
        var parsed = Read<ScreenshotParams>(paramsElement).Value;
        if (parsed.PaddingPx is < 0)
        {
            throw new InvalidParamsException("params.paddingPx must be a non-negative integer.");
        }

        if (!ScreenshotBackground.TryNormalize(parsed.Background, out var background))
        {
            throw new InvalidParamsException(
                $"params.background must be '{ScreenshotBackground.Transparent}', '{ScreenshotBackground.Theme}', or '{ScreenshotBackground.White}'."
            );
        }

        if (!ScreenshotDpi.IsValid(parsed.Dpi))
        {
            throw new InvalidParamsException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"params.dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}."
                )
            );
        }

        var hasSelector = parsed.ToQuery().HasCriterion || parsed.RuntimeId is not null;
        if (parsed.Nth is < 0)
        {
            throw new InvalidParamsException("params.nth must be a non-negative integer.");
        }

        if (!hasSelector && parsed.Nth is not null)
        {
            throw new InvalidParamsException("params.nth requires automationId, name, controlType, nearAutomationId, or runtimeId.");
        }

        IReadOnlyList<ScreenshotTargetSpec>? targets = null;
        if (parsed.Targets is { Count: > 0 } rawTargets)
        {
            var list = new List<ScreenshotTargetSpec>(rawTargets.Count);
            for (var i = 0; i < rawTargets.Count; i++)
            {
                var entry = rawTargets[i];
                if (entry is null)
                {
                    throw new InvalidParamsException($"params.targets[{i}] must be an object.");
                }

                if (entry.Nth is < 0)
                {
                    throw new InvalidParamsException($"params.targets[{i}].nth must be a non-negative integer.");
                }

                var query = entry.ToQuery();
                if (!query.HasCriterion)
                {
                    throw new InvalidParamsException($"params.targets[{i}] must set automationId, name, controlType, or nearAutomationId.");
                }

                list.Add(new ScreenshotTargetSpec { Id = entry.Id, Selector = ElementSelector.FromQuery(query) });
            }

            targets = list;
        }

        var includeObstacles = parsed.IncludeObstacles == true;

        if (!hasSelector && targets is null && parsed.PaddingPx is null && background is null && parsed.Dpi is null && !includeObstacles)
        {
            return ScreenshotOptions.Default;
        }

        return new ScreenshotOptions
        {
            Selector = hasSelector ? ToSelector(parsed) : null,
            Targets = targets,
            PaddingPx = parsed.PaddingPx,
            Background = background,
            Dpi = parsed.Dpi,
            IncludeObstacles = includeObstacles,
        };
    }

    public static (ElementSelector Selector, ElementSelector? To, DragActionOptions Options) ReadDrag(JsonElement? paramsElement)
    {
        var parsed = Read<DragParams>(paramsElement);
        var to = ReadOptionalDragDestination(parsed.Value.ToTargetQuery(), parsed.Value.ToRuntimeId);
        var options = ReadDragActionOptions(
            parsed.Value.Button,
            parsed.Value.Modifiers,
            parsed.Value.Origin,
            parsed.Value.FromOffsetX,
            parsed.Value.FromOffsetY,
            parsed.Value.ToOffsetX,
            parsed.Value.ToOffsetY
        );
        return (ToSelector(parsed.Value), to, options);
    }

    public static (ElementSelector Selector, double OffsetX, double OffsetY) ReadClickAt(JsonElement? paramsElement)
    {
        var parsed = Read<ClickAtParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException("params.offsetX is required.");
        }

        if (parsed.Value.OffsetX is not double offsetX)
        {
            throw new InvalidParamsException("params.offsetX must be a number.");
        }

        if (parsed.Value.OffsetY is not double offsetY)
        {
            throw new InvalidParamsException("params.offsetY must be a number.");
        }

        if (!double.IsFinite(offsetX))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.offsetX must be a finite number.");
        }

        if (!double.IsFinite(offsetY))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.offsetY must be a finite number.");
        }

        return (ToSelector(parsed.Value), offsetX, offsetY);
    }

    public static (ElementSelector Selector, int Delta) ReadWheel(JsonElement? paramsElement)
    {
        var parsed = Read<WheelParams>(paramsElement);
        var delta = RequireInt(parsed, parsed.Value.Delta, "delta");
        return (ToSelector(parsed.Value), delta);
    }

    public static (ElementSelector Selector, HumanMouseMotion Motion) ReadMoveHuman(JsonElement? paramsElement)
    {
        var parsed = Read<MoveHumanParams>(paramsElement);
        var motion = BuildMotion(
            parsed,
            parsed.Value.DurationMs,
            parsed.Value.Steps,
            parsed.Value.Easing,
            parsed.Value.Curvature,
            parsed.Value.OffsetX,
            parsed.Value.OffsetY
        );
        return (ToSelector(parsed.Value), motion);
    }

    public static (ElementSelector Selector, HumanMouseMotion Motion, string Button, int PressMs) ReadClickHuman(JsonElement? paramsElement)
    {
        var parsed = Read<ClickHumanParams>(paramsElement);
        var motion = BuildMotion(
            parsed,
            parsed.Value.DurationMs,
            parsed.Value.Steps,
            parsed.Value.Easing,
            parsed.Value.Curvature,
            parsed.Value.OffsetX,
            parsed.Value.OffsetY
        );
        var button = parsed.Value.Button ?? MouseButtons.Left;
        if (!MouseButtons.IsValid(button))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
            );
        }

        var pressMs = parsed.Value.PressMs ?? Graft.Instrumentation.Input.InputInjector.DefaultHumanPressMs;
        RequireDurationAction(pressMs, "pressMs");
        return (ToSelector(parsed.Value), motion, button, pressMs);
    }

    public static (ElementSelector Selector, HumanMouseMotion Motion, int PressMs, int IntervalMs) ReadDoubleClickHuman(JsonElement? paramsElement)
    {
        var parsed = Read<DoubleClickHumanParams>(paramsElement);
        var motion = BuildMotion(
            parsed,
            parsed.Value.DurationMs,
            parsed.Value.Steps,
            parsed.Value.Easing,
            parsed.Value.Curvature,
            parsed.Value.OffsetX,
            parsed.Value.OffsetY
        );
        var pressMs = parsed.Value.PressMs ?? Graft.Instrumentation.Input.InputInjector.DefaultHumanPressMs;
        var intervalMs = parsed.Value.IntervalMs ?? Graft.Instrumentation.Input.InputInjector.DefaultHumanDoubleClickIntervalMs;
        RequireDurationAction(pressMs, "pressMs");
        RequireDurationAction(intervalMs, "intervalMs");
        return (ToSelector(parsed.Value), motion, pressMs, intervalMs);
    }

    public static (
        ElementSelector From,
        ElementSelector? To,
        HumanMouseMotion Motion,
        int MoveDurationMs,
        int HoldMs,
        DragActionOptions Options
    ) ReadDragHuman(JsonElement? paramsElement)
    {
        var parsed = Read<DragHumanParams>(paramsElement);
        var to = ReadOptionalDragDestination(parsed.Value.ToTargetQuery(), parsed.Value.ToRuntimeId);
        var motion = BuildMotion(parsed, parsed.Value.DurationMs, parsed.Value.Steps, parsed.Value.Easing, parsed.Value.Curvature, 0, 0);
        var moveDurationMs = parsed.Value.MoveDurationMs ?? 0;
        var holdMs = parsed.Value.HoldMs ?? Graft.Instrumentation.Input.InputInjector.DefaultHumanDragHoldMs;
        RequireDurationAction(moveDurationMs, "moveDurationMs");
        RequireDurationAction(holdMs, "holdMs");
        var options = ReadDragActionOptions(
            parsed.Value.Button,
            parsed.Value.Modifiers,
            parsed.Value.Origin,
            parsed.Value.FromOffsetX,
            parsed.Value.FromOffsetY,
            parsed.Value.ToOffsetX,
            parsed.Value.ToOffsetY
        );
        return (ToSelector(parsed.Value), to, motion, moveDurationMs, holdMs, options);
    }

    public static (ElementSelector Selector, int Delta, int Steps, int IntervalMs, int MoveDurationMs) ReadWheelHuman(JsonElement? paramsElement)
    {
        var parsed = Read<WheelHumanParams>(paramsElement);
        var delta = RequireInt(parsed, parsed.Value.Delta, "delta");
        var steps = RequireInt(parsed, parsed.Value.Steps, "steps");
        var intervalMs = RequireInt(parsed, parsed.Value.IntervalMs, "intervalMs");
        var moveDurationMs = parsed.Value.MoveDurationMs ?? 0;
        if (steps <= 0 || steps > Graft.Instrumentation.Input.InputInjector.MaxHumanSteps)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.steps must be between 1 and {Graft.Instrumentation.Input.InputInjector.MaxHumanSteps}."
            );
        }

        RequireDurationAction(intervalMs, "intervalMs");
        RequireDurationAction(moveDurationMs, "moveDurationMs");
        return (ToSelector(parsed.Value), delta, steps, intervalMs, moveDurationMs);
    }

    public static (ElementSelector Selector, ActionabilityCheckOptions Options) ReadWaitForStable(JsonElement? paramsElement)
    {
        var parsed = Read<WaitForStableParams>(paramsElement);
        var checkStability = parsed.Value.CheckStability ?? true;
        var stableFrames = parsed.Value.StableFrames ?? ActionabilityCheckOptions.DefaultStableFrames;
        if (stableFrames < 2)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.stableFrames must be an integer >= 2.");
        }

        var frameIntervalMs = parsed.Value.FrameIntervalMs ?? ActionabilityCheckOptions.DefaultFrameIntervalMs;
        if (frameIntervalMs < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.frameIntervalMs must be zero or positive.");
        }

        var timeoutMs = parsed.Value.TimeoutMs ?? ActionabilityCheckOptions.DefaultTimeoutMs;
        if (timeoutMs <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.timeoutMs must be a positive integer.");
        }

        var tolerance = parsed.Value.Tolerance ?? ActionabilityCheckOptions.DefaultTolerance;
        if (!double.IsFinite(tolerance) || tolerance < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.tolerance must be a finite non-negative number.");
        }

        var options = new ActionabilityCheckOptions
        {
            StableFrames = stableFrames,
            FrameIntervalMs = frameIntervalMs,
            TimeoutMs = timeoutMs,
            CheckStability = checkStability,
            CheckOcclusion = parsed.Value.CheckOcclusion ?? false,
            Tolerance = tolerance,
        };
        return (ToSelector(parsed.Value), options);
    }

    public static (ElementSelector Selector, int? DurationMs, string? Label, string? Color) ReadHighlight(JsonElement? paramsElement)
    {
        var parsed = Read<HighlightParams>(paramsElement);
        if (parsed.Value.DurationMs is < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.durationMs must be zero or positive.");
        }

        return (ToSelector(parsed.Value), parsed.Value.DurationMs, parsed.Value.Label, parsed.Value.Color);
    }

    public static (ElementSelector Selector, string[] Paths) ReadDropFiles(JsonElement? paramsElement)
    {
        var parsed = Read<DropFilesParams>(paramsElement);
        if (parsed.Value.Paths is null)
        {
            throw new InvalidParamsException("params.paths is required.");
        }

        if (parsed.Value.Paths.Length == 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.paths must contain at least one file path.");
        }

        for (var i = 0; i < parsed.Value.Paths.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(parsed.Value.Paths[i]))
            {
                throw new ElementActionException(GraftErrorCodes.ActionFailed, $"params.paths[{i}] must be a non-empty file path.");
            }
        }

        return (ToSelector(parsed.Value), parsed.Value.Paths);
    }

    public static (ElementSelector Selector, string Value) ReadSetValue(JsonElement? paramsElement)
    {
        var parsed = Read<SetValueParams>(paramsElement);
        var value = RequireString(parsed.Value.Value, "value", allowEmpty: true);
        return (ToSelector(parsed.Value), value);
    }

    public static (ElementSelector Selector, string Text) ReadSendKeys(JsonElement? paramsElement)
    {
        var parsed = Read<SendKeysParams>(paramsElement);
        var text = RequireString(parsed.Value.Text, "text", allowEmpty: true);
        return (ToSelector(parsed.Value), text);
    }

    public static (ElementSelector Selector, string Text, TimeSpan Delay) ReadTypeHuman(JsonElement? paramsElement)
    {
        var parsed = Read<TypeHumanParams>(paramsElement);
        var text = RequireString(parsed.Value.Text, "text", allowEmpty: true);
        if (parsed.Value.DelayMs is not int delayMs || delayMs < 0)
        {
            throw new InvalidParamsException("params.delayMs must be a non-negative integer.");
        }

        return (ToSelector(parsed.Value), text, TimeSpan.FromMilliseconds(delayMs));
    }

    public static (ElementSelector Selector, string Keys) ReadPressKeys(JsonElement? paramsElement)
    {
        var parsed = Read<PressKeysParams>(paramsElement);
        var keys = RequireString(parsed.Value.Keys, "keys", allowEmpty: false, emptyMessage: "params.keys must be a non-empty chord string.");
        return (ToSelector(parsed.Value), keys);
    }

    public static (ElementSelector Selector, string Text, bool RestoreClipboard) ReadPaste(JsonElement? paramsElement)
    {
        var parsed = Read<PasteParams>(paramsElement);
        var text = RequireString(parsed.Value.Text, "text", allowEmpty: true);
        return (ToSelector(parsed.Value), text, parsed.Value.RestoreClipboard);
    }

    public static (ElementSelector Selector, int? Index) ReadScrollIntoView(JsonElement? paramsElement)
    {
        var parsed = Read<ScrollIntoViewParams>(paramsElement);
        if (parsed.Value.Index is < 0)
        {
            throw new InvalidParamsException("params.index must be a non-negative integer.");
        }

        return (ToSelector(parsed.Value), parsed.Value.Index);
    }

    public static (ElementSelector Selector, int? Index, string? Key) ReadSelect(JsonElement? paramsElement)
    {
        var parsed = Read<SelectParams>(paramsElement);
        var hasIndex = parsed.Value.Index is not null;
        var hasKey = parsed.Value.Key is not null;
        if (hasIndex == hasKey)
        {
            throw new InvalidParamsException("params must have exactly one of index or key.");
        }

        if (hasIndex)
        {
            if (parsed.Value.Index < 0)
            {
                throw new InvalidParamsException("params.index must be a non-negative integer.");
            }

            return (ToSelector(parsed.Value), parsed.Value.Index, null);
        }

        if (string.IsNullOrWhiteSpace(parsed.Value.Key))
        {
            throw new InvalidParamsException("params.key must be a non-empty string.");
        }

        return (ToSelector(parsed.Value), null, parsed.Value.Key);
    }

    public static (ElementSelector Selector, IReadOnlyList<int> Indexes) ReadSelectMany(JsonElement? paramsElement)
    {
        var parsed = Read<SelectManyParams>(paramsElement);
        if (parsed.Value.Indexes is null)
        {
            throw new InvalidParamsException("params.indexes is required.");
        }

        foreach (var index in parsed.Value.Indexes)
        {
            if (index < 0)
            {
                throw new InvalidParamsException("params.indexes entries must be non-negative integers.");
            }
        }

        return (ToSelector(parsed.Value), parsed.Value.Indexes);
    }

    public static (ElementSelector Selector, string Path) ReadElementPath(JsonElement? paramsElement)
    {
        var parsed = Read<ElementPathParams>(paramsElement);
        var path = RequireString(parsed.Value.Path, "path", allowEmpty: false);
        return (ToSelector(parsed.Value), path);
    }

    public static (ElementSelector Selector, int? Row, DataGridRowCondition? RowWhere, int? Column, string? ColumnKey) ReadCell(
        JsonElement? paramsElement
    )
    {
        var (selector, row, rowWhere, column, columnKey, _) = ReadCellCore(paramsElement);
        return (selector, row, rowWhere, column, columnKey);
    }

    public static (ElementSelector Selector, int? Row, DataGridRowCondition? RowWhere, int? Column, string? ColumnKey, string Value) ReadSetCellValue(
        JsonElement? paramsElement
    )
    {
        var (selector, row, rowWhere, column, columnKey, cellParams) = ReadCellCore(paramsElement);
        var value = RequireString(cellParams.Value, "value", allowEmpty: true);
        return (selector, row, rowWhere, column, columnKey, value);
    }

    public static (ElementSelector Selector, string ColumnKey, string Value, string MatchMode) ReadSelectRow(JsonElement? paramsElement)
    {
        var parsed = Read<SelectRowParams>(paramsElement);
        var columnKey = RequireString(parsed.Value.ColumnKey, "columnKey", allowEmpty: false);
        var value = RequireString(parsed.Value.Value, "value", allowEmpty: true);
        var matchMode = ReadRowMatchMode(parsed.Value.Match, value, "params.match", "params.value");
        return (ToSelector(parsed.Value), columnKey, value, matchMode);
    }

    public static (ElementSelector Selector, string ColumnKey) ReadColumnKey(JsonElement? paramsElement)
    {
        var parsed = Read<ColumnKeyParams>(paramsElement);
        var columnKey = RequireString(parsed.Value.ColumnKey, "columnKey", allowEmpty: false);
        return (ToSelector(parsed.Value), columnKey);
    }

    public static int ReadWindowId(JsonElement? paramsElement)
    {
        var parsed = Read<WindowIdParams>(paramsElement);
        return RequireInt(parsed, parsed.Value.WindowId, "windowId");
    }

    public static int? ReadOptionalWindowId(JsonElement? paramsElement) => Read<WindowIdParams>(paramsElement).Value.WindowId;

    public static (int? WindowId, double Width, double Height) ReadResizeWindow(JsonElement? paramsElement)
    {
        var parsed = Read<ResizeWindowParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException("params.width and params.height are required.");
        }

        if (parsed.Value.Width is not double width)
        {
            throw new InvalidParamsException("params.width must be a number.");
        }

        if (parsed.Value.Height is not double height)
        {
            throw new InvalidParamsException("params.height must be a number.");
        }

        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.width must be a positive finite number.");
        }

        if (!double.IsFinite(height) || height <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.height must be a positive finite number.");
        }

        return (parsed.Value.WindowId, width, height);
    }

    public static (int? WindowId, double Left, double Top) ReadMoveWindow(JsonElement? paramsElement)
    {
        var parsed = Read<MoveWindowParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException("params.left and params.top are required.");
        }

        if (parsed.Value.Left is not double left)
        {
            throw new InvalidParamsException("params.left must be a number.");
        }

        if (parsed.Value.Top is not double top)
        {
            throw new InvalidParamsException("params.top must be a number.");
        }

        if (!double.IsFinite(left))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.left must be a finite number.");
        }

        if (!double.IsFinite(top))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.top must be a finite number.");
        }

        return (parsed.Value.WindowId, left, top);
    }

    public static (int? WindowId, string State) ReadSetWindowState(JsonElement? paramsElement)
    {
        var parsed = Read<SetWindowStateParams>(paramsElement);
        var state = RequireString(parsed.Value.State, "state", allowEmpty: false);
        if (!WindowStates.IsValid(state))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"params.state must be one of: {string.Join(", ", WindowStates.All)}.");
        }

        return (parsed.Value.WindowId, state);
    }

    public static string ReadDialogPath(JsonElement? paramsElement)
    {
        var parsed = Read<DialogPathParams>(paramsElement);
        return RequireString(parsed.Value.Path, "path", allowEmpty: false);
    }

    public static string[] ReadDialogPaths(JsonElement? paramsElement)
    {
        var parsed = Read<DialogPathParams>(paramsElement);
        if (parsed.Value.Paths is { Length: > 0 } paths)
        {
            for (var i = 0; i < paths.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(paths[i]))
                {
                    throw new InvalidParamsException($"params.paths[{i}] must be a non-empty string.");
                }
            }

            return paths;
        }

        if (parsed.Value.Paths is { Length: 0 })
        {
            throw new InvalidParamsException("params.paths must contain at least one path.");
        }

        return [RequireString(parsed.Value.Path, "path", allowEmpty: false)];
    }

    public static string ReadMessageBoxResult(JsonElement? paramsElement)
    {
        var parsed = Read<MessageBoxArmParams>(paramsElement);
        return RequireString(parsed.Value.Result, "result", allowEmpty: false);
    }

    public static DateTimeOffset ReadSetFixedTime(JsonElement? paramsElement)
    {
        var parsed = Read<SetFixedTimeParams>(paramsElement);
        var utcTime = RequireString(parsed.Value.UtcTime, "utcTime", allowEmpty: false);
        if (
            !DateTimeOffset.TryParse(
                utcTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
                out var timestamp
            )
        )
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.utcTime must be a valid ISO-8601 timestamp.");
        }

        return timestamp.ToUniversalTime();
    }

    public static TimeSpan ReadAdvanceTime(JsonElement? paramsElement)
    {
        var parsed = Read<AdvanceTimeParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException("params.deltaMs is required.");
        }

        if (parsed.Value.DeltaMs is not double deltaMs)
        {
            throw new InvalidParamsException("params.deltaMs must be a number.");
        }

        if (!double.IsFinite(deltaMs) || deltaMs < 0)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.deltaMs must be a non-negative finite number.");
        }

        return TimeSpan.FromMilliseconds(deltaMs);
    }

    private static (ElementSelector Selector, int? Row, DataGridRowCondition? RowWhere, int? Column, string? ColumnKey, CellParams Raw) ReadCellCore(
        JsonElement? paramsElement
    )
    {
        var parsed = Read<CellParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException(
                "Exactly one of params.row or params.rowWhere and exactly one of params.column or params.columnKey are required."
            );
        }

        var hasRow = parsed.Value.Row is not null;
        var hasRowWhere = parsed.Value.RowWhere is not null;
        if (hasRow == hasRowWhere)
        {
            throw new InvalidParamsException("Exactly one of params.row or params.rowWhere is required.");
        }

        int? row = null;
        DataGridRowCondition? rowWhere = null;
        if (hasRow)
        {
            if (parsed.Value.Row < 0)
            {
                throw new InvalidParamsException("params.row must be a non-negative integer.");
            }

            row = parsed.Value.Row;
        }
        else
        {
            var rawRowWhere = parsed.Value.RowWhere!;
            var whereColumnKey = RequireString(rawRowWhere.ColumnKey, "rowWhere.columnKey", allowEmpty: false);
            var whereValue = RequireString(rawRowWhere.Value, "rowWhere.value", allowEmpty: true);
            var whereMatch = ReadRowMatchMode(rawRowWhere.Match, whereValue, "params.rowWhere.match", "params.rowWhere.value");
            rowWhere = new DataGridRowCondition(whereColumnKey, whereValue, whereMatch);
        }

        var hasColumn = parsed.Value.Column is not null;
        var hasKey = parsed.Value.ColumnKey is not null;
        if (hasColumn == hasKey)
        {
            throw new InvalidParamsException("Exactly one of params.column or params.columnKey is required.");
        }

        if (hasColumn)
        {
            if (parsed.Value.Column < 0)
            {
                throw new InvalidParamsException("params.column must be a non-negative integer.");
            }

            return (ToSelector(parsed.Value), row, rowWhere, parsed.Value.Column, null, parsed.Value);
        }

        if (string.IsNullOrWhiteSpace(parsed.Value.ColumnKey))
        {
            throw new InvalidParamsException("params.columnKey must be a non-empty string.");
        }

        return (ToSelector(parsed.Value), row, rowWhere, null, parsed.Value.ColumnKey, parsed.Value);
    }

    private static string ReadRowMatchMode(string? rawMatch, string value, string matchField, string valueField)
    {
        var matchMode = rawMatch ?? DataGridRowMatchModes.Exact;
        if (!DataGridRowMatchModes.IsValid(matchMode))
        {
            throw new InvalidParamsException($"{matchField} must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'.");
        }

        if (string.Equals(matchMode, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && value.Length == 0)
        {
            throw new InvalidParamsException($"{valueField} must be non-empty when {matchField} is '{DataGridRowMatchModes.Contains}'.");
        }

        return matchMode;
    }

    private static ElementSelector? ReadOptionalDragDestination(SelectorQuery toQuery, int? toRuntimeId)
    {
        var hasAnyDestinationField =
            toQuery.AutomationId is not null
            || toQuery.Name is not null
            || toQuery.ControlType is not null
            || toQuery.NearAutomationId is not null
            || toQuery.Nth is not null
            || toRuntimeId is not null;
        if (!hasAnyDestinationField)
        {
            return null;
        }

        if (!toQuery.HasCriterion)
        {
            throw new InvalidParamsException("Drag destination must set toAutomationId, toName, toControlType, or toNearAutomationId.");
        }

        if (toQuery.Nth is < 0)
        {
            throw new InvalidParamsException("params.toNth must be a non-negative integer.");
        }

        var baseTo = ElementSelector.FromQuery(toQuery);
        return new ElementSelector
        {
            AutomationId = baseTo.AutomationId,
            Name = baseTo.Name,
            ControlType = baseTo.ControlType,
            NearAutomationId = baseTo.NearAutomationId,
            Nth = baseTo.Nth,
            RuntimeId = toRuntimeId,
        };
    }

    private static DragActionOptions ReadDragActionOptions(
        string? buttonRaw,
        IReadOnlyList<string>? modifiersRaw,
        string? originRaw,
        double? fromOffsetX,
        double? fromOffsetY,
        double? toOffsetX,
        double? toOffsetY
    )
    {
        var button = buttonRaw ?? MouseButtons.Left;
        if (!MouseButtons.IsValid(button))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
            );
        }

        IReadOnlyList<string> modifiers;
        try
        {
            modifiers = KeyChordParser.NormalizeModifiers(modifiersRaw);
        }
        catch (ArgumentException ex)
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"params.modifiers: {ex.Message}");
        }

        var origin = originRaw ?? DragPointOrigins.Center;
        if (!DragPointOrigins.IsValid(origin))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.origin must be '{DragPointOrigins.Center}', '{DragPointOrigins.TopLeft}', or '{DragPointOrigins.Ratio}'."
            );
        }

        var fromPoint = ReadDragPoint(fromOffsetX, fromOffsetY, origin, "fromOffsetX", "fromOffsetY");
        var toPoint = ReadDragPoint(toOffsetX, toOffsetY, origin, "toOffsetX", "toOffsetY");
        return new DragActionOptions(button, modifiers.Count == 0 ? null : modifiers, fromPoint, toPoint);
    }

    private static DragPointSpec? ReadDragPoint(double? x, double? y, string origin, string xName, string yName)
    {
        if (x is { } xVal && !double.IsFinite(xVal))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"params.{xName} must be a finite number.");
        }

        if (y is { } yVal && !double.IsFinite(yVal))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"params.{yName} must be a finite number.");
        }

        if (x is null && y is null)
        {
            return null;
        }

        if (string.Equals(origin, DragPointOrigins.Center, StringComparison.Ordinal))
        {
            return new DragPointSpec(x ?? 0.0, y ?? 0.0, DragPointOrigins.Center);
        }

        if (x is null || y is null)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.{xName} and params.{yName} must both be set when origin is '{origin}'."
            );
        }

        if (string.Equals(origin, DragPointOrigins.TopLeft, StringComparison.Ordinal))
        {
            if (x.Value < 0.0)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"params.{xName} must be zero or positive when origin is '{DragPointOrigins.TopLeft}'."
                );
            }

            if (y.Value < 0.0)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ActionFailed,
                    $"params.{yName} must be zero or positive when origin is '{DragPointOrigins.TopLeft}'."
                );
            }

            return new DragPointSpec(x.Value, y.Value, DragPointOrigins.TopLeft);
        }

        if (x.Value is < 0.0 or > 1.0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.{xName} must be between 0.0 and 1.0 when origin is '{DragPointOrigins.Ratio}'."
            );
        }

        if (y.Value is < 0.0 or > 1.0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.{yName} must be between 0.0 and 1.0 when origin is '{DragPointOrigins.Ratio}'."
            );
        }

        return new DragPointSpec(x.Value, y.Value, DragPointOrigins.Ratio);
    }

    private static ElementSelector ToSelector(ElementTargetParams target)
    {
        var selector = ElementSelector.FromQuery(target.ToQuery());
        return new ElementSelector
        {
            AutomationId = selector.AutomationId,
            Name = selector.Name,
            ControlType = selector.ControlType,
            NearAutomationId = selector.NearAutomationId,
            Nth = selector.Nth,
            RuntimeId = target.RuntimeId,
        };
    }

    private static string RequireString(string? value, string propertyName, bool allowEmpty, string? emptyMessage = null)
    {
        if (value is null)
        {
            throw new InvalidParamsException($"params.{propertyName} is required.");
        }

        if (!allowEmpty && string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidParamsException(emptyMessage ?? $"params.{propertyName} must be a non-empty string.");
        }

        return value;
    }

    private static int RequireInt<T>(Parsed<T> parsed, int? value, string propertyName)
        where T : class
    {
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException($"params.{propertyName} is required.");
        }

        if (value is not int number)
        {
            throw new InvalidParamsException($"params.{propertyName} must be an integer.");
        }

        return number;
    }

    private static HumanMouseMotion BuildMotion<T>(
        Parsed<T> parsed,
        int? durationMsRaw,
        int? steps,
        string? easingRaw,
        double? curvatureRaw,
        double? offsetXRaw,
        double? offsetYRaw
    )
        where T : class
    {
        var durationMs = RequireInt(parsed, durationMsRaw, "durationMs");
        RequireDurationAction(durationMs, "durationMs");
        if (steps is <= 0 or > Graft.Instrumentation.Input.InputInjector.MaxHumanSteps)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.steps must be between 1 and {Graft.Instrumentation.Input.InputInjector.MaxHumanSteps}."
            );
        }

        var easing = easingRaw ?? MouseEasings.EaseInOut;
        if (easing is not (MouseEasings.EaseInOut or MouseEasings.Linear))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.easing must be '{MouseEasings.EaseInOut}' or '{MouseEasings.Linear}'."
            );
        }

        var curvature = curvatureRaw ?? 0.0;
        var offsetX = offsetXRaw ?? 0.0;
        var offsetY = offsetYRaw ?? 0.0;
        if (!double.IsFinite(curvature) || Math.Abs(curvature) > Graft.Instrumentation.Input.InputInjector.MaxHumanCurvature)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.curvature must be a finite number between -{Graft.Instrumentation.Input.InputInjector.MaxHumanCurvature} and {Graft.Instrumentation.Input.InputInjector.MaxHumanCurvature}."
            );
        }

        if (!double.IsFinite(offsetX))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.offsetX must be a finite number.");
        }

        if (!double.IsFinite(offsetY))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, "params.offsetY must be a finite number.");
        }

        return new HumanMouseMotion(durationMs, steps, easing, curvature, offsetX, offsetY);
    }

    private static void RequireDurationAction(int value, string propertyName)
    {
        if (value < 0 || value > Graft.Instrumentation.Input.InputInjector.MaxHumanDurationMs)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"params.{propertyName} must be between 0 and {Graft.Instrumentation.Input.InputInjector.MaxHumanDurationMs}."
            );
        }
    }
}

#endif
