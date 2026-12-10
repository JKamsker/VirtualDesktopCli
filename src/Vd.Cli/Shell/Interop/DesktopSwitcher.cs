namespace Vd.Cli.Shell.Interop;

/// <summary>
/// Switches desktops the way MScholtes' MakeVisible does: briefly hand focus to the taskbar so
/// taskbar buttons do not flash, switch, then minimize the taskbar focus away again.
/// </summary>
internal static class DesktopSwitcher
{
    public static void Switch(IVirtualDesktopManagerInternal manager, IVirtualDesktop target, bool animate)
    {
        var focusHost = animate
            ? NativeMethods.FindWindow("Shell_TrayWnd", string.Empty)
            : NativeMethods.FindWindow("XamlExplorerHostIslandWindow", null);

        if (focusHost != IntPtr.Zero)
            StealForeground(focusHost);

        manager.WaitForAnimationToComplete();
        if (animate)
        {
            manager.SwitchDesktopWithAnimation(target);
            manager.WaitForAnimationToComplete();
        }
        else
        {
            manager.SwitchDesktop(target);
        }

        if (focusHost != IntPtr.Zero)
            NativeMethods.ShowWindow(focusHost, NativeMethods.SW_MINIMIZE);
    }

    /// <summary>
    /// Foreground changes are normally refused for background processes; attaching to the
    /// foreground thread's input makes the request count as the user's.
    /// </summary>
    public static void BringToForeground(IntPtr hwnd) => StealForeground(hwnd);

    private static void StealForeground(IntPtr hwnd)
    {
        var hostThread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        if (hostThread == 0)
            return; // The window is gone.

        // Right after a desktop switch there may be no foreground window at all; then there is nothing to
        // attach to, but the window should still come up. Only attach threads other than our own.
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var attachHost = hostThread != currentThread;
        var attachForeground = foregroundThread != 0 && foregroundThread != currentThread && foregroundThread != hostThread;

        if (attachHost)
            NativeMethods.AttachThreadInput(hostThread, currentThread, true);
        if (attachForeground)
            NativeMethods.AttachThreadInput(foregroundThread, currentThread, true);
        try
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachForeground)
                NativeMethods.AttachThreadInput(foregroundThread, currentThread, false);
            if (attachHost)
                NativeMethods.AttachThreadInput(hostThread, currentThread, false);
        }
    }
}
