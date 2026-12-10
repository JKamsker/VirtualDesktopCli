namespace Vd.Cli.Shell;

/// <summary>
/// Everything the CLI needs from the Windows virtual desktop shell.
/// The COM implementation is <see cref="ComVirtualDesktopShell"/>; tests use a fake.
/// </summary>
public interface IVirtualDesktopShell
{
    /// <summary>Which features this Windows build has; unsupported ones throw <see cref="Common.CliException.Unsupported"/>.</summary>
    ShellCapabilities Capabilities { get; }

    IReadOnlyList<DesktopInfo> GetDesktops();
    DesktopInfo CreateDesktop(string? name);
    void RenameDesktop(Guid desktopId, string? name);
    void SwitchToDesktop(Guid desktopId, bool animate);
    void MoveDesktop(Guid desktopId, int targetIndex);
    void RemoveDesktop(Guid desktopId, Guid fallbackDesktopId);
    void SetWallpaper(Guid desktopId, string path);

    /// <summary>Windows that appear in Alt+Tab / Task View, in Z-order.</summary>
    IReadOnlyList<WindowInfo> GetWindows();

    /// <summary>Describes any top-level window, or null if the shell does not track it.</summary>
    WindowInfo? DescribeWindow(nint handle);

    nint GetForegroundWindow();
    void MoveWindow(nint handle, Guid desktopId);
    void SetWindowPinned(nint handle, bool pinned);
    void SetAppPinned(nint handle, bool pinned);

    /// <summary>Window bounds in physical pixels plus its DPI, or null if the window is gone.</summary>
    WindowFrame? GetWindowFrame(nint handle);

    /// <summary>Restores the window if minimized and brings it to the foreground.</summary>
    void FocusWindow(nint handle);

    /// <summary>
    /// Drops the connection to the shell, so the next call connects again. A long-running caller (layout watch) uses
    /// it after a failure: when Explorer restarts, the old connection stays broken for good.
    /// </summary>
    void Reconnect();
}

public sealed record WindowFrame(int Left, int Top, int Width, int Height, int Dpi);

public static class VirtualDesktopShellExtensions
{
    public static Guid CurrentDesktopId(this IVirtualDesktopShell shell) => shell.GetDesktops().First(d => d.IsCurrent).Id;

    /// <summary>
    /// Moving windows can make Windows switch to the target desktop (for example when the window
    /// was in the foreground). Without --follow, the user stays where they were.
    /// </summary>
    public static void ReturnTo(this IVirtualDesktopShell shell, Guid desktopId)
    {
        if (shell.CurrentDesktopId() != desktopId)
            shell.SwitchToDesktop(desktopId, animate: false);
    }
}

public sealed record DesktopInfo(
    int Number,
    Guid Id,
    string? Name,
    string DisplayName,
    bool IsCurrent,
    string? WallpaperPath);

public sealed record WindowInfo(
    nint Handle,
    string Title,
    int ProcessId,
    string ProcessName,
    string? AppId,
    Guid? DesktopId,
    int? DesktopNumber,
    string? DesktopName,
    bool IsPinned,
    bool IsAppPinned)
{
    public string HandleHex => $"0x{(long)Handle:X}";
    public bool IsOnAllDesktops => IsPinned || IsAppPinned;
}
