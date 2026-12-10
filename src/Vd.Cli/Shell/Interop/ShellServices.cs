using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

/// <summary>Connected COM objects from explorer's immersive shell.</summary>
internal sealed class ShellServices
{
    private static readonly Guid DesktopIid = typeof(IVirtualDesktop).GUID;

    private ShellServices(
        IVirtualDesktopManagerInternal manager,
        IVirtualDesktopManager publicManager,
        IApplicationViewCollection views,
        IVirtualDesktopPinnedApps pinned)
    {
        Manager = manager;
        PublicManager = publicManager;
        Views = views;
        Pinned = pinned;
    }

    public IVirtualDesktopManagerInternal Manager { get; }
    public IVirtualDesktopManager PublicManager { get; }
    public IApplicationViewCollection Views { get; }
    public IVirtualDesktopPinnedApps Pinned { get; }

    public static ShellServices Connect()
    {
        var shell = (IShellServiceProvider)CreateInstance(ShellGuids.ImmersiveShell);

        return new ShellServices(
            Query<IVirtualDesktopManagerInternal>(shell, ShellGuids.VirtualDesktopManagerInternalService),
            (IVirtualDesktopManager)CreateInstance(ShellGuids.VirtualDesktopManager),
            Query<IApplicationViewCollection>(shell, typeof(IApplicationViewCollection).GUID),
            Query<IVirtualDesktopPinnedApps>(shell, ShellGuids.VirtualDesktopPinnedAppsService));
    }

    public List<IVirtualDesktop> GetDesktopObjects()
    {
        Manager.GetDesktops(out var array);
        try
        {
            array.GetCount(out var count);
            var desktops = new List<IVirtualDesktop>(count);
            var iid = DesktopIid;
            for (var i = 0; i < count; i++)
            {
                array.GetAt(i, ref iid, out var obj);
                desktops.Add((IVirtualDesktop)obj);
            }

            return desktops;
        }
        finally
        {
            Marshal.ReleaseComObject(array);
        }
    }

    public IVirtualDesktop Find(Guid desktopId) => Manager.FindDesktop(ref desktopId);

    public IApplicationView? TryGetView(IntPtr hwnd) =>
        Views.GetViewForHwnd(hwnd, out var view) == 0 ? view : null;

    private static object CreateInstance(Guid clsid)
    {
        var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
        return Activator.CreateInstance(type)
            ?? throw new COMException($"Could not create COM object {clsid}.");
    }

    private static T Query<T>(IShellServiceProvider shell, Guid service)
    {
        var iid = typeof(T).GUID;
        return (T)shell.QueryService(ref service, ref iid);
    }
}
