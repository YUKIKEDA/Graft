namespace Graft.Instrumentation.Dialogs;

#if GRAFT_TEST

/// <summary>
/// One-shot file or folder dialog arm for the in-process agent (test seam).
/// </summary>
/// <remarks>
/// <see cref="OpenFile"/>, <see cref="SaveFile"/>, and <see cref="OpenFolder"/> do not share state.
/// The wire methods stay separate.
/// </remarks>
public sealed class DialogArm
{
    private readonly object _gate = new();
    private ArmKind _kind = ArmKind.None;
    private string[]? _paths;

    private DialogArm() { }

    /// <summary>
    /// Gets the open-file arm.
    /// </summary>
    public static DialogArm OpenFile { get; } = new();

    /// <summary>
    /// Gets the save-file arm.
    /// </summary>
    public static DialogArm SaveFile { get; } = new();

    /// <summary>
    /// Gets the open-folder arm.
    /// </summary>
    public static DialogArm OpenFolder { get; } = new();

    /// <summary>
    /// Arms the next consumption to return <paramref name="path"/> (OK).
    /// </summary>
    /// <param name="path">Path to return.</param>
    public void ArmPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            _kind = ArmKind.Ok;
            _paths = [path];
        }
    }

    /// <summary>
    /// Arms the next consumption to return one or more <paramref name="paths"/> (OK).
    /// </summary>
    /// <param name="paths">Non-empty list of paths to return.</param>
    public void ArmPaths(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        var copy = new string[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            var entry = paths[i];
            if (string.IsNullOrWhiteSpace(entry))
            {
                throw new ArgumentException($"paths[{i}] must be a non-empty string.", nameof(paths));
            }

            copy[i] = entry;
        }

        lock (_gate)
        {
            _kind = ArmKind.Ok;
            _paths = copy;
        }
    }

    /// <summary>
    /// Arms the next consumption to return cancel (<see langword="null"/> path).
    /// </summary>
    public void ArmCancel()
    {
        lock (_gate)
        {
            _kind = ArmKind.Cancel;
            _paths = null;
        }
    }

    /// <summary>
    /// Clears any pending arm without consuming (tests).
    /// </summary>
    public void Reset()
    {
        lock (_gate)
        {
            _kind = ArmKind.None;
            _paths = null;
        }
    }

    /// <summary>
    /// Tries to consume a pending arm (one-shot), returning the first path when armed with multiple paths.
    /// </summary>
    /// <param name="path">OK path when armed with one or more paths; otherwise <see langword="null"/>.</param>
    /// <param name="canceled"><see langword="true"/> when armed for cancel.</param>
    /// <returns><see langword="true"/> when an arm was consumed.</returns>
    public bool TryConsume(out string? path, out bool canceled)
    {
        if (!TryConsumePaths(out var paths, out canceled))
        {
            path = null;
            return false;
        }

        path = paths.Length > 0 ? paths[0] : null;
        return true;
    }

    /// <summary>
    /// Tries to consume a pending arm (one-shot), returning all armed paths.
    /// </summary>
    /// <param name="paths">OK paths when armed with paths; otherwise empty.</param>
    /// <param name="canceled"><see langword="true"/> when armed for cancel.</param>
    /// <returns><see langword="true"/> when an arm was consumed.</returns>
    public bool TryConsumePaths(out string[] paths, out bool canceled)
    {
        lock (_gate)
        {
            switch (_kind)
            {
                case ArmKind.Ok:
                    paths = _paths ?? [];
                    canceled = false;
                    _kind = ArmKind.None;
                    _paths = null;
                    return true;
                case ArmKind.Cancel:
                    paths = [];
                    canceled = true;
                    _kind = ArmKind.None;
                    _paths = null;
                    return true;
                default:
                    paths = [];
                    canceled = false;
                    return false;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether an arm is currently pending without consuming it.
    /// </summary>
    internal bool HasPendingArm
    {
        get
        {
            lock (_gate)
            {
                return _kind != ArmKind.None;
            }
        }
    }

    private enum ArmKind
    {
        None,
        Ok,
        Cancel,
    }
}

#endif
