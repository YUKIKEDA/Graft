using Graft.Core.Scenario;
using Graft.Protocol;

namespace Graft.Core.Tests;

public sealed class LaunchOptionsTests
{
    /// <summary>
    /// BuildStartInfo wires WorkingDirectory, NoBuild, and Arguments (after '--') for csproj launches.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - A csproj path, working directory, NoBuild=true, and arguments including spaces
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - FileName is dotnet, ArgumentList contains --no-build followed by '--' and each argument verbatim
    /// - WorkingDirectory is normalized to a full path
    /// </remarks>
    [Fact]
    public void BuildStartInfo_Csproj_WiresWorkingDirectoryNoBuildAndArguments()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "graft-workdir");
        var args = new[] { "--flag", "value with spaces" };

        var psi = AppProcessLauncher.BuildStartInfo(
            "App.csproj",
            "pipe",
            "token",
            "GraftTest",
            workingDirectory: workDir,
            arguments: args,
            noBuild: true
        );

        Assert.Equal("dotnet", psi.FileName);
        Assert.Equal(Path.GetFullPath(workDir), psi.WorkingDirectory);
        Assert.Equal(["run", "--project", "App.csproj", "-c", "GraftTest", "--no-build", "--", "--flag", "value with spaces"], psi.ArgumentList);
    }

    /// <summary>
    /// BuildStartInfo passes Arguments directly to executable launches without dotnet run flags.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - An exe path, NoBuild=true, and two arguments
    ///
    /// Steps:
    /// - Call AppProcessLauncher.BuildStartInfo
    ///
    /// Expected:
    /// - FileName is App.exe and ArgumentList contains only the two arguments verbatim
    /// </remarks>
    [Fact]
    public void BuildStartInfo_Executable_WiresArgumentsDirectly()
    {
        var psi = AppProcessLauncher.BuildStartInfo("App.exe", "pipe", "token", "GraftTest", arguments: ["--mode", "headless"], noBuild: true);

        Assert.Equal("App.exe", psi.FileName);
        Assert.Equal(["--mode", "headless"], psi.ArgumentList);
    }

    /// <summary>
    /// ScenarioJson parses extended launch options into LaunchOperation.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch step with workingDirectory, arguments, noBuild, and initial window geometry
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse
    ///
    /// Expected:
    /// - LaunchOperation carries every parsed option accurately
    /// </remarks>
    [Fact]
    public void Parse_LaunchWithExtendedOptions_PopulatesLaunchOperation()
    {
        const string json = """
            {
              "v": 1,
              "steps": [
                {
                  "action": "launch",
                  "appPath": "App.csproj",
                  "workingDirectory": "sub",
                  "arguments": ["--seed", "hello world"],
                  "noBuild": true,
                  "initialWindowWidth": 1280,
                  "initialWindowHeight": 720,
                  "initialWindowX": 100,
                  "initialWindowY": 50
                }
              ]
            }
            """;

        var doc = ScenarioJson.Parse(json);
        var launch = Assert.IsType<LaunchOperation>(Assert.Single(doc.Operations));
        Assert.Equal("sub", launch.WorkingDirectory);
        Assert.Equal(["--seed", "hello world"], launch.Arguments);
        Assert.True(launch.NoBuild);
        Assert.Equal(1280, launch.InitialWindowWidth);
        Assert.Equal(720, launch.InitialWindowHeight);
        Assert.Equal(100, launch.InitialWindowX);
        Assert.Equal(50, launch.InitialWindowY);
    }

    /// <summary>
    /// ScenarioJson rejects invalid extended launch options.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Scenario JSON launch steps with zero width, non-string argument, and non-boolean noBuild
    ///
    /// Steps:
    /// - Call ScenarioJson.Parse for each payload
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 0 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowWidth": 800 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowHeight": 600 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowX": 10 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "initialWindowY": 20 }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "arguments": [123] }""")]
    [InlineData("""{ "action": "launch", "appPath": "App.exe", "noBuild": "yes" }""")]
    public void Parse_LaunchWithInvalidExtendedOptions_ThrowsGraftException(string stepJson)
    {
        var json = $$"""{ "v": 1, "steps": [ {{stepJson}} ] }""";
        var ex = Assert.Throws<GraftException>(() => ScenarioJson.Parse(json));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
    }

    /// <summary>
    /// Application.LaunchAsync rejects non-positive initial window dimensions before spawning a process.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with InitialWindowWidth=0 or InitialWindowHeight=-10
    ///
    /// Steps:
    /// - Call Application.LaunchAsync
    ///
    /// Expected:
    /// - Throws ArgumentOutOfRangeException
    /// </remarks>
    [Theory]
    [InlineData(0, null)]
    [InlineData(null, -10)]
    public async Task LaunchAsync_NonPositiveWindowSize_ThrowsArgumentOutOfRangeException(int? width, int? height)
    {
        var options = new LaunchOptions
        {
            AppPath = "missing.exe",
            InitialWindowWidth = width,
            InitialWindowHeight = height,
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Application.LaunchAsync(options));
    }

    /// <summary>
    /// Application.LaunchAsync rejects half-specified initial window size or position pairs and timeouts exceeding CancelAfter limits.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - LaunchOptions with only one dimension or coordinate, or timeout of 5,000,000 seconds
    ///
    /// Steps:
    /// - Call Application.LaunchAsync
    ///
    /// Expected:
    /// - Throws ArgumentException for half-specified pairs and ArgumentOutOfRangeException for oversized timeout
    /// </remarks>
    [Fact]
    public async Task LaunchAsync_HalfSpecifiedBoundsOrOversizedTimeout_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", InitialWindowWidth = 800 })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", InitialWindowX = 10 })
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Application.LaunchAsync(new LaunchOptions { AppPath = "missing.exe", Timeout = TimeSpan.FromSeconds(5_000_000) })
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Application.ConnectAsync("pipe", "token", TimeSpan.FromSeconds(5_000_000)));
    }
}
