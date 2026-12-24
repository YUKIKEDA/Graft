using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Graft.Core.Imaging;
using Graft.Core.Selectors;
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
    private static readonly TimeSpan MaxScenarioWaitTimeout = TimeSpan.FromMilliseconds(int.MaxValue);

    /// <summary>
    /// Runs all operations in order, disposing the launched session afterwards.
    /// </summary>
    /// <param name="scenario">Compiled scenario.</param>
    /// <param name="options">Optional overrides for launch paths, environment variables, annotation writer, and result export.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the scenario finishes successfully.</returns>
    /// <exception cref="GraftException">Validation, launch, step execution, or result export on a passing run failed.</exception>
    public static Task RunAsync(ScenarioDocument scenario, ScenarioRunOptions? options = null, CancellationToken cancellationToken = default) =>
        RunAsync(scenario, options, Application.LaunchAsync, cancellationToken);

    /// <summary>
    /// Runs all operations in order and returns a structured <c>v: 1</c> <see cref="ScenarioRunResult"/>, disposing the launched session afterwards.
    /// </summary>
    /// <remarks>
    /// Captures <see cref="GraftException"/> failures from validation, launch, and step execution into the returned result.
    /// Does not swallow <see cref="OperationCanceledException"/>, argument exceptions such as <see cref="ArgumentNullException"/>,
    /// or write failures for <see cref="ScenarioRunOptions.ResultOutputPath"/>.
    /// </remarks>
    /// <param name="scenario">Compiled scenario.</param>
    /// <param name="options">Optional overrides for launch paths, environment variables, annotation writer, and result export.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The structured execution result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scenario"/> is <see langword="null"/>.</exception>
    /// <exception cref="GraftException">Writing <see cref="ScenarioRunOptions.ResultOutputPath"/> failed.</exception>
    public static Task<ScenarioRunResult> RunWithResultAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options = null,
        CancellationToken cancellationToken = default
    ) => RunWithResultAsync(scenario, options, Application.LaunchAsync, cancellationToken);

    internal static async Task RunAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        CancellationToken cancellationToken = default
    )
    {
        var result = await ExecuteWithResultAsync(scenario, options, launcher, throwOnWriteFailureWhenFailed: false, cancellationToken)
            .ConfigureAwait(false);
        result.ThrowIfFailed();
    }

    internal static Task<ScenarioRunResult> RunWithResultAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        CancellationToken cancellationToken = default
    ) => ExecuteWithResultAsync(scenario, options, launcher, throwOnWriteFailureWhenFailed: true, cancellationToken);

    internal static (ScreenshotCaptureOptions Options, ScenarioScreenshotTargetMap TargetMap) BuildScreenshotCaptureOptions(
        ScreenshotOperation screenshot
    ) => BuildScreenshotCapturePlan(screenshot);

    internal static (
        ScreenshotCaptureOptions Options,
        Dictionary<int, (string? TargetId, string? FromId, string? ToId)> TargetIds,
        Dictionary<int, string> AvoidTargetIds
    ) BuildScreenshotCaptureOptionsWithAvoid(ScreenshotOperation screenshot)
    {
        var (options, targetMap) = BuildScreenshotCapturePlan(screenshot);
        return (options, targetMap.ToLegacyDictionary(), new Dictionary<int, string>(targetMap.AvoidTargetIds));
    }

    internal static (ScreenshotCaptureOptions Options, ScenarioScreenshotTargetMap TargetMap) BuildScreenshotCapturePlan(
        ScreenshotOperation screenshot
    )
    {
        var registry = new ScreenshotTargetRegistry();
        var map = new Dictionary<int, ScenarioAnnotationTargets>();
        var avoidTargetIds = new Dictionary<int, string>();
        var hasAutoPlacedAnnotation = false;

        if (screenshot.Annotations is { Count: > 0 } annotations)
        {
            for (var i = 0; i < annotations.Count; i++)
            {
                var entry = annotations[i];
                if (entry is null)
                {
                    map[i] = ScenarioAnnotationTargets.Empty;
                    continue;
                }

                if (string.Equals(entry.Type, "callout", StringComparison.Ordinal) || string.Equals(entry.Type, "badge", StringComparison.Ordinal))
                {
                    hasAutoPlacedAnnotation = true;
                }

                var targetId = entry.Target is not null ? registry.Register(entry.Target, "target") : null;
                var targetIds = RegisterSelectorList(registry, entry.Targets, "targets");
                var fromId = entry.From is not null ? registry.Register(entry.From, "from") : null;
                var fromIds = RegisterSelectorList(registry, entry.FromTargets, "fromTargets");
                var toId = entry.To is not null ? registry.Register(entry.To, "to") : null;
                var toIds = RegisterSelectorList(registry, entry.ToTargets, "toTargets");
                map[i] = new ScenarioAnnotationTargets(targetId, fromId, toId)
                {
                    TargetIds = targetIds,
                    FromIds = fromIds,
                    ToIds = toIds,
                };
            }
        }

        List<string>? cropTargetIds = null;
        if (screenshot.Crop is { Kind: ScreenshotCropKind.Targets, Targets: { Count: > 0 } cropTargets })
        {
            cropTargetIds = new List<string>(cropTargets.Count);
            foreach (var selector in cropTargets)
            {
                cropTargetIds.Add(registry.Register(selector, nameof(screenshot.Crop)));
            }
        }

        if (screenshot.Avoid is { Count: > 0 } avoidList)
        {
            for (var i = 0; i < avoidList.Count; i++)
            {
                var entry = avoidList[i];
                if (entry?.Target is { } avoidTarget)
                {
                    avoidTargetIds[i] = registry.Register(avoidTarget, $"avoid[{i}]");
                }
            }
        }

        var includeObstacles = screenshot.AutoObstacles ?? hasAutoPlacedAnnotation;
        var options = new ScreenshotCaptureOptions
        {
            PaddingPx = screenshot.PaddingPx,
            Background = screenshot.Background,
            Dpi = screenshot.Dpi,
            IncludeObstacles = includeObstacles,
            Targets = registry.Targets.Count > 0 ? registry.Targets : null,
        };
        return (options, new ScenarioScreenshotTargetMap(map, cropTargetIds, avoidTargetIds));
    }

    private static IReadOnlyList<string>? RegisterSelectorList(
        ScreenshotTargetRegistry registry,
        IReadOnlyList<Selector>? selectors,
        string paramName
    )
    {
        if (selectors is null)
        {
            return null;
        }

        var ids = new string[selectors.Count];
        for (var i = 0; i < selectors.Count; i++)
        {
            ids[i] = registry.Register(selectors[i], paramName);
        }

        return ids;
    }

    private static async Task<ScenarioRunResult> ExecuteWithResultAsync(
        ScenarioDocument scenario,
        ScenarioRunOptions? options,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        bool throwOnWriteFailureWhenFailed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(launcher);

        var startedAt = DateTimeOffset.UtcNow;
        var startedTimestamp = Stopwatch.GetTimestamp();
        var scope = new ScenarioExecutionScope();
        scope.CollectRedactedSecrets(scenario.Operations);
        scope.CollectEnvironmentSecrets(scenario.Operations, options?.Environment);
        var rootSteps = new List<ScenarioStepResult>();
        var counts = new StepCounts();
        var holder = new SessionHolder(ResolveSessionWaitOptions(scenario, options));
        ScenarioRunError? runError = null;
        ExceptionDispatchInfo? capturedException = null;
        var unexpectedFailure = false;
        ScenarioRunResult? finalResult = null;

        try
        {
            using (ScenarioExecutionScope.Enter(scope))
            {
                ValidateWaitOptions(scenario.WaitOptions);
                ValidateOperations(scenario.Operations);
                _ = LaunchEnvironment.ValidateAndCopy(options?.Environment, "ScenarioRunOptions.Environment");
                await ExecuteAsync(scenario.Operations, holder, launcher, options, rootSteps, [], counts, scope, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (GraftException ex)
        {
            var (scrubbedError, wasScrubbed) = scope.ScrubError(ex);
            runError = scrubbedError;
            capturedException = wasScrubbed ? null : ExceptionDispatchInfo.Capture(ex);
        }
        catch (Exception ex)
        {
            unexpectedFailure = true;
            runError = new ScenarioRunError { Code = GraftErrorCodes.ActionFailed, Message = scope.ScrubUnexpectedText(ex.Message) };
            throw;
        }
        finally
        {
            var session = holder.Session;
            try
            {
                if (session is not null)
                {
                    if (runError is not null || unexpectedFailure)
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
                        try
                        {
                            await session.DisposeAsync().ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            unexpectedFailure = true;
                            runError = new ScenarioRunError { Code = GraftErrorCodes.ActionFailed, Message = scope.ScrubUnexpectedText(ex.Message) };
                            throw;
                        }
                    }
                }
            }
            finally
            {
                finalResult = new ScenarioRunResult
                {
                    Version = ScenarioRunResult.CurrentVersion,
                    Name = scenario.Name,
                    Description = scenario.Description,
                    Status = runError is null && !unexpectedFailure ? ScenarioRunStatuses.Passed : ScenarioRunStatuses.Failed,
                    StartedAt = startedAt,
                    FinishedAt = DateTimeOffset.UtcNow,
                    DurationMs = ElapsedMs(startedTimestamp),
                    TotalSteps = counts.Total,
                    PassedSteps = counts.Passed,
                    FailedSteps = counts.Failed,
                    Steps = rootSteps,
                    Error = runError,
                    CapturedException = capturedException,
                };

                if (options?.ResultOutputPath is { } outputPath)
                {
                    var bestEffort = unexpectedFailure || (runError is not null && !throwOnWriteFailureWhenFailed);
                    await WriteResultAsync(finalResult, outputPath, scope, bestEffort).ConfigureAwait(false);
                }
            }
        }

        return finalResult!;
    }

    private static async Task WriteResultAsync(ScenarioRunResult result, string outputPath, ScenarioExecutionScope scope, bool bestEffort)
    {
        try
        {
            await ScenarioRunResultJson.WriteAsync(result, outputPath, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (bestEffort)
            {
                return;
            }

            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"Failed to write scenario result to '{outputPath}': {scope.ScrubUnexpectedText(ex.Message)}",
                ex
            );
        }
    }

    private static double ElapsedMs(long startedTimestamp) =>
        Math.Round(Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds, 1, MidpointRounding.AwayFromZero);

    private static async Task ExecuteAsync(
        IReadOnlyList<ScenarioOperation> operations,
        SessionHolder holder,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        ScenarioRunOptions? options,
        List<ScenarioStepResult> stepResults,
        IReadOnlyList<string> groupPath,
        StepCounts counts,
        ScenarioExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        foreach (var operation in operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stepStarted = Stopwatch.GetTimestamp();
            IReadOnlyList<string>? currentGroupPath = groupPath.Count > 0 ? groupPath.ToArray() : null;

            if (operation is GroupOperation group)
            {
                var childSteps = new List<ScenarioStepResult>();
                var childGroupPath = new string[groupPath.Count + 1];
                for (var i = 0; i < groupPath.Count; i++)
                {
                    childGroupPath[i] = groupPath[i];
                }

                childGroupPath[^1] = group.Name;
                var session = holder.Session;
                try
                {
                    if (session is not null)
                    {
                        await session
                            .StepAsync(
                                group.Name,
                                group.Description,
                                () =>
                                    ExecuteAsync(group.Steps, holder, launcher, options, childSteps, childGroupPath, counts, scope, cancellationToken)
                            )
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await ExecuteAsync(group.Steps, holder, launcher, options, childSteps, childGroupPath, counts, scope, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    stepResults.Add(
                        new ScenarioStepResult
                        {
                            Action = ScenarioActions.Group,
                            Name = group.Name,
                            Description = group.Description,
                            GroupPath = currentGroupPath,
                            Status = ScenarioRunStatuses.Passed,
                            DurationMs = ElapsedMs(stepStarted),
                            Steps = childSteps,
                        }
                    );
                }
                catch (GraftException ex)
                {
                    var childFailed =
                        childSteps.Count > 0 && string.Equals(childSteps[^1].Status, ScenarioRunStatuses.Failed, StringComparison.Ordinal);
                    stepResults.Add(
                        new ScenarioStepResult
                        {
                            Action = ScenarioActions.Group,
                            Name = group.Name,
                            Description = group.Description,
                            GroupPath = currentGroupPath,
                            Status = ScenarioRunStatuses.Failed,
                            DurationMs = ElapsedMs(stepStarted),
                            Steps = childSteps,
                            Error = childFailed ? null : scope.ScrubError(ex).Error,
                        }
                    );
                    throw;
                }

                continue;
            }

            counts.Total++;
            var artifactRecorder = new ScenarioExecutionScope.ScenarioStepArtifactRecorder();
            try
            {
                using (scope.EnterStep(artifactRecorder))
                {
                    await ExecuteLeafAsync(operation, holder, launcher, options, artifactRecorder, cancellationToken).ConfigureAwait(false);
                }

                counts.Passed++;
                stepResults.Add(
                    new ScenarioStepResult
                    {
                        Action = operation.Action,
                        Description = operation.Description,
                        GroupPath = currentGroupPath,
                        Status = ScenarioRunStatuses.Passed,
                        DurationMs = ElapsedMs(stepStarted),
                        Artifacts = artifactRecorder.ToArtifacts(),
                    }
                );
            }
            catch (GraftException ex)
            {
                counts.Failed++;
                stepResults.Add(
                    new ScenarioStepResult
                    {
                        Action = operation.Action,
                        Description = operation.Description,
                        GroupPath = currentGroupPath,
                        Status = ScenarioRunStatuses.Failed,
                        DurationMs = ElapsedMs(stepStarted),
                        Artifacts = artifactRecorder.ToArtifacts(),
                        Error = scope.ScrubError(ex).Error,
                    }
                );
                throw;
            }
        }
    }

    private static async Task ExecuteLeafAsync(
        ScenarioOperation operation,
        SessionHolder holder,
        Func<LaunchOptions, CancellationToken, Task<GraftSession>> launcher,
        ScenarioRunOptions? options,
        ScenarioExecutionScope.ScenarioStepArtifactRecorder artifacts,
        CancellationToken cancellationToken
    )
    {
        var session = holder.Session;
        switch (operation)
        {
            case LaunchOperation launch:
                if (session is not null)
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, "Scenario may contain only one launch step.");
                }

                holder.Session = await launcher(ToLaunchOptions(launch, options), cancellationToken).ConfigureAwait(false);
                if (holder.WaitOptions is { } resolvedWaitOptions)
                {
                    holder.Session.WaitOptions = resolvedWaitOptions;
                }

                break;

            case InvokeOperation invoke:
                EnsureSession(session);
                await GetTargetQuery(session!, invoke.Target, invoke).InvokeAsync(cancellationToken).ConfigureAwait(false);
                break;

            case RightClickOperation rightClick:
                EnsureSession(session);
                await GetTargetQuery(session!, rightClick.Target, rightClick).RightClickAsync(cancellationToken).ConfigureAwait(false);
                break;

            case DoubleClickOperation doubleClick:
                EnsureSession(session);
                await GetTargetQuery(session!, doubleClick.Target, doubleClick).DoubleClickAsync(cancellationToken).ConfigureAwait(false);
                break;

            case HoverOperation hover:
                EnsureSession(session);
                await GetTargetQuery(session!, hover.Target, hover).HoverAsync(cancellationToken).ConfigureAwait(false);
                break;

            case DragOperation drag:
                EnsureSession(session);
                var dragQuery = GetTargetQuery(session!, drag.Target, drag);
                var dragOptions = BuildDragOptions(
                    drag.Button,
                    drag.Modifiers,
                    drag.Origin,
                    drag.FromOffsetX,
                    drag.FromOffsetY,
                    drag.ToOffsetX,
                    drag.ToOffsetY
                );
                if (drag.To is null)
                {
                    await dragQuery.DragAsync(dragOptions ?? DragOptions.Default, cancellationToken).ConfigureAwait(false);
                }
                else if (dragOptions is null)
                {
                    await dragQuery.DragAsync(drag.To, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await dragQuery.DragAsync(drag.To, dragOptions, cancellationToken).ConfigureAwait(false);
                }

                break;

            case ClickAtOperation clickAt:
                EnsureSession(session);
                await GetTargetQuery(session!, clickAt.Target, clickAt)
                    .ClickAtAsync(clickAt.OffsetX, clickAt.OffsetY, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case WheelOperation wheel:
                EnsureSession(session);
                await GetTargetQuery(session!, wheel.Target, wheel).WheelAsync(wheel.Delta, cancellationToken).ConfigureAwait(false);
                break;

            case MoveHumanOperation moveHuman:
                EnsureSession(session);
                await GetTargetQuery(session!, moveHuman.Target, moveHuman)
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
                await GetTargetQuery(session!, clickHuman.Target, clickHuman)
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
                await GetTargetQuery(session!, doubleClickHuman.Target, doubleClickHuman)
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
                var dragHumanQuery = GetTargetQuery(session!, dragHuman.Target, dragHuman);
                var dragHumanOptions = BuildDragOptions(
                    dragHuman.Button,
                    dragHuman.Modifiers,
                    dragHuman.Origin,
                    dragHuman.FromOffsetX,
                    dragHuman.FromOffsetY,
                    dragHuman.ToOffsetX,
                    dragHuman.ToOffsetY
                );
                var dragHumanMotion = new HumanMouseOptions
                {
                    Steps = dragHuman.Steps,
                    Easing = dragHuman.Easing ?? MouseEasings.EaseInOut,
                    Curvature = dragHuman.Curvature,
                };
                if (dragHuman.To is null)
                {
                    await dragHumanQuery
                        .DragHumanAsync(
                            dragHuman.DurationMs,
                            dragHumanOptions,
                            dragHuman.MoveDurationMs,
                            dragHuman.HoldMs ?? 30,
                            dragHumanMotion,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }
                else if (dragHumanOptions is null)
                {
                    await dragHumanQuery
                        .DragHumanAsync(
                            dragHuman.To,
                            dragHuman.DurationMs,
                            dragHuman.MoveDurationMs,
                            dragHuman.HoldMs ?? 30,
                            dragHumanMotion,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }
                else
                {
                    await dragHumanQuery
                        .DragHumanAsync(
                            dragHuman.To,
                            dragHuman.DurationMs,
                            dragHumanOptions,
                            dragHuman.MoveDurationMs,
                            dragHuman.HoldMs ?? 30,
                            dragHumanMotion,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                break;

            case WheelHumanOperation wheelHuman:
                EnsureSession(session);
                await GetTargetQuery(session!, wheelHuman.Target, wheelHuman)
                    .WheelHumanAsync(wheelHuman.Delta, wheelHuman.Steps, wheelHuman.IntervalMs, wheelHuman.MoveDurationMs, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SetValueOperation setValue:
                EnsureSession(session);
                await GetTargetQuery(session!, setValue.Target, setValue)
                    .SetValueAsync(setValue.Value, setValue.Redact, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ToggleOperation toggle:
                EnsureSession(session);
                await GetTargetQuery(session!, toggle.Target, toggle).ToggleAsync(cancellationToken).ConfigureAwait(false);
                break;

            case SendKeysOperation sendKeys:
                EnsureSession(session);
                await GetTargetQuery(session!, sendKeys.Target, sendKeys)
                    .SendKeysAsync(sendKeys.Text, sendKeys.Redact, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case TypeHumanOperation typeHuman:
                EnsureSession(session);
                await GetTargetQuery(session!, typeHuman.Target, typeHuman)
                    .TypeHumanAsync(typeHuman.Text, TimeSpan.FromMilliseconds(typeHuman.DelayMs), typeHuman.Redact, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case PressKeysOperation pressKeys:
                EnsureSession(session);
                await GetTargetQuery(session!, pressKeys.Target, pressKeys).PressAsync(pressKeys.Keys, cancellationToken).ConfigureAwait(false);
                break;

            case PasteOperation paste:
                EnsureSession(session);
                await GetTargetQuery(session!, paste.Target, paste)
                    .PasteAsync(paste.Text, new PasteOptions { RestoreClipboard = paste.RestoreClipboard, Redact = paste.Redact }, cancellationToken)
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

                var (captureOptions, targetMap) = BuildScreenshotCapturePlan(screenshot);
                var hasCaptureOptions =
                    captureOptions.PaddingPx is not null
                    || captureOptions.Background is not null
                    || captureOptions.Dpi is not null
                    || captureOptions.IncludeObstacles
                    || captureOptions.Targets is { Count: > 0 };

                var shot = screenshot.Target is { } shotTarget
                    ? (
                        hasCaptureOptions
                            ? await GetTargetQuery(session!, shotTarget, screenshot)
                                .ScreenshotAsync(captureOptions, cancellationToken)
                                .ConfigureAwait(false)
                            : await GetTargetQuery(session!, shotTarget, screenshot).ScreenshotAsync(cancellationToken).ConfigureAwait(false)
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
                        .AnnotationWriter!.WriteAsync(shot, screenshot, outputPath, sidecarPath, targetMap, cancellationToken)
                        .ConfigureAwait(false);
                    artifacts.RecordScreenshot(outputPath);
                    if (sidecarPath is not null)
                    {
                        artifacts.RecordSidecar(sidecarPath);
                    }
                }
                else
                {
                    Screenshot finalShot;
                    try
                    {
                        finalShot = ScreenshotImageProcessor.ApplyPlainTransform(
                            shot,
                            screenshot.Crop,
                            targetMap.CropTargetIds,
                            screenshot.CanvasPadding,
                            screenshot.CanvasBackground
                        );
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
                    {
                        throw new GraftException(GraftErrorCodes.ActionFailed, ex.Message, ex);
                    }

                    await finalShot.SaveAsync(outputPath, cancellationToken).ConfigureAwait(false);
                    artifacts.RecordScreenshot(outputPath);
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
                    _ = await GetTargetQuery(session!, expectShotTarget, expectScreenshot)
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
                    await GetTargetQuery(session!, scroll.Target, scroll).ScrollIntoViewAsync(scrollIndex, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await GetTargetQuery(session!, scroll.Target, scroll).ScrollIntoViewAsync(cancellationToken).ConfigureAwait(false);
                }

                break;

            case SelectOperation select:
                EnsureSession(session);
                if (select.Key is not null)
                {
                    await GetTargetQuery(session!, select.Target, select).SelectAsync(select.Key, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await GetTargetQuery(session!, select.Target, select).SelectAsync(select.Index!.Value, cancellationToken).ConfigureAwait(false);
                }

                break;

            case SelectManyOperation selectMany:
                EnsureSession(session);
                await GetTargetQuery(session!, selectMany.Target, selectMany)
                    .SelectManyAsync(selectMany.Indexes, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SelectMenuOperation selectMenu:
                EnsureSession(session);
                await GetTargetQuery(session!, selectMenu.Target, selectMenu)
                    .SelectMenuAsync(selectMenu.Path, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case SelectTreeOperation selectTree:
                EnsureSession(session);
                await GetTargetQuery(session!, selectTree.Target, selectTree)
                    .SelectTreeAsync(selectTree.Path, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpandOperation expand:
                EnsureSession(session);
                await GetTargetQuery(session!, expand.Target, expand).ExpandAsync(cancellationToken).ConfigureAwait(false);
                break;

            case CollapseOperation collapse:
                EnsureSession(session);
                await GetTargetQuery(session!, collapse.Target, collapse).CollapseAsync(cancellationToken).ConfigureAwait(false);
                break;

            case ExpectNameOperation expectName:
                EnsureSession(session);
                await GetTargetQuery(session!, expectName.Target, expectName)
                    .ExpectNameAsync(expectName.Name, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectSelectedOperation expectSelected:
                EnsureSession(session);
                await GetTargetQuery(session!, expectSelected.Target, expectSelected)
                    .ExpectSelectedAsync(expectSelected.Selected, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectExpandedOperation expectExpanded:
                EnsureSession(session);
                await GetTargetQuery(session!, expectExpanded.Target, expectExpanded)
                    .ExpectExpandedAsync(expectExpanded.Expanded, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectCheckedOperation expectChecked:
                EnsureSession(session);
                await GetTargetQuery(session!, expectChecked.Target, expectChecked)
                    .ExpectCheckedAsync(expectChecked.Checked, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectEnabledOperation expectEnabled:
                EnsureSession(session);
                await GetTargetQuery(session!, expectEnabled.Target, expectEnabled)
                    .ExpectEnabledAsync(expectEnabled.Enabled, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectVisibleOperation expectVisible:
                EnsureSession(session);
                await GetTargetQuery(session!, expectVisible.Target, expectVisible)
                    .ExpectVisibleAsync(expectVisible.Visible, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectFocusedOperation expectFocused:
                EnsureSession(session);
                await GetTargetQuery(session!, expectFocused.Target, expectFocused).ExpectFocusedAsync(cancellationToken).ConfigureAwait(false);
                break;

            case ExpectNameContainsOperation expectNameContains:
                EnsureSession(session);
                await GetTargetQuery(session!, expectNameContains.Target, expectNameContains)
                    .ExpectNameContainsAsync(expectNameContains.Substring, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectNameMatchesOperation expectNameMatches:
                EnsureSession(session);
                await GetTargetQuery(session!, expectNameMatches.Target, expectNameMatches)
                    .ExpectNameMatchesAsync(expectNameMatches.Pattern, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectValueOperation expectValue:
                EnsureSession(session);
                await GetTargetQuery(session!, expectValue.Target, expectValue)
                    .ExpectValueAsync(expectValue.Value, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectToolTipOperation expectToolTip:
                EnsureSession(session);
                await GetTargetQuery(session!, expectToolTip.Target, expectToolTip)
                    .ExpectToolTipAsync(expectToolTip.ToolTip, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case WaitForOperation waitFor:
                EnsureSession(session);
                await GetTargetQuery(session!, waitFor.Target, waitFor).WaitForAsync(cancellationToken).ConfigureAwait(false);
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
                await GetTargetQuery(session!, highlight.Target, highlight)
                    .HighlightAsync(highlight.DurationMs, highlight.Label, highlight.Color, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ClearHighlightOperation:
                EnsureSession(session);
                await session!.ClearHighlightAsync(cancellationToken).ConfigureAwait(false);
                break;

            case DropFilesOperation dropFiles:
                EnsureSession(session);
                await GetTargetQuery(session!, dropFiles.Target, dropFiles).DropFilesAsync(dropFiles.Paths, cancellationToken).ConfigureAwait(false);
                break;

            case ExpectGoneOperation expectGone:
                EnsureSession(session);
                await GetTargetQuery(session!, expectGone.Target, expectGone).ExpectGoneAsync(cancellationToken).ConfigureAwait(false);
                break;

            case ExpectCountOperation expectCount:
                EnsureSession(session);
                await GetTargetQuery(session!, expectCount.Target, expectCount)
                    .ExpectCountAsync(expectCount.Count, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectNoBindingErrorsOperation:
                EnsureSession(session);
                await session!.ExpectNoBindingErrorsAsync(cancellationToken).ConfigureAwait(false);
                break;

            case GetCellTextOperation getCellText:
                EnsureSession(session);
                _ = getCellText.RowWhere is { } getRowWhere
                    ? (
                        getCellText.ColumnKey is null
                            ? await GetTargetQuery(session!, getCellText.Target, getCellText)
                                .GetCellTextAsync(getRowWhere, getCellText.Column!.Value, cancellationToken)
                                .ConfigureAwait(false)
                            : await GetTargetQuery(session!, getCellText.Target, getCellText)
                                .GetCellTextAsync(getRowWhere, getCellText.ColumnKey, cancellationToken)
                                .ConfigureAwait(false)
                    )
                    : (
                        getCellText.ColumnKey is null
                            ? await GetTargetQuery(session!, getCellText.Target, getCellText)
                                .GetCellTextAsync(getCellText.Row!.Value, getCellText.Column!.Value, cancellationToken)
                                .ConfigureAwait(false)
                            : await GetTargetQuery(session!, getCellText.Target, getCellText)
                                .GetCellTextAsync(getCellText.Row!.Value, getCellText.ColumnKey, cancellationToken)
                                .ConfigureAwait(false)
                    );
                break;

            case SetCellValueOperation setCellValue:
                EnsureSession(session);
                if (setCellValue.RowWhere is { } setRowWhere)
                {
                    if (setCellValue.ColumnKey is null)
                    {
                        await GetTargetQuery(session!, setCellValue.Target, setCellValue)
                            .SetCellValueAsync(setRowWhere, setCellValue.Column!.Value, setCellValue.Value, setCellValue.Redact, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await GetTargetQuery(session!, setCellValue.Target, setCellValue)
                            .SetCellValueAsync(setRowWhere, setCellValue.ColumnKey, setCellValue.Value, setCellValue.Redact, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else if (setCellValue.ColumnKey is null)
                {
                    await GetTargetQuery(session!, setCellValue.Target, setCellValue)
                        .SetCellValueAsync(
                            setCellValue.Row!.Value,
                            setCellValue.Column!.Value,
                            setCellValue.Value,
                            setCellValue.Redact,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }
                else
                {
                    await GetTargetQuery(session!, setCellValue.Target, setCellValue)
                        .SetCellValueAsync(
                            setCellValue.Row!.Value,
                            setCellValue.ColumnKey,
                            setCellValue.Value,
                            setCellValue.Redact,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                break;

            case SelectCellOperation selectCell:
                EnsureSession(session);
                if (selectCell.RowWhere is { } selectRowWhere)
                {
                    if (selectCell.ColumnKey is null)
                    {
                        await GetTargetQuery(session!, selectCell.Target, selectCell)
                            .SelectCellAsync(selectRowWhere, selectCell.Column!.Value, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await GetTargetQuery(session!, selectCell.Target, selectCell)
                            .SelectCellAsync(selectRowWhere, selectCell.ColumnKey, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else if (selectCell.ColumnKey is null)
                {
                    await GetTargetQuery(session!, selectCell.Target, selectCell)
                        .SelectCellAsync(selectCell.Row!.Value, selectCell.Column!.Value, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await GetTargetQuery(session!, selectCell.Target, selectCell)
                        .SelectCellAsync(selectCell.Row!.Value, selectCell.ColumnKey, cancellationToken)
                        .ConfigureAwait(false);
                }

                break;

            case SelectRowOperation selectRow:
                EnsureSession(session);
                await GetTargetQuery(session!, selectRow.Target, selectRow)
                    .SelectRowAsync(selectRow.ColumnKey, selectRow.Value, selectRow.Match, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ClickColumnHeaderOperation clickColumnHeader:
                EnsureSession(session);
                await GetTargetQuery(session!, clickColumnHeader.Target, clickColumnHeader)
                    .ClickColumnHeaderAsync(clickColumnHeader.ColumnKey, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case AddRowOperation addRow:
                EnsureSession(session);
                await GetTargetQuery(session!, addRow.Target, addRow).AddRowAsync(cancellationToken).ConfigureAwait(false);
                break;

            case DeleteSelectedRowsOperation deleteSelectedRows:
                EnsureSession(session);
                await GetTargetQuery(session!, deleteSelectedRows.Target, deleteSelectedRows)
                    .DeleteSelectedRowsAsync(cancellationToken)
                    .ConfigureAwait(false);
                break;

            case ExpectCellTextOperation expectCellText:
                EnsureSession(session);
                if (expectCellText.RowWhere is { } expectRowWhere)
                {
                    if (expectCellText.ColumnKey is null)
                    {
                        await GetTargetQuery(session!, expectCellText.Target, expectCellText)
                            .ExpectCellTextAsync(expectRowWhere, expectCellText.Column!.Value, expectCellText.Text, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await GetTargetQuery(session!, expectCellText.Target, expectCellText)
                            .ExpectCellTextAsync(expectRowWhere, expectCellText.ColumnKey, expectCellText.Text, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else if (expectCellText.ColumnKey is null)
                {
                    await GetTargetQuery(session!, expectCellText.Target, expectCellText)
                        .ExpectCellTextAsync(expectCellText.Row!.Value, expectCellText.Column!.Value, expectCellText.Text, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await GetTargetQuery(session!, expectCellText.Target, expectCellText)
                        .ExpectCellTextAsync(expectCellText.Row!.Value, expectCellText.ColumnKey, expectCellText.Text, cancellationToken)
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
                _ = waitForWindow.TimeoutMs is { } waitWindowTimeoutMs
                    ? await session!
                        .WaitForWindowAsync(
                            TimeSpan.FromMilliseconds(waitWindowTimeoutMs),
                            waitForWindow.Title,
                            waitForWindow.AutomationId,
                            waitForWindow.SwitchTo,
                            cancellationToken
                        )
                        .ConfigureAwait(false)
                    : await session!
                        .WaitForWindowAsync(waitForWindow.Title, waitForWindow.AutomationId, waitForWindow.SwitchTo, cancellationToken)
                        .ConfigureAwait(false);
                break;

            case WaitForWindowClosedOperation waitForWindowClosed:
                EnsureSession(session);
                if (waitForWindowClosed.TimeoutMs is { } waitWindowClosedTimeoutMs)
                {
                    await session!
                        .WaitForWindowClosedAsync(
                            TimeSpan.FromMilliseconds(waitWindowClosedTimeoutMs),
                            waitForWindowClosed.Title,
                            waitForWindowClosed.AutomationId,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }
                else
                {
                    await session!
                        .WaitForWindowClosedAsync(waitForWindowClosed.Title, waitForWindowClosed.AutomationId, cancellationToken)
                        .ConfigureAwait(false);
                }

                break;

            case InvokeOpeningWindowOperation invokeOpening:
                EnsureSession(session);
                _ = await GetTargetQuery(session!, invokeOpening.Target, invokeOpening)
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

    private static ElementQuery GetTargetQuery(GraftSession session, Selector selector, TimedScenarioOperation operation)
    {
        var query = session.GetBy(selector);
        return operation.TimeoutMs is { } timeoutMs ? query.WithTimeout(TimeSpan.FromMilliseconds(timeoutMs)) : query;
    }

    private static WaitOptions? ResolveSessionWaitOptions(ScenarioDocument scenario, ScenarioRunOptions? options)
    {
        if (options?.WaitOptions is { } runtimeOverride)
        {
            return runtimeOverride;
        }

        if (scenario.WaitOptions is { } documentOptions)
        {
            return documentOptions.ToWaitOptions();
        }

        return null;
    }

    private static void ValidateWaitOptions(ScenarioWaitOptions? waitOptions)
    {
        if (waitOptions is null)
        {
            return;
        }

        ValidateScenarioTimeout(waitOptions.ActionTimeout, "waitOptions.actionTimeoutMs");
        ValidateScenarioTimeout(waitOptions.ExpectTimeout, "waitOptions.expectTimeoutMs");
        ValidateScenarioTimeout(waitOptions.PollInterval, "waitOptions.pollIntervalMs");
    }

    private static void ValidateScenarioTimeout(TimeSpan? value, string name)
    {
        if (value is { } duration && (duration <= TimeSpan.Zero || duration > MaxScenarioWaitTimeout))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"Scenario '{name}' must be greater than 0 and at most {int.MaxValue} ms.");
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
            var operation = operations[i];
            if (operation is TimedScenarioOperation { TimeoutMs: <= 0 } or WaitForStableOperation { TimeoutMs: <= 0 })
            {
                throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] {operation.Action}.timeoutMs must be positive.");
            }

            switch (operation)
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

                case ScreenshotOperation screenshot:
                    if (
                        screenshot.Annotations is { Count: > 0 }
                        && (
                            string.IsNullOrWhiteSpace(screenshot.Format)
                            || string.Equals(screenshot.Format, ScreenshotOutputFormat.Png, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] screenshot annotations cannot be rendered when format is 'png'. Use format 'svg' or 'bakedPng'."
                        );
                    }

                    if (
                        screenshot.LayoutMode is not null
                        && (!ScreenshotLayoutModes.TryNormalize(screenshot.LayoutMode, out var normalizedLayoutMode) || normalizedLayoutMode is null)
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] screenshot.layoutMode must be '{ScreenshotLayoutModes.Strict}' or '{ScreenshotLayoutModes.BestEffort}'."
                        );
                    }

                    if (screenshot.Avoid is { Count: > 0 } avoidEntries)
                    {
                        for (var j = 0; j < avoidEntries.Count; j++)
                        {
                            var avoidEntry = avoidEntries[j];
                            if (avoidEntry is null)
                            {
                                throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}].avoid[{j}] must not be null.");
                            }
                        }
                    }

                    if (screenshot.Crop?.Kind == ScreenshotCropKind.Annotations && screenshot.Annotations is not { Count: > 0 })
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] screenshot.crop mode 'annotations' requires at least one entry in 'annotations'."
                        );
                    }

                    if (
                        screenshot.CanvasBackground is not null
                        && !CssColorParser.TryParseRgba(screenshot.CanvasBackground, out _, out _, out _, out _)
                    )
                    {
                        throw new GraftException(
                            GraftErrorCodes.ActionFailed,
                            $"steps[{i}] screenshot.canvasBackground '{screenshot.CanvasBackground}' is not a valid CSS color."
                        );
                    }

                    ScreenshotStyleValidation.ValidateTheme(screenshot.Theme, $"steps[{i}] screenshot.theme");
                    if (screenshot.Annotations is { Count: > 0 } screenshotAnnotations)
                    {
                        for (var entryIndex = 0; entryIndex < screenshotAnnotations.Count; entryIndex++)
                        {
                            var entry = screenshotAnnotations[entryIndex];
                            if (entry is null)
                            {
                                continue;
                            }

                            var entryContext = $"steps[{i}].annotations[{entryIndex}]";
                            if (string.Equals(entry.Type, "badge", StringComparison.Ordinal))
                            {
                                ScreenshotStyleValidation.ValidateBadgeStepOrLabel(entry.Step, entry.Label, entryContext);
                            }

                            if (string.Equals(entry.Type, "callout", StringComparison.Ordinal))
                            {
                                ScreenshotStyleValidation.ValidateOptionalCalloutStyle(entry.CalloutStyle, $"{entryContext}.calloutStyle");
                            }
                            else if (entry.CalloutStyle is not null)
                            {
                                throw new GraftException(
                                    GraftErrorCodes.ActionFailed,
                                    $"{entryContext}.calloutStyle is only supported for callout annotations."
                                );
                            }

                            if (string.Equals(entry.Type, "highlight", StringComparison.Ordinal))
                            {
                                ScreenshotStyleValidation.ValidateOptionalBorderPlacement(entry.BorderPlacement, $"{entryContext}.borderPlacement");
                                ScreenshotStyleValidation.ValidateOptionalBorderOffsetPx(entry.BorderOffsetPx, $"{entryContext}.borderOffsetPx");
                            }
                            else if (entry.BorderPlacement is not null || entry.BorderOffsetPx is not null)
                            {
                                throw new GraftException(
                                    GraftErrorCodes.ActionFailed,
                                    $"{entryContext} borderPlacement and borderOffsetPx are only supported on highlight annotations."
                                );
                            }

                            ScreenshotStyleValidation.ValidateStyle(entry.Style, $"{entryContext}.style");
                        }
                    }

                    break;

                case SelectOperation select when select.Key is null && select.Index is null:
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{i}] select requires either 'key' or 'index'.");

                case GetCellTextOperation getCellText:
                    ValidateCellOperation(
                        i,
                        ScenarioActions.GetCellText,
                        getCellText.Row,
                        getCellText.RowWhere,
                        getCellText.Column,
                        getCellText.ColumnKey
                    );
                    break;

                case SetCellValueOperation setCellValue:
                    ValidateCellOperation(
                        i,
                        ScenarioActions.SetCellValue,
                        setCellValue.Row,
                        setCellValue.RowWhere,
                        setCellValue.Column,
                        setCellValue.ColumnKey
                    );
                    break;

                case SelectCellOperation selectCell:
                    ValidateCellOperation(
                        i,
                        ScenarioActions.SelectCell,
                        selectCell.Row,
                        selectCell.RowWhere,
                        selectCell.Column,
                        selectCell.ColumnKey
                    );
                    break;

                case SelectRowOperation selectRow:
                    ValidateRowCondition(i, ScenarioActions.SelectRow, selectRow.ColumnKey, selectRow.Value, selectRow.Match);
                    break;

                case ExpectCellTextOperation expectCellText:
                    ValidateCellOperation(
                        i,
                        ScenarioActions.ExpectCellText,
                        expectCellText.Row,
                        expectCellText.RowWhere,
                        expectCellText.Column,
                        expectCellText.ColumnKey
                    );
                    break;

                case ClickHumanOperation clickHuman when clickHuman.Button is not null && !MouseButtons.IsValid(clickHuman.Button):
                    throw new GraftException(
                        GraftErrorCodes.ActionFailed,
                        $"steps[{i}] clickHuman.button must be '{MouseButtons.Left}', '{MouseButtons.Right}', or '{MouseButtons.Middle}'."
                    );

                case DragOperation drag:
                    ValidateProgrammaticDragOptions(
                        i,
                        ScenarioActions.Drag,
                        drag.Button,
                        drag.Modifiers,
                        drag.Origin,
                        drag.FromOffsetX,
                        drag.FromOffsetY,
                        drag.ToOffsetX,
                        drag.ToOffsetY
                    );
                    break;

                case DragHumanOperation dragHuman:
                    ValidateProgrammaticDragOptions(
                        i,
                        ScenarioActions.DragHuman,
                        dragHuman.Button,
                        dragHuman.Modifiers,
                        dragHuman.Origin,
                        dragHuman.FromOffsetX,
                        dragHuman.FromOffsetY,
                        dragHuman.ToOffsetX,
                        dragHuman.ToOffsetY
                    );
                    break;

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

    private static void ValidateCellOperation(int stepIndex, string action, int? row, DataGridRowCondition? rowWhere, int? column, string? columnKey)
    {
        var hasRow = row is not null;
        var hasRowWhere = rowWhere is not null;
        if (hasRow == hasRowWhere)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action} requires exactly one of 'row' or 'rowWhere'.");
        }

        if (row is < 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action}.row must be a non-negative integer.");
        }

        if (rowWhere is not null)
        {
            ValidateRowCondition(stepIndex, $"{action}.rowWhere", rowWhere.ColumnKey, rowWhere.Value, rowWhere.Match);
        }

        var hasColumn = column is not null;
        var hasColumnKey = columnKey is not null;
        if (!hasColumn && !hasColumnKey)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action} requires either 'columnKey' or 'column'.");
        }

        if (hasColumn && hasColumnKey)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action} cannot set both 'column' and 'columnKey'.");
        }

        if (column is < 0)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action}.column must be a non-negative integer.");
        }

        if (hasColumnKey && string.IsNullOrWhiteSpace(columnKey))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action}.columnKey must be a non-empty string.");
        }
    }

    private static void ValidateRowCondition(int stepIndex, string context, string? columnKey, string? value, string? match)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {context}.columnKey must be a non-empty string.");
        }

        if (value is null)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {context}.value is required.");
        }

        if (!DataGridRowMatchModes.IsValid(match))
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"steps[{stepIndex}] {context}.match must be '{DataGridRowMatchModes.Exact}' or '{DataGridRowMatchModes.Contains}'."
            );
        }

        if (string.Equals(match, DataGridRowMatchModes.Contains, StringComparison.Ordinal) && value.Length == 0)
        {
            throw new GraftException(
                GraftErrorCodes.ActionFailed,
                $"steps[{stepIndex}] {context}.value must be non-empty when match is '{DataGridRowMatchModes.Contains}'."
            );
        }
    }

    private static DragOptions? BuildDragOptions(
        string? button,
        IReadOnlyList<string>? modifiers,
        string? origin,
        double? fromOffsetX,
        double? fromOffsetY,
        double? toOffsetX,
        double? toOffsetY
    )
    {
        if (
            button is null
            && (modifiers is null || modifiers.Count == 0)
            && origin is null
            && fromOffsetX is null
            && fromOffsetY is null
            && toOffsetX is null
            && toOffsetY is null
        )
        {
            return null;
        }

        return new DragOptions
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

    private static void ValidateProgrammaticDragOptions(
        int stepIndex,
        string action,
        string? button,
        IReadOnlyList<string>? modifiers,
        string? origin,
        double? fromOffsetX,
        double? fromOffsetY,
        double? toOffsetX,
        double? toOffsetY
    )
    {
        try
        {
            _ = BuildDragOptions(button, modifiers, origin, fromOffsetX, fromOffsetY, toOffsetX, toOffsetY);
        }
        catch (ArgumentException ex)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"steps[{stepIndex}] {action}: {ex.Message}", ex);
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
        public SessionHolder(WaitOptions? waitOptions)
        {
            WaitOptions = waitOptions;
        }

        public WaitOptions? WaitOptions { get; }

        public GraftSession? Session { get; set; }
    }

    private sealed class StepCounts
    {
        public int Total { get; set; }

        public int Passed { get; set; }

        public int Failed { get; set; }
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
