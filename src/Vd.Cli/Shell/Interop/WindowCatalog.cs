using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

/// <summary>Enumerates switcher-visible windows through the shell's application view collection.</summary>
internal static class WindowCatalog
{
    // Alt+Tab shows browser tabs as separate entries via proxy windows; they are not movable windows.
    private const string TabProxyClass = "Windows.Internal.Shell.TabProxyWindow";

    // A UWP app's content window; its ApplicationFrameWindow (ApplicationFrameHost) is what Alt+Tab shows and moves.
    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    public static List<WindowInfo> Enumerate(ShellServices shell, IReadOnlyList<DesktopInfo> desktops)
    {
        var byId = desktops.ToDictionary(d => d.Id);
        var processNames = new Dictionary<int, string>();
        var windows = new List<WindowInfo>();

        var array = shell.Views.GetViewsByZOrder();
        try
        {
            array.GetCount(out var count);
            var iid = shell.Views.ViewIid;
            for (var i = 0; i < count; i++)
            {
                try
                {
                    array.GetAt(i, ref iid, out var obj);
                    var view = shell.Views.Wrap(obj);
                    if (view.GetShowInSwitchers() == 0)
                        continue;

                    var hwnd = view.GetThumbnailWindow();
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
    /// Where vd's IApplicationView declaration is unverified (<see cref="ShellCapabilities.WindowViews"/> false), it
    /// calls nothing on a view: windows come from EnumWindows, filtered like Alt+Tab, and their desktop from the
    /// documented IVirtualDesktopManager. No app ids, and pins only as far as the public API reports them.
    /// </summary>
    public static List<WindowInfo> EnumeratePublic(ShellServices shell, IReadOnlyList<DesktopInfo> desktops)
    {
        var byId = desktops.ToDictionary(d => d.Id);
        var processNames = new Dictionary<int, string>();
        var windows = new List<WindowInfo>();
        foreach (var hwnd in NativeMethods.GetTopLevelWindows())
        {
            try
            {
                if (IsSwitcherWindow(hwnd) && DescribePublic(shell, hwnd, byId, processNames) is { } window)
                    windows.Add(window);
            }
            catch (Exception ex) when (IsViewFailure(ex))
            {
                // The window closed while we looked at it.
            }
        }

        return windows;
    }

    /// <summary>A window as the public API sees it, or null when the shell does not place it on any desktop.</summary>
    public static WindowInfo? DescribePublic(
        ShellServices shell,
        IntPtr hwnd,
        IReadOnlyDictionary<Guid, DesktopInfo> desktopsById,
        Dictionary<int, string>? processNameCache = null)
    {
        Guid id;
        try
        {
            id = shell.PublicManager.GetWindowDesktopId(hwnd);
        }
        catch (Exception ex) when (IsViewFailure(ex))
        {
            return null;
        }

        if (id == Guid.Empty)
            return null;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        var isPinned = id == ShellGuids.WindowOnAllDesktops;
        var isAppPinned = id == ShellGuids.AppOnAllDesktops;
        desktopsById.TryGetValue(id, out var desktop);
        return new WindowInfo(
            hwnd,
            NativeMethods.GetWindowTitle(hwnd),
            processId,
            GetProcessName(processId, processNameCache),
            null,
            desktop?.Id,
            desktop?.Number,
            desktop?.Name,
            isPinned,
            isAppPinned);
    }

    private static bool IsSwitcherWindow(IntPtr hwnd)
    {
        // Cheap checks first: most top-level windows are invisible or untitled.
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.GetWindowTextLength(hwnd) == 0)
            return false;

        var owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER);
        return IsSwitcherWindow(new SwitcherFacts(
            Visible: true,
            Titled: true,
            ExStyle: NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE),
            Owned: owner != IntPtr.Zero,
            OwnerVisible: owner != IntPtr.Zero && NativeMethods.IsWindowVisible(owner),
            ClassName: NativeMethods.GetWindowClass(hwnd),
            Cloaked: NativeMethods.GetCloaked(hwnd)));
    }

    /// <summary>What <see cref="IsSwitcherWindow(SwitcherFacts)"/> needs to know about a top-level window.</summary>
    /// <param name="Cloaked">The DWMWA_CLOAKED flags (DWM_CLOAKED_APP 1, SHELL 2, INHERITED 4).</param>
    internal readonly record struct SwitcherFacts(bool Visible, bool Titled, int ExStyle, bool Owned, bool OwnerVisible, string ClassName, int Cloaked);

    /// <summary>
    /// Roughly what Alt+Tab shows, best effort (the shell's real rules are undocumented):
    /// <list type="bullet">
    /// <item>visible and titled;</item>
    /// <item>not a browser tab proxy or a UWP <c>Windows.UI.Core.CoreWindow</c> (its ApplicationFrameWindow is the entry);</item>
    /// <item>not cloaked by its app or inherited from its owner (suspended UWP apps, hidden frames). Cloaked by the
    /// shell (DWM_CLOAKED_SHELL) is what windows on other desktops are, so those stay;</item>
    /// <item><c>WS_EX_APPWINDOW</c> always counts; otherwise no tool window, no <c>WS_EX_NOACTIVATE</c> window, and no
    /// window owned by a visible window (dialogs). An owned window whose owner is hidden, as with a WinForms or Java
    /// main window under a hidden parking window, counts.</item>
    /// </list>
    /// </summary>
    internal static bool IsSwitcherWindow(SwitcherFacts window)
    {
        if (!window.Visible || !window.Titled || window.ClassName is TabProxyClass or CoreWindowClass)
            return false;

        if ((window.Cloaked & (NativeMethods.DWM_CLOAKED_APP | NativeMethods.DWM_CLOAKED_INHERITED)) != 0)
            return false;

        if ((window.ExStyle & NativeMethods.WS_EX_APPWINDOW) != 0)
            return true;

        if ((window.ExStyle & (NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE)) != 0)
            return false;

        return !(window.Owned && window.OwnerVisible);
    }

    /// <summary>
    /// What one bad view can throw: COM and Win32 errors (<see cref="ExternalException"/>, which includes
    /// <see cref="COMException"/>), a vanished handle or process, access denied, or an object that is no view.
    /// </summary>
    private static bool IsViewFailure(Exception ex) =>
        ex is ExternalException or ArgumentException or UnauthorizedAccessException or InvalidCastException;

    public static WindowInfo Describe(
        ShellServices shell,
        ShellView view,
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

    private static Guid? TryGetDesktopId(ShellServices shell, ShellView view, IntPtr hwnd)
    {
        Guid id;
        try
        {
            id = shell.PublicManager.GetWindowDesktopId(hwnd);
        }
        catch (Exception ex) when (IsViewFailure(ex))
        {
            id = view.GetVirtualDesktopId();
        }

        if (id == Guid.Empty || id == ShellGuids.AppOnAllDesktops || id == ShellGuids.WindowOnAllDesktops)
            return null;
        return id;
    }

    private static string? TryGetAppId(ShellView view)
    {
        try
        {
            var appId = view.GetAppUserModelId();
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
