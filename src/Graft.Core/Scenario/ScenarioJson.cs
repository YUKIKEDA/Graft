using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Graft.Core.Imaging;
using Graft.Core.Selectors;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Core.Scenario;

/// <summary>
/// Parses Scenario JSON (exchange form) into a compiled <see cref="ScenarioDocument"/>.
/// </summary>
/// <remarks>
/// JSON Schema: <c>docs/scenario.schema.json</c>. Execute with <see cref="ScenarioRunner"/>.
/// </remarks>
public static class ScenarioJson
{
    /// <summary>
    /// Shared serializer options for Scenario JSON.
    /// </summary>
    public static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>
    /// Allowed root-level properties matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedRootProperties = new(StringComparer.Ordinal)
    {
        "v",
        "name",
        "description",
        "waitOptions",
        "steps",
    };

    /// <summary>
    /// Allowed root <c>waitOptions</c> properties matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedWaitOptionsProperties = new(StringComparer.Ordinal)
    {
        "actionTimeoutMs",
        "expectTimeoutMs",
        "pollIntervalMs",
    };

    /// <summary>
    /// Allowed <c>armMessageBox.result</c> enum values matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedMessageBoxResults = new(StringComparer.Ordinal) { "None", "OK", "Cancel", "Yes", "No" };

    /// <summary>
    /// Allowed <c>screenshotTheme</c> properties matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedScreenshotThemeProperties = Props(
        "accentColor",
        "arrowFontSize",
        "arrowFontWeight",
        "badgeBorderColor",
        "badgeFillColor",
        "badgeFontSize",
        "badgeFontWeight",
        "badgeRadius",
        "badgeTextColor",
        "calloutBackgroundColor",
        "calloutBorderColor",
        "calloutFontSize",
        "calloutFontWeight",
        "calloutPadding",
        "calloutStyle",
        "calloutTextColor",
        "cornerRadius",
        "fontFamily",
        "highlightFillColor",
        "redactColor",
        "spotlightColor",
        "strokeWidth"
    );

    /// <summary>
    /// Allowed <c>screenshotAnnotationStyle</c> properties matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedScreenshotAnnotationStyleProperties = Props(
        "borderColor",
        "cornerRadius",
        "fillColor",
        "fontSize",
        "fontWeight",
        "padding",
        "strokeWidth",
        "textColor"
    );

    /// <summary>
    /// Allowed <c>calloutStyle</c> enum values matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly HashSet<string> AllowedCalloutStyles = ScreenshotStyleValidation.AllowedCalloutStyles;

    /// <summary>
    /// Allowed property sets per step action matching <c>docs/scenario.schema.json</c>.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedStepProperties = new Dictionary<string, HashSet<string>>(
        StringComparer.Ordinal
    )
    {
        [ScenarioActions.Launch] = Props(
            "action",
            "appPath",
            "arguments",
            "configuration",
            "description",
            "environment",
            "gracefulShutdown",
            "initialWindowHeight",
            "initialWindowWidth",
            "initialWindowX",
            "initialWindowY",
            "noBuild",
            "shutdownTimeoutSeconds",
            "timeoutSeconds",
            "workingDirectory"
        ),
        [ScenarioActions.Group] = Props("action", "description", "name", "steps"),
        [ScenarioActions.Invoke] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.RightClick] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.DoubleClick] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.Hover] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.Drag] = Props(
            "action",
            "automationId",
            "button",
            "description",
            "fromOffsetX",
            "fromOffsetY",
            "modifiers",
            "origin",
            "target",
            "timeoutMs",
            "to",
            "toAutomationId",
            "toOffsetX",
            "toOffsetY"
        ),
        [ScenarioActions.ClickAt] = Props("action", "automationId", "description", "offsetX", "offsetY", "target", "timeoutMs"),
        [ScenarioActions.Wheel] = Props("action", "automationId", "delta", "description", "target", "timeoutMs"),
        [ScenarioActions.MoveHuman] = Props(
            "action",
            "automationId",
            "curvature",
            "description",
            "durationMs",
            "easing",
            "offsetX",
            "offsetY",
            "steps",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.ClickHuman] = Props(
            "action",
            "automationId",
            "button",
            "curvature",
            "description",
            "durationMs",
            "easing",
            "offsetX",
            "offsetY",
            "pressMs",
            "steps",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.DoubleClickHuman] = Props(
            "action",
            "automationId",
            "curvature",
            "description",
            "durationMs",
            "easing",
            "intervalMs",
            "offsetX",
            "offsetY",
            "pressMs",
            "steps",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.DragHuman] = Props(
            "action",
            "automationId",
            "button",
            "curvature",
            "description",
            "durationMs",
            "easing",
            "fromOffsetX",
            "fromOffsetY",
            "holdMs",
            "modifiers",
            "moveDurationMs",
            "origin",
            "steps",
            "target",
            "timeoutMs",
            "to",
            "toAutomationId",
            "toOffsetX",
            "toOffsetY"
        ),
        [ScenarioActions.WheelHuman] = Props(
            "action",
            "automationId",
            "delta",
            "description",
            "intervalMs",
            "moveDurationMs",
            "steps",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.SetValue] = Props("action", "automationId", "description", "redact", "target", "timeoutMs", "value"),
        [ScenarioActions.Toggle] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.SendKeys] = Props("action", "automationId", "description", "redact", "target", "text", "timeoutMs"),
        [ScenarioActions.TypeHuman] = Props("action", "automationId", "delayMs", "description", "redact", "target", "text", "timeoutMs"),
        [ScenarioActions.PressKeys] = Props("action", "automationId", "description", "keys", "target", "timeoutMs"),
        [ScenarioActions.Paste] = Props("action", "automationId", "description", "redact", "restoreClipboard", "target", "text", "timeoutMs"),
        [ScenarioActions.Screenshot] = Props(
            "action",
            "annotations",
            "autoObstacles",
            "automationId",
            "avoid",
            "background",
            "canvasBackground",
            "canvasPadding",
            "crop",
            "description",
            "dpi",
            "format",
            "layoutMode",
            "paddingPx",
            "path",
            "sidecarPath",
            "target",
            "theme",
            "timeoutMs"
        ),
        [ScenarioActions.ExpectScreenshot] = Props(
            "action",
            "automationId",
            "background",
            "baselinePath",
            "channelTolerance",
            "description",
            "diffOutputDir",
            "dpi",
            "maskRegions",
            "maxDiffPixelRatio",
            "maxDiffPixels",
            "paddingPx",
            "target",
            "timeoutMs",
            "updateBaseline"
        ),
        [ScenarioActions.ScrollIntoView] = Props("action", "automationId", "description", "index", "target", "timeoutMs"),
        [ScenarioActions.Select] = Props("action", "automationId", "description", "index", "key", "target", "timeoutMs"),
        [ScenarioActions.SelectMany] = Props("action", "automationId", "description", "indexes", "target", "timeoutMs"),
        [ScenarioActions.SelectMenu] = Props("action", "automationId", "description", "path", "target", "timeoutMs"),
        [ScenarioActions.SelectTree] = Props("action", "automationId", "description", "path", "target", "timeoutMs"),
        [ScenarioActions.Expand] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.Collapse] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectName] = Props("action", "automationId", "description", "name", "target", "timeoutMs"),
        [ScenarioActions.ExpectSelected] = Props("action", "automationId", "description", "selected", "target", "timeoutMs"),
        [ScenarioActions.ExpectExpanded] = Props("action", "automationId", "description", "expanded", "target", "timeoutMs"),
        [ScenarioActions.ExpectChecked] = Props("action", "automationId", "checked", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectEnabled] = Props("action", "automationId", "description", "enabled", "target", "timeoutMs"),
        [ScenarioActions.ExpectVisible] = Props("action", "automationId", "description", "target", "timeoutMs", "visible"),
        [ScenarioActions.ExpectFocused] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectNameContains] = Props("action", "automationId", "description", "substring", "target", "timeoutMs"),
        [ScenarioActions.ExpectNameMatches] = Props("action", "automationId", "description", "pattern", "target", "timeoutMs"),
        [ScenarioActions.ExpectValue] = Props("action", "automationId", "description", "target", "timeoutMs", "value"),
        [ScenarioActions.ExpectToolTip] = Props("action", "automationId", "description", "target", "timeoutMs", "toolTip"),
        [ScenarioActions.WaitFor] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.WaitForTransient] = Props(
            "action",
            "appearTimeoutMs",
            "automationId",
            "description",
            "disappearTimeoutMs",
            "expectDisappear",
            "expectedName",
            "expectedNameContains",
            "target"
        ),
        [ScenarioActions.WaitForStable] = Props(
            "action",
            "automationId",
            "checkOcclusion",
            "description",
            "frameIntervalMs",
            "stableFrames",
            "target",
            "timeoutMs",
            "tolerance"
        ),
        [ScenarioActions.Highlight] = Props("action", "automationId", "color", "description", "durationMs", "label", "target", "timeoutMs"),
        [ScenarioActions.ClearHighlight] = Props("action", "description"),
        [ScenarioActions.DropFiles] = Props("action", "automationId", "description", "paths", "target", "timeoutMs"),
        [ScenarioActions.ExpectGone] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectCount] = Props("action", "automationId", "count", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectNoBindingErrors] = Props("action", "description"),
        [ScenarioActions.GetCellText] = Props(
            "action",
            "automationId",
            "column",
            "columnKey",
            "description",
            "row",
            "rowWhere",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.SetCellValue] = Props(
            "action",
            "automationId",
            "column",
            "columnKey",
            "description",
            "redact",
            "row",
            "rowWhere",
            "target",
            "timeoutMs",
            "value"
        ),
        [ScenarioActions.SelectCell] = Props(
            "action",
            "automationId",
            "column",
            "columnKey",
            "description",
            "row",
            "rowWhere",
            "target",
            "timeoutMs"
        ),
        [ScenarioActions.SelectRow] = Props("action", "automationId", "columnKey", "description", "match", "target", "timeoutMs", "value"),
        [ScenarioActions.ClickColumnHeader] = Props("action", "automationId", "columnKey", "description", "target", "timeoutMs"),
        [ScenarioActions.AddRow] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.DeleteSelectedRows] = Props("action", "automationId", "description", "target", "timeoutMs"),
        [ScenarioActions.ExpectCellText] = Props(
            "action",
            "automationId",
            "column",
            "columnKey",
            "description",
            "row",
            "rowWhere",
            "target",
            "text",
            "timeoutMs"
        ),
        [ScenarioActions.ListWindows] = Props("action", "description"),
        [ScenarioActions.SwitchWindow] = Props("action", "description", "windowId"),
        [ScenarioActions.ActivateWindow] = Props("action", "description", "windowId"),
        [ScenarioActions.ResizeWindow] = Props("action", "description", "height", "width", "windowId"),
        [ScenarioActions.MoveWindow] = Props("action", "description", "left", "top", "windowId"),
        [ScenarioActions.SetWindowState] = Props("action", "description", "state", "windowId"),
        [ScenarioActions.WaitForWindow] = Props("action", "automationId", "description", "switchTo", "timeoutMs", "title"),
        [ScenarioActions.WaitForWindowClosed] = Props("action", "automationId", "description", "timeoutMs", "title"),
        [ScenarioActions.ArmOpenFile] = Props("action", "description", "path", "paths"),
        [ScenarioActions.ArmOpenFileCancel] = Props("action", "description"),
        [ScenarioActions.ArmSaveFile] = Props("action", "description", "path"),
        [ScenarioActions.ArmSaveFileCancel] = Props("action", "description"),
        [ScenarioActions.ArmOpenFolder] = Props("action", "description", "path"),
        [ScenarioActions.ArmOpenFolderCancel] = Props("action", "description"),
        [ScenarioActions.ArmMessageBox] = Props("action", "description", "result"),
        [ScenarioActions.InvokeOpeningWindow] = Props("action", "automationId", "description", "target", "timeoutMs", "waitForNewWindow"),
        [ScenarioActions.SetFixedTime] = Props("action", "description", "utcTime"),
        [ScenarioActions.AdvanceTime] = Props("action", "deltaMs", "description"),
    };

    /// <summary>
    /// Parses Scenario JSON text into a compiled scenario.
    /// </summary>
    /// <param name="json">Scenario JSON.</param>
    /// <returns>Compiled scenario with typed operations.</returns>
    /// <exception cref="GraftException">JSON is invalid or fails Scenario contract checks.</exception>
    public static ScenarioDocument Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"Scenario JSON is invalid: {ex.Message}", ex);
        }

        using (document)
        {
            return Compile(document.RootElement);
        }
    }

    /// <summary>
    /// Reads a Scenario JSON file and parses it.
    /// </summary>
    /// <param name="path">Path to a <c>.json</c> Scenario file.</param>
    /// <returns>Compiled scenario.</returns>
    /// <exception cref="GraftException">File or JSON is invalid.</exception>
    public static ScenarioDocument ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var json = File.ReadAllText(path);
            return Parse(json);
        }
        catch (GraftException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"Failed to read Scenario file '{path}': {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Compiles a Scenario JSON root element into the internal operation model.
    /// </summary>
    /// <param name="root">JSON object root.</param>
    /// <returns>Compiled scenario.</returns>
    /// <exception cref="GraftException">Contract validation failed.</exception>
    public static ScenarioDocument Compile(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Scenario root must be a JSON object.");
        }

        EnsureAllowedProperties(root, AllowedRootProperties, "Scenario root");

        if (
            !root.TryGetProperty("v", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out var version)
        )
        {
            throw Invalid("Scenario requires integer property 'v'.");
        }

        if (version != ScenarioDocument.CurrentVersion)
        {
            throw Invalid($"Unsupported Scenario version {version}; expected {ScenarioDocument.CurrentVersion}.");
        }

        string? name = TryReadOptionalNonEmptyString(root, "name", "Scenario 'name'");
        string? description = TryReadOptionalNonEmptyString(root, "description", "Scenario 'description'");
        ScenarioWaitOptions? waitOptions = TryCompileWaitOptions(root);

        if (!root.TryGetProperty("steps", out var stepsElement) || stepsElement.ValueKind != JsonValueKind.Array)
        {
            throw Invalid("Scenario requires a non-empty 'steps' array.");
        }

        if (stepsElement.GetArrayLength() == 0)
        {
            throw Invalid("Scenario 'steps' must contain at least one step.");
        }

        var operations = new List<ScenarioOperation>(stepsElement.GetArrayLength());
        var index = 0;
        foreach (var step in stepsElement.EnumerateArray())
        {
            operations.Add(CompileStep(step, index));
            index++;
        }

        return new ScenarioDocument
        {
            Version = version,
            Name = name,
            Description = description,
            WaitOptions = waitOptions,
            Operations = operations,
        };
    }

    internal static ScreenshotCropSpec ParseCropElement(JsonElement cropElement, string context)
    {
        if (cropElement.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        var hasRectKey =
            cropElement.TryGetProperty("x", out _)
            || cropElement.TryGetProperty("y", out _)
            || cropElement.TryGetProperty("width", out _)
            || cropElement.TryGetProperty("height", out _);
        var hasTargetsKey = cropElement.TryGetProperty("targets", out var targetsElement);
        var hasModeKey = cropElement.TryGetProperty("mode", out var modeElement);

        var modeCount = (hasRectKey ? 1 : 0) + (hasTargetsKey ? 1 : 0) + (hasModeKey ? 1 : 0);
        if (modeCount != 1)
        {
            throw Invalid(
                $"{context} must specify exactly one crop mode: pixel rectangle ({{ x, y, width, height }}), element union ({{ targets, paddingPx? }}), or annotation auto-crop ({{ mode: 'annotations', paddingPx? }})."
            );
        }

        if (hasRectKey)
        {
            EnsureAllowedProperties(cropElement, Props("x", "y", "width", "height"), context);
            var x = RequireIntWithMinimum(cropElement, "x", context, minimum: 0);
            var y = RequireIntWithMinimum(cropElement, "y", context, minimum: 0);
            var width = RequireIntWithMinimum(cropElement, "width", context, minimum: 1);
            var height = RequireIntWithMinimum(cropElement, "height", context, minimum: 1);
            return ScreenshotCropSpec.FromRect(x, y, width, height);
        }

        if (hasTargetsKey)
        {
            EnsureAllowedProperties(cropElement, Props("targets", "paddingPx"), context);
            if (targetsElement.ValueKind != JsonValueKind.Array || targetsElement.GetArrayLength() == 0)
            {
                throw Invalid($"{context}.targets must be a non-empty array of selector objects.");
            }

            var selectors = new List<Selector>(targetsElement.GetArrayLength());
            var targetIndex = 0;
            foreach (var entry in targetsElement.EnumerateArray())
            {
                var selector = ParseTargetObject(entry, $"{context}.targets[{targetIndex}]", allowFilters: false, depth: 0);
                try
                {
                    ScreenshotTargetRegistry.Validate(selector, "targets");
                }
                catch (ArgumentException ex)
                {
                    throw Invalid($"{context}.targets[{targetIndex}] is invalid: {ex.Message}");
                }

                selectors.Add(selector);
                targetIndex++;
            }

            var paddingPx = TryReadOptionalNonNegativeInt(cropElement, "paddingPx", context);
            return ScreenshotCropSpec.FromTargets(selectors, paddingPx);
        }

        EnsureAllowedProperties(cropElement, Props("mode", "paddingPx"), context);
        if (
            modeElement.ValueKind != JsonValueKind.String
            || !string.Equals(modeElement.GetString(), ScreenshotCropSpec.AnnotationsMode, StringComparison.Ordinal)
        )
        {
            throw Invalid($"{context}.mode must be '{ScreenshotCropSpec.AnnotationsMode}'.");
        }

        var autoPaddingPx = TryReadOptionalNonNegativeInt(cropElement, "paddingPx", context);
        return ScreenshotCropSpec.FromAnnotations(autoPaddingPx);
    }

    internal static CanvasPadding ParseCanvasPaddingElement(JsonElement paddingElement, string context)
    {
        if (paddingElement.ValueKind == JsonValueKind.Number)
        {
            if (!paddingElement.TryGetInt32(out var uniform) || uniform < 0)
            {
                throw Invalid($"{context} must be a non-negative integer.");
            }

            return CanvasPadding.Uniform(uniform);
        }

        if (paddingElement.ValueKind == JsonValueKind.Object)
        {
            EnsureAllowedProperties(paddingElement, Props("top", "right", "bottom", "left"), context);
            var top = TryReadOptionalNonNegativeInt(paddingElement, "top", context);
            var right = TryReadOptionalNonNegativeInt(paddingElement, "right", context);
            var bottom = TryReadOptionalNonNegativeInt(paddingElement, "bottom", context);
            var left = TryReadOptionalNonNegativeInt(paddingElement, "left", context);
            return new CanvasPadding(top, right, bottom, left);
        }

        throw Invalid($"{context} must be a non-negative integer or an object with optional non-negative top, right, bottom, and left integers.");
    }

    internal static string ParseCanvasBackgroundString(string? value, string context)
    {
        if (!CssColorParser.TryParseRgba(value, out _, out _, out _, out _))
        {
            throw Invalid(
                $"{context} '{value}' is not a valid CSS color. Expected 'transparent', #RGB, #RGBA, #RRGGBB, #RRGGBBAA, rgb(...), or rgba(...)."
            );
        }

        return value!.Trim();
    }

    private static ScenarioWaitOptions? TryCompileWaitOptions(JsonElement root)
    {
        if (!root.TryGetProperty("waitOptions", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Scenario 'waitOptions' must be a JSON object.");
        }

        EnsureAllowedProperties(element, AllowedWaitOptionsProperties, "Scenario 'waitOptions'");

        var actionTimeoutMs = TryReadPositiveOptionalInt(element, "actionTimeoutMs", "Scenario 'waitOptions'");
        var expectTimeoutMs = TryReadPositiveOptionalInt(element, "expectTimeoutMs", "Scenario 'waitOptions'");
        var pollIntervalMs = TryReadPositiveOptionalInt(element, "pollIntervalMs", "Scenario 'waitOptions'");

        return new ScenarioWaitOptions(
            actionTimeoutMs is { } actionMs ? TimeSpan.FromMilliseconds(actionMs) : null,
            expectTimeoutMs is { } expectMs ? TimeSpan.FromMilliseconds(expectMs) : null,
            pollIntervalMs is { } pollMs ? TimeSpan.FromMilliseconds(pollMs) : null
        );
    }

    private static ScenarioOperation CompileStep(JsonElement step, int index)
    {
        if (step.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"steps[{index}] must be a JSON object.");
        }

        if (!step.TryGetProperty("action", out var actionElement) || actionElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] requires string property 'action'.");
        }

        var action = actionElement.GetString();
        if (action is null || !AllowedStepProperties.TryGetValue(action, out var allowedProps))
        {
            throw Invalid($"steps[{index}] has unknown action '{action}'.");
        }

        EnsureAllowedProperties(step, allowedProps, $"steps[{index}] {action}");
        var description = TryReadOptionalNonEmptyString(step, "description", $"steps[{index}].description");
        ScenarioOperation operation = action switch
        {
            ScenarioActions.Launch => CompileLaunch(step, index),
            ScenarioActions.Invoke => CompileInvoke(step, index),
            ScenarioActions.RightClick => CompileRightClick(step, index),
            ScenarioActions.DoubleClick => CompileDoubleClick(step, index),
            ScenarioActions.Hover => CompileHover(step, index),
            ScenarioActions.Drag => CompileDrag(step, index),
            ScenarioActions.ClickAt => CompileClickAt(step, index),
            ScenarioActions.Wheel => CompileWheel(step, index),
            ScenarioActions.MoveHuman => CompileMoveHuman(step, index),
            ScenarioActions.ClickHuman => CompileClickHuman(step, index),
            ScenarioActions.DoubleClickHuman => CompileDoubleClickHuman(step, index),
            ScenarioActions.DragHuman => CompileDragHuman(step, index),
            ScenarioActions.WheelHuman => CompileWheelHuman(step, index),
            ScenarioActions.SetValue => CompileSetValue(step, index),
            ScenarioActions.Toggle => CompileToggle(step, index),
            ScenarioActions.SendKeys => CompileSendKeys(step, index),
            ScenarioActions.TypeHuman => CompileTypeHuman(step, index),
            ScenarioActions.PressKeys => CompilePressKeys(step, index),
            ScenarioActions.Paste => CompilePaste(step, index),
            ScenarioActions.Screenshot => CompileScreenshot(step, index),
            ScenarioActions.ExpectScreenshot => CompileExpectScreenshot(step, index),
            ScenarioActions.ScrollIntoView => CompileScrollIntoView(step, index),
            ScenarioActions.Select => CompileSelect(step, index),
            ScenarioActions.SelectMany => CompileSelectMany(step, index),
            ScenarioActions.SelectMenu => CompileSelectMenu(step, index),
            ScenarioActions.SelectTree => CompileSelectTree(step, index),
            ScenarioActions.Expand => CompileExpand(step, index),
            ScenarioActions.Collapse => CompileCollapse(step, index),
            ScenarioActions.ExpectName => CompileExpectName(step, index),
            ScenarioActions.ExpectSelected => CompileExpectSelected(step, index),
            ScenarioActions.ExpectExpanded => CompileExpectExpanded(step, index),
            ScenarioActions.ExpectChecked => CompileExpectChecked(step, index),
            ScenarioActions.ExpectEnabled => CompileExpectEnabled(step, index),
            ScenarioActions.ExpectVisible => CompileExpectVisible(step, index),
            ScenarioActions.ExpectFocused => CompileExpectFocused(step, index),
            ScenarioActions.ExpectNameContains => CompileExpectNameContains(step, index),
            ScenarioActions.ExpectNameMatches => CompileExpectNameMatches(step, index),
            ScenarioActions.ExpectValue => CompileExpectValue(step, index),
            ScenarioActions.ExpectToolTip => CompileExpectToolTip(step, index),
            ScenarioActions.WaitFor => CompileWaitFor(step, index),
            ScenarioActions.WaitForTransient => CompileWaitForTransient(step, index),
            ScenarioActions.WaitForStable => CompileWaitForStable(step, index),
            ScenarioActions.Highlight => CompileHighlight(step, index),
            ScenarioActions.ClearHighlight => new ClearHighlightOperation(),
            ScenarioActions.DropFiles => CompileDropFiles(step, index),
            ScenarioActions.ExpectGone => CompileExpectGone(step, index),
            ScenarioActions.ExpectCount => CompileExpectCount(step, index),
            ScenarioActions.ExpectNoBindingErrors => new ExpectNoBindingErrorsOperation(),
            ScenarioActions.GetCellText => CompileGetCellText(step, index),
            ScenarioActions.SetCellValue => CompileSetCellValue(step, index),
            ScenarioActions.SelectCell => CompileSelectCell(step, index),
            ScenarioActions.SelectRow => CompileSelectRow(step, index),
            ScenarioActions.ClickColumnHeader => CompileClickColumnHeader(step, index),
            ScenarioActions.AddRow => CompileAddRow(step, index),
            ScenarioActions.DeleteSelectedRows => CompileDeleteSelectedRows(step, index),
            ScenarioActions.ExpectCellText => CompileExpectCellText(step, index),
            ScenarioActions.ArmOpenFile => CompileArmOpenFile(step, index),
            ScenarioActions.ArmOpenFileCancel => new ArmOpenFileCancelOperation(),
            ScenarioActions.ArmSaveFile => CompileArmSaveFile(step, index),
            ScenarioActions.ArmSaveFileCancel => new ArmSaveFileCancelOperation(),
            ScenarioActions.ArmOpenFolder => CompileArmOpenFolder(step, index),
            ScenarioActions.ArmOpenFolderCancel => new ArmOpenFolderCancelOperation(),
            ScenarioActions.ArmMessageBox => CompileArmMessageBox(step, index),
            ScenarioActions.ListWindows => new ListWindowsOperation(),
            ScenarioActions.SwitchWindow => CompileSwitchWindow(step, index),
            ScenarioActions.ActivateWindow => CompileActivateWindow(step, index),
            ScenarioActions.ResizeWindow => CompileResizeWindow(step, index),
            ScenarioActions.MoveWindow => CompileMoveWindow(step, index),
            ScenarioActions.SetWindowState => CompileSetWindowState(step, index),
            ScenarioActions.WaitForWindow => CompileWaitForWindow(step, index),
            ScenarioActions.WaitForWindowClosed => CompileWaitForWindowClosed(step, index),
            ScenarioActions.InvokeOpeningWindow => CompileInvokeOpeningWindow(step, index),
            ScenarioActions.SetFixedTime => CompileSetFixedTime(step, index),
            ScenarioActions.AdvanceTime => CompileAdvanceTime(step, index),
            ScenarioActions.Group => CompileGroup(step, index),
            _ => throw Invalid($"steps[{index}] has unknown action '{action}'."),
        };
        if (operation is TimedScenarioOperation timed)
        {
            var timeoutMs = TryReadPositiveOptionalInt(step, "timeoutMs", index);
            if (timeoutMs is not null)
            {
                operation = timed with { TimeoutMs = timeoutMs };
            }
        }

        return description is null ? operation : operation with { Description = description };
    }

    private static SetFixedTimeOperation CompileSetFixedTime(JsonElement step, int index)
    {
        var raw = RequireNonEmptyString(step, "utcTime", index);
        if (
            !DateTimeOffset.TryParse(
                raw,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var timestamp
            )
        )
        {
            throw Invalid($"steps[{index}].utcTime must be a valid ISO-8601 timestamp.");
        }

        return new SetFixedTimeOperation(timestamp.ToUniversalTime());
    }

    private static AdvanceTimeOperation CompileAdvanceTime(JsonElement step, int index)
    {
        var deltaMs = RequireFiniteNumber(step, "deltaMs", index);
        if (deltaMs < 0)
        {
            throw Invalid($"steps[{index}].deltaMs must be >= 0.");
        }

        return new AdvanceTimeOperation(deltaMs);
    }

    private static GroupOperation CompileGroup(JsonElement step, int index)
    {
        var name = RequireNonEmptyString(step, "name", index);
        if (
            !step.TryGetProperty("steps", out var stepsElement)
            || stepsElement.ValueKind != JsonValueKind.Array
            || stepsElement.GetArrayLength() == 0
        )
        {
            throw Invalid($"steps[{index}] group requires a non-empty 'steps' array.");
        }

        var nested = new List<ScenarioOperation>(stepsElement.GetArrayLength());
        var childIndex = 0;
        foreach (var child in stepsElement.EnumerateArray())
        {
            nested.Add(CompileStep(child, childIndex));
            childIndex++;
        }

        return new GroupOperation(name, nested);
    }

    private static LaunchOperation CompileLaunch(JsonElement step, int index)
    {
        var appPath = RequireNonEmptyString(step, "appPath", index);
        string? configuration = null;
        if (step.TryGetProperty("configuration", out _))
        {
            configuration = RequireNonEmptyString(step, "configuration", index);
        }

        TimeSpan? timeout = null;
        if (step.TryGetProperty("timeoutSeconds", out var timeoutElement))
        {
            if (timeoutElement.ValueKind != JsonValueKind.Number || !timeoutElement.TryGetDouble(out var seconds))
            {
                throw Invalid($"steps[{index}].timeoutSeconds must be a finite positive number.");
            }

            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                throw Invalid($"steps[{index}].timeoutSeconds must be a finite positive number.");
            }

            try
            {
                timeout = TimeSpan.FromSeconds(seconds);
            }
            catch (OverflowException)
            {
                throw Invalid($"steps[{index}].timeoutSeconds is out of range.");
            }

            if (timeout <= TimeSpan.Zero || timeout > AgentConnection.MaxTimeout)
            {
                throw Invalid($"steps[{index}].timeoutSeconds is out of range.");
            }
        }

        string? workingDirectory = null;
        if (step.TryGetProperty("workingDirectory", out _))
        {
            workingDirectory = RequireNonEmptyString(step, "workingDirectory", index);
        }

        List<string>? arguments = null;
        if (step.TryGetProperty("arguments", out var argsElement))
        {
            if (argsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid($"steps[{index}].arguments must be an array of strings.");
            }

            arguments = new List<string>(argsElement.GetArrayLength());
            foreach (var entry in argsElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String)
                {
                    throw Invalid($"steps[{index}].arguments must contain only strings.");
                }

                arguments.Add(entry.GetString() ?? string.Empty);
            }
        }

        Dictionary<string, string>? environment = null;
        if (step.TryGetProperty("environment", out var envElement))
        {
            if (envElement.ValueKind != JsonValueKind.Object)
            {
                throw Invalid($"steps[{index}].environment must be a JSON object.");
            }

            var envContext = $"steps[{index}].environment";
            environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in envElement.EnumerateObject())
            {
                LaunchEnvironment.ValidateKey(property.Name, envContext);
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw Invalid($"{envContext}['{property.Name}'] must be a string.");
                }

                LaunchEnvironment.AddUniqueEntry(environment, property.Name, property.Value.GetString()!, envContext);
            }
        }

        var noBuild = false;
        if (step.TryGetProperty("noBuild", out var noBuildElement))
        {
            if (noBuildElement.ValueKind != JsonValueKind.True && noBuildElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].noBuild must be a boolean.");
            }

            noBuild = noBuildElement.GetBoolean();
        }

        int? initialWindowWidth = TryReadPositiveOptionalInt(step, "initialWindowWidth", index);
        int? initialWindowHeight = TryReadPositiveOptionalInt(step, "initialWindowHeight", index);
        int? initialWindowX = TryReadOptionalInt(step, "initialWindowX", index);
        int? initialWindowY = TryReadOptionalInt(step, "initialWindowY", index);

        if ((initialWindowWidth is null) != (initialWindowHeight is null))
        {
            throw Invalid($"steps[{index}] launch requires both 'initialWindowWidth' and 'initialWindowHeight' when setting initial window size.");
        }

        if ((initialWindowX is null) != (initialWindowY is null))
        {
            throw Invalid($"steps[{index}] launch requires both 'initialWindowX' and 'initialWindowY' when setting initial window position.");
        }

        var gracefulShutdown = true;
        if (step.TryGetProperty("gracefulShutdown", out var gracefulElement))
        {
            if (gracefulElement.ValueKind != JsonValueKind.True && gracefulElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].gracefulShutdown must be a boolean.");
            }

            gracefulShutdown = gracefulElement.GetBoolean();
        }

        TimeSpan? shutdownTimeout = null;
        if (step.TryGetProperty("shutdownTimeoutSeconds", out var shutdownTimeoutElement))
        {
            if (shutdownTimeoutElement.ValueKind != JsonValueKind.Number || !shutdownTimeoutElement.TryGetDouble(out var shutdownSeconds))
            {
                throw Invalid($"steps[{index}].shutdownTimeoutSeconds must be a finite non-negative number.");
            }

            if (!double.IsFinite(shutdownSeconds) || shutdownSeconds < 0)
            {
                throw Invalid($"steps[{index}].shutdownTimeoutSeconds must be a finite non-negative number.");
            }

            try
            {
                shutdownTimeout = TimeSpan.FromSeconds(shutdownSeconds);
            }
            catch (OverflowException)
            {
                throw Invalid($"steps[{index}].shutdownTimeoutSeconds is out of range.");
            }

            if (shutdownTimeout < TimeSpan.Zero || shutdownTimeout > AgentConnection.MaxTimeout)
            {
                throw Invalid($"steps[{index}].shutdownTimeoutSeconds is out of range.");
            }
        }

        return new LaunchOperation(
            appPath,
            configuration,
            timeout,
            workingDirectory,
            arguments,
            noBuild,
            initialWindowWidth,
            initialWindowHeight,
            initialWindowX,
            initialWindowY,
            environment,
            gracefulShutdown,
            shutdownTimeout
        );
    }

    private static int? TryReadOptionalInt(JsonElement step, string propertyName, int index)
    {
        if (!step.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            throw Invalid($"steps[{index}].{propertyName} must be an integer.");
        }

        return value;
    }

    private static int? TryReadPositiveOptionalInt(JsonElement step, string propertyName, int index) =>
        TryReadPositiveOptionalInt(step, propertyName, $"steps[{index}]");

    private static int? TryReadPositiveOptionalInt(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            throw Invalid($"{context}.{propertyName} must be an integer.");
        }

        if (value <= 0)
        {
            throw Invalid($"{context}.{propertyName} must be positive.");
        }

        return value;
    }

    private static InvokeOperation CompileInvoke(JsonElement step, int index) => new(RequireTarget(step, index));

    private static RightClickOperation CompileRightClick(JsonElement step, int index) => new(RequireTarget(step, index));

    private static DoubleClickOperation CompileDoubleClick(JsonElement step, int index) => new(RequireTarget(step, index));

    private static HoverOperation CompileHover(JsonElement step, int index) => new(RequireTarget(step, index));

    private static DragOperation CompileDrag(JsonElement step, int index)
    {
        var from = RequireTarget(step, index);
        var to = RequireSide(step, index, "toAutomationId", "to", required: false);
        var (button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, toOffsetY) = ReadDragFields(step, index);
        return new DragOperation(from, to, button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, toOffsetY);
    }

    private static ClickAtOperation CompileClickAt(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ClickAtOperation(automationId, RequireFiniteNumber(step, "offsetX", index), RequireFiniteNumber(step, "offsetY", index));
    }

    private static WheelOperation CompileWheel(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new WheelOperation(automationId, RequireInt(step, "delta", index));
    }

    private static MoveHumanOperation CompileMoveHuman(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var durationMs = RequireNonNegativeInt(step, "durationMs", index);
        var offsetX = TryReadFiniteDouble(step, "offsetX", index) ?? 0;
        var offsetY = TryReadFiniteDouble(step, "offsetY", index) ?? 0;
        var steps = TryReadPositiveOptionalInt(step, "steps", index);
        var easing = TryReadEasing(step, index);
        var curvature = TryReadFiniteDouble(step, "curvature", index) ?? 0;
        return new MoveHumanOperation(target, durationMs, offsetX, offsetY, steps, easing, curvature);
    }

    private static ClickHumanOperation CompileClickHuman(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var durationMs = RequireNonNegativeInt(step, "durationMs", index);
        string? button = null;
        if (step.TryGetProperty("button", out var buttonEl))
        {
            if (buttonEl.ValueKind != JsonValueKind.String || !MouseButtons.IsValid(buttonEl.GetString()))
            {
                throw Invalid($"steps[{index}].button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'.");
            }

            button = buttonEl.GetString();
        }

        var pressMs = TryReadNonNegativeOptionalInt(step, "pressMs", index);
        var offsetX = TryReadFiniteDouble(step, "offsetX", index) ?? 0;
        var offsetY = TryReadFiniteDouble(step, "offsetY", index) ?? 0;
        var steps = TryReadPositiveOptionalInt(step, "steps", index);
        var easing = TryReadEasing(step, index);
        var curvature = TryReadFiniteDouble(step, "curvature", index) ?? 0;
        return new ClickHumanOperation(target, durationMs, button, pressMs, offsetX, offsetY, steps, easing, curvature);
    }

    private static DoubleClickHumanOperation CompileDoubleClickHuman(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var durationMs = RequireNonNegativeInt(step, "durationMs", index);
        var pressMs = TryReadNonNegativeOptionalInt(step, "pressMs", index);
        var intervalMs = TryReadNonNegativeOptionalInt(step, "intervalMs", index);
        var offsetX = TryReadFiniteDouble(step, "offsetX", index) ?? 0;
        var offsetY = TryReadFiniteDouble(step, "offsetY", index) ?? 0;
        var steps = TryReadPositiveOptionalInt(step, "steps", index);
        var easing = TryReadEasing(step, index);
        var curvature = TryReadFiniteDouble(step, "curvature", index) ?? 0;
        return new DoubleClickHumanOperation(target, durationMs, pressMs, intervalMs, offsetX, offsetY, steps, easing, curvature);
    }

    private static DragHumanOperation CompileDragHuman(JsonElement step, int index)
    {
        var from = RequireTarget(step, index);
        var to = RequireSide(step, index, "toAutomationId", "to", required: false);
        var durationMs = RequireNonNegativeInt(step, "durationMs", index);
        var moveDurationMs = TryReadNonNegativeOptionalInt(step, "moveDurationMs", index) ?? 0;
        var holdMs = TryReadNonNegativeOptionalInt(step, "holdMs", index);
        var steps = TryReadPositiveOptionalInt(step, "steps", index);
        var easing = TryReadEasing(step, index);
        var curvature = TryReadFiniteDouble(step, "curvature", index) ?? 0;
        var (button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, toOffsetY) = ReadDragFields(step, index);
        return new DragHumanOperation(
            from,
            to,
            durationMs,
            moveDurationMs,
            holdMs,
            steps,
            easing,
            curvature,
            button,
            modifiers,
            origin,
            fromOffsetX,
            fromOffsetY,
            toOffsetX,
            toOffsetY
        );
    }

    private static (
        string? Button,
        IReadOnlyList<string>? Modifiers,
        string? Origin,
        double? FromOffsetX,
        double? FromOffsetY,
        double? ToOffsetX,
        double? ToOffsetY
    ) ReadDragFields(JsonElement step, int index)
    {
        string? button = null;
        if (step.TryGetProperty("button", out var buttonEl))
        {
            if (buttonEl.ValueKind != JsonValueKind.String || !MouseButtons.IsValid(buttonEl.GetString()))
            {
                throw Invalid($"steps[{index}].button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'.");
            }

            button = buttonEl.GetString();
        }

        IReadOnlyList<string>? modifiers = null;
        if (step.TryGetProperty("modifiers", out var modifiersEl))
        {
            if (modifiersEl.ValueKind != JsonValueKind.Array)
            {
                throw Invalid($"steps[{index}].modifiers must be an array of strings.");
            }

            var rawList = new List<string>();
            var itemIndex = 0;
            foreach (var item in modifiersEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    throw Invalid($"steps[{index}].modifiers[{itemIndex}] must be a string.");
                }

                rawList.Add(item.GetString() ?? string.Empty);
                itemIndex++;
            }

            try
            {
                var normalized = KeyChordParser.NormalizeModifiers(rawList);
                modifiers = normalized.Count == 0 ? null : normalized;
            }
            catch (ArgumentException ex)
            {
                throw Invalid($"steps[{index}].modifiers: {ex.Message}");
            }
        }

        string? origin = null;
        if (step.TryGetProperty("origin", out var originEl))
        {
            if (originEl.ValueKind != JsonValueKind.String || !DragPointOrigins.IsValid(originEl.GetString()))
            {
                throw Invalid(
                    $"steps[{index}].origin must be '{DragPointOrigins.Center}', '{DragPointOrigins.TopLeft}', or '{DragPointOrigins.Ratio}'."
                );
            }

            origin = originEl.GetString();
        }

        var fromOffsetX = TryReadFiniteDouble(step, "fromOffsetX", index);
        var fromOffsetY = TryReadFiniteDouble(step, "fromOffsetY", index);
        var toOffsetX = TryReadFiniteDouble(step, "toOffsetX", index);
        var toOffsetY = TryReadFiniteDouble(step, "toOffsetY", index);

        try
        {
            _ = new DragOptions
            {
                Button = button ?? MouseButtons.Left,
                Modifiers = modifiers,
                Origin = origin ?? DragPointOrigins.Center,
                FromOffsetX = fromOffsetX,
                FromOffsetY = fromOffsetY,
                ToOffsetX = toOffsetX,
                ToOffsetY = toOffsetY,
            }.ValidateAndNormalize();
        }
        catch (ArgumentException ex)
        {
            throw Invalid($"steps[{index}]: {ex.Message}");
        }

        return (button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, toOffsetY);
    }

    private static WheelHumanOperation CompileWheelHuman(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var delta = RequireInt(step, "delta", index);
        var steps = RequireInt(step, "steps", index);
        if (steps <= 0)
        {
            throw Invalid($"steps[{index}].steps must be a positive integer.");
        }

        var intervalMs = RequireNonNegativeInt(step, "intervalMs", index);
        var moveDurationMs = TryReadNonNegativeOptionalInt(step, "moveDurationMs", index) ?? 0;
        return new WheelHumanOperation(target, delta, steps, intervalMs, moveDurationMs);
    }

    private static WaitForStableOperation CompileWaitForStable(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var stableFrames = TryReadOptionalInt(step, "stableFrames", index);
        if (stableFrames is < 2)
        {
            throw Invalid($"steps[{index}].stableFrames must be an integer >= 2.");
        }

        var frameIntervalMs = TryReadNonNegativeOptionalInt(step, "frameIntervalMs", index);
        var timeoutMs = TryReadPositiveOptionalInt(step, "timeoutMs", index);
        var checkOcclusion = false;
        if (step.TryGetProperty("checkOcclusion", out var checkElement))
        {
            if (checkElement.ValueKind != JsonValueKind.True && checkElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].checkOcclusion must be a boolean.");
            }

            checkOcclusion = checkElement.GetBoolean();
        }

        var tolerance = TryReadFiniteDouble(step, "tolerance", index);
        if (tolerance is < 0)
        {
            throw Invalid($"steps[{index}].tolerance must be non-negative.");
        }

        return new WaitForStableOperation(target, stableFrames, frameIntervalMs, timeoutMs, checkOcclusion, tolerance);
    }

    private static int? TryReadNonNegativeOptionalInt(JsonElement step, string propertyName, int index)
    {
        var value = TryReadOptionalInt(step, propertyName, index);
        if (value is < 0)
        {
            throw Invalid($"steps[{index}].{propertyName} must be a non-negative integer.");
        }

        return value;
    }

    private static HighlightOperation CompileHighlight(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var durationMs = TryReadNonNegativeOptionalInt(step, "durationMs", index);
        string? label = null;
        if (step.TryGetProperty("label", out var labelElement))
        {
            if (labelElement.ValueKind != JsonValueKind.String)
            {
                throw Invalid($"steps[{index}].label must be a string.");
            }

            label = labelElement.GetString();
        }

        string? color = null;
        if (step.TryGetProperty("color", out var colorElement))
        {
            if (colorElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(colorElement.GetString()))
            {
                throw Invalid($"steps[{index}].color must be a non-empty string.");
            }

            color = colorElement.GetString();
        }

        return new HighlightOperation(target, durationMs, label, color);
    }

    private static DropFilesOperation CompileDropFiles(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        if (
            !step.TryGetProperty("paths", out var pathsElement)
            || pathsElement.ValueKind != JsonValueKind.Array
            || pathsElement.GetArrayLength() == 0
        )
        {
            throw Invalid($"steps[{index}].paths must be a non-empty array of strings.");
        }

        var paths = new List<string>(pathsElement.GetArrayLength());
        for (var i = 0; i < pathsElement.GetArrayLength(); i++)
        {
            var entry = pathsElement[i];
            if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString()))
            {
                throw Invalid($"steps[{index}].paths[{i}] must be a non-empty string.");
            }

            paths.Add(entry.GetString()!);
        }

        return new DropFilesOperation(target, paths);
    }

    private static double? TryReadFiniteDouble(JsonElement step, string propertyName, int index)
    {
        if (!step.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out var value) || !double.IsFinite(value))
        {
            throw Invalid($"steps[{index}].{propertyName} must be a finite number.");
        }

        return value;
    }

    private static string? TryReadEasing(JsonElement step, int index)
    {
        if (!step.TryGetProperty("easing", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String || element.GetString() is not (MouseEasings.EaseInOut or MouseEasings.Linear))
        {
            throw Invalid($"steps[{index}].easing must be '{MouseEasings.EaseInOut}' or '{MouseEasings.Linear}'.");
        }

        return element.GetString();
    }

    private static SetValueOperation CompileSetValue(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] setValue requires string property 'value'.");
        }

        return new SetValueOperation(automationId, valueElement.GetString() ?? string.Empty, TryReadOptionalBoolean(step, "redact", index));
    }

    private static ToggleOperation CompileToggle(JsonElement step, int index) => new(RequireTarget(step, index));

    private static SendKeysOperation CompileSendKeys(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] sendKeys requires string property 'text'.");
        }

        return new SendKeysOperation(automationId, textElement.GetString() ?? string.Empty, TryReadOptionalBoolean(step, "redact", index));
    }

    private static TypeHumanOperation CompileTypeHuman(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] typeHuman requires string property 'text'.");
        }

        if (
            !step.TryGetProperty("delayMs", out var delayElement)
            || delayElement.ValueKind != JsonValueKind.Number
            || !delayElement.TryGetInt32(out var delayMs)
            || delayMs < 0
        )
        {
            throw Invalid($"steps[{index}] typeHuman requires non-negative integer property 'delayMs'.");
        }

        return new TypeHumanOperation(automationId, textElement.GetString() ?? string.Empty, delayMs, TryReadOptionalBoolean(step, "redact", index));
    }

    private static PasteOperation CompilePaste(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        if (!step.TryGetProperty("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] paste requires string property 'text'.");
        }

        return new PasteOperation(
            target,
            textElement.GetString() ?? string.Empty,
            TryReadOptionalBoolean(step, "restoreClipboard", index, defaultValue: true),
            TryReadOptionalBoolean(step, "redact", index)
        );
    }

    private static PressKeysOperation CompilePressKeys(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var keys = RequireNonEmptyString(step, "keys", index);
        try
        {
            _ = KeyChordParser.Parse(keys);
        }
        catch (ArgumentException ex)
        {
            throw Invalid($"steps[{index}] pressKeys has invalid keys: {ex.Message}");
        }

        return new PressKeysOperation(automationId, keys);
    }

    private static ScreenshotOperation CompileScreenshot(JsonElement step, int index)
    {
        var path = RequireNonEmptyString(step, "path", index);
        var target = RequireSide(step, index, "automationId", "target", required: false);

        int? paddingPx = null;
        if (step.TryGetProperty("paddingPx", out var paddingElement))
        {
            if (paddingElement.ValueKind != JsonValueKind.Number || !paddingElement.TryGetInt32(out var parsedPadding) || parsedPadding < 0)
            {
                throw Invalid($"steps[{index}] screenshot.paddingPx must be a non-negative integer.");
            }

            paddingPx = parsedPadding;
        }

        string? background = null;
        if (step.TryGetProperty("background", out var bgElement))
        {
            if (
                bgElement.ValueKind != JsonValueKind.String
                || !Graft.Protocol.Messages.ScreenshotBackground.TryNormalize(bgElement.GetString(), out background)
            )
            {
                throw Invalid($"steps[{index}] screenshot.background must be 'transparent', 'theme', or 'white'.");
            }

            if (background is null)
            {
                throw Invalid($"steps[{index}] screenshot.background must be 'transparent', 'theme', or 'white'.");
            }
        }

        string? format = null;
        if (step.TryGetProperty("format", out var formatElement))
        {
            if (
                formatElement.ValueKind != JsonValueKind.String
                || !ScreenshotOutputFormat.TryNormalize(formatElement.GetString(), out format)
                || format is null
            )
            {
                throw Invalid($"steps[{index}] screenshot.format must be 'png', 'svg', or 'bakedPng'.");
            }
        }

        string? sidecarPath = null;
        if (step.TryGetProperty("sidecarPath", out _))
        {
            sidecarPath = RequireNonEmptyString(step, "sidecarPath", index);
        }

        IReadOnlyList<ScreenshotAnnotationSpec>? annotations = null;
        if (step.TryGetProperty("annotations", out var annotationsElement))
        {
            if (annotationsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid($"steps[{index}] screenshot.annotations must be an array.");
            }

            var list = new List<ScreenshotAnnotationSpec>(annotationsElement.GetArrayLength());
            var entryIndex = 0;
            foreach (var entry in annotationsElement.EnumerateArray())
            {
                list.Add(CompileScreenshotAnnotation(entry, index, entryIndex));
                entryIndex++;
            }

            annotations = list;
        }

        var theme = TryCompileScreenshotTheme(step, $"steps[{index}].theme");
        var dpi = TryReadOptionalDpi(step, "screenshot", index);

        string? layoutMode = null;
        if (step.TryGetProperty("layoutMode", out var layoutModeElement))
        {
            if (
                layoutModeElement.ValueKind != JsonValueKind.String
                || !ScreenshotLayoutModes.TryNormalize(layoutModeElement.GetString(), out layoutMode)
                || layoutMode is null
            )
            {
                throw Invalid(
                    $"steps[{index}] screenshot.layoutMode must be '{ScreenshotLayoutModes.Strict}' or '{ScreenshotLayoutModes.BestEffort}'."
                );
            }
        }

        bool? autoObstacles = null;
        if (step.TryGetProperty("autoObstacles", out var autoObstaclesElement))
        {
            if (autoObstaclesElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw Invalid($"steps[{index}] screenshot.autoObstacles must be a boolean.");
            }

            autoObstacles = autoObstaclesElement.GetBoolean();
        }

        IReadOnlyList<ScreenshotAvoidSpec>? avoid = null;
        if (step.TryGetProperty("avoid", out var avoidElement))
        {
            if (avoidElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid($"steps[{index}] screenshot.avoid must be an array.");
            }

            var avoidList = new List<ScreenshotAvoidSpec>(avoidElement.GetArrayLength());
            var entryIndex = 0;
            foreach (var entry in avoidElement.EnumerateArray())
            {
                avoidList.Add(CompileScreenshotAvoid(entry, index, entryIndex));
                entryIndex++;
            }

            avoid = avoidList;
        }

        ScreenshotCropSpec? crop = null;
        if (step.TryGetProperty("crop", out var cropElement))
        {
            crop = ParseCropElement(cropElement, $"steps[{index}] screenshot.crop");
        }

        CanvasPadding? canvasPadding = null;
        if (step.TryGetProperty("canvasPadding", out var canvasPaddingElement))
        {
            canvasPadding = ParseCanvasPaddingElement(canvasPaddingElement, $"steps[{index}] screenshot.canvasPadding");
        }

        string? canvasBackground = null;
        if (step.TryGetProperty("canvasBackground", out var canvasBgElement))
        {
            if (canvasBgElement.ValueKind != JsonValueKind.String)
            {
                throw Invalid($"steps[{index}] screenshot.canvasBackground must be a valid CSS color string.");
            }

            canvasBackground = ParseCanvasBackgroundString(canvasBgElement.GetString(), $"steps[{index}] screenshot.canvasBackground");
        }

        if (annotations is { Count: > 0 } && (format is null || string.Equals(format, ScreenshotOutputFormat.Png, StringComparison.Ordinal)))
        {
            throw Invalid($"steps[{index}] screenshot annotations cannot be rendered when format is 'png'. Use format 'svg' or 'bakedPng'.");
        }

        if (crop?.Kind == ScreenshotCropKind.Annotations && annotations is not { Count: > 0 })
        {
            throw Invalid($"steps[{index}] screenshot.crop mode 'annotations' requires at least one entry in 'annotations'.");
        }

        return new ScreenshotOperation(path, target, paddingPx, background, format, sidecarPath, annotations, dpi)
        {
            LayoutMode = layoutMode,
            AutoObstacles = autoObstacles,
            Avoid = avoid,
            Theme = theme,
            Crop = crop,
            CanvasPadding = canvasPadding,
            CanvasBackground = canvasBackground,
        };
    }

    private static ScreenshotAvoidSpec CompileScreenshotAvoid(JsonElement entry, int stepIndex, int entryIndex)
    {
        var context = $"steps[{stepIndex}].avoid[{entryIndex}]";
        if (entry.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        var hasRectProp = false;
        var hasSelectorProp = false;
        foreach (var property in entry.EnumerateObject())
        {
            switch (property.Name)
            {
                case "x" or "y" or "width" or "height":
                    hasRectProp = true;
                    break;
                case "automationId" or "name" or "controlType" or "nearAutomationId" or "nth":
                    hasSelectorProp = true;
                    break;
                default:
                    throw Invalid($"{context} has unknown property '{property.Name}'.");
            }
        }

        if (hasRectProp && hasSelectorProp)
        {
            throw Invalid($"{context} must be either a selector object or a pixel rectangle, not both.");
        }

        if (!hasRectProp && !hasSelectorProp)
        {
            throw Invalid(
                $"{context} must specify either a selector (automationId, name, controlType, or nearAutomationId) or a pixel rectangle (x, y, width, height)."
            );
        }

        if (hasRectProp)
        {
            var x = RequireMaskRegionInt(entry, "x", context, minimum: 0);
            var y = RequireMaskRegionInt(entry, "y", context, minimum: 0);
            var width = RequireMaskRegionInt(entry, "width", context, minimum: 1);
            var height = RequireMaskRegionInt(entry, "height", context, minimum: 1);
            return ScreenshotAvoidSpec.FromRect(new ScreenshotRect(x, y, width, height));
        }

        var selector = ParseTargetObject(entry, context, allowFilters: false, depth: 0);
        return ScreenshotAvoidSpec.FromTarget(selector);
    }

    private static int RequireIntWithMinimum(JsonElement entry, string propertyName, string context, int minimum)
    {
        if (
            !entry.TryGetProperty(propertyName, out var element)
            || element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt32(out var value)
            || value < minimum
        )
        {
            throw Invalid($"{context}.{propertyName} must be an integer >= {minimum}.");
        }

        return value;
    }

    private static int TryReadOptionalNonNegativeInt(JsonElement entry, string propertyName, string context)
    {
        if (!entry.TryGetProperty(propertyName, out var element))
        {
            return 0;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value) || value < 0)
        {
            throw Invalid($"{context}.{propertyName} must be a non-negative integer.");
        }

        return value;
    }

    private static ExpectScreenshotOperation CompileExpectScreenshot(JsonElement step, int index)
    {
        var baselinePath = RequireNonEmptyString(step, "baselinePath", index);
        var target = RequireSide(step, index, "automationId", "target", required: false);

        var channelTolerance = TryReadOptionalInt(step, "channelTolerance", index) ?? 0;
        if (channelTolerance is < 0 or > 255)
        {
            throw Invalid($"steps[{index}] expectScreenshot.channelTolerance must be an integer between 0 and 255.");
        }

        var maxDiffPixelRatio = TryReadFiniteDouble(step, "maxDiffPixelRatio", index);
        if (maxDiffPixelRatio is < 0.0 or > 1.0)
        {
            throw Invalid($"steps[{index}] expectScreenshot.maxDiffPixelRatio must be a finite number between 0.0 and 1.0.");
        }

        var maxDiffPixels = TryReadOptionalInt(step, "maxDiffPixels", index);
        if (maxDiffPixels is < 0)
        {
            throw Invalid($"steps[{index}] expectScreenshot.maxDiffPixels must be a non-negative integer.");
        }

        IReadOnlyList<ScreenshotMaskRegion>? maskRegions = null;
        if (step.TryGetProperty("maskRegions", out var maskRegionsElement))
        {
            if (maskRegionsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid($"steps[{index}] expectScreenshot.maskRegions must be an array.");
            }

            var list = new List<ScreenshotMaskRegion>(maskRegionsElement.GetArrayLength());
            var entryIndex = 0;
            foreach (var entry in maskRegionsElement.EnumerateArray())
            {
                list.Add(CompileScreenshotMaskRegion(entry, index, entryIndex));
                entryIndex++;
            }

            maskRegions = list;
        }

        var updateBaseline = TryReadOptionalBoolean(step, "updateBaseline", index);

        string? diffOutputDir = null;
        if (step.TryGetProperty("diffOutputDir", out _))
        {
            diffOutputDir = RequireNonEmptyString(step, "diffOutputDir", index);
        }

        int? paddingPx = null;
        if (step.TryGetProperty("paddingPx", out var paddingElement))
        {
            if (paddingElement.ValueKind != JsonValueKind.Number || !paddingElement.TryGetInt32(out var parsedPadding) || parsedPadding < 0)
            {
                throw Invalid($"steps[{index}] expectScreenshot.paddingPx must be a non-negative integer.");
            }

            paddingPx = parsedPadding;
        }

        string? background = null;
        if (step.TryGetProperty("background", out var bgElement))
        {
            if (
                bgElement.ValueKind != JsonValueKind.String
                || !Graft.Protocol.Messages.ScreenshotBackground.TryNormalize(bgElement.GetString(), out background)
                || background is null
            )
            {
                throw Invalid($"steps[{index}] expectScreenshot.background must be 'transparent', 'theme', or 'white'.");
            }
        }

        var dpi = TryReadOptionalDpi(step, "expectScreenshot", index);
        return new ExpectScreenshotOperation(
            baselinePath,
            target,
            channelTolerance,
            maxDiffPixelRatio,
            maxDiffPixels,
            maskRegions,
            updateBaseline,
            diffOutputDir,
            paddingPx,
            background,
            dpi
        );
    }

    private static double? TryReadOptionalDpi(JsonElement step, string actionName, int index)
    {
        var dpi = TryReadFiniteDouble(step, "dpi", index);
        if (!ScreenshotDpi.IsValid(dpi))
        {
            throw Invalid(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"steps[{index}] {actionName}.dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}."
                )
            );
        }

        return dpi;
    }

    private static ScreenshotMaskRegion CompileScreenshotMaskRegion(JsonElement entry, int stepIndex, int entryIndex)
    {
        var context = $"steps[{stepIndex}].maskRegions[{entryIndex}]";
        if (entry.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        EnsureAllowedProperties(entry, Props("x", "y", "width", "height"), context);
        var x = RequireMaskRegionInt(entry, "x", context, minimum: 0);
        var y = RequireMaskRegionInt(entry, "y", context, minimum: 0);
        var width = RequireMaskRegionInt(entry, "width", context, minimum: 1);
        var height = RequireMaskRegionInt(entry, "height", context, minimum: 1);
        return new ScreenshotMaskRegion(x, y, width, height);
    }

    private static int RequireMaskRegionInt(JsonElement entry, string propertyName, string context, int minimum)
    {
        if (
            !entry.TryGetProperty(propertyName, out var element)
            || element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt32(out var value)
            || value < minimum
        )
        {
            throw Invalid($"{context}.{propertyName} must be an integer >= {minimum}.");
        }

        return value;
    }

    private static ScreenshotAnnotationSpec CompileScreenshotAnnotation(JsonElement entry, int stepIndex, int entryIndex)
    {
        var context = $"steps[{stepIndex}].annotations[{entryIndex}]";
        if (entry.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        if (!entry.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{context} requires string property 'type'.");
        }

        var type = typeElement.GetString()!;
        switch (type)
        {
            case "highlight":
            {
                EnsureAllowedProperties(
                    entry,
                    Props("type", "automationId", "target", "targets", "rect", "spotlight", "borderPlacement", "borderOffsetPx", "style"),
                    context
                );
                var (target, targets, rect) = RequireAnnotationTargetSlot(entry, context, "automationId", "target", "targets", "rect");
                var spotlight = false;
                if (entry.TryGetProperty("spotlight", out var spotlightEl))
                {
                    if (spotlightEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        throw Invalid($"{context}.spotlight must be a boolean.");
                    }

                    spotlight = spotlightEl.GetBoolean();
                }

                string? borderPlacement = null;
                if (entry.TryGetProperty("borderPlacement", out var borderPlacementEl))
                {
                    if (borderPlacementEl.ValueKind != JsonValueKind.String)
                    {
                        throw Invalid($"{context}.borderPlacement must be a string.");
                    }

                    borderPlacement = borderPlacementEl.GetString();
                    if (borderPlacement is not ("center" or "inside" or "outside"))
                    {
                        throw Invalid($"{context}.borderPlacement must be 'center', 'inside', or 'outside'.");
                    }
                }

                double? borderOffsetPx = null;
                if (entry.TryGetProperty("borderOffsetPx", out var borderOffsetEl))
                {
                    if (
                        borderOffsetEl.ValueKind != JsonValueKind.Number
                        || !borderOffsetEl.TryGetDouble(out var parsedOffset)
                        || !double.IsFinite(parsedOffset)
                        || parsedOffset < 0.0
                    )
                    {
                        throw Invalid($"{context}.borderOffsetPx must be a finite non-negative number.");
                    }

                    borderOffsetPx = parsedOffset;
                }

                var style = TryCompileScreenshotAnnotationStyle(entry, context);
                return new ScreenshotAnnotationSpec("highlight", Target: target, Spotlight: spotlight)
                {
                    Targets = targets,
                    Rect = rect,
                    BorderPlacement = borderPlacement,
                    BorderOffsetPx = borderOffsetPx,
                    Style = style,
                };
            }

            case "callout":
            {
                EnsureAllowedProperties(
                    entry,
                    Props("type", "automationId", "target", "targets", "rect", "label", "placement", "calloutStyle", "style"),
                    context
                );
                var (target, targets, rect) = RequireAnnotationTargetSlot(entry, context, "automationId", "target", "targets", "rect");
                var label = RequireNonEmptyString(entry, "label", stepIndex);
                string? placement = null;
                if (entry.TryGetProperty("placement", out var placementEl))
                {
                    if (placementEl.ValueKind != JsonValueKind.String)
                    {
                        throw Invalid($"{context}.placement must be a string.");
                    }

                    placement = placementEl.GetString();
                    if (placement is not ("auto" or "top" or "bottom" or "left" or "right"))
                    {
                        throw Invalid($"{context}.placement must be 'auto', 'top', 'bottom', 'left', or 'right'.");
                    }
                }

                var calloutStyle = TryReadOptionalCalloutStyle(entry, $"{context}.calloutStyle");
                var style = TryCompileScreenshotAnnotationStyle(entry, context);
                return new ScreenshotAnnotationSpec("callout", Target: target, Label: label, Placement: placement)
                {
                    Targets = targets,
                    Rect = rect,
                    CalloutStyle = calloutStyle,
                    Style = style,
                };
            }

            case "badge":
            {
                EnsureAllowedProperties(entry, Props("type", "automationId", "target", "targets", "rect", "step", "label", "style"), context);
                var (target, targets, rect) = RequireAnnotationTargetSlot(entry, context, "automationId", "target", "targets", "rect");
                var hasStep = entry.TryGetProperty("step", out var stepEl);
                var hasLabel = entry.TryGetProperty("label", out var labelEl);
                if (hasStep && hasLabel)
                {
                    throw Invalid($"{context} must specify either 'step' or 'label', not both.");
                }

                if (!hasStep && !hasLabel)
                {
                    throw Invalid($"{context} requires either 'step' (positive integer) or 'label' (non-empty string).");
                }

                int? stepNumber = null;
                string? badgeLabel = null;
                if (hasStep)
                {
                    if (stepEl.ValueKind != JsonValueKind.Number || !stepEl.TryGetInt32(out var parsedStep) || parsedStep <= 0)
                    {
                        throw Invalid($"{context}.step must be a positive integer.");
                    }

                    stepNumber = parsedStep;
                }
                else
                {
                    if (labelEl.ValueKind != JsonValueKind.String)
                    {
                        throw Invalid($"{context}.label must be a string.");
                    }

                    badgeLabel = labelEl.GetString();
                }

                ScreenshotStyleValidation.ValidateBadgeStepOrLabel(stepNumber, badgeLabel, context);
                var style = TryCompileScreenshotAnnotationStyle(entry, context);
                return new ScreenshotAnnotationSpec("badge", Target: target, Label: badgeLabel, Step: stepNumber)
                {
                    Targets = targets,
                    Rect = rect,
                    Style = style,
                };
            }

            case "arrow":
            {
                EnsureAllowedProperties(
                    entry,
                    Props(
                        "type",
                        "fromAutomationId",
                        "from",
                        "fromTargets",
                        "fromRect",
                        "toAutomationId",
                        "to",
                        "toTargets",
                        "toRect",
                        "label",
                        "style"
                    ),
                    context
                );
                var (from, fromTargets, fromRect) = RequireAnnotationTargetSlot(
                    entry,
                    context,
                    "fromAutomationId",
                    "from",
                    "fromTargets",
                    "fromRect"
                );
                var (to, toTargets, toRect) = RequireAnnotationTargetSlot(entry, context, "toAutomationId", "to", "toTargets", "toRect");
                string? label = null;
                if (entry.TryGetProperty("label", out var labelEl))
                {
                    if (labelEl.ValueKind != JsonValueKind.String)
                    {
                        throw Invalid($"{context}.label must be a string.");
                    }

                    label = labelEl.GetString();
                }

                var style = TryCompileScreenshotAnnotationStyle(entry, context);
                return new ScreenshotAnnotationSpec("arrow", From: from, To: to, Label: label)
                {
                    FromTargets = fromTargets,
                    FromRect = fromRect,
                    ToTargets = toTargets,
                    ToRect = toRect,
                    Style = style,
                };
            }

            case "redact":
            {
                EnsureAllowedProperties(entry, Props("type", "automationId", "target", "targets", "rect", "mode", "style"), context);
                var (target, targets, rect) = RequireAnnotationTargetSlot(entry, context, "automationId", "target", "targets", "rect");
                string? mode = null;
                if (entry.TryGetProperty("mode", out var modeEl))
                {
                    if (modeEl.ValueKind != JsonValueKind.String)
                    {
                        throw Invalid($"{context}.mode must be a string.");
                    }

                    mode = modeEl.GetString();
                    if (mode is not ("Solid" or "Blur" or "Pixelate"))
                    {
                        throw Invalid($"{context}.mode must be 'Solid', 'Blur', or 'Pixelate'.");
                    }
                }

                var style = TryCompileScreenshotAnnotationStyle(entry, context);
                return new ScreenshotAnnotationSpec("redact", Target: target, Mode: mode)
                {
                    Targets = targets,
                    Rect = rect,
                    Style = style,
                };
            }

            default:
                throw Invalid($"{context} has unsupported annotation type '{type}'.");
        }
    }

    private static (Selector? Target, IReadOnlyList<Selector>? Targets, ScreenshotRect? Rect) RequireAnnotationTargetSlot(
        JsonElement entry,
        string context,
        string idName,
        string targetName,
        string targetsName,
        string rectName
    )
    {
        var hasId = entry.TryGetProperty(idName, out var idElement);
        var hasTarget = entry.TryGetProperty(targetName, out var targetElement);
        var hasTargets = entry.TryGetProperty(targetsName, out var targetsElement);
        var hasRect = entry.TryGetProperty(rectName, out var rectElement);

        var specifiedCount = (hasId ? 1 : 0) + (hasTarget ? 1 : 0) + (hasTargets ? 1 : 0) + (hasRect ? 1 : 0);
        if (specifiedCount == 0)
        {
            throw Invalid($"{context} requires exactly one of '{idName}', '{targetName}', '{targetsName}', or '{rectName}'.");
        }

        if (specifiedCount > 1)
        {
            throw Invalid($"{context} must set only one of '{idName}', '{targetName}', '{targetsName}', or '{rectName}'.");
        }

        if (hasId)
        {
            if (idElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idElement.GetString()))
            {
                throw Invalid($"{context}.{idName} must be a non-empty string.");
            }

            return (Selector.ByAutomationId(idElement.GetString()!), null, null);
        }

        if (hasTarget)
        {
            return (CompileWireSelector(targetElement, $"{context}.{targetName}"), null, null);
        }

        if (hasTargets)
        {
            if (targetsElement.ValueKind != JsonValueKind.Array || targetsElement.GetArrayLength() == 0)
            {
                throw Invalid($"{context}.{targetsName} must be a non-empty array of wire selectors.");
            }

            var selectors = new List<Selector>(targetsElement.GetArrayLength());
            var itemIndex = 0;
            foreach (var item in targetsElement.EnumerateArray())
            {
                selectors.Add(CompileWireSelector(item, $"{context}.{targetsName}[{itemIndex}]"));
                itemIndex++;
            }

            return (null, selectors, null);
        }

        return (null, null, CompileScreenshotRect(rectElement, $"{context}.{rectName}"));
    }

    private static Selector CompileWireSelector(JsonElement element, string context)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be an object.");
        }

        string? automationId = null;
        string? name = null;
        string? controlType = null;
        string? nearAutomationId = null;
        int? nth = null;
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "automationId":
                    automationId = RequireWireTargetString(property.Value, context, property.Name);
                    break;
                case "name":
                    name = RequireWireTargetString(property.Value, context, property.Name);
                    break;
                case "controlType":
                    controlType = RequireWireTargetString(property.Value, context, property.Name);
                    break;
                case "nearAutomationId":
                    nearAutomationId = RequireWireTargetString(property.Value, context, property.Name);
                    break;
                case "nth":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var nthValue))
                    {
                        throw Invalid($"{context}.nth must be an integer.");
                    }

                    if (nthValue < 0)
                    {
                        throw Invalid($"{context}.nth must be >= 0.");
                    }

                    nth = nthValue;
                    break;
                default:
                    throw Invalid($"{context} has unknown property '{property.Name}'.");
            }
        }

        var selector = new Selector
        {
            AutomationId = automationId,
            Name = name,
            ControlType = controlType,
            NearAutomationId = nearAutomationId,
            Nth = nth,
        };

        try
        {
            ScreenshotTargetRegistry.Validate(selector, context);
        }
        catch (ArgumentException ex)
        {
            throw Invalid($"{context}: {ex.Message}");
        }

        return selector;
    }

    private static string RequireWireTargetString(JsonElement element, string context, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
        {
            throw Invalid($"{context}.{propertyName} must be a non-empty string.");
        }

        return element.GetString()!;
    }

    private static ScreenshotRect CompileScreenshotRect(JsonElement entry, string context)
    {
        if (entry.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        EnsureAllowedProperties(entry, Props("x", "y", "width", "height"), context);
        var x = RequireMaskRegionInt(entry, "x", context, minimum: 0);
        var y = RequireMaskRegionInt(entry, "y", context, minimum: 0);
        var width = RequireMaskRegionInt(entry, "width", context, minimum: 1);
        var height = RequireMaskRegionInt(entry, "height", context, minimum: 1);
        return new ScreenshotRect(x, y, width, height);
    }

    private static ScreenshotThemeSpec? TryCompileScreenshotTheme(JsonElement step, string context)
    {
        if (!step.TryGetProperty("theme", out var themeEl))
        {
            return null;
        }

        if (themeEl.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        EnsureAllowedProperties(themeEl, AllowedScreenshotThemeProperties, context);

        var theme = new ScreenshotThemeSpec
        {
            AccentColor = TryReadOptionalStringProperty(themeEl, "accentColor", context),
            StrokeWidth = TryReadOptionalNumberProperty(themeEl, "strokeWidth", context),
            FontFamily = TryReadOptionalStringProperty(themeEl, "fontFamily", context),
            BadgeRadius = TryReadOptionalNumberProperty(themeEl, "badgeRadius", context),
            CornerRadius = TryReadOptionalNumberProperty(themeEl, "cornerRadius", context),
            SpotlightColor = TryReadOptionalStringProperty(themeEl, "spotlightColor", context),
            BadgeTextColor = TryReadOptionalStringProperty(themeEl, "badgeTextColor", context),
            CalloutBackgroundColor = TryReadOptionalStringProperty(themeEl, "calloutBackgroundColor", context),
            CalloutTextColor = TryReadOptionalStringProperty(themeEl, "calloutTextColor", context),
            RedactColor = TryReadOptionalStringProperty(themeEl, "redactColor", context),
            HighlightFillColor = TryReadOptionalStringProperty(themeEl, "highlightFillColor", context),
            CalloutStyle = TryReadOptionalCalloutStyle(themeEl, $"{context}.calloutStyle"),
            CalloutBorderColor = TryReadOptionalStringProperty(themeEl, "calloutBorderColor", context),
            CalloutFontSize = TryReadOptionalNumberProperty(themeEl, "calloutFontSize", context),
            CalloutFontWeight = TryReadOptionalFontWeight(themeEl, "calloutFontWeight", context),
            CalloutPadding = TryReadOptionalPadding(themeEl, "calloutPadding", context),
            BadgeFillColor = TryReadOptionalStringProperty(themeEl, "badgeFillColor", context),
            BadgeBorderColor = TryReadOptionalStringProperty(themeEl, "badgeBorderColor", context),
            BadgeFontSize = TryReadOptionalNumberProperty(themeEl, "badgeFontSize", context),
            BadgeFontWeight = TryReadOptionalFontWeight(themeEl, "badgeFontWeight", context),
            ArrowFontSize = TryReadOptionalNumberProperty(themeEl, "arrowFontSize", context),
            ArrowFontWeight = TryReadOptionalFontWeight(themeEl, "arrowFontWeight", context),
        };
        ScreenshotStyleValidation.ValidateTheme(theme, context);
        return theme;
    }

    private static ScreenshotAnnotationStyleSpec? TryCompileScreenshotAnnotationStyle(JsonElement entry, string entryContext)
    {
        if (!entry.TryGetProperty("style", out var styleEl))
        {
            return null;
        }

        var context = $"{entryContext}.style";
        if (styleEl.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        EnsureAllowedProperties(styleEl, AllowedScreenshotAnnotationStyleProperties, context);

        var style = new ScreenshotAnnotationStyleSpec
        {
            BorderColor = TryReadOptionalStringProperty(styleEl, "borderColor", context),
            StrokeWidth = TryReadOptionalNumberProperty(styleEl, "strokeWidth", context),
            FillColor = TryReadOptionalStringProperty(styleEl, "fillColor", context),
            TextColor = TryReadOptionalStringProperty(styleEl, "textColor", context),
            FontSize = TryReadOptionalNumberProperty(styleEl, "fontSize", context),
            FontWeight = TryReadOptionalFontWeight(styleEl, "fontWeight", context),
            Padding = TryReadOptionalPadding(styleEl, "padding", context),
            CornerRadius = TryReadOptionalNumberProperty(styleEl, "cornerRadius", context),
        };
        ScreenshotStyleValidation.ValidateStyle(style, context);
        return style;
    }

    private static string? TryReadOptionalCalloutStyle(JsonElement obj, string fieldContext)
    {
        if (!obj.TryGetProperty("calloutStyle", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{fieldContext} must be a string.");
        }

        var value = element.GetString();
        ScreenshotStyleValidation.ValidateOptionalCalloutStyle(value, fieldContext);
        return value;
    }

    private static string? TryReadOptionalFontWeight(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        var fieldContext = $"{context}.{propertyName}";
        string? raw;
        if (element.ValueKind == JsonValueKind.String)
        {
            raw = element.GetString();
        }
        else if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var numeric))
        {
            raw = numeric.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            throw Invalid($"{fieldContext} must be 'normal', 'bold', or an integer between 100 and 900.");
        }

        return ScreenshotStyleValidation.NormalizeOptionalFontWeight(raw, fieldContext);
    }

    private static ScreenshotPaddingSpec? TryReadOptionalPadding(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        var fieldContext = $"{context}.{propertyName}";
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetDouble(out var all) || !double.IsFinite(all) || all < 0)
            {
                throw Invalid($"{fieldContext} must be a finite non-negative number.");
            }

            return ScreenshotPaddingSpec.Uniform(all);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{fieldContext} must be a non-negative number or an object with top/right/bottom/left properties.");
        }

        EnsureAllowedProperties(element, Props("top", "right", "bottom", "left"), fieldContext);
        var top = TryReadOptionalNumberProperty(element, "top", fieldContext) ?? 0.0;
        var right = TryReadOptionalNumberProperty(element, "right", fieldContext) ?? 0.0;
        var bottom = TryReadOptionalNumberProperty(element, "bottom", fieldContext) ?? 0.0;
        var left = TryReadOptionalNumberProperty(element, "left", fieldContext) ?? 0.0;
        var padding = new ScreenshotPaddingSpec(top, right, bottom, left);
        ScreenshotStyleValidation.ValidateOptionalPadding(padding, fieldContext);
        return padding;
    }

    private static string? TryReadOptionalStringProperty(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{context}.{propertyName} must be a string.");
        }

        return element.GetString();
    }

    private static double? TryReadOptionalNumberProperty(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out var value) || !double.IsFinite(value))
        {
            throw Invalid($"{context}.{propertyName} must be a finite number.");
        }

        return value;
    }

    private static ScrollIntoViewOperation CompileScrollIntoView(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        int? itemIndex = null;
        if (step.TryGetProperty("index", out var indexElement))
        {
            if (indexElement.ValueKind != JsonValueKind.Number || !indexElement.TryGetInt32(out var i) || i < 0)
            {
                throw Invalid($"steps[{index}] scrollIntoView.index must be a non-negative integer.");
            }

            itemIndex = i;
        }

        return new ScrollIntoViewOperation(automationId, itemIndex);
    }

    private static SelectOperation CompileSelect(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var hasIndex = step.TryGetProperty("index", out var indexElement);
        var hasKey = step.TryGetProperty("key", out var keyElement);
        if (hasIndex == hasKey)
        {
            throw Invalid($"steps[{index}] select requires exactly one of 'index' or 'key'.");
        }

        if (hasIndex)
        {
            if (indexElement.ValueKind != JsonValueKind.Number || !indexElement.TryGetInt32(out var itemIndex) || itemIndex < 0)
            {
                throw Invalid($"steps[{index}] select.index must be a non-negative integer.");
            }

            return new SelectOperation(automationId, Index: itemIndex);
        }

        if (keyElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(keyElement.GetString()))
        {
            throw Invalid($"steps[{index}] select.key must be a non-empty string.");
        }

        return new SelectOperation(automationId, Key: keyElement.GetString());
    }

    private static SelectMenuOperation CompileSelectMenu(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var path = RequireNonEmptyString(step, "path", index);
        return new SelectMenuOperation(automationId, path);
    }

    private static SelectTreeOperation CompileSelectTree(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var path = RequireNonEmptyString(step, "path", index);
        return new SelectTreeOperation(automationId, path);
    }

    private static SelectManyOperation CompileSelectMany(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("indexes", out var indexesElement) || indexesElement.ValueKind != JsonValueKind.Array)
        {
            throw Invalid($"steps[{index}] selectMany requires array property 'indexes'.");
        }

        var indexes = new List<int>(indexesElement.GetArrayLength());
        foreach (var entry in indexesElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Number || !entry.TryGetInt32(out var itemIndex) || itemIndex < 0)
            {
                throw Invalid($"steps[{index}] selectMany.indexes must be an array of non-negative integers.");
            }

            indexes.Add(itemIndex);
        }

        return new SelectManyOperation(automationId, indexes);
    }

    private static ExpandOperation CompileExpand(JsonElement step, int index) => new(RequireTarget(step, index));

    private static CollapseOperation CompileCollapse(JsonElement step, int index) => new(RequireTarget(step, index));

    private static ExpectNameOperation CompileExpectName(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectName requires string property 'name'.");
        }

        return new ExpectNameOperation(automationId, nameElement.GetString() ?? string.Empty);
    }

    private static ExpectSelectedOperation CompileExpectSelected(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ExpectSelectedOperation(automationId, RequireBoolean(step, "selected", index));
    }

    private static ExpectExpandedOperation CompileExpectExpanded(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ExpectExpandedOperation(automationId, RequireBoolean(step, "expanded", index));
    }

    private static ExpectCheckedOperation CompileExpectChecked(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ExpectCheckedOperation(automationId, RequireBoolean(step, "checked", index));
    }

    private static ExpectEnabledOperation CompileExpectEnabled(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ExpectEnabledOperation(automationId, RequireBoolean(step, "enabled", index));
    }

    private static ExpectVisibleOperation CompileExpectVisible(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        return new ExpectVisibleOperation(automationId, RequireBoolean(step, "visible", index));
    }

    private static ExpectFocusedOperation CompileExpectFocused(JsonElement step, int index) => new(RequireTarget(step, index));

    private static ExpectNameContainsOperation CompileExpectNameContains(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("substring", out var substringElement) || substringElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectNameContains requires string property 'substring'.");
        }

        var substring = substringElement.GetString();
        if (string.IsNullOrEmpty(substring))
        {
            throw Invalid($"steps[{index}] expectNameContains 'substring' must be non-empty.");
        }

        return new ExpectNameContainsOperation(automationId, substring);
    }

    private static ExpectNameMatchesOperation CompileExpectNameMatches(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("pattern", out var patternElement) || patternElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectNameMatches requires string property 'pattern'.");
        }

        var pattern = patternElement.GetString();
        if (string.IsNullOrEmpty(pattern))
        {
            throw Invalid($"steps[{index}] expectNameMatches 'pattern' must be non-empty.");
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline, ElementQuery.NameMatchTimeout);
        }
        catch (ArgumentException ex)
        {
            throw Invalid($"steps[{index}] expectNameMatches has invalid regex pattern: {ex.Message}");
        }

        return new ExpectNameMatchesOperation(automationId, pattern);
    }

    private static ExpectValueOperation CompileExpectValue(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectValue requires string property 'value'.");
        }

        return new ExpectValueOperation(automationId, valueElement.GetString() ?? string.Empty);
    }

    private static ExpectToolTipOperation CompileExpectToolTip(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("toolTip", out var toolTipElement) || toolTipElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectToolTip requires string property 'toolTip'.");
        }

        return new ExpectToolTipOperation(automationId, toolTipElement.GetString() ?? string.Empty);
    }

    private static WaitForOperation CompileWaitFor(JsonElement step, int index) => new(RequireTarget(step, index));

    private static WaitForTransientOperation CompileWaitForTransient(JsonElement step, int index)
    {
        var target = RequireTarget(step, index);
        var appearTimeoutMs = TryReadPositiveOptionalInt(step, "appearTimeoutMs", index);
        var disappearTimeoutMs = TryReadPositiveOptionalInt(step, "disappearTimeoutMs", index);

        var expectDisappear = true;
        if (step.TryGetProperty("expectDisappear", out var expectDisappearElement))
        {
            if (expectDisappearElement.ValueKind != JsonValueKind.True && expectDisappearElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].expectDisappear must be a boolean.");
            }

            expectDisappear = expectDisappearElement.GetBoolean();
        }

        string? expectedName = null;
        if (step.TryGetProperty("expectedName", out var expectedNameElement))
        {
            if (expectedNameElement.ValueKind != JsonValueKind.String)
            {
                throw Invalid($"steps[{index}].expectedName must be a string.");
            }

            expectedName = expectedNameElement.GetString();
        }

        string? expectedNameContains = null;
        if (step.TryGetProperty("expectedNameContains", out var expectedNameContainsElement))
        {
            if (expectedNameContainsElement.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(expectedNameContainsElement.GetString()))
            {
                throw Invalid($"steps[{index}].expectedNameContains must be a non-empty string.");
            }

            expectedNameContains = expectedNameContainsElement.GetString();
        }

        return new WaitForTransientOperation(target, appearTimeoutMs, disappearTimeoutMs, expectDisappear, expectedName, expectedNameContains);
    }

    private static ExpectGoneOperation CompileExpectGone(JsonElement step, int index) => new(RequireTarget(step, index));

    private static ExpectCountOperation CompileExpectCount(JsonElement step, int index) =>
        new(RequireTarget(step, index), RequireNonNegativeInt(step, "count", index));

    private static GetCellTextOperation CompileGetCellText(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var (row, rowWhere) = RequireRowOrRowWhere(step, index, ScenarioActions.GetCellText);
        var (column, columnKey) = RequireColumnOrColumnKey(step, index, ScenarioActions.GetCellText);
        return new GetCellTextOperation(automationId, row, column, columnKey, rowWhere);
    }

    private static SetCellValueOperation CompileSetCellValue(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] {ScenarioActions.SetCellValue} requires string property 'value'.");
        }

        var (row, rowWhere) = RequireRowOrRowWhere(step, index, ScenarioActions.SetCellValue);
        var (column, columnKey) = RequireColumnOrColumnKey(step, index, ScenarioActions.SetCellValue);
        return new SetCellValueOperation(
            automationId,
            row,
            column,
            columnKey,
            valueElement.GetString() ?? string.Empty,
            TryReadOptionalBoolean(step, "redact", index),
            rowWhere
        );
    }

    private static SelectCellOperation CompileSelectCell(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var (row, rowWhere) = RequireRowOrRowWhere(step, index, ScenarioActions.SelectCell);
        var (column, columnKey) = RequireColumnOrColumnKey(step, index, ScenarioActions.SelectCell);
        return new SelectCellOperation(automationId, row, column, columnKey, rowWhere);
    }

    private static SelectRowOperation CompileSelectRow(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var columnKey = RequireNonEmptyString(step, "columnKey", index);
        if (!step.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] {ScenarioActions.SelectRow} requires string property 'value'.");
        }

        var value = valueElement.GetString() ?? string.Empty;
        var match = ReadOptionalRowMatchMode(step, value, $"steps[{index}].match", $"steps[{index}].value");
        return new SelectRowOperation(automationId, columnKey, value, match);
    }

    private static ClickColumnHeaderOperation CompileClickColumnHeader(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var columnKey = RequireNonEmptyString(step, "columnKey", index);
        return new ClickColumnHeaderOperation(automationId, columnKey);
    }

    private static AddRowOperation CompileAddRow(JsonElement step, int index) => new(RequireTarget(step, index));

    private static DeleteSelectedRowsOperation CompileDeleteSelectedRows(JsonElement step, int index) => new(RequireTarget(step, index));

    private static ExpectCellTextOperation CompileExpectCellText(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        if (!step.TryGetProperty("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] expectCellText requires string property 'text'.");
        }

        var (row, rowWhere) = RequireRowOrRowWhere(step, index, ScenarioActions.ExpectCellText);
        var (column, columnKey) = RequireColumnOrColumnKey(step, index, ScenarioActions.ExpectCellText);
        return new ExpectCellTextOperation(automationId, row, column, columnKey, textElement.GetString() ?? string.Empty, rowWhere);
    }

    private static (int? Row, DataGridRowCondition? RowWhere) RequireRowOrRowWhere(JsonElement step, int index, string action)
    {
        var hasRow = step.TryGetProperty("row", out var rowElement);
        var hasRowWhere = step.TryGetProperty("rowWhere", out var rowWhereElement);
        if (hasRow == hasRowWhere)
        {
            throw Invalid($"steps[{index}] {action} requires exactly one of 'row' or 'rowWhere'.");
        }

        if (hasRow)
        {
            if (rowElement.ValueKind != JsonValueKind.Number || !rowElement.TryGetInt32(out var rowValue) || rowValue < 0)
            {
                throw Invalid($"steps[{index}] {action}.row must be a non-negative integer.");
            }

            return (rowValue, null);
        }

        var context = $"steps[{index}].rowWhere";
        if (rowWhereElement.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be a JSON object.");
        }

        EnsureAllowedProperties(rowWhereElement, Props("columnKey", "value", "match"), context);

        if (
            !rowWhereElement.TryGetProperty("columnKey", out var columnKeyElement)
            || columnKeyElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(columnKeyElement.GetString())
        )
        {
            throw Invalid($"{context}.columnKey must be a non-empty string.");
        }

        if (!rowWhereElement.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{context} requires string property 'value'.");
        }

        var value = valueElement.GetString() ?? string.Empty;
        var match = ReadOptionalRowMatchMode(rowWhereElement, value, $"{context}.match", $"{context}.value");
        return (null, new DataGridRowCondition(columnKeyElement.GetString()!, value, match));
    }

    private static string ReadOptionalRowMatchMode(JsonElement container, string value, string matchContext, string valueContext)
    {
        var match = DataGridRowMatchModes.Exact;
        if (container.TryGetProperty("match", out var matchElement))
        {
            if (matchElement.ValueKind != JsonValueKind.String || !DataGridRowMatchModes.IsValid(matchElement.GetString()))
            {
                throw Invalid($"{matchContext} must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'.");
            }

            match = matchElement.GetString()!;
        }

        if (string.Equals(match, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && value.Length == 0)
        {
            throw Invalid($"{valueContext} must be non-empty when {matchContext} is '{DataGridRowMatchModes.Contains}'.");
        }

        return match;
    }

    private static (int? Column, string? ColumnKey) RequireColumnOrColumnKey(JsonElement step, int index, string action)
    {
        var hasColumn = step.TryGetProperty("column", out var columnElement);
        var hasKey = step.TryGetProperty("columnKey", out var columnKeyElement);
        if (hasColumn == hasKey)
        {
            throw Invalid($"steps[{index}] {action} requires exactly one of 'column' or 'columnKey'.");
        }

        if (hasColumn)
        {
            if (columnElement.ValueKind != JsonValueKind.Number || !columnElement.TryGetInt32(out var columnValue) || columnValue < 0)
            {
                throw Invalid($"steps[{index}] {action}.column must be a non-negative integer.");
            }

            return (columnValue, null);
        }

        if (columnKeyElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(columnKeyElement.GetString()))
        {
            throw Invalid($"steps[{index}] {action}.columnKey must be a non-empty string.");
        }

        return (null, columnKeyElement.GetString());
    }

    private static int RequireNonNegativeInt(JsonElement step, string propertyName, int index)
    {
        if (!step.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            throw Invalid($"steps[{index}] requires integer property '{propertyName}'.");
        }

        if (value < 0)
        {
            throw Invalid($"steps[{index}].{propertyName} must be >= 0.");
        }

        return value;
    }

    private static SwitchWindowOperation CompileSwitchWindow(JsonElement step, int index)
    {
        if (
            !step.TryGetProperty("windowId", out var windowIdElement)
            || windowIdElement.ValueKind != JsonValueKind.Number
            || !windowIdElement.TryGetInt32(out var windowId)
        )
        {
            throw Invalid($"steps[{index}] switchWindow requires integer property 'windowId'.");
        }

        return new SwitchWindowOperation(windowId);
    }

    private static ActivateWindowOperation CompileActivateWindow(JsonElement step, int index) => new(OptionalWindowId(step, index));

    private static ResizeWindowOperation CompileResizeWindow(JsonElement step, int index)
    {
        var width = RequireFiniteNumber(step, "width", index);
        var height = RequireFiniteNumber(step, "height", index);
        if (width <= 0)
        {
            throw Invalid($"steps[{index}].width must be > 0.");
        }

        if (height <= 0)
        {
            throw Invalid($"steps[{index}].height must be > 0.");
        }

        var windowId = OptionalWindowId(step, index);
        return new ResizeWindowOperation(width, height, windowId);
    }

    private static MoveWindowOperation CompileMoveWindow(JsonElement step, int index)
    {
        var left = RequireFiniteNumber(step, "left", index);
        var top = RequireFiniteNumber(step, "top", index);
        var windowId = OptionalWindowId(step, index);
        return new MoveWindowOperation(left, top, windowId);
    }

    private static SetWindowStateOperation CompileSetWindowState(JsonElement step, int index)
    {
        var state = RequireNonEmptyString(step, "state", index);
        if (!Graft.Protocol.Messages.WindowStates.IsValid(state))
        {
            throw Invalid($"steps[{index}].state must be one of: {string.Join(", ", Graft.Protocol.Messages.WindowStates.All)}.");
        }

        var windowId = OptionalWindowId(step, index);
        return new SetWindowStateOperation(state, windowId);
    }

    private static double RequireFiniteNumber(JsonElement step, string propertyName, int index)
    {
        if (
            !step.TryGetProperty(propertyName, out var element)
            || element.ValueKind != JsonValueKind.Number
            || !element.TryGetDouble(out var value)
            || !double.IsFinite(value)
        )
        {
            throw Invalid($"steps[{index}] requires finite numeric property '{propertyName}'.");
        }

        return value;
    }

    private static int? OptionalWindowId(JsonElement step, int index)
    {
        if (!step.TryGetProperty("windowId", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var windowId))
        {
            throw Invalid($"steps[{index}].windowId must be an integer.");
        }

        return windowId;
    }

    private static WaitForWindowOperation CompileWaitForWindow(JsonElement step, int index)
    {
        string? title = null;
        string? automationId = null;
        if (step.TryGetProperty("title", out _))
        {
            title = RequireNonEmptyString(step, "title", index);
        }

        if (step.TryGetProperty("automationId", out _))
        {
            automationId = RequireNonEmptyString(step, "automationId", index);
        }

        if (title is null && automationId is null)
        {
            throw Invalid($"steps[{index}] waitForWindow requires 'title' and/or 'automationId'.");
        }

        var switchTo = true;
        if (step.TryGetProperty("switchTo", out var switchElement))
        {
            if (switchElement.ValueKind != JsonValueKind.True && switchElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].switchTo must be a boolean.");
            }

            switchTo = switchElement.GetBoolean();
        }

        return new WaitForWindowOperation(title, automationId, switchTo);
    }

    private static WaitForWindowClosedOperation CompileWaitForWindowClosed(JsonElement step, int index)
    {
        string? title = null;
        string? automationId = null;
        if (step.TryGetProperty("title", out _))
        {
            title = RequireNonEmptyString(step, "title", index);
        }

        if (step.TryGetProperty("automationId", out _))
        {
            automationId = RequireNonEmptyString(step, "automationId", index);
        }

        if (title is null && automationId is null)
        {
            throw Invalid($"steps[{index}] waitForWindowClosed requires 'title' and/or 'automationId'.");
        }

        return new WaitForWindowClosedOperation(title, automationId);
    }

    private static ArmOpenFileOperation CompileArmOpenFile(JsonElement step, int index)
    {
        var hasPath = step.TryGetProperty("path", out _);
        var hasPaths = step.TryGetProperty("paths", out var pathsElement);
        if (hasPath == hasPaths)
        {
            throw Invalid($"steps[{index}] armOpenFile requires exactly one of 'path' or 'paths'.");
        }

        if (hasPaths)
        {
            if (pathsElement.ValueKind != JsonValueKind.Array || pathsElement.GetArrayLength() == 0)
            {
                throw Invalid($"steps[{index}].paths must be a non-empty array of strings.");
            }

            var paths = new List<string>(pathsElement.GetArrayLength());
            for (var i = 0; i < pathsElement.GetArrayLength(); i++)
            {
                var entry = pathsElement[i];
                if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString()))
                {
                    throw Invalid($"steps[{index}].paths[{i}] must be a non-empty string.");
                }

                paths.Add(entry.GetString()!);
            }

            return new ArmOpenFileOperation(paths[0], paths);
        }

        return new(RequireNonEmptyString(step, "path", index));
    }

    private static ArmSaveFileOperation CompileArmSaveFile(JsonElement step, int index) => new(RequireNonEmptyString(step, "path", index));

    private static ArmOpenFolderOperation CompileArmOpenFolder(JsonElement step, int index) => new(RequireNonEmptyString(step, "path", index));

    private static ArmMessageBoxOperation CompileArmMessageBox(JsonElement step, int index)
    {
        var result = RequireNonEmptyString(step, "result", index);
        if (!AllowedMessageBoxResults.Contains(result))
        {
            throw Invalid($"steps[{index}].result must be one of: None, OK, Cancel, Yes, No.");
        }

        return new ArmMessageBoxOperation(result);
    }

    private static InvokeOpeningWindowOperation CompileInvokeOpeningWindow(JsonElement step, int index)
    {
        var automationId = RequireTarget(step, index);
        var waitForNewWindow = true;
        if (step.TryGetProperty("waitForNewWindow", out var waitElement))
        {
            if (waitElement.ValueKind != JsonValueKind.True && waitElement.ValueKind != JsonValueKind.False)
            {
                throw Invalid($"steps[{index}].waitForNewWindow must be a boolean.");
            }

            waitForNewWindow = waitElement.GetBoolean();
        }

        return new InvokeOpeningWindowOperation(automationId, waitForNewWindow);
    }

    private static bool TryReadOptionalBoolean(JsonElement step, string propertyName, int index, bool defaultValue = false)
    {
        if (!step.TryGetProperty(propertyName, out var element))
        {
            return defaultValue;
        }

        if (element.ValueKind != JsonValueKind.True && element.ValueKind != JsonValueKind.False)
        {
            throw Invalid($"steps[{index}].{propertyName} must be a boolean.");
        }

        return element.GetBoolean();
    }

    private static bool RequireBoolean(JsonElement step, string propertyName, int index)
    {
        if (
            !step.TryGetProperty(propertyName, out var element)
            || (element.ValueKind != JsonValueKind.True && element.ValueKind != JsonValueKind.False)
        )
        {
            throw Invalid($"steps[{index}] requires boolean property '{propertyName}'.");
        }

        return element.GetBoolean();
    }

    private static int RequireInt(JsonElement step, string propertyName, int index)
    {
        if (!step.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var value))
        {
            throw Invalid($"steps[{index}] requires integer property '{propertyName}'.");
        }

        return value;
    }

    private static Selector RequireTarget(JsonElement step, int index) => RequireSide(step, index, "automationId", "target", required: true)!;

    private static Selector? RequireSide(JsonElement step, int index, string idName, string objectName, bool required, bool allowFilters = true)
    {
        var hasId = step.TryGetProperty(idName, out var idElement);
        var hasObject = step.TryGetProperty(objectName, out var objectElement);
        if (hasId && hasObject)
        {
            throw Invalid($"steps[{index}] sets both '{idName}' and '{objectName}'.");
        }

        if (!hasId && !hasObject)
        {
            if (required)
            {
                throw Invalid($"steps[{index}] requires '{idName}' or '{objectName}'.");
            }

            return null;
        }

        if (hasId)
        {
            if (idElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idElement.GetString()))
            {
                throw Invalid($"steps[{index}].{idName} must be a non-empty string.");
            }

            return Selector.ByAutomationId(idElement.GetString()!);
        }

        return ParseTargetObject(objectElement, $"steps[{index}].{objectName}", allowFilters, depth: 0);
    }

    private static Selector ParseTargetObject(JsonElement objectElement, string context, bool allowFilters, int depth)
    {
        if (depth > Selector.MaxNestingDepth)
        {
            throw Invalid($"{context} exceeds maximum selector nesting depth of {Selector.MaxNestingDepth}.");
        }

        if (objectElement.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"{context} must be an object.");
        }

        string? automationId = null;
        string? name = null;
        string? controlType = null;
        string? nearAutomationId = null;
        int? nth = null;
        Selector? has = null;
        string? hasText = null;
        Selector? child = null;
        Selector? descendant = null;
        foreach (var property in objectElement.EnumerateObject())
        {
            switch (property.Name)
            {
                case "automationId":
                    automationId = RequireTargetString(property.Value, context, property.Name);
                    break;
                case "name":
                    name = RequireTargetString(property.Value, context, property.Name);
                    break;
                case "controlType":
                    controlType = RequireTargetString(property.Value, context, property.Name);
                    break;
                case "nearAutomationId":
                    nearAutomationId = RequireTargetString(property.Value, context, property.Name);
                    break;
                case "nth":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var nthValue))
                    {
                        throw Invalid($"{context}.nth must be an integer.");
                    }

                    if (nthValue < 0)
                    {
                        throw Invalid($"{context}.nth must be >= 0.");
                    }

                    nth = nthValue;
                    break;
                case "has" when allowFilters:
                    has = ParseTargetObject(property.Value, $"{context}.has", allowFilters: true, depth: depth + 1);
                    break;
                case "hasText" when allowFilters:
                    hasText = RequireTargetString(property.Value, context, property.Name);
                    break;
                case "child" when allowFilters:
                    child = ParseTargetObject(property.Value, $"{context}.child", allowFilters: true, depth: depth + 1);
                    break;
                case "descendant" when allowFilters:
                    descendant = ParseTargetObject(property.Value, $"{context}.descendant", allowFilters: true, depth: depth + 1);
                    break;
                default:
                    throw Invalid($"{context} has unknown property '{property.Name}'.");
            }
        }

        if (child is not null && descendant is not null)
        {
            throw Invalid($"{context} cannot set both 'child' and 'descendant'.");
        }

        if (
            string.IsNullOrWhiteSpace(automationId)
            && string.IsNullOrWhiteSpace(name)
            && string.IsNullOrWhiteSpace(controlType)
            && string.IsNullOrWhiteSpace(nearAutomationId)
        )
        {
            throw Invalid($"{context} must set automationId, name, controlType, or nearAutomationId.");
        }

        return new Selector
        {
            AutomationId = automationId,
            Name = name,
            ControlType = controlType,
            NearAutomationId = nearAutomationId,
            Nth = nth,
            Has = has,
            HasText = hasText,
            Child = child,
            Descendant = descendant,
        };
    }

    private static string RequireTargetString(JsonElement element, string context, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
        {
            throw Invalid($"{context}.{propertyName} must be a non-empty string.");
        }

        return element.GetString()!;
    }

    private static string? TryReadOptionalNonEmptyString(JsonElement obj, string propertyName, string context)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{context} must be a string when present.");
        }

        var value = element.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Invalid($"{context} must be non-empty when present.");
        }

        return value;
    }

    private static string RequireNonEmptyString(JsonElement step, string propertyName, int index)
    {
        if (!step.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"steps[{index}] requires string property '{propertyName}'.");
        }

        var value = element.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Invalid($"steps[{index}].{propertyName} must be non-empty.");
        }

        return value;
    }

    private static HashSet<string> Props(params string[] names) => new(names, StringComparer.Ordinal);

    private static void EnsureAllowedProperties(JsonElement obj, HashSet<string> allowed, string context)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
            {
                throw Invalid($"{context} has unknown property '{property.Name}'.");
            }
        }
    }

    private static GraftException Invalid(string message) => new(GraftErrorCodes.ActionFailed, message);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            PropertyNameCaseInsensitive = false,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
