using System.Diagnostics;
using System.Text.Json;
using Graft.Core;
using Graft.Core.Scenario;
using Graft.McpServer.Security;
using Graft.McpServer.Session;
using Graft.McpServer.Tools;
using Graft.Protocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Graft.McpServer.Tests;

/// <summary>
/// Path confinement for MCP-supplied paths (#87 / #88). Mutates process environment, so it runs in the serial collection.
/// </summary>
[Collection(McpUiCollection.Name)]
public sealed class McpPathPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "graft-mcp-root-" + Guid.NewGuid().ToString("N"));

    public McpPathPolicyTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, _root);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, null);
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    /// <summary>
    /// Paths inside the allowed root resolve to full paths.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - EnsureAllowed for the root itself and a nested file
    ///
    /// Expected:
    /// - Both return their normalized full path
    /// </remarks>
    [Fact]
    public void EnsureAllowed_InsideRoot_ReturnsFullPath()
    {
        var nested = Path.Combine(_root, "sub", "shot.png");

        Assert.Equal(Path.GetFullPath(nested), McpPathPolicy.EnsureAllowed(nested, "path"));
        Assert.Equal(Path.GetFullPath(_root), McpPathPolicy.EnsureAllowed(_root, "path"));
    }

    /// <summary>
    /// Traversal, sibling-prefix, and unrelated absolute paths are rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - EnsureAllowed for root/../x, a sibling directory sharing the root's name prefix, and an unrelated temp path
    ///
    /// Expected:
    /// - Each throws GraftException action.failed naming the allowed roots
    /// </remarks>
    [Fact]
    public void EnsureAllowed_OutsideRoot_Throws()
    {
        var candidates = new[]
        {
            Path.Combine(_root, "..", "escape.png"),
            _root + "-sibling" + Path.DirectorySeparatorChar + "x.png",
            Path.Combine(Path.GetTempPath(), "elsewhere.exe"),
        };

        foreach (var candidate in candidates)
        {
            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(candidate, "path"));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains(McpPathPolicy.AllowedRootsEnvironmentVariable, ex.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// GRAFT_MCP_ALLOW_ANY_PATH=1 disables confinement.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOW_ANY_PATH=1
    ///
    /// Steps:
    /// - EnsureAllowed for a path outside the configured root
    ///
    /// Expected:
    /// - Returns the full path without throwing
    /// </remarks>
    [Fact]
    public void EnsureAllowed_AllowAnyPath_DisablesConfinement()
    {
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowAnyPathEnvironmentVariable, "1");
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere.exe");

        Assert.Equal(Path.GetFullPath(outside), McpPathPolicy.EnsureAllowed(outside, "path"));
    }

    /// <summary>
    /// graft_run_scenario rejects a Scenario whose screenshot path escapes the allowed root, before launching anything.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - RunScenario with inline JSON: launch (app inside root) + screenshot to ../../evil.png
    ///
    /// Expected:
    /// - IsError; code action.failed; message mentions screenshot.path
    /// </remarks>
    [Fact]
    public async Task RunScenario_ScreenshotPathOutsideRoot_IsRejected()
    {
        var app = JsonSerializer.Serialize(Path.Combine(_root, "App.exe"));
        var evil = JsonSerializer.Serialize(Path.Combine(_root, "..", "..", "evil.png"));
        var json = $$"""
            {
              "v": 1,
              "name": "escape",
              "steps": [
                { "action": "launch", "appPath": {{app}} },
                { "action": "screenshot", "path": {{evil}} }
              ]
            }
            """;

        var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(scenarioJson: json);

        Assert.True(result.IsError);
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains("screenshot.path", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// graft_launch over stdio refuses an appPath outside the server's allowed roots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - MCP server started with GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - CallToolAsync graft_launch with an appPath outside the root
    ///
    /// Expected:
    /// - IsError; code action.failed; message says outside the allowed roots
    /// </remarks>
    [Fact]
    public async Task Launch_AppPathOutsideRoot_IsRejectedOverStdio()
    {
        var serverDll = Path.Combine(AppContext.BaseDirectory, "Graft.McpServer.dll");
        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "Graft.McpServer",
                Command = "dotnet",
                Arguments = ["exec", serverDll],
                EnvironmentVariables = new Dictionary<string, string?> { [McpPathPolicy.AllowedRootsEnvironmentVariable] = _root },
            }
        );
        await using var client = await McpClient.CreateAsync(transport);

        var outside = Path.Combine(Path.GetTempPath(), "not-allowed", "App.exe");
        var result = await client.CallToolAsync("graft_launch", new Dictionary<string, object?> { ["appPath"] = outside });

        Assert.True(result.IsError);
        using var doc = JsonDocument.Parse(GetText(result));
        Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
        Assert.Contains("outside the allowed roots", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Paths through an NTFS directory junction pointing outside the allowed root are rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Outside temp directory with an existing file and an existing subdirectory
    /// - NTFS directory junction inside temp root targeting the outside directory
    ///
    /// Steps:
    /// - EnsureAllowed for an existing file, a non-existent file, a non-existent file under an existing subdirectory, and a nested non-existent path through the junction
    ///
    /// Expected:
    /// - Each throws GraftException action.failed naming GRAFT_MCP_ALLOWED_ROOTS
    /// </remarks>
    [Fact]
    public void EnsureAllowed_JunctionPointingOutsideRoot_Throws()
    {
        var outside = CreateTempDirectory("graft-mcp-outside-");
        var junction = Path.Combine(_root, "escape");
        try
        {
            var existingFile = Path.Combine(outside, "existing.txt");
            File.WriteAllText(existingFile, "data");
            Directory.CreateDirectory(Path.Combine(outside, "real-sub"));
            CreateJunction(junction, outside);

            var candidates = new[]
            {
                Path.Combine(junction, "existing.txt"),
                Path.Combine(junction, "new-shot.png"),
                Path.Combine(junction, "real-sub", "new-shot.png"),
                Path.Combine(junction, "nested", "dir", "new-shot.png"),
            };

            foreach (var candidate in candidates)
            {
                var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(candidate, "path"));
                Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
                Assert.Contains(McpPathPolicy.AllowedRootsEnvironmentVariable, ex.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            DeleteJunction(junction);
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// Paths through an NTFS directory junction targeting another directory inside the allowed root are permitted.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Directory real-inside inside temp root and junction alias-inside targeting real-inside
    ///
    /// Steps:
    /// - EnsureAllowed for an existing file and a non-existent file through alias-inside
    ///
    /// Expected:
    /// - Both return the canonical path under real-inside
    /// </remarks>
    [Fact]
    public void EnsureAllowed_JunctionPointingInsideRoot_ReturnsCanonicalPath()
    {
        var realInside = Path.Combine(_root, "real-inside");
        Directory.CreateDirectory(realInside);
        var existingFile = Path.Combine(realInside, "existing.txt");
        File.WriteAllText(existingFile, "data");
        var junction = Path.Combine(_root, "alias-inside");
        try
        {
            CreateJunction(junction, realInside);

            var throughExisting = Path.Combine(junction, "existing.txt");
            var throughMissing = Path.Combine(junction, "sub", "shot.png");

            Assert.Equal(Path.GetFullPath(existingFile), McpPathPolicy.EnsureAllowed(throughExisting, "path"));
            Assert.Equal(Path.GetFullPath(Path.Combine(realInside, "sub", "shot.png")), McpPathPolicy.EnsureAllowed(throughMissing, "path"));
        }
        finally
        {
            DeleteJunction(junction);
        }
    }

    /// <summary>
    /// Allowed roots that traverse an NTFS directory junction are canonicalized so target paths match.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Temp target directory outside temp root
    /// - NTFS directory junction inside temp root targeting that directory
    /// - GRAFT_MCP_ALLOWED_ROOTS set to the junction path
    ///
    /// Steps:
    /// - Read GetAllowedRoots and call EnsureAllowed for both the junction path and the target path
    ///
    /// Expected:
    /// - GetAllowedRoots returns the canonical target path, and both EnsureAllowed calls return the canonical file path
    /// </remarks>
    [Fact]
    public void EnsureAllowed_AllowedRootViaJunction_MatchesCanonicalTarget()
    {
        var targetRoot = CreateTempDirectory("graft-mcp-target-");
        var rootAlias = Path.Combine(_root, "root-alias");
        try
        {
            CreateJunction(rootAlias, targetRoot);
            Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, rootAlias);

            var expectedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetRoot));
            var expectedFile = Path.GetFullPath(Path.Combine(targetRoot, "sub", "shot.png"));

            Assert.Equal([expectedRoot], McpPathPolicy.GetAllowedRoots());
            Assert.Equal(expectedFile, McpPathPolicy.EnsureAllowed(Path.Combine(rootAlias, "sub", "shot.png"), "path"));
            Assert.Equal(expectedFile, McpPathPolicy.EnsureAllowed(Path.Combine(targetRoot, "sub", "shot.png"), "path"));
        }
        finally
        {
            DeleteJunction(rootAlias);
            TryDeleteDirectory(targetRoot);
        }
    }

    /// <summary>
    /// Chained intermediate junctions that ultimately escape the allowed root are rejected.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Temp root contains junction alias targeting mid, and mid contains junction escape targeting outside
    ///
    /// Steps:
    /// - EnsureAllowed for a non-existent file traversing alias/escape/shot.png
    ///
    /// Expected:
    /// - Throws GraftException action.failed naming GRAFT_MCP_ALLOWED_ROOTS
    /// </remarks>
    [Fact]
    public void EnsureAllowed_ChainedJunctionPointingOutsideRoot_Throws()
    {
        var outside = CreateTempDirectory("graft-mcp-outside-");
        var mid = Path.Combine(_root, "mid");
        var innerEscape = Path.Combine(mid, "escape");
        var outerAlias = Path.Combine(_root, "alias");
        try
        {
            Directory.CreateDirectory(mid);
            CreateJunction(innerEscape, outside);
            CreateJunction(outerAlias, mid);

            var candidate = Path.Combine(outerAlias, "escape", "shot.png");
            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(candidate, "path"));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains(McpPathPolicy.AllowedRootsEnvironmentVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            DeleteJunction(outerAlias);
            DeleteJunction(innerEscape);
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// A dangling junction whose target no longer exists is rejected with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - NTFS directory junction created to an outside directory that is then deleted
    ///
    /// Steps:
    /// - EnsureAllowed for a file path under the dangling junction
    ///
    /// Expected:
    /// - Throws GraftException action.failed
    /// </remarks>
    [Fact]
    public void EnsureAllowed_DanglingJunctionPointingOutsideRoot_Throws()
    {
        var vanished = CreateTempDirectory("graft-mcp-vanished-");
        var dangling = Path.Combine(_root, "dangling");
        try
        {
            CreateJunction(dangling, vanished);
            Directory.Delete(vanished);

            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(Path.Combine(dangling, "shot.png"), "path"));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
        finally
        {
            DeleteJunction(dangling);
            TryDeleteDirectory(vanished);
        }
    }

    /// <summary>
    /// A deep directory junction cycle exceeding the resolution hop limit throws GraftException with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Directory cycle-a contains junction to-b targeting cycle-b, and cycle-b contains junction to-a targeting cycle-a
    ///
    /// Steps:
    /// - EnsureAllowed for a path traversing to-b and to-a repeatedly beyond the hop limit
    ///
    /// Expected:
    /// - Throws GraftException action.failed
    /// </remarks>
    [Fact]
    public void EnsureAllowed_JunctionCycle_ThrowsActionFailed()
    {
        var dirA = Path.Combine(_root, "cycle-a");
        var dirB = Path.Combine(_root, "cycle-b");
        var toB = Path.Combine(dirA, "to-b");
        var toA = Path.Combine(dirB, "to-a");
        try
        {
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            CreateJunction(toB, dirB);
            CreateJunction(toA, dirA);

            var segments = new List<string> { toB };
            for (var i = 0; i < 18; i++)
            {
                segments.Add("to-a");
                segments.Add("to-b");
            }

            segments.Add("file.txt");
            var cyclicPath = Path.Combine([.. segments]);

            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(cyclicPath, "path"));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        }
        finally
        {
            DeleteJunction(toB);
            DeleteJunction(toA);
        }
    }

    /// <summary>
    /// graft_run_scenario rejects a Scenario whose screenshot path escapes the allowed root through a junction.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - NTFS directory junction inside temp root targeting an outside directory
    ///
    /// Steps:
    /// - RunScenario with inline JSON: launch (app inside root) + screenshot to junction/evil.png
    ///
    /// Expected:
    /// - IsError; code action.failed; message mentions screenshot.path
    /// </remarks>
    [Fact]
    public async Task RunScenario_ScreenshotPathThroughJunctionOutsideRoot_IsRejected()
    {
        var outside = CreateTempDirectory("graft-mcp-outside-");
        var junction = Path.Combine(_root, "escape");
        try
        {
            CreateJunction(junction, outside);
            var app = JsonSerializer.Serialize(Path.Combine(_root, "App.exe"));
            var evil = JsonSerializer.Serialize(Path.Combine(junction, "evil.png"));
            var json = $$"""
                {
                  "v": 1,
                  "name": "escape-junction",
                  "steps": [
                    { "action": "launch", "appPath": {{app}} },
                    { "action": "screenshot", "path": {{evil}} }
                  ]
                }
                """;

            var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(scenarioJson: json);

            Assert.True(result.IsError);
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("screenshot.path", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            DeleteJunction(junction);
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// Windows NTFS alternate data stream syntax is rejected even inside an allowed root.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running on Windows
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - Call EnsureAllowed with ADS paths (absolute :ads, :$DATA, relative :ads, and leading colon)
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Theory]
    [InlineData("shot.png:ads")]
    [InlineData("shot.png:$DATA")]
    [InlineData(":ads")]
    public void EnsureAllowed_AlternateDataStream_ThrowsActionFailed(string relativeCandidate)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var absoluteCandidate = relativeCandidate.StartsWith(':') ? relativeCandidate : Path.Combine(_root, relativeCandidate);
        var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(absoluteCandidate, "path"));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("alternate data streams", ex.Message, StringComparison.OrdinalIgnoreCase);

        if (!relativeCandidate.StartsWith(':'))
        {
            var relEx = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(relativeCandidate, "path"));
            Assert.Equal(GraftErrorCodes.ActionFailed, relEx.Code);
        }
    }

    /// <summary>
    /// Windows device path prefixes are rejected by EnsureAllowed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running on Windows
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - Call EnsureAllowed with \\?\, \\.\, //?/, and //./ prefixed paths
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed mentioning device path prefix
    /// </remarks>
    [Theory]
    [InlineData(@"\\?\")]
    [InlineData(@"\\.\")]
    [InlineData("//?/")]
    [InlineData("//./")]
    public void EnsureAllowed_WindowsDevicePrefix_ThrowsActionFailed(string prefix)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var candidate = prefix + Path.Combine(_root, "shot.png");
        var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed(candidate, "path"));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("device path prefix", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Malformed GRAFT_MCP_ALLOWED_ROOTS entries and embedded NUL paths throw GraftException with action.failed.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS set to an NTFS ADS path or device prefix on Windows
    /// - EnsureAllowed called with a path containing an embedded NUL character
    ///
    /// Steps:
    /// - Call EnsureAllowed with "bad\0root"
    /// - On Windows, call GetAllowedRoots with ADS and device-prefix entries
    ///
    /// Expected:
    /// - Each throws GraftException with code action.failed
    /// </remarks>
    [Fact]
    public void GetAllowedRoots_MalformedEntry_ThrowsActionFailed()
    {
        // Windows environment variables truncate at NUL, so exercise Path.GetFullPath error wrapping via EnsureAllowed.
        var nullEx = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureAllowed("bad\0root", "path"));
        Assert.Equal(GraftErrorCodes.ActionFailed, nullEx.Code);
        Assert.Contains("not a valid path", nullEx.Message, StringComparison.OrdinalIgnoreCase);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, Path.Combine(_root, "sub:ads"));
        var adsEx = Assert.Throws<GraftException>(() => McpPathPolicy.GetAllowedRoots());
        Assert.Equal(GraftErrorCodes.ActionFailed, adsEx.Code);

        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, @"\\?\" + _root);
        var devEx = Assert.Throws<GraftException>(() => McpPathPolicy.GetAllowedRoots());
        Assert.Equal(GraftErrorCodes.ActionFailed, devEx.Code);
    }

    /// <summary>
    /// GRAFT_MCP_ALLOWED_ROOTS containing only separators and whitespace throws a clear configuration error.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS set to separator characters and whitespace (e.g. ";; ")
    ///
    /// Steps:
    /// - Call GetAllowedRoots
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed stating no valid root directories were configured
    /// </remarks>
    [Fact]
    public void GetAllowedRoots_SeparatorsOnly_ThrowsConfigurationError()
    {
        var sep = Path.PathSeparator;
        Environment.SetEnvironmentVariable(McpPathPolicy.AllowedRootsEnvironmentVariable, $"{sep} {sep}{sep}");

        var ex = Assert.Throws<GraftException>(() => McpPathPolicy.GetAllowedRoots());
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("no valid root directories", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// EnsureScenarioAllowed rejects launch.workingDirectory outside allowed roots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Scenario launch operation whose AppPath is inside root and WorkingDirectory is outside root
    ///
    /// Steps:
    /// - Call McpPathPolicy.EnsureScenarioAllowed
    ///
    /// Expected:
    /// - Throws GraftException action.failed naming launch.workingDirectory
    /// </remarks>
    [Fact]
    public void EnsureScenarioAllowed_WorkingDirectoryOutsideRoot_Throws()
    {
        var outside = CreateTempDirectory("graft-mcp-wd-outside-");
        try
        {
            var document = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new LaunchOperation(Path.Combine(_root, "App.exe"), WorkingDirectory: outside)],
            };

            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureScenarioAllowed(document, appPathOverride: null));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains("launch.workingDirectory", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// CanonicalizeScenario rewrites relative launch, screenshot, and dialog paths against server CWD so launch.workingDirectory cannot escape allowed roots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Server Environment.CurrentDirectory temporarily set to temp root\a\b
    /// - Scenario sets launch.workingDirectory to temp root and uses relative ..\..\ paths for screenshot and file/folder dialog operations
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario with and without appPathOverride
    ///
    /// Expected:
    /// - All relative paths (including armOpenFile.paths) are rewritten to canonical full paths under temp root
    /// - When appPathOverride is supplied, launch.AppPath is left untouched while WorkingDirectory and dialog/screenshot paths are canonicalized
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_RelativeDialogPathsWithWorkingDirectory_RewritesToCanonicalPaths()
    {
        var nestedCwd = Path.Combine(_root, "a", "b");
        Directory.CreateDirectory(nestedCwd);
        var previousCwd = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = nestedCwd;
            var document = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Name = "relative-escape-check",
                Operations =
                [
                    new LaunchOperation(@"..\..\App.exe", WorkingDirectory: _root),
                    new ScreenshotOperation(@"..\..\shot.png", SidecarPath: @"..\..\shot.graft.json"),
                    new ArmOpenFileOperation(@"..\..\single.txt"),
                    new ArmOpenFileOperation(@"..\..\m1.txt", [@"..\..\m1.txt", @"..\..\m2.txt"]),
                    new ArmSaveFileOperation(@"..\..\escaped.txt"),
                    new ArmOpenFolderOperation(@"..\..\folder"),
                    new DropFilesOperation(Graft.Core.Selectors.Selector.ByAutomationId("DropZone"), [@"..\..\drop1.txt", @"..\..\drop2.png"]),
                ],
            };

            var canonical = McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null);
            Assert.Equal("relative-escape-check", canonical.Name);
            var launch = Assert.IsType<LaunchOperation>(canonical.Operations[0]);
            Assert.Equal(Path.Combine(_root, "App.exe"), launch.AppPath);
            Assert.Equal(Path.GetFullPath(_root), launch.WorkingDirectory);
            var shot = Assert.IsType<ScreenshotOperation>(canonical.Operations[1]);
            Assert.Equal(Path.Combine(_root, "shot.png"), shot.Path);
            Assert.Equal(Path.Combine(_root, "shot.graft.json"), shot.SidecarPath);
            var openSingle = Assert.IsType<ArmOpenFileOperation>(canonical.Operations[2]);
            Assert.Equal(Path.Combine(_root, "single.txt"), openSingle.Path);
            Assert.Null(openSingle.Paths);
            var openMulti = Assert.IsType<ArmOpenFileOperation>(canonical.Operations[3]);
            Assert.Equal(Path.Combine(_root, "m1.txt"), openMulti.Path);
            Assert.Equal([Path.Combine(_root, "m1.txt"), Path.Combine(_root, "m2.txt")], openMulti.Paths);
            var save = Assert.IsType<ArmSaveFileOperation>(canonical.Operations[4]);
            Assert.Equal(Path.Combine(_root, "escaped.txt"), save.Path);
            var folder = Assert.IsType<ArmOpenFolderOperation>(canonical.Operations[5]);
            Assert.Equal(Path.Combine(_root, "folder"), folder.Path);
            var dropFiles = Assert.IsType<DropFilesOperation>(canonical.Operations[6]);
            Assert.Equal([Path.Combine(_root, "drop1.txt"), Path.Combine(_root, "drop2.png")], dropFiles.Paths);

            var overridden = McpPathPolicy.CanonicalizeScenario(
                new ScenarioDocument
                {
                    Version = ScenarioDocument.CurrentVersion,
                    Operations = [new LaunchOperation(@"C:\ignored\override.exe", WorkingDirectory: @"..\..\")],
                },
                appPathOverride: Path.Combine(_root, "Override.exe")
            );
            var overriddenLaunch = Assert.IsType<LaunchOperation>(overridden.Operations[0]);
            Assert.Equal(@"C:\ignored\override.exe", overriddenLaunch.AppPath);
            Assert.NotNull(overriddenLaunch.WorkingDirectory);
            Assert.Equal(Path.GetFullPath(_root), Path.TrimEndingDirectorySeparator(overriddenLaunch.WorkingDirectory));
        }
        finally
        {
            Environment.CurrentDirectory = previousCwd;
        }
    }

    /// <summary>
    /// EnsureScenarioAllowed rejects dropFiles paths outside the allowed roots.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Scenario document containing a dropFiles step with a path outside the temp root
    ///
    /// Steps:
    /// - Call McpPathPolicy.EnsureScenarioAllowed
    ///
    /// Expected:
    /// - Throws GraftException with code action.failed naming dropFiles.paths
    /// </remarks>
    [Fact]
    public void EnsureScenarioAllowed_DropFilesOutsideRoot_Throws()
    {
        var outside = Path.Combine(Path.GetTempPath(), "graft-outside-" + Guid.NewGuid().ToString("N"), "secret.txt");
        var appPath = Path.Combine(_root, "App.csproj");
        var json = $$"""
            {
              "v": 1,
              "steps": [
                { "action": "launch", "appPath": {{System.Text.Json.JsonSerializer.Serialize(appPath)}} },
                { "action": "dropFiles", "automationId": "DropZone", "paths": [{{System.Text.Json.JsonSerializer.Serialize(outside)}}] }
              ]
            }
            """;
        var doc = Graft.Core.Scenario.ScenarioJson.Parse(json);

        var ex = Assert.Throws<GraftException>(() => McpPathPolicy.EnsureScenarioAllowed(doc, appPathOverride: null));
        Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
        Assert.Contains("dropFiles.paths", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// CanonicalizeScenario recursively rewrites relative paths inside single and nested GroupOperation blocks.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Server Environment.CurrentDirectory temporarily set to temp root\a\b
    /// - Scenario wraps relative ..\..\ screenshot, dialog, and dropFiles operations inside single and nested GroupOperation blocks
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario without appPathOverride
    /// - Call McpPathPolicy.CanonicalizeScenario with appPathOverride for a nested LaunchOperation
    ///
    /// Expected:
    /// - Every nested screenshot, armOpenFile (single and paths), armSaveFile, armOpenFolder, dropFiles, and launch path is rewritten to a canonical full path under temp root
    /// - When appPathOverride is supplied, the nested launch.AppPath is left untouched while WorkingDirectory is canonicalized
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_NestedGroupWithRelativePaths_RewritesToCanonicalPaths()
    {
        var nestedCwd = Path.Combine(_root, "a", "b");
        Directory.CreateDirectory(nestedCwd);
        var previousCwd = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = nestedCwd;
            var document = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Name = "nested-relative",
                Operations =
                [
                    new GroupOperation(
                        "outer",
                        [
                            new ScreenshotOperation(@"..\..\outer-shot.png"),
                            new GroupOperation(
                                "inner",
                                [
                                    new ArmOpenFileOperation(@"..\..\single.txt"),
                                    new ArmOpenFileOperation(@"..\..\m1.txt", [@"..\..\m1.txt", @"..\..\m2.txt"]),
                                    new ArmSaveFileOperation(@"..\..\save.txt"),
                                    new ArmOpenFolderOperation(@"..\..\folder"),
                                    new DropFilesOperation(
                                        Graft.Core.Selectors.Selector.ByAutomationId("DropZone"),
                                        [@"..\..\drop1.txt", @"..\..\drop2.png"]
                                    ),
                                ]
                            ),
                        ]
                    ),
                ],
            };

            var canonical = McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null);
            var outer = Assert.IsType<GroupOperation>(Assert.Single(canonical.Operations));
            var outerShot = Assert.IsType<ScreenshotOperation>(outer.Steps[0]);
            Assert.Equal(Path.Combine(_root, "outer-shot.png"), outerShot.Path);
            var inner = Assert.IsType<GroupOperation>(outer.Steps[1]);
            var openSingle = Assert.IsType<ArmOpenFileOperation>(inner.Steps[0]);
            Assert.Equal(Path.Combine(_root, "single.txt"), openSingle.Path);
            Assert.Null(openSingle.Paths);
            var openMulti = Assert.IsType<ArmOpenFileOperation>(inner.Steps[1]);
            Assert.Equal(Path.Combine(_root, "m1.txt"), openMulti.Path);
            Assert.Equal([Path.Combine(_root, "m1.txt"), Path.Combine(_root, "m2.txt")], openMulti.Paths);
            var save = Assert.IsType<ArmSaveFileOperation>(inner.Steps[2]);
            Assert.Equal(Path.Combine(_root, "save.txt"), save.Path);
            var folder = Assert.IsType<ArmOpenFolderOperation>(inner.Steps[3]);
            Assert.Equal(Path.Combine(_root, "folder"), folder.Path);
            var dropFiles = Assert.IsType<DropFilesOperation>(inner.Steps[4]);
            Assert.Equal([Path.Combine(_root, "drop1.txt"), Path.Combine(_root, "drop2.png")], dropFiles.Paths);

            var overridden = McpPathPolicy.CanonicalizeScenario(
                new ScenarioDocument
                {
                    Version = ScenarioDocument.CurrentVersion,
                    Operations = [new GroupOperation("outer", [new LaunchOperation(@"C:\ignored\override.exe", WorkingDirectory: @"..\..\")])],
                },
                appPathOverride: Path.Combine(_root, "Override.exe")
            );
            var overriddenGroup = Assert.IsType<GroupOperation>(Assert.Single(overridden.Operations));
            var overriddenLaunch = Assert.IsType<LaunchOperation>(Assert.Single(overriddenGroup.Steps));
            Assert.Equal(@"C:\ignored\override.exe", overriddenLaunch.AppPath);
            Assert.NotNull(overriddenLaunch.WorkingDirectory);
            Assert.Equal(Path.GetFullPath(_root), Path.TrimEndingDirectorySeparator(overriddenLaunch.WorkingDirectory));
        }
        finally
        {
            Environment.CurrentDirectory = previousCwd;
        }
    }

    /// <summary>
    /// CanonicalizeScenario rejects paths outside the allowed root inside nested GroupOperation blocks.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - Outside temp directory path
    ///
    /// Steps:
    /// - Wrap screenshot, armOpenFile (path and paths), armSaveFile, armOpenFolder, dropFiles, and launch (appPath and workingDirectory) inside two levels of GroupOperation
    /// - Call McpPathPolicy.CanonicalizeScenario on each document
    ///
    /// Expected:
    /// - Each throws GraftException action.failed naming the offending field
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_NestedGroupOutsideRoot_Throws()
    {
        var outside = CreateTempDirectory("graft-mcp-nested-outside-");
        try
        {
            var outsideFile = Path.Combine(outside, "escape.txt");
            var insideFile = Path.Combine(_root, "inside.txt");
            var cases = new (string Purpose, ScenarioOperation Operation)[]
            {
                ("screenshot.path", new ScreenshotOperation(Path.Combine(outside, "evil.png"))),
                ("armOpenFile.path", new ArmOpenFileOperation(outsideFile)),
                ("armOpenFile.paths", new ArmOpenFileOperation(insideFile, [insideFile, outsideFile])),
                ("armSaveFile.path", new ArmSaveFileOperation(outsideFile)),
                ("armOpenFolder.path", new ArmOpenFolderOperation(outside)),
                ("dropFiles.paths", new DropFilesOperation(Graft.Core.Selectors.Selector.ByAutomationId("DropZone"), [insideFile, outsideFile])),
                ("launch.appPath", new LaunchOperation(Path.Combine(outside, "App.exe"))),
                ("launch.workingDirectory", new LaunchOperation(Path.Combine(_root, "App.exe"), WorkingDirectory: outside)),
            };

            foreach (var (purpose, operation) in cases)
            {
                var document = new ScenarioDocument
                {
                    Version = ScenarioDocument.CurrentVersion,
                    Operations = [new GroupOperation("outer", [new GroupOperation("inner", [operation])])],
                };

                var ex = Assert.Throws<GraftException>(() => McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null));
                Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
                Assert.Contains(purpose, ex.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// graft_run_scenario rejects a Scenario whose screenshot path inside nested groups escapes through a junction.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    /// - NTFS directory junction inside temp root targeting an outside directory
    ///
    /// Steps:
    /// - RunScenario with inline JSON placing screenshot to junction/evil.png inside nested group blocks
    ///
    /// Expected:
    /// - IsError; code action.failed; message mentions screenshot.path
    /// </remarks>
    [Fact]
    public async Task RunScenario_NestedGroupScreenshotThroughJunctionOutsideRoot_IsRejected()
    {
        var outside = CreateTempDirectory("graft-mcp-nested-junc-");
        var junction = Path.Combine(_root, "escape");
        try
        {
            CreateJunction(junction, outside);
            var app = JsonSerializer.Serialize(Path.Combine(_root, "App.exe"));
            var evil = JsonSerializer.Serialize(Path.Combine(junction, "evil.png"));
            var json = $$"""
                {
                  "v": 1,
                  "name": "escape-nested-junction",
                  "steps": [
                    { "action": "launch", "appPath": {{app}} },
                    {
                      "action": "group",
                      "name": "outer",
                      "steps": [
                        {
                          "action": "group",
                          "name": "inner",
                          "steps": [
                            { "action": "screenshot", "path": {{evil}} }
                          ]
                        }
                      ]
                    }
                  ]
                }
                """;

            var result = await new GraftRunScenarioTool(new GraftSessionHub()).RunScenario(scenarioJson: json);

            Assert.True(result.IsError);
            using var doc = JsonDocument.Parse(GetText(result));
            Assert.Equal(GraftErrorCodes.ActionFailed, doc.RootElement.GetProperty("code").GetString());
            Assert.Contains("screenshot.path", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            DeleteJunction(junction);
            TryDeleteDirectory(outside);
        }
    }

    /// <summary>
    /// CanonicalizeScenario rejects Windows NTFS alternate data streams inside nested GroupOperation blocks.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Running on Windows
    /// - GRAFT_MCP_ALLOWED_ROOTS = temp root
    ///
    /// Steps:
    /// - Wrap screenshot, armOpenFile (path and paths), armSaveFile, armOpenFolder, and dropFiles with ADS paths inside nested GroupOperation blocks
    /// - Call McpPathPolicy.CanonicalizeScenario on each document
    ///
    /// Expected:
    /// - Each throws GraftException action.failed mentioning alternate data streams
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_NestedGroupAlternateDataStream_ThrowsActionFailed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var adsPath = Path.Combine(_root, "shot.png:ads");
        var insideFile = Path.Combine(_root, "inside.txt");
        ScenarioOperation[] operations =
        [
            new ScreenshotOperation(adsPath),
            new ArmOpenFileOperation(adsPath),
            new ArmOpenFileOperation(insideFile, [insideFile, adsPath]),
            new ArmSaveFileOperation(adsPath),
            new ArmOpenFolderOperation(adsPath),
            new DropFilesOperation(Graft.Core.Selectors.Selector.ByAutomationId("DropZone"), [insideFile, adsPath]),
        ];

        foreach (var operation in operations)
        {
            var document = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Operations = [new GroupOperation("outer", [new GroupOperation("inner", [operation])])],
            };

            var ex = Assert.Throws<GraftException>(() => McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null));
            Assert.Equal(GraftErrorCodes.ActionFailed, ex.Code);
            Assert.Contains("alternate data streams", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// CanonicalizeScenario preserves optional descriptions on the document root, nested groups, canonicalized operations, and untouched leaf operations.
    /// </summary>
    /// <remarks>
    /// Preconditions:
    /// - Allowed root directory containing relative files referenced by launch, screenshot, expectScreenshot, dialog arm, and dropFiles operations
    /// - Each document, group, and leaf operation carries a distinct Description
    ///
    /// Steps:
    /// - Call McpPathPolicy.CanonicalizeScenario with appPathOverride unset and again with appPathOverride set
    ///
    /// Expected:
    /// - Document, group, path-rewritten, and untouched leaf Description values are preserved identically on the returned copy
    /// </remarks>
    [Fact]
    public void CanonicalizeScenario_PreservesDescriptionsAcrossRootGroupsAndLeaves()
    {
        var previousDir = Environment.CurrentDirectory;
        var subDir = Path.Combine(_root, "sub");
        Directory.CreateDirectory(subDir);
        Environment.CurrentDirectory = subDir;
        try
        {
            var document = new ScenarioDocument
            {
                Version = ScenarioDocument.CurrentVersion,
                Name = "Described scenario",
                Description = "Root description",
                Operations =
                [
                    new GroupOperation(
                        "Outer",
                        [
                            new LaunchOperation(@"..\App.exe", WorkingDirectory: @"..\") { Description = "Launch description" },
                            new ScreenshotOperation(@"..\shot.png", SidecarPath: @"..\shot.json") { Description = "Screenshot description" },
                            new ExpectScreenshotOperation(@"..\base.png", DiffOutputDir: @"..\diff") { Description = "ExpectScreenshot description" },
                            new ArmOpenFileOperation(@"..\open.txt") { Description = "ArmOpenFile single description" },
                            new ArmOpenFileOperation(@"..\open1.txt", [@"..\open1.txt", @"..\open2.txt"])
                            {
                                Description = "ArmOpenFile multi description",
                            },
                            new ArmSaveFileOperation(@"..\save.txt") { Description = "ArmSaveFile description" },
                            new ArmOpenFolderOperation(@"..\folder") { Description = "ArmOpenFolder description" },
                            new DropFilesOperation(Graft.Core.Selectors.Selector.ByAutomationId("Drop"), [@"..\drop.txt"])
                            {
                                Description = "DropFiles description",
                            },
                            new InvokeOperation(Graft.Core.Selectors.Selector.ByAutomationId("Btn")) { Description = "Invoke description" },
                        ]
                    )
                    {
                        Description = "Outer description",
                    },
                ],
            };

            var canonical = McpPathPolicy.CanonicalizeScenario(document, appPathOverride: null);
            Assert.Equal("Root description", canonical.Description);

            var group = Assert.IsType<GroupOperation>(Assert.Single(canonical.Operations));
            Assert.Equal("Outer description", group.Description);
            Assert.Equal("Launch description", Assert.IsType<LaunchOperation>(group.Steps[0]).Description);
            Assert.Equal("Screenshot description", Assert.IsType<ScreenshotOperation>(group.Steps[1]).Description);
            Assert.Equal("ExpectScreenshot description", Assert.IsType<ExpectScreenshotOperation>(group.Steps[2]).Description);
            Assert.Equal("ArmOpenFile single description", Assert.IsType<ArmOpenFileOperation>(group.Steps[3]).Description);
            Assert.Equal("ArmOpenFile multi description", Assert.IsType<ArmOpenFileOperation>(group.Steps[4]).Description);
            Assert.Equal("ArmSaveFile description", Assert.IsType<ArmSaveFileOperation>(group.Steps[5]).Description);
            Assert.Equal("ArmOpenFolder description", Assert.IsType<ArmOpenFolderOperation>(group.Steps[6]).Description);
            Assert.Equal("DropFiles description", Assert.IsType<DropFilesOperation>(group.Steps[7]).Description);
            Assert.Equal("Invoke description", Assert.IsType<InvokeOperation>(group.Steps[8]).Description);

            var overridden = McpPathPolicy.CanonicalizeScenario(document, appPathOverride: Path.Combine(_root, "override.exe"));
            Assert.Equal("Root description", overridden.Description);
            var overriddenGroup = Assert.IsType<GroupOperation>(Assert.Single(overridden.Operations));
            Assert.Equal("Outer description", overriddenGroup.Description);
            Assert.Equal("Launch description", Assert.IsType<LaunchOperation>(overriddenGroup.Steps[0]).Description);
        }
        finally
        {
            Environment.CurrentDirectory = previousDir;
        }
    }

    private static string CreateTempDirectory(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CreateJunction(string linkPath, string targetPath)
    {
        using var process = Process.Start(
            new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            }
        )!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J failed ({process.ExitCode}): {stdout} {stderr}");
    }

    private static void DeleteJunction(string linkPath)
    {
        try
        {
            if (Directory.Exists(linkPath))
            {
                Directory.Delete(linkPath, recursive: false);
            }
        }
        catch (IOException)
        {
            // Best-effort junction cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
    }

    private static string GetText(CallToolResult result) => string.Join(string.Empty, result.Content.OfType<TextContentBlock>().Select(b => b.Text));
}
