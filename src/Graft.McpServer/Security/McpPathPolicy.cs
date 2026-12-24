using Graft.Core;
using Graft.Core.Scenario;
using Graft.Protocol;

namespace Graft.McpServer.Security;

/// <summary>
/// Confines file-system paths received from MCP callers (LLMs, semi-trusted) to allowed roots.
/// </summary>
/// <remarks>
/// Applies to app paths that are launched, Scenario files that are read, screenshot destinations
/// that are written, and file / folder paths armed into the app's dialogs. By default the only
/// allowed root is the server's current working directory (MCP clients start servers in the
/// workspace). Configure with <see cref="AllowedRootsEnvironmentVariable"/> (list separated by
/// <see cref="Path.PathSeparator"/>) or disable with <see cref="AllowAnyPathEnvironmentVariable"/>=1.
/// Relative paths resolve against the current working directory, like the rest of Graft.Core.
/// </remarks>
public static class McpPathPolicy
{
    /// <summary>
    /// Environment variable listing allowed root directories (separated by <see cref="Path.PathSeparator"/>).
    /// </summary>
    public const string AllowedRootsEnvironmentVariable = "GRAFT_MCP_ALLOWED_ROOTS";

    /// <summary>
    /// Environment variable that disables path confinement when set to <c>1</c>.
    /// </summary>
    public const string AllowAnyPathEnvironmentVariable = "GRAFT_MCP_ALLOW_ANY_PATH";

    private const int MaxLinkHops = 32;

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Returns the allowed roots currently in effect (canonical full paths); empty when confinement is disabled.
    /// </summary>
    /// <returns>Allowed root directories.</returns>
    public static IReadOnlyList<string> GetAllowedRoots()
    {
        if (Environment.GetEnvironmentVariable(AllowAnyPathEnvironmentVariable) == "1")
        {
            return Array.Empty<string>();
        }

        var configured = Environment.GetEnvironmentVariable(AllowedRootsEnvironmentVariable);
        string[] roots;
        if (string.IsNullOrWhiteSpace(configured))
        {
            roots = [Environment.CurrentDirectory];
        }
        else
        {
            roots = configured.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (roots.Length == 0)
            {
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    $"{AllowedRootsEnvironmentVariable} is set but contains no valid root directories."
                );
            }
        }

        return roots
            .Select(r =>
                Path.TrimEndingDirectorySeparator(
                    ResolveCanonicalPath(NormalizePath(r, AllowedRootsEnvironmentVariable), AllowedRootsEnvironmentVariable)
                )
            )
            .ToArray();
    }

    /// <summary>
    /// Resolves <paramref name="path"/> to a canonical full path and verifies it lies under an allowed root.
    /// </summary>
    /// <param name="path">Caller-supplied path (absolute or relative to the current directory).</param>
    /// <param name="purpose">Short label for the error message (e.g. <c>appPath</c>).</param>
    /// <returns>The normalized canonical full path.</returns>
    /// <exception cref="GraftException">The path is empty, invalid, uses disallowed Windows syntax, cannot resolve links, or lies outside every allowed root (<c>action.failed</c>).</exception>
    public static string EnsureAllowed(string? path, string purpose)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{purpose} must be non-empty.");
        }

        var fullPath = NormalizePath(path, purpose);

        if (Environment.GetEnvironmentVariable(AllowAnyPathEnvironmentVariable) == "1")
        {
            return fullPath;
        }

        var canonicalPath = ResolveCanonicalPath(fullPath, purpose);
        var roots = GetAllowedRoots();
        if (roots.Any(root => IsUnder(canonicalPath, root)))
        {
            return canonicalPath;
        }

        var message =
            $"{purpose} '{canonicalPath}' is outside the allowed roots ({string.Join(", ", roots)}). "
            + $"Set {AllowedRootsEnvironmentVariable} on the MCP server to allow more directories.";
        throw new GraftException(GraftErrorCodes.ActionFailed, message);
    }

    /// <summary>
    /// Verifies every path a Scenario would touch (launch app, working directory, screenshots, armed dialog paths).
    /// </summary>
    /// <param name="document">Parsed Scenario.</param>
    /// <param name="appPathOverride">
    /// App path override from the tool call; when set, <c>launch.appPath</c> is not used and not checked.
    /// </param>
    /// <exception cref="GraftException">A path is outside the allowed roots.</exception>
    public static void EnsureScenarioAllowed(ScenarioDocument document, string? appPathOverride) =>
        _ = CanonicalizeScenario(document, appPathOverride);

    /// <summary>
    /// Verifies and rewrites every path a Scenario would touch (launch app, working directory, screenshots, armed dialog paths) to its canonical full path.
    /// </summary>
    /// <param name="document">Parsed Scenario.</param>
    /// <param name="appPathOverride">
    /// App path override from the tool call; when set, <c>launch.appPath</c> is not used and not checked.
    /// </param>
    /// <returns>A copy of <paramref name="document"/> with validated paths replaced by canonical full paths.</returns>
    /// <exception cref="GraftException">A path is outside the allowed roots.</exception>
    public static ScenarioDocument CanonicalizeScenario(ScenarioDocument document, string? appPathOverride)
    {
        ArgumentNullException.ThrowIfNull(document);

        return new ScenarioDocument
        {
            Version = document.Version,
            Name = document.Name,
            Description = document.Description,
            WaitOptions = document.WaitOptions,
            Operations = CanonicalizeOperations(document.Operations, appPathOverride),
        };
    }

    private static IReadOnlyList<ScenarioOperation> CanonicalizeOperations(IReadOnlyList<ScenarioOperation> operations, string? appPathOverride)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var canonicalOperations = new List<ScenarioOperation>(operations.Count);
        foreach (var operation in operations)
        {
            canonicalOperations.Add(
                operation switch
                {
                    GroupOperation group => group with { Steps = CanonicalizeOperations(group.Steps, appPathOverride) },
                    LaunchOperation launch => launch with
                    {
                        AppPath = string.IsNullOrWhiteSpace(appPathOverride) ? EnsureAllowed(launch.AppPath, "launch.appPath") : launch.AppPath,
                        WorkingDirectory = string.IsNullOrWhiteSpace(launch.WorkingDirectory)
                            ? launch.WorkingDirectory
                            : EnsureAllowed(launch.WorkingDirectory, "launch.workingDirectory"),
                    },
                    ScreenshotOperation screenshot => screenshot with
                    {
                        Path = EnsureAllowed(screenshot.Path, "screenshot.path"),
                        SidecarPath = string.IsNullOrWhiteSpace(screenshot.SidecarPath)
                            ? screenshot.SidecarPath
                            : EnsureAllowed(screenshot.SidecarPath, "screenshot.sidecarPath"),
                    },
                    ExpectScreenshotOperation expectScreenshot => expectScreenshot with
                    {
                        BaselinePath = EnsureAllowed(expectScreenshot.BaselinePath, "expectScreenshot.baselinePath"),
                        DiffOutputDir = string.IsNullOrWhiteSpace(expectScreenshot.DiffOutputDir)
                            ? expectScreenshot.DiffOutputDir
                            : EnsureAllowed(expectScreenshot.DiffOutputDir, "expectScreenshot.diffOutputDir"),
                    },
                    ArmOpenFileOperation armOpenFile => CanonicalizeArmOpenFile(armOpenFile),
                    ArmSaveFileOperation armSaveFile => armSaveFile with { Path = EnsureAllowed(armSaveFile.Path, "armSaveFile.path") },
                    ArmOpenFolderOperation armOpenFolder => armOpenFolder with { Path = EnsureAllowed(armOpenFolder.Path, "armOpenFolder.path") },
                    DropFilesOperation dropFiles => CanonicalizeDropFiles(dropFiles),
                    _ => operation,
                }
            );
        }

        return canonicalOperations;
    }

    private static ArmOpenFileOperation CanonicalizeArmOpenFile(ArmOpenFileOperation armOpenFile)
    {
        if (armOpenFile.Paths is { Count: > 0 } paths)
        {
            var canonicalPaths = new string[paths.Count];
            for (var i = 0; i < paths.Count; i++)
            {
                canonicalPaths[i] = EnsureAllowed(paths[i], "armOpenFile.paths");
            }

            return armOpenFile with
            {
                Path = canonicalPaths[0],
                Paths = canonicalPaths,
            };
        }

        return armOpenFile with
        {
            Path = EnsureAllowed(armOpenFile.Path, "armOpenFile.path"),
        };
    }

    private static DropFilesOperation CanonicalizeDropFiles(DropFilesOperation dropFiles)
    {
        var canonicalPaths = new string[dropFiles.Paths.Count];
        for (var i = 0; i < dropFiles.Paths.Count; i++)
        {
            canonicalPaths[i] = EnsureAllowed(dropFiles.Paths[i], "dropFiles.paths");
        }

        return dropFiles with
        {
            Paths = canonicalPaths,
        };
    }

    private static string NormalizePath(string path, string purpose)
    {
        RejectUnsafeWindowsPathSyntax(path.TrimStart(), purpose);

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{purpose} is not a valid path: {ex.Message}");
        }

        RejectUnsafeWindowsPathSyntax(fullPath, purpose);
        return fullPath;
    }

    private static void RejectUnsafeWindowsPathSyntax(string path, string purpose)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var normalizedSlashes = path.Replace('/', '\\');
        if (normalizedSlashes.StartsWith(@"\\?\", StringComparison.Ordinal) || normalizedSlashes.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            throw new GraftException(GraftErrorCodes.ActionFailed, $"{purpose} '{path}' must not use a Windows device path prefix.");
        }

        // Only a single leading ASCII drive letter specifier (e.g. "C:") is permitted; any other ':' targets NTFS alternate data streams.
        var colonIndex = normalizedSlashes.IndexOf(':');
        if (colonIndex >= 0)
        {
            var isDriveLetter = colonIndex == 1 && char.IsAsciiLetter(normalizedSlashes[0]);
            if (!isDriveLetter || normalizedSlashes.IndexOf(':', colonIndex + 1) >= 0)
            {
                throw new GraftException(
                    GraftErrorCodes.ActionFailed,
                    $"{purpose} '{path}' must not contain ':' outside a drive-letter prefix (NTFS alternate data streams are not allowed)."
                );
            }
        }
    }

    private static string ResolveCanonicalPath(string fullPath, string purpose)
    {
        var current = Path.GetFullPath(fullPath);

        for (var hop = 0; hop <= MaxLinkHops; hop++)
        {
            var pathRoot = Path.GetPathRoot(current);
            if (string.IsNullOrEmpty(pathRoot))
            {
                return current;
            }

            var relative = current[pathRoot.Length..];
            if (string.IsNullOrEmpty(relative))
            {
                return Path.GetFullPath(pathRoot);
            }

            var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            var prefix = pathRoot;
            var restarted = false;

            for (var i = 0; i < segments.Length; i++)
            {
                prefix = Path.Combine(prefix, segments[i]);

                FileSystemInfo? target;
                try
                {
                    if (!TryGetAttributes(prefix, out var attributes))
                    {
                        // Remaining segments cannot exist beneath a missing ancestor; keep them normalized.
                        return current;
                    }

                    if (!attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        continue;
                    }

                    FileSystemInfo entry = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(prefix) : new FileInfo(prefix);
                    target = entry.ResolveLinkTarget(returnFinalTarget: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new GraftException(GraftErrorCodes.ActionFailed, $"{purpose} '{fullPath}' could not resolve link target: {ex.Message}");
                }

                if (target is null)
                {
                    continue;
                }

                var targetFull = Path.GetFullPath(target.FullName);
                if (string.Equals(targetFull, prefix, PathComparison))
                {
                    continue;
                }

                // Restart from the path root because targetFull may traverse intermediate links.
                var tail = segments[(i + 1)..];
                current = tail.Length == 0 ? targetFull : Path.GetFullPath(Path.Combine([targetFull, .. tail]));
                restarted = true;
                break;
            }

            if (!restarted)
            {
                return current;
            }
        }

        throw new GraftException(GraftErrorCodes.ActionFailed, $"{purpose} '{fullPath}' exceeded the maximum link resolution depth ({MaxLinkHops}).");
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
    }

    private static bool IsUnder(string fullPath, string root)
    {
        if (string.Equals(Path.TrimEndingDirectorySeparator(fullPath), root, PathComparison))
        {
            return true;
        }

        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, PathComparison);
    }
}
