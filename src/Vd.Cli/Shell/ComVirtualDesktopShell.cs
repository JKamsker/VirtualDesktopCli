using System.Runtime.InteropServices;
using Vd.Cli.Common;
using Vd.Cli.Shell.Interop;

namespace Vd.Cli.Shell;

/// <summary>
/// <see cref="IVirtualDesktopShell"/> backed by explorer's undocumented virtual desktop COM API.
/// Connects lazily, so help/version/usage errors never touch COM.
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

    public IReadOnlyList<DesktopInfo> GetDesktops() => Call(() =>
    {
        var currentId = Services.Manager.GetCurrentDesktop().GetId();
        return Services.GetDesktopObjects()
            .Select((desktop, index) => ToInfo(desktop, index, currentId))
            .ToList();
    });

    public DesktopInfo CreateDesktop(string? name)
    {
        var id = Call(() => Services.Manager.CreateDesktop().GetId());
        if (!string.IsNullOrEmpty(name))
            RenameDesktop(id, name);
        return GetDesktops().First(d => d.Id == id);
    }

    public void RenameDesktop(Guid desktopId, string? name) => Call(() =>
    {
        var hstring = HString.Create(name);
        try
        {
            Services.Manager.SetDesktopName(Services.Find(desktopId), hstring);
        }
        finally
        {
            HString.Free(hstring);
        }
    });

    public void SwitchToDesktop(Guid desktopId, bool animate) =>
        Call(() => DesktopSwitcher.Switch(Services.Manager, Services.Find(desktopId), animate));

    public void MoveDesktop(Guid desktopId, int targetIndex) =>
        Call(() => Services.Manager.MoveDesktop(Services.Find(desktopId), targetIndex));

    public void RemoveDesktop(Guid desktopId, Guid fallbackDesktopId) =>
        Call(() => Services.Manager.RemoveDesktop(Services.Find(desktopId), Services.Find(fallbackDesktopId)));

    public void SetWallpaper(Guid desktopId, string path) => Call(() =>
    {
        var hstring = HString.Create(path);
        try
        {
            Services.Manager.SetDesktopWallpaper(Services.Find(desktopId), hstring);
        }
        finally
        {
            HString.Free(hstring);
        }
    });

    public IReadOnlyList<WindowInfo> GetWindows()
    {
        var desktops = GetDesktops();
        return Call(() => WindowCatalog.Enumerate(Services, desktops));
    }

    public WindowInfo? DescribeWindow(nint handle)
    {
        if (handle == 0 || !NativeMethods.IsWindow(handle))
            return null;

        var byId = GetDesktops().ToDictionary(d => d.Id);
        return Call(() => Services.TryGetView(handle) is { } view
            ? WindowCatalog.Describe(Services, view, handle, byId)
            : null);
    }

    public nint GetForegroundWindow() => NativeMethods.GetForegroundWindow();

    public void MoveWindow(nint handle, Guid desktopId) =>
        Call(() => WindowMover.Move(Services, handle, Services.Find(desktopId)));

    public void SetWindowPinned(nint handle, bool pinned) => Call(() =>
    {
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
        RequireView(handle).GetAppUserModelId(out var appId);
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

    private IApplicationView RequireView(nint handle) =>
        Services.TryGetView(handle)
        ?? throw CliException.NotFound($"Window 0x{(long)handle:X} is not tracked by the virtual desktop shell.");

    private static DesktopInfo ToInfo(IVirtualDesktop desktop, int index, Guid currentId)
    {
        var id = desktop.GetId();
        var name = HString.ReadAndFree(desktop.GetName());
        var wallpaper = HString.ReadAndFree(desktop.GetWallpaperPath());
        var number = index + 1;

        return new DesktopInfo(
            number,
            id,
            string.IsNullOrEmpty(name) ? null : name,
            string.IsNullOrEmpty(name) ? $"Desktop {number}" : name,
            id == currentId,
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
