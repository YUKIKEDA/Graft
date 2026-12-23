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
        var target = Read<ElementTargetParams>(paramsElement).Value;
        if (!target.ToQuery().HasCriterion && target.RuntimeId is null)
        {
            return ScreenshotOptions.Default;
        }

        return new ScreenshotOptions { Selector = ToSelector(target) };
    }

    public static (ElementSelector Selector, ElementSelector To) ReadDrag(JsonElement? paramsElement)
    {
        var parsed = Read<DragParams>(paramsElement);
        var toQuery = parsed.Value.ToTargetQuery();
        if (!toQuery.HasCriterion && parsed.Value.ToRuntimeId is null)
        {
            throw new InvalidParamsException("Drag destination must set automationId, name, controlType, nearAutomationId, or runtimeId.");
        }

        var baseTo = ElementSelector.FromQuery(toQuery);
        var to = new ElementSelector
        {
            AutomationId = baseTo.AutomationId,
            Name = baseTo.Name,
            ControlType = baseTo.ControlType,
            NearAutomationId = baseTo.NearAutomationId,
            Nth = baseTo.Nth,
            RuntimeId = parsed.Value.ToRuntimeId,
        };
        return (ToSelector(parsed.Value), to);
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

        return (ToSelector(parsed.Value), offsetX, offsetY);
    }

    public static (ElementSelector Selector, int Delta) ReadWheel(JsonElement? paramsElement)
    {
        var parsed = Read<WheelParams>(paramsElement);
        var delta = RequireInt(parsed, parsed.Value.Delta, "delta");
        return (ToSelector(parsed.Value), delta);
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

        if (parsed.Value.Indexes.Count == 0)
        {
            throw new InvalidParamsException("params.indexes must not be empty.");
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

    public static (ElementSelector Selector, int Row, int? Column, string? ColumnKey) ReadCell(JsonElement? paramsElement)
    {
        var (selector, row, column, columnKey, _) = ReadCellCore(paramsElement);
        return (selector, row, column, columnKey);
    }

    public static (ElementSelector Selector, int Row, int? Column, string? ColumnKey, string Value) ReadSetCellValue(JsonElement? paramsElement)
    {
        var (selector, row, column, columnKey, cellParams) = ReadCellCore(paramsElement);
        var value = RequireString(cellParams.Value, "value", allowEmpty: true);
        return (selector, row, column, columnKey, value);
    }

    public static (ElementSelector Selector, string ColumnKey, string Value) ReadSelectRow(JsonElement? paramsElement)
    {
        var parsed = Read<SelectRowParams>(paramsElement);
        var columnKey = RequireString(parsed.Value.ColumnKey, "columnKey", allowEmpty: false);
        var value = RequireString(parsed.Value.Value, "value", allowEmpty: true);
        return (ToSelector(parsed.Value), columnKey, value);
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

    private static (ElementSelector Selector, int Row, int? Column, string? ColumnKey, CellParams Raw) ReadCellCore(JsonElement? paramsElement)
    {
        var parsed = Read<CellParams>(paramsElement);
        if (!parsed.HadObject)
        {
            throw new InvalidParamsException("params.row and exactly one of params.column or params.columnKey are required.");
        }

        if (parsed.Value.Row is not int row || row < 0)
        {
            throw new InvalidParamsException("params.row must be a non-negative integer.");
        }

        var hasColumn = parsed.Value.Column is not null;
        var hasKey = !string.IsNullOrWhiteSpace(parsed.Value.ColumnKey);
        if (hasColumn == hasKey)
        {
            throw new InvalidParamsException("Exactly one of params.column or params.columnKey is required.");
        }

        if (hasColumn && parsed.Value.Column < 0)
        {
            throw new InvalidParamsException("params.column must be a non-negative integer.");
        }

        return (ToSelector(parsed.Value), row, hasColumn ? parsed.Value.Column : null, hasKey ? parsed.Value.ColumnKey : null, parsed.Value);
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
}

#endif
