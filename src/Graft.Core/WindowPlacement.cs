using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Graft.Core;

/// <summary>
/// Best-effort helper to apply optional initial window bounds after launch on Windows.
/// </summary>
internal static class WindowPlacement
{
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;

    /// <summary>
    /// Moves and/or resizes the main window of <paramref name="process"/> when initial bounds are configured.
    /// </summary>
    /// <param name="process">Launched application process.</param>
    /// <param name="options">Launch options carrying optional initial window geometry.</param>
    /// <returns><see langword="true"/> when <c>SetWindowPos</c> succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryApplyInitialBounds(Process process, LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(options);

        var hasMove = options.InitialWindowX is not null && options.InitialWindowY is not null;
        var hasSize = options.InitialWindowWidth is not null && options.InitialWindowHeight is not null;
        if (!hasMove && !hasSize)
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            process.Refresh();
            var handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var flags = SwpNoZOrder | SwpNoActivate;
            if (!hasMove)
            {
                flags |= SwpNoMove;
            }

            if (!hasSize)
            {
                flags |= SwpNoSize;
            }

            return SetWindowPos(
                handle,
                IntPtr.Zero,
                options.InitialWindowX ?? 0,
                options.InitialWindowY ?? 0,
                options.InitialWindowWidth ?? 0,
                options.InitialWindowHeight ?? 0,
                flags
            );
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
