namespace Vd.Cli.Shell;

/// <summary>
/// Everything the CLI needs from the Windows virtual desktop shell.
/// The COM implementation is <see cref="ComVirtualDesktopShell"/>; tests use a fake.
/// </summary>
public interface IVirtualDesktopShell
{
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
