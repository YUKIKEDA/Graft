using System.Reflection;
using Graft.Core.Scenario;
using Graft.Core.Selectors;
using Graft.Protocol;

namespace Graft.Core.Tests;

public sealed class ScenarioRunnerTests
{
    /// <summary>
    /// Runner rejects scenarios that do not start with launch.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with only invoke
    ///
    /// Steps:
    /// - ScenarioRunner.RunAsync
    ///
    /// Expected:
    /// - GraftException action.failed about launch first
    /// </remarks>
    [Fact]
    public async Task RunAsync_WithoutLeadingLaunch_Throws()
    {
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new InvokeOperation(Selector.ByAutomationId("SampleButton"))],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("launch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner rejects a duplicate launch step before launching the first app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with two LaunchOperation entries pointing to a missing app path
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync
    ///
    /// Expected:
    /// - Throws GraftException action.failed mentioning only one launch step (not app path not found)
    /// </remarks>
    [Fact]
    public async Task RunAsync_DuplicateLaunch_ThrowsBeforeLaunch()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, null, null), new LaunchOperation(missing, null, null)],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("only one launch step", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner pre-validates programmatic select and grid operations missing both key/name and index/column.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document starting with a LaunchOperation pointing to a missing app path followed by an invalid SelectOperation or grid operation
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync for each invalid operation
    ///
    /// Expected:
    /// - Throws GraftException action.failed before attempting to start the app
    /// </remarks>
    [Theory]
    [InlineData("select")]
    [InlineData("getCellText")]
    [InlineData("setCellValue")]
    [InlineData("selectCell")]
    [InlineData("expectCellText")]
    public async Task RunAsync_ProgrammaticMissingKeyOrIndex_ThrowsBeforeLaunch(string action)
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var target = Selector.ByAutomationId("Grid");
        ScenarioOperation invalid = action switch
        {
            "select" => new SelectOperation(target, Index: null, Key: null),
            "getCellText" => new GetCellTextOperation(target, Row: 0, Column: null, ColumnKey: null),
            "setCellValue" => new SetCellValueOperation(target, Row: 0, Column: null, ColumnKey: null, Value: "x"),
            "selectCell" => new SelectCellOperation(target, Row: 0, Column: null, ColumnKey: null),
            "expectCellText" => new ExpectCellTextOperation(target, Row: 0, Column: null, ColumnKey: null, Text: "x"),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, null, null), invalid],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("requires either", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Runner pre-validates programmatic LaunchOperation initial window bounds before launching the app.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Document with a LaunchOperation targeting a missing app path and invalid initial window bounds (partial width/height pair, partial X/Y pair, or non-positive size)
    ///
    /// Steps:
    /// - Call ScenarioRunner.RunAsync for each invalid geometry case
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed before attempting to start the app, rather than ArgumentException or ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(800, null, null, null, "initialWindowHeight")]
    [InlineData(null, 600, null, null, "initialWindowWidth")]
    [InlineData(null, null, 100, null, "initialWindowY")]
    [InlineData(null, null, null, 50, "initialWindowX")]
    [InlineData(0, 600, null, null, "must be positive")]
    [InlineData(800, -10, null, null, "must be positive")]
    public async Task RunAsync_ProgrammaticInvalidInitialWindowBounds_ThrowsBeforeLaunch(
        int? width,
        int? height,
        int? x,
        int? y,
        string expectedMention
    )
    {
        var missing = Path.Combine(Path.GetTempPath(), $"graft-missing-{Guid.NewGuid():N}.exe");
        var scenario = new ScenarioDocument
        {
            Version = ScenarioDocument.CurrentVersion,
            Operations = [new LaunchOperation(missing, InitialWindowWidth: width, InitialWindowHeight: height, InitialWindowX: x, InitialWindowY: y)],
        };

        var ex = await Assert.ThrowsAsync<GraftException>(() => ScenarioRunner.RunAsync(scenario));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains(expectedMention, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ResolveScreenshotPath resolves relative paths against WorkingDirectory or cwd and leaves rooted paths unchanged.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Private static ScenarioRunner.ResolveScreenshotPath helper resolved via reflection
    /// - Relative path "shots/out.png" and a rooted temp path
    ///
    /// Steps:
    /// - Invoke ResolveScreenshotPath with relative path + WorkingDirectory, relative path + null options, and rooted path + WorkingDirectory
    ///
    /// Expected:
    /// - Relative path with WorkingDirectory resolves under WorkingDirectory
    /// - Relative path without WorkingDirectory resolves under the current directory
    /// - Rooted path is returned unchanged
    /// </remarks>
    [Fact]
    public void ResolveScreenshotPath_HandlesRelativeAndRootedPaths()
    {
        var method = typeof(ScenarioRunner).GetMethod("ResolveScreenshotPath", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var workDir = Path.Combine(Path.GetTempPath(), "graft-scenario-wd");
        var rooted = Path.Combine(Path.GetTempPath(), "graft-abs", "shot.png");

        var withWorkDir = (string)method!.Invoke(null, ["shots/out.png", new ScenarioRunOptions { WorkingDirectory = workDir }])!;
        var withoutWorkDir = (string)method.Invoke(null, ["shots/out.png", null])!;
        var rootedResult = (string)method.Invoke(null, [rooted, new ScenarioRunOptions { WorkingDirectory = workDir }])!;

        Assert.Equal(Path.GetFullPath(Path.Combine(workDir, "shots/out.png")), withWorkDir);
        Assert.Equal(Path.GetFullPath("shots/out.png"), withoutWorkDir);
        Assert.Equal(rooted, rootedResult);
    }
}
