namespace Vd.Cli.Shell.Interop;

/// <summary>
/// Switches desktops the way MScholtes' MakeVisible does: briefly hand focus to a shell window so taskbar buttons
/// do not flash, switch, then minimize the focus away again. Which shell window depends on the Windows build.
/// </summary>
internal static class DesktopSwitcher
{
    /// <summary>Windows 11 24H2 and later (variant I): the taskbar when animating, else the XAML host window.</summary>
    public static IntPtr ModernFocusHost(bool animate) => animate
        ? NativeMethods.FindWindow("Shell_TrayWnd", string.Empty)
        : NativeMethods.FindWindow("XamlExplorerHostIslandWindow", null);

    /// <summary>Windows 10 to Windows 11 23H2 (variants A to H): the desktop window, "Program Manager".</summary>
    public static IntPtr ClassicFocusHost() => NativeMethods.FindWindow("Progman", null);

    /// <param name="focusHost">Shell window that holds the focus during the switch; zero to skip the focus dance.</param>
    /// <param name="switchDesktop">The variant's own switch call(s).</param>
    public static void Switch(IntPtr focusHost, Action switchDesktop)
    {
        if (focusHost != IntPtr.Zero)
            StealForeground(focusHost);

        switchDesktop();

        if (focusHost != IntPtr.Zero)
            NativeMethods.ShowWindow(focusHost, NativeMethods.SW_MINIMIZE);
    }

    /// <summary>
    /// Builds with the animation slots (variants G, H, I): wait for a running animation, then switch with or without
    /// one. Before 22621.2215 there is no animation API; those variants call SwitchDesktop directly.
    /// </summary>
    public static void SwitchAnimated(bool animate, Action waitForAnimation, Action switchPlain, Action switchAnimated)
    {
        waitForAnimation();
        if (animate)
        {
            switchAnimated();
            waitForAnimation();
        }
        else
        {
            switchPlain();
        }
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
