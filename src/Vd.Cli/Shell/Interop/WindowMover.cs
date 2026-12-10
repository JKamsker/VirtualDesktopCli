using System.Diagnostics;
using System.Runtime.InteropServices;
using Vd.Cli.Common;

namespace Vd.Cli.Shell.Interop;

internal static class WindowMover
{
    public const string ElevatedHint =
        "Some system and elevated windows refuse desktop moves. Run vd elevated if the target app runs as administrator.";

    public static void Move(ShellServices shell, IntPtr hwnd, IVirtualDesktop desktop)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);

        // Our own windows can use the public, documented API.
        if (processId == Environment.ProcessId && TryMoveOwnWindow(shell, hwnd, desktop))
            return;

        var view = shell.TryGetView(hwnd);
        if (view is not null && shell.Manager.CanViewMoveDesktops(view))
        {
            shell.Manager.MoveViewToDesktop(view, desktop);
            return;
        }

        // Some apps (e.g. owned/child frames) only move via what Windows considers the main window.
        var mainWindow = GetMainWindow(processId);
        var mainView = mainWindow != IntPtr.Zero && mainWindow != hwnd ? shell.TryGetView(mainWindow) : null;
        if (mainView is null || !shell.Manager.CanViewMoveDesktops(mainView))
        {
            throw CliException.Conflict(
                $"Window 0x{(long)hwnd:X} cannot be moved between desktops.",
                ElevatedHint);
        }

        shell.Manager.MoveViewToDesktop(mainView, desktop);
    }

    private static bool TryMoveOwnWindow(ShellServices shell, IntPtr hwnd, IVirtualDesktop desktop)
    {
        try
        {
            var id = desktop.GetId();
            shell.PublicManager.MoveWindowToDesktop(hwnd, ref id);
            return true;
        }
        catch (COMException)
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
