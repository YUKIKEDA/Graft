using Graft.Protocol;

namespace Graft.Core.Scenario;

/// <summary>
/// Executes a compiled <see cref="ScenarioDocument"/> via <see cref="Application.LaunchAsync"/>
/// and Fluent GetBy operations.
/// </summary>
/// <remarks>
/// Failures from Expect / Invoke / SetValue surface as <see cref="GraftException"/> with
/// <see cref="GraftException.Report"/> when Core attaches diagnostics.
/// </remarks>
public static class ScenarioRunner
{
    /// <summary>
    /// Runs all operations in order, disposing the launched session afterwards.
    /// </summary>
    /// <param name="scenario">Compiled scenario.</param>
    /// <param name="options">Optional path overrides for launch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the scenario finishes successfully.</returns>
    /// <exception cref="GraftException">Validation, launch, or step execution failed.</exception>
    public static Task RunAsync(ScenarioDocument scenario, ScenarioRunOptions? options = null, CancellationToken cancellationToken = default) =>
        RunAsync(scenario, options, Application.LaunchAsync, cancellationToken);

    internal static async Task RunAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(launcher);
        ValidateOperations(scenario.Operations);
        _ = LaunchEnvironment.ValidateAndCopy(options?.Environment, "ScenarioRunOptions.Environment");

        var holder = new SessionHolder();
        var failed = false;
        try
        {
            await ExecuteAsync(scenario.Operations, holder, launcher, options, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            var session = holder.Session;
            if (session is not null)
            {
                if (failed)
                {
                    try
                    {
                        await session.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Do not mask the primary scenario failure with a teardown error.
                    }
                }
                else
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    internal static (
        ScreenshotCaptureOptions Options,
        Dictionary<int, (string? TargetId, string? FromId, string? ToId)> TargetIds
    ) BuildScreenshotCaptureOptions(ScreenshotOperation screenshot)
    {
        var registry = new ScreenshotTargetRegistry();
        var map = new Dictionary<int, (string? TargetId, string? FromId, string? ToId)>();

        if (screenshot.Annotations is { Count: > 0 } annotations)
        {
            for (var i = 0; i < annotations.Count; i++)
            {
                var entry = annotations[i];
                if (entry is null)
                {
                    map[i] = (null, null, null);
                    continue;
                }

                var targetId = entry.Target is not null ? registry.Register(entry.Target) : null;
                var fromId = entry.From is not null ? registry.Register(entry.From) : null;
                var toId = entry.To is not null ? registry.Register(entry.To) : null;
                map[i] = (targetId, fromId, toId);
            }
        }

        var options = new ScreenshotCaptureOptions
        {
            PaddingPx = screenshot.PaddingPx,
            Background = screenshot.Background,
            Dpi = screenshot.Dpi,
            Targets = registry.Targets.Count > 0 ? registry.Targets : null,
        };
        return (options, map);
    }

    private static async Task ExecuteAsync(
        IReadOnlyList<ScenarioOperation> operations,
        SessionHolder holder,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        ScenarioRunOptions? options,
        CancellationToken cancellationToken
    )
    {
        foreach (var operation in operations)
        {
            var session = holder.Session;
            cancellationToken.ThrowIfCancellationRequested();
            switch (operation)
            {
                case GroupOperation group:
                    if (session is not null)
                    {
                        await session
                            .StepAsync(group.Name, group.Description, () => ExecuteAsync(group.Steps, holder, launcher, options, cancellationToken))
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await ExecuteAsync(group.Steps, holder, launcher, options, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case LaunchOperation launch:
                    if (session is not null)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario may contain only one launch step.");
                    }

                    holder.Session = await launcher(ToLaunchOptions(launch, options), cancellationToken).ConfigureAwait(false);
                    break;

                case InvokeOperation invoke:
                    EnsureSession(session);
                    await session!.GetBy(invoke.Target).InvokeAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case RightClickOperation rightClick:
                    EnsureSession(session);
                    await session!.GetBy(rightClick.Target).RightClickAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case DoubleClickOperation doubleClick:
                    EnsureSession(session);
                    await session!.GetBy(doubleClick.Target).DoubleClickAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case HoverOperation hover:
                    EnsureSession(session);
                    await session!.GetBy(hover.Target).HoverAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case DragOperation drag:
                    EnsureSession(session);
                    await session!.GetBy(drag.Target).DragAsync(drag.To, cancellationToken).ConfigureAwait(false);
                    break;

                case ClickAtOperation clickAt:
                    EnsureSession(session);
                    await session!.GetBy(clickAt.Target).ClickAtAsync(clickAt.OffsetX, clickAt.OffsetY, cancellationToken).ConfigureAwait(false);
                    break;

                case WheelOperation wheel:
                    EnsureSession(session);
                    await session!.GetBy(wheel.Target).WheelAsync(wheel.Delta, cancellationToken).ConfigureAwait(false);
                    break;

                case MoveHumanOperation moveHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(moveHuman.Target)
                        .MoveHumanAsync(
                            moveHuman.DurationMs,
                            new HumanMouseOptions
                            {
                                OffsetX = moveHuman.OffsetX,
                                OffsetY = moveHuman.OffsetY,
                                Steps = moveHuman.Steps,
                                Easing = moveHuman.Easing ?? MouseEasings.EaseInOut,
                                Curvature = moveHuman.Curvature,
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case ClickHumanOperation clickHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(clickHuman.Target)
                        .ClickHumanAsync(
                            clickHuman.DurationMs,
                            clickHuman.Button ?? MouseButtons.Left,
                            clickHuman.PressMs ?? 50,
                            new HumanMouseOptions
                            {
                                OffsetX = clickHuman.OffsetX,
                                OffsetY = clickHuman.OffsetY,
                                Steps = clickHuman.Steps,
                                Easing = clickHuman.Easing ?? MouseEasings.EaseInOut,
                                Curvature = clickHuman.Curvature,
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case DoubleClickHumanOperation doubleClickHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(doubleClickHuman.Target)
                        .DoubleClickHumanAsync(
                            doubleClickHuman.DurationMs,
                            doubleClickHuman.PressMs ?? 50,
                            doubleClickHuman.IntervalMs ?? 80,
                            new HumanMouseOptions
                            {
                                OffsetX = doubleClickHuman.OffsetX,
                                OffsetY = doubleClickHuman.OffsetY,
                                Steps = doubleClickHuman.Steps,
                                Easing = doubleClickHuman.Easing ?? MouseEasings.EaseInOut,
                                Curvature = doubleClickHuman.Curvature,
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case DragHumanOperation dragHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(dragHuman.Target)
                        .DragHumanAsync(
                            dragHuman.To,
                            dragHuman.DurationMs,
                            dragHuman.MoveDurationMs,
                            dragHuman.HoldMs ?? 30,
                            new HumanMouseOptions
                            {
                                Steps = dragHuman.Steps,
                                Easing = dragHuman.Easing ?? MouseEasings.EaseInOut,
                                Curvature = dragHuman.Curvature,
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case WheelHumanOperation wheelHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(wheelHuman.Target)
                        .WheelHumanAsync(wheelHuman.Delta, wheelHuman.Steps, wheelHuman.IntervalMs, wheelHuman.MoveDurationMs, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case SetValueOperation setValue:
                    EnsureSession(session);
                    await session!.GetBy(setValue.Target).SetValueAsync(setValue.Value, setValue.Redact, cancellationToken).ConfigureAwait(false);
                    break;

                case ToggleOperation toggle:
                    EnsureSession(session);
                    await session!.GetBy(toggle.Target).ToggleAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case SendKeysOperation sendKeys:
                    EnsureSession(session);
                    await session!.GetBy(sendKeys.Target).SendKeysAsync(sendKeys.Text, sendKeys.Redact, cancellationToken).ConfigureAwait(false);
                    break;

                case TypeHumanOperation typeHuman:
                    EnsureSession(session);
                    await session!
                        .GetBy(typeHuman.Target)
                        .TypeHumanAsync(typeHuman.Text, TimeSpan.FromMilliseconds(typeHuman.DelayMs), typeHuman.Redact, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case PressKeysOperation pressKeys:
                    EnsureSession(session);
                    await session!.GetBy(pressKeys.Target).PressAsync(pressKeys.Keys, cancellationToken).ConfigureAwait(false);
                    break;

                case PasteOperation paste:
                    EnsureSession(session);
                    await session!
                        .GetBy(paste.Target)
                        .PasteAsync(
                            paste.Text,
                            new PasteOptions { RestoreClipboard = paste.RestoreClipboard, Redact = paste.Redact },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case ScreenshotOperation screenshot:
                    EnsureSession(session);
                    var needsAnnotationWriter =
                        string.Equals(screenshot.Format, ScreenshotOutputFormat.Svg, StringComparison.Ordinal)
                        || string.Equals(screenshot.Format, ScreenshotOutputFormat.BakedPng, StringComparison.Ordinal)
                        || !string.IsNullOrWhiteSpace(screenshot.SidecarPath)
                        || screenshot.Annotations is { Count: > 0 };

                    if (needsAnnotationWriter && options?.AnnotationWriter is null)
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"Screenshot step requests annotated output (format='{screenshot.Format ?? ScreenshotOutputFormat.Png}'), but no IScenarioAnnotationWriter / IAnnotationRenderer is registered."
                        );
                    }

                    var (captureOptions, targetIds) = BuildScreenshotCaptureOptions(screenshot);
                    var hasCaptureOptions =
                        captureOptions.PaddingPx is not null
                        || captureOptions.Background is not null
                        || captureOptions.Dpi is not null
                        || captureOptions.Targets is { Count: > 0 };

                    var shot = screenshot.Target is { } shotTarget
                        ? (
                            hasCaptureOptions
                                ? await session!.GetBy(shotTarget).ScreenshotAsync(captureOptions, cancellationToken).ConfigureAwait(false)
                                : await session!.GetBy(shotTarget).ScreenshotAsync(cancellationToken).ConfigureAwait(false)
                        )
                        : (
                            hasCaptureOptions
                                ? await session!.ScreenshotAsync(captureOptions, cancellationToken).ConfigureAwait(false)
                                : await session!.ScreenshotAsync(cancellationToken).ConfigureAwait(false)
                        );

                    var outputPath = ResolveScreenshotPath(screenshot.Path, options);
                    if (needsAnnotationWriter)
                    {
                        var sidecarPath = string.IsNullOrWhiteSpace(screenshot.SidecarPath)
                            ? null
                            : ResolveScreenshotPath(screenshot.SidecarPath, options);
                        await options!
                            .AnnotationWriter!.WriteAsync(shot, screenshot, outputPath, sidecarPath, targetIds, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await shot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case ExpectScreenshotOperation expectScreenshot:
                    EnsureSession(session);
                    var baselinePath = ResolveScreenshotPath(expectScreenshot.BaselinePath, options);
                    var diffOutputDir = string.IsNullOrWhiteSpace(expectScreenshot.DiffOutputDir)
                        ? null
                        : ResolveScreenshotPath(expectScreenshot.DiffOutputDir, options);
                    var expectCaptureOptions =
                        expectScreenshot.PaddingPx is not null || expectScreenshot.Background is not null || expectScreenshot.Dpi is not null
                            ? new ScreenshotCaptureOptions
                            {
                                PaddingPx = expectScreenshot.PaddingPx,
                                Background = expectScreenshot.Background,
                                Dpi = expectScreenshot.Dpi,
                            }
                            : null;
                    var expectOptions = expectScreenshot.MaxDiffPixelRatio is { } maxRatio
                        ? new ScreenshotExpectOptions
                        {
                            ChannelTolerance = expectScreenshot.ChannelTolerance,
                            MaxDiffPixelRatio = maxRatio,
                            MaxDiffPixels = expectScreenshot.MaxDiffPixels,
                            MaskRegions = expectScreenshot.MaskRegions,
                            UpdateBaseline = expectScreenshot.UpdateBaseline,
                            DiffOutputDirectory = diffOutputDir,
                            CaptureOptions = expectCaptureOptions,
                        }
                        : new ScreenshotExpectOptions
                        {
                            ChannelTolerance = expectScreenshot.ChannelTolerance,
                            MaxDiffPixels = expectScreenshot.MaxDiffPixels,
                            MaskRegions = expectScreenshot.MaskRegions,
                            UpdateBaseline = expectScreenshot.UpdateBaseline,
                            DiffOutputDirectory = diffOutputDir,
                            CaptureOptions = expectCaptureOptions,
                        };
                    if (expectScreenshot.Target is { } expectShotTarget)
                    {
                        _ = await session!
                            .GetBy(expectShotTarget)
                            .ExpectScreenshotAsync(baselinePath, expectOptions, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        _ = await session!.ExpectScreenshotAsync(baselinePath, expectOptions, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case ScrollIntoViewOperation scroll:
                    EnsureSession(session);
                    if (scroll.Index is { } scrollIndex)
                    {
                        await session!.GetBy(scroll.Target).ScrollIntoViewAsync(scrollIndex, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await session!.GetBy(scroll.Target).ScrollIntoViewAsync(cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case SelectOperation select:
                    EnsureSession(session);
                    if (select.Key is not null)
                    {
                        await session!.GetBy(select.Target).SelectAsync(select.Key, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await session!.GetBy(select.Target).SelectAsync(select.Index!.Value, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case SelectManyOperation selectMany:
                    EnsureSession(session);
                    await session!.GetBy(selectMany.Target).SelectManyAsync(selectMany.Indexes, cancellationToken).ConfigureAwait(false);
                    break;

                case SelectMenuOperation selectMenu:
                    EnsureSession(session);
                    await session!.GetBy(selectMenu.Target).SelectMenuAsync(selectMenu.Path, cancellationToken).ConfigureAwait(false);
                    break;

                case SelectTreeOperation selectTree:
                    EnsureSession(session);
                    await session!.GetBy(selectTree.Target).SelectTreeAsync(selectTree.Path, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpandOperation expand:
                    EnsureSession(session);
                    await session!.GetBy(expand.Target).ExpandAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case CollapseOperation collapse:
                    EnsureSession(session);
                    await session!.GetBy(collapse.Target).CollapseAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectNameOperation expectName:
                    EnsureSession(session);
                    await session!.GetBy(expectName.Target).ExpectNameAsync(expectName.Name, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectSelectedOperation expectSelected:
                    EnsureSession(session);
                    await session!.GetBy(expectSelected.Target).ExpectSelectedAsync(expectSelected.Selected, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectExpandedOperation expectExpanded:
                    EnsureSession(session);
                    await session!.GetBy(expectExpanded.Target).ExpectExpandedAsync(expectExpanded.Expanded, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectCheckedOperation expectChecked:
                    EnsureSession(session);
                    await session!.GetBy(expectChecked.Target).ExpectCheckedAsync(expectChecked.Checked, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectEnabledOperation expectEnabled:
                    EnsureSession(session);
                    await session!.GetBy(expectEnabled.Target).ExpectEnabledAsync(expectEnabled.Enabled, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectVisibleOperation expectVisible:
                    EnsureSession(session);
                    await session!.GetBy(expectVisible.Target).ExpectVisibleAsync(expectVisible.Visible, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectFocusedOperation expectFocused:
                    EnsureSession(session);
                    await session!.GetBy(expectFocused.Target).ExpectFocusedAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectNameContainsOperation expectNameContains:
                    EnsureSession(session);
                    await session!
                        .GetBy(expectNameContains.Target)
                        .ExpectNameContainsAsync(expectNameContains.Substring, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case ExpectNameMatchesOperation expectNameMatches:
                    EnsureSession(session);
                    await session!
                        .GetBy(expectNameMatches.Target)
                        .ExpectNameMatchesAsync(expectNameMatches.Pattern, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case ExpectValueOperation expectValue:
                    EnsureSession(session);
                    await session!.GetBy(expectValue.Target).ExpectValueAsync(expectValue.Value, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectToolTipOperation expectToolTip:
                    EnsureSession(session);
                    await session!.GetBy(expectToolTip.Target).ExpectToolTipAsync(expectToolTip.ToolTip, cancellationToken).ConfigureAwait(false);
                    break;

                case WaitForOperation waitFor:
                    EnsureSession(session);
                    await session!.GetBy(waitFor.Target).WaitForAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case WaitForTransientOperation waitForTransient:
                    EnsureSession(session);
                    _ = await session!
                        .GetBy(waitForTransient.Target)
                        .WaitForTransientAsync(BuildTransientWaitOptions(waitForTransient, session!.WaitOptions), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case WaitForStableOperation waitForStable:
                    EnsureSession(session);
                    await session!
                        .GetBy(waitForStable.Target)
                        .WaitForStableAsync(
                            waitForStable.StableFrames,
                            waitForStable.FrameIntervalMs is { } fi ? TimeSpan.FromMilliseconds(fi) : null,
                            waitForStable.CheckOcclusion,
                            waitForStable.Tolerance,
                            waitForStable.TimeoutMs is { } tm ? TimeSpan.FromMilliseconds(tm) : null,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;

                case HighlightOperation highlight:
                    EnsureSession(session);
                    await session!
                        .GetBy(highlight.Target)
                        .HighlightAsync(highlight.DurationMs, highlight.Label, highlight.Color, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case ClearHighlightOperation:
                    EnsureSession(session);
                    await session!.ClearHighlightAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case DropFilesOperation dropFiles:
                    EnsureSession(session);
                    await session!.GetBy(dropFiles.Target).DropFilesAsync(dropFiles.Paths, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectGoneOperation expectGone:
                    EnsureSession(session);
                    await session!.GetBy(expectGone.Target).ExpectGoneAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectCountOperation expectCount:
                    EnsureSession(session);
                    await session!.GetBy(expectCount.Target).ExpectCountAsync(expectCount.Count, cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectNoBindingErrorsOperation:
                    EnsureSession(session);
                    await session!.ExpectNoBindingErrorsAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case GetCellTextOperation getCellText:
                    EnsureSession(session);
                    _ = getCellText.ColumnKey is null
                        ? await session!
                            .GetBy(getCellText.Target)
                            .GetCellTextAsync(getCellText.Row, getCellText.Column!.Value, cancellationToken)
                            .ConfigureAwait(false)
                        : await session!
                            .GetBy(getCellText.Target)
                            .GetCellTextAsync(getCellText.Row, getCellText.ColumnKey, cancellationToken)
                            .ConfigureAwait(false);
                    break;

                case SetCellValueOperation setCellValue:
                    EnsureSession(session);
                    if (setCellValue.ColumnKey is null)
                    {
                        await session!
                            .GetBy(setCellValue.Target)
                            .SetCellValueAsync(
                                setCellValue.Row,
                                setCellValue.Column!.Value,
                                setCellValue.Value,
                                setCellValue.Redact,
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await session!
                            .GetBy(setCellValue.Target)
                            .SetCellValueAsync(setCellValue.Row, setCellValue.ColumnKey, setCellValue.Value, setCellValue.Redact, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;

                case SelectCellOperation selectCell:
                    EnsureSession(session);
                    if (selectCell.ColumnKey is null)
                    {
                        await session!
                            .GetBy(selectCell.Target)
                            .SelectCellAsync(selectCell.Row, selectCell.Column!.Value, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await session!
                            .GetBy(selectCell.Target)
                            .SelectCellAsync(selectCell.Row, selectCell.ColumnKey, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;

                case SelectRowOperation selectRow:
                    EnsureSession(session);
                    await session!
                        .GetBy(selectRow.Target)
                        .SelectRowAsync(selectRow.ColumnKey, selectRow.Value, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case ClickColumnHeaderOperation clickColumnHeader:
                    EnsureSession(session);
                    await session!
                        .GetBy(clickColumnHeader.Target)
                        .ClickColumnHeaderAsync(clickColumnHeader.ColumnKey, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case AddRowOperation addRow:
                    EnsureSession(session);
                    await session!.GetBy(addRow.Target).AddRowAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case DeleteSelectedRowsOperation deleteSelectedRows:
                    EnsureSession(session);
                    await session!.GetBy(deleteSelectedRows.Target).DeleteSelectedRowsAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ExpectCellTextOperation expectCellText:
                    EnsureSession(session);
                    if (expectCellText.ColumnKey is null)
                    {
                        await session!
                            .GetBy(expectCellText.Target)
                            .ExpectCellTextAsync(expectCellText.Row, expectCellText.Column!.Value, expectCellText.Text, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await session!
                            .GetBy(expectCellText.Target)
                            .ExpectCellTextAsync(expectCellText.Row, expectCellText.ColumnKey, expectCellText.Text, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;

                case ArmOpenFileOperation armOpenFile:
                    EnsureSession(session);
                    if (armOpenFile.Paths is { Count: > 0 } paths)
                    {
                        await session!.ArmOpenFileAsync(paths, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await session!.ArmOpenFileAsync(armOpenFile.Path, cancellationToken).ConfigureAwait(false);
                    }

                    break;

                case ArmOpenFileCancelOperation:
                    EnsureSession(session);
                    await session!.ArmOpenFileCancelAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ArmSaveFileOperation armSaveFile:
                    EnsureSession(session);
                    await session!.ArmSaveFileAsync(armSaveFile.Path, cancellationToken).ConfigureAwait(false);
                    break;

                case ArmSaveFileCancelOperation:
                    EnsureSession(session);
                    await session!.ArmSaveFileCancelAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ArmOpenFolderOperation armOpenFolder:
                    EnsureSession(session);
                    await session!.ArmOpenFolderAsync(armOpenFolder.Path, cancellationToken).ConfigureAwait(false);
                    break;

                case ArmOpenFolderCancelOperation:
                    EnsureSession(session);
                    await session!.ArmOpenFolderCancelAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case ArmMessageBoxOperation armMessageBox:
                    EnsureSession(session);
                    await session!.ArmMessageBoxAsync(armMessageBox.Result, cancellationToken).ConfigureAwait(false);
                    break;

                case ListWindowsOperation:
                    EnsureSession(session);
                    _ = await session!.ListWindowsAsync(cancellationToken).ConfigureAwait(false);
                    break;

                case SwitchWindowOperation switchWindow:
                    EnsureSession(session);
                    await session!.SwitchToWindowAsync(switchWindow.WindowId, cancellationToken).ConfigureAwait(false);
                    break;

                case ActivateWindowOperation activateWindow:
                    EnsureSession(session);
                    await session!.ActivateWindowAsync(activateWindow.WindowId, cancellationToken).ConfigureAwait(false);
                    break;

                case ResizeWindowOperation resizeWindow:
                    EnsureSession(session);
                    await session!
                        .ResizeWindowAsync(resizeWindow.Width, resizeWindow.Height, resizeWindow.WindowId, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case MoveWindowOperation moveWindow:
                    EnsureSession(session);
                    await session!.MoveWindowAsync(moveWindow.Left, moveWindow.Top, moveWindow.WindowId, cancellationToken).ConfigureAwait(false);
                    break;

                case SetWindowStateOperation setWindowState:
                    EnsureSession(session);
                    await session!.SetWindowStateAsync(setWindowState.State, setWindowState.WindowId, cancellationToken).ConfigureAwait(false);
                    break;

                case WaitForWindowOperation waitForWindow:
                    EnsureSession(session);
                    _ = await session!
                        .WaitForWindowAsync(waitForWindow.Title, waitForWindow.AutomationId, waitForWindow.SwitchTo, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case WaitForWindowClosedOperation waitForWindowClosed:
                    EnsureSession(session);
                    await session!
                        .WaitForWindowClosedAsync(waitForWindowClosed.Title, waitForWindowClosed.AutomationId, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case InvokeOpeningWindowOperation invokeOpening:
                    EnsureSession(session);
                    _ = await session!
                        .GetBy(invokeOpening.Target)
                        .InvokeOpeningWindowAsync(invokeOpening.WaitForNewWindow, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case SetFixedTimeOperation setFixedTime:
                    EnsureSession(session);
                    await session!.SetFixedTimeAsync(setFixedTime.UtcTime, cancellationToken).ConfigureAwait(false);
                    break;

                case AdvanceTimeOperation advanceTime:
                    EnsureSession(session);
                    await session!.AdvanceTimeAsync(TimeSpan.FromMilliseconds(advanceTime.DeltaMs), cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"Unsupported Scenario operation '{operation.Action}'.");
            }
        }
    }

    private static void ValidateOperations(IReadOnlyList<ScenarioOperation> operations)
    {
        if (operations.Count == 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario has no operations to run.");
        }

        if (operations[0] is not LaunchOperation)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario must start with a launch step.");
        }

        ValidateOperationsCore(operations, allowLaunchAtZero: true);
    }

    private static void ValidateOperationsCore(IReadOnlyList<ScenarioOperation> operations, bool allowLaunchAtZero)
    {
        for (var i = 0; i < operations.Count; i++)
        {
            switch (operations[i])
            {
                case LaunchOperation when !(allowLaunchAtZero && i == 0):
                    throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario may contain only one launch step.");

                case GroupOperation group:
                    if (group.Steps.Count == 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] group requires a non-empty 'steps' array.");
                    }

                    ValidateOperationsCore(group.Steps, allowLaunchAtZero: false);
                    break;

                case LaunchOperation launch:
                    if (launch.InitialWindowWidth is <= 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] launch.initialWindowWidth must be positive.");
                    }

                    if (launch.InitialWindowHeight is <= 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] launch.initialWindowHeight must be positive.");
                    }

                    if ((launch.InitialWindowWidth is null) != (launch.InitialWindowHeight is null))
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] launch requires both 'initialWindowWidth' and 'initialWindowHeight' when setting initial window size."
                        );
                    }

                    if ((launch.InitialWindowX is null) != (launch.InitialWindowY is null))
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] launch requires both 'initialWindowX' and 'initialWindowY' when setting initial window position."
                        );
                    }

                    _ = LaunchEnvironment.ValidateAndCopy(launch.Environment, $"steps[{i}].environment");

                    if (
                        launch.ShutdownTimeout is { } shutdownTimeout
                        && (shutdownTimeout < TimeSpan.Zero || shutdownTimeout > AgentConnection.MaxTimeout)
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] launch.shutdownTimeoutSeconds must be zero or positive and at most 4294967.294 seconds."
                        );
                    }

                    break;

                case ScreenshotOperation screenshot
                    when screenshot.Annotations is { Count: > 0 }
                        && (
                            string.IsNullOrWhiteSpace(screenshot.Format)
                            || string.Equals(screenshot.Format, ScreenshotOutputFormat.Png, StringComparison.OrdinalIgnoreCase)
                        ):
                    throw new GraftException(
                        GraftErrorCodes.ActionFailed,
                        $"steps[{i}] screenshot annotations cannot be rendered when format is 'png'. Use format 'svg' or 'bakedPng'."
                    );

                case SelectOperation select when select.Key is null && select.Index is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] select requires either 'key' or 'index'.");

                case GetCellTextOperation getCellText when getCellText.ColumnKey is null && getCellText.Column is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] getCellText requires either 'columnKey' or 'column'.");

                case SetCellValueOperation setCellValue when setCellValue.ColumnKey is null && setCellValue.Column is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] setCellValue requires either 'columnKey' or 'column'.");

                case SelectCellOperation selectCell when selectCell.ColumnKey is null && selectCell.Column is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] selectCell requires either 'columnKey' or 'column'.");

                case ExpectCellTextOperation expectCellText when expectCellText.ColumnKey is null && expectCellText.Column is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] expectCellText requires either 'columnKey' or 'column'.");

                case WaitForTransientOperation waitForTransient:
                    if (waitForTransient.AppearTimeoutMs is <= 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] waitForTransient.appearTimeoutMs must be positive.");
                    }

                    if (waitForTransient.DisappearTimeoutMs is <= 0)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] waitForTransient.disappearTimeoutMs must be positive.");
                    }

                    if (waitForTransient.ExpectedNameContains is { Length: 0 })
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] waitForTransient.expectedNameContains must be non-empty when specified."
                        );
                    }

                    break;
            }
        }
    }

    private static TransientWaitOptions BuildTransientWaitOptions(WaitForTransientOperation operation, WaitOptions sessionWaitOptions)
    {
        var pollInterval = sessionWaitOptions.ResolvedPollInterval;
        Func<Graft.Protocol.Messages.TreeNode, bool>? predicate =
            operation.ExpectedName is null && operation.ExpectedNameContains is null
                ? null
                : node =>
                    (operation.ExpectedName is null || string.Equals(node.Name, operation.ExpectedName, StringComparison.Ordinal))
                    && (operation.ExpectedNameContains is null || node.Name.Contains(operation.ExpectedNameContains, StringComparison.Ordinal));

        return new TransientWaitOptions
        {
            Appear = operation.AppearTimeoutMs is { } appearMs
                ? new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(appearMs), PollInterval = pollInterval }
                : null,
            Disappear = operation.DisappearTimeoutMs is { } disappearMs
                ? new WaitOptions { ExpectTimeout = TimeSpan.FromMilliseconds(disappearMs), PollInterval = pollInterval }
                : null,
            ExpectDisappear = operation.ExpectDisappear,
            Predicate = predicate,
        };
    }

    private sealed class SessionHolder
    {
        public GraftSession? Session { get; set; }
    }

    private static string ResolveScreenshotPath(string path, ScenarioRunOptions? options)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        if (!string.IsNullOrWhiteSpace(options?.WorkingDirectory))
        {
            return Path.GetFullPath(Path.Combine(options.WorkingDirectory, path));
        }

        return Path.GetFullPath(path);
    }

    private static void EnsureSession(GraftSession? session)
    {
        if (session is null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario step requires an active session; launch must run first.");
        }
    }

    private static LaunchOptions ToLaunchOptions(LaunchOperation launch, ScenarioRunOptions? options)
    {
        var appPath = ResolveAppPath(launch.AppPath, options);
        string? workingDirectory = null;
        if (!string.IsNullOrWhiteSpace(launch.WorkingDirectory))
        {
            workingDirectory =
                Path.IsPathRooted(launch.WorkingDirectory) ? launch.WorkingDirectory
                : !string.IsNullOrWhiteSpace(options?.WorkingDirectory)
                    ? Path.GetFullPath(Path.Combine(options.WorkingDirectory, launch.WorkingDirectory))
                : Path.GetFullPath(launch.WorkingDirectory);
        }
        else if (!string.IsNullOrWhiteSpace(options?.WorkingDirectory))
        {
            workingDirectory = Path.GetFullPath(options.WorkingDirectory);
        }

        return new LaunchOptions
        {
            AppPath = appPath,
            Configuration = LaunchOptions.NormalizeConfiguration(launch.Configuration),
            Timeout = launch.Timeout ?? LaunchOptions.DefaultTimeout,
            GracefulShutdown = launch.GracefulShutdown,
            ShutdownTimeout = launch.ShutdownTimeout ?? LaunchOptions.DefaultShutdownTimeout,
            WorkingDirectory = workingDirectory,
            Arguments = launch.Arguments,
            NoBuild = launch.NoBuild,
            InitialWindowWidth = launch.InitialWindowWidth,
            InitialWindowHeight = launch.InitialWindowHeight,
            InitialWindowX = launch.InitialWindowX,
            InitialWindowY = launch.InitialWindowY,
            Environment = LaunchEnvironment.Merge(launch.Environment, options?.Environment, "steps[0].environment", "ScenarioRunOptions.Environment"),
        };
    }

    private static string ResolveAppPath(string scenarioAppPath, ScenarioRunOptions? options)
    {
        if (!string.IsNullOrWhiteSpace(options?.AppPath))
        {
            return Path.GetFullPath(options.AppPath);
        }

        if (Path.IsPathRooted(scenarioAppPath))
        {
            return scenarioAppPath;
        }

        if (!string.IsNullOrWhiteSpace(options?.WorkingDirectory))
        {
            return Path.GetFullPath(Path.Combine(options.WorkingDirectory, scenarioAppPath));
        }

        return Path.GetFullPath(scenarioAppPath);
    }
}
