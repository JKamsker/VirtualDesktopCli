using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

/// <summary>Enumerates switcher-visible windows through the shell's application view collection.</summary>
internal static class WindowCatalog
{
    private static readonly Guid ViewIid = typeof(IApplicationView).GUID;

    // Alt+Tab shows browser tabs as separate entries via proxy windows; they are not movable windows.
    private const string TabProxyClass = "Windows.Internal.Shell.TabProxyWindow";

    public static List<WindowInfo> Enumerate(ShellServices shell, IReadOnlyList<DesktopInfo> desktops)
    {
        var byId = desktops.ToDictionary(d => d.Id);
        var processNames = new Dictionary<int, string>();
        var windows = new List<WindowInfo>();

        shell.Views.GetViewsByZOrder(out var array);
        try
        {
            array.GetCount(out var count);
            var iid = ViewIid;
            for (var i = 0; i < count; i++)
            {
                try
                {
                    array.GetAt(i, ref iid, out var obj);
                    var view = (IApplicationView)obj;
                    view.GetShowInSwitchers(out var showInSwitchers);
                    if (showInSwitchers == 0)
                        continue;

                    view.GetThumbnailWindow(out var hwnd);
                    if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || NativeMethods.GetWindowClass(hwnd) == TabProxyClass)
                        continue;

                    windows.Add(Describe(shell, view, hwnd, byId, processNames));
                }
                catch (Exception ex) when (IsViewFailure(ex))
                {
                    // Views can disappear while we enumerate, or belong to a process vd may not inspect; skip them
                    // rather than fail 'window list' and everything built on it.
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(array);
        }

        return windows;
    }

    /// <summary>
    /// What one bad view can throw: COM and Win32 errors (<see cref="ExternalException"/>, which includes
    /// <see cref="COMException"/>), a vanished handle or process, access denied, or an object that is no view.
    /// </summary>
    private static bool IsViewFailure(Exception ex) =>
        ex is ExternalException or ArgumentException or UnauthorizedAccessException or InvalidCastException;

    public static WindowInfo Describe(
        ShellServices shell,
        IApplicationView view,
        IntPtr hwnd,
        IReadOnlyDictionary<Guid, DesktopInfo> desktopsById,
        Dictionary<int, string>? processNameCache = null)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        var processName = GetProcessName(processId, processNameCache);
        var appId = TryGetAppId(view);
        var isPinned = shell.Pinned.IsViewPinned(view);
        var isAppPinned = appId is not null && shell.Pinned.IsAppIdPinned(appId);

        DesktopInfo? desktop = null;
        if (!isPinned && !isAppPinned && TryGetDesktopId(shell, view, hwnd) is { } desktopId)
            desktopsById.TryGetValue(desktopId, out desktop);

        return new WindowInfo(
            hwnd,
            NativeMethods.GetWindowTitle(hwnd),
            processId,
            processName,
            appId,
            desktop?.Id,
            desktop?.Number,
            desktop?.Name,
            isPinned,
            isAppPinned);
    }

    private static Guid? TryGetDesktopId(ShellServices shell, IApplicationView view, IntPtr hwnd)
    {
        Guid id;
        try
        {
            id = shell.PublicManager.GetWindowDesktopId(hwnd);
        }
        catch (Exception ex) when (IsViewFailure(ex))
        {
            view.GetVirtualDesktopId(out id);
        }

        if (id == Guid.Empty || id == ShellGuids.AppOnAllDesktops || id == ShellGuids.WindowOnAllDesktops)
            return null;
        return id;
    }

    private static string? TryGetAppId(IApplicationView view)
    {
        try
        {
            view.GetAppUserModelId(out var appId);
            return string.IsNullOrEmpty(appId) ? null : appId;
        }
        catch (Exception ex) when (IsViewFailure(ex))
        {
            return null;
        }
    }

    private static string GetProcessName(int processId, Dictionary<int, string>? cache)
    {
        if (cache is not null && cache.TryGetValue(processId, out var cached))
            return cached;

        string name;
        try
        {
            using var process = Process.GetProcessById(processId);
            name = process.ProcessName;
        }
        catch (ArgumentException)
        {
            name = "?";
        }
        catch (InvalidOperationException)
        {
            name = "?";
        }

        if (cache is not null)
            cache[processId] = name;
        return name;
    }
}
