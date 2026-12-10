using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell.Interop;

namespace Vd.Cli.Shell;

/// <summary>
/// <see cref="IVirtualDesktopShell"/> backed by explorer's undocumented virtual desktop COM API, in the interface
/// variant of this Windows build (see <see cref="ShellVariants"/>). Connects lazily, so help/version/usage errors
/// never touch COM.
/// </summary>
internal sealed class ComVirtualDesktopShell : IVirtualDesktopShell
{
    private const string ShellHint =
        "Explorer may have restarted, or this Windows build changed the internal API. Run 'vd doctor' for details.";

    private ShellServices? _services;

    private ShellServices Services
    {
        get
        {
            if (_services is not null)
                return _services;

            ShellCompatibility.EnsureSupported();
            return _services = Call(ShellServices.Connect, "Could not connect to the virtual desktop shell.");
        }
    }

    public ShellCapabilities Capabilities => Services.Capabilities;

    /// <summary>The COM proxies of a restarted Explorer answer RPC_E_DISCONNECTED forever; the next call connects anew.</summary>
    public void Reconnect() => _services = null;

    public IReadOnlyList<DesktopInfo> GetDesktops() => Call(() =>
    {
        var currentId = Services.Desktops.GetCurrentDesktopId();
        return Services.Desktops.GetDesktops()
            .Select((desktop, index) => ToInfo(desktop, index, currentId))
            .ToList();
    });

    public DesktopInfo CreateDesktop(string? name)
    {
        // Checked first: a build without names must not be left with an extra, unnamed desktop.
        if (!string.IsNullOrEmpty(name))
            Capabilities.Require(ShellFeature.DesktopNames);

        var id = Call(() => Services.Desktops.CreateDesktop());
        if (!string.IsNullOrEmpty(name))
            RenameDesktop(id, name);
        return GetDesktops().First(d => d.Id == id);
    }

    public void RenameDesktop(Guid desktopId, string? name) =>
        Call(() => Services.Desktops.RenameDesktop(desktopId, name));

    public void SwitchToDesktop(Guid desktopId, bool animate) =>
        Call(() => Services.Desktops.SwitchDesktop(desktopId, animate));

    public void MoveDesktop(Guid desktopId, int targetIndex) =>
        Call(() => Services.Desktops.MoveDesktop(desktopId, targetIndex));

    public void RemoveDesktop(Guid desktopId, Guid fallbackDesktopId) =>
        Call(() => Services.Desktops.RemoveDesktop(desktopId, fallbackDesktopId));

    public void SetWallpaper(Guid desktopId, string path) =>
        Call(() => Services.Desktops.SetWallpaper(desktopId, path));

    public IReadOnlyList<WindowInfo> GetWindows()
    {
        var desktops = GetDesktops();
        return Call(() => Capabilities.WindowViews
            ? WindowCatalog.Enumerate(Services, desktops)
            : WindowCatalog.EnumeratePublic(Services, desktops));
    }

    public WindowInfo? DescribeWindow(nint handle)
    {
        if (handle == 0 || !NativeMethods.IsWindow(handle))
            return null;

        var byId = GetDesktops().ToDictionary(d => d.Id);
        if (!Capabilities.WindowViews)
            return Call(() => WindowCatalog.DescribePublic(Services, handle, byId));

        return Call(() => Services.TryGetView(handle) is { } view
            ? WindowCatalog.Describe(Services, view, handle, byId)
            : null);
    }

    public nint GetForegroundWindow() => NativeMethods.GetForegroundWindow();

    public void MoveWindow(nint handle, Guid desktopId) =>
        Call(() => WindowMover.Move(Services, handle, desktopId));

    public void SetWindowPinned(nint handle, bool pinned) => Call(() =>
    {
        Capabilities.Require(ShellFeature.PinWindows);
        var view = RequireView(handle);
        if (Services.Pinned.IsViewPinned(view) == pinned)
            return;
        if (pinned)
            Services.Pinned.PinView(view);
        else
            Services.Pinned.UnpinView(view);
    });

    public void SetAppPinned(nint handle, bool pinned) => Call(() =>
    {
        Capabilities.Require(ShellFeature.PinWindows);
        var appId = RequireView(handle).GetAppUserModelId();
        if (Services.Pinned.IsAppIdPinned(appId) == pinned)
            return;
        if (pinned)
            Services.Pinned.PinAppID(appId);
        else
            Services.Pinned.UnpinAppID(appId);
    });

    public WindowFrame? GetWindowFrame(nint handle)
    {
        if (handle == 0 || !NativeMethods.GetWindowRect(handle, out var rect))
            return null;

        var dpi = (int)NativeMethods.GetDpiForWindow(handle);
        return new WindowFrame(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, dpi == 0 ? 96 : dpi);
    }

    public void FocusWindow(nint handle)
    {
        if (handle == 0 || !NativeMethods.IsWindow(handle))
            return;

        if (NativeMethods.IsIconic(handle))
            NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);
        DesktopSwitcher.BringToForeground(handle);
    }

    private ShellView RequireView(nint handle) =>
        Services.TryGetView(handle)
        ?? throw CliException.NotFound($"Window 0x{(long)handle:X} is not tracked by the virtual desktop shell.");

    private static DesktopInfo ToInfo(DesktopRecord desktop, int index, Guid currentId)
    {
        var name = desktop.Name;
        var wallpaper = desktop.WallpaperPath;
        var number = index + 1;

        return new DesktopInfo(
            number,
            desktop.Id,
            string.IsNullOrEmpty(name) ? null : name,
            string.IsNullOrEmpty(name) ? $"Desktop {number}" : name,
            desktop.Id == currentId,
            string.IsNullOrEmpty(wallpaper) ? null : wallpaper);
    }

    private static void Call(Action action, string? message = null) =>
        Call<object?>(() => { action(); return null; }, message);

    /// <summary>
    /// Maps COM failures to classified errors. Besides COMException, the runtime turns E_ACCESSDENIED,
    /// E_INVALIDARG and E_NOTIMPL into UnauthorizedAccessException, ArgumentException and NotImplementedException.
    /// </summary>
    internal static T Call<T>(Func<T> func, string? message = null)
    {
        try
        {
            return func();
        }
        catch (UnauthorizedAccessException ex)
        {
            // Typically a window of an elevated app, which a normal vd may not touch.
            throw CliException.Conflict(
                $"{message ?? "Virtual desktop shell call failed."} Access was denied.", WindowMover.ElevatedHint, ex);
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or NotImplementedException)
        {
            throw CliException.Shell(
                $"{message ?? "Virtual desktop shell call failed."} (HRESULT 0x{ex.HResult:X8})", ShellHint, ex);
        }
        catch (InvalidCastException ex)
        {
            throw CliException.Shell(
                $"{message ?? "Virtual desktop shell call failed."} The shell interface did not match.", ShellHint, ex);
        }
    }
}
