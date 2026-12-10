using System.Diagnostics;
using System.Runtime.InteropServices;
using Vd.Cli.Common;

namespace Vd.Cli.Shell.Interop;

internal static class WindowMover
{
    public const string ElevatedHint =
        "Some system and elevated windows refuse desktop moves. Run vd elevated if the target app runs as administrator.";

    public static void Move(ShellServices shell, IntPtr hwnd, Guid desktopId)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);

        // Our own windows can use the public, documented API. Where vd's view declaration is unverified, every window
        // tries it first; Windows lets it move only some windows of other processes.
        if ((processId == Environment.ProcessId || !shell.Capabilities.WindowViews) && TryMoveOwnWindow(shell, hwnd, desktopId))
            return;

        // From here vd only hands explorer its own view object for the internal manager; it never calls the view itself.

        var view = shell.TryGetView(hwnd);
        if (view is not null && shell.Desktops.CanViewMoveDesktops(view))
        {
            shell.Desktops.MoveViewToDesktop(view, desktopId);
            return;
        }

        // Some apps (e.g. owned/child frames) only move via what Windows considers the main window.
        var mainWindow = GetMainWindow(processId);
        var mainView = mainWindow != IntPtr.Zero && mainWindow != hwnd ? shell.TryGetView(mainWindow) : null;
        if (mainView is null || !shell.Desktops.CanViewMoveDesktops(mainView))
        {
            throw CliException.Conflict(
                $"Window 0x{(long)hwnd:X} cannot be moved between desktops.",
                ElevatedHint);
        }

        shell.Desktops.MoveViewToDesktop(mainView, desktopId);
    }

    private static bool TryMoveOwnWindow(ShellServices shell, IntPtr hwnd, Guid desktopId)
    {
        try
        {
            var id = desktopId;
            shell.PublicManager.MoveWindowToDesktop(hwnd, ref id);
            return true;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static IntPtr GetMainWindow(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.MainWindowHandle;
        }
        catch (ArgumentException)
        {
            return IntPtr.Zero;
        }
    }
}
