// View family of variants C to I: Windows 10 1809 (build 17763) and every build after it, Windows Server 2019 and later.
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes). IApplicationView is declared as
// IUnknown with explicit IInspectable slots (.NET 5+ has no WinRT marshalling).
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513")]
internal interface IApplicationView
{
    // IInspectable
    void GetIids(out uint iidCount, out IntPtr iids);
    void GetRuntimeClassName(out IntPtr className);
    void GetTrustLevel(out int trustLevel);

    // IApplicationView
    void SetFocus();
    void SwitchTo();
    void TryInvokeBack(IntPtr callback);
    void GetThumbnailWindow(out IntPtr hwnd);
    void GetMonitor(out IntPtr immersiveMonitor);
    void GetVisibility(out int visibility);
    void SetCloak(int cloakType, int unknown);
    void GetPosition(ref Guid guid, out IntPtr position);
    void SetPosition(ref IntPtr position);
    void InsertAfterWindow(IntPtr hwnd);
    void GetExtendedFramePosition(out NativeRect rect);
    void GetAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void SetAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id);
    void IsEqualByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out int result);
    void GetViewState(out uint state);
    void SetViewState(uint state);
    void GetNeediness(out int neediness);
    void GetLastActivationTimestamp(out ulong timestamp);
    void SetLastActivationTimestamp(ulong timestamp);
    void GetVirtualDesktopId(out Guid guid);
    void SetVirtualDesktopId(ref Guid guid);
    void GetShowInSwitchers(out int flag);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5")]
internal interface IApplicationViewCollection
{
    void GetViews(out IObjectArray array);
    void GetViewsByZOrder(out IObjectArray array);
    void GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IObjectArray array);

    [PreserveSig]
    int GetViewForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] out object view); // IApplicationView*
}

internal sealed class ViewsModern(IApplicationViewCollection views) : ViewCollection
{
    public override Guid ViewIid => typeof(IApplicationView).GUID;

    public override IObjectArray GetViewsByZOrder()
    {
        views.GetViewsByZOrder(out var array);
        return array;
    }

    public override ShellView Wrap(object view) => new View((IApplicationView)view);

    public override ShellView? TryGetView(IntPtr hwnd) => views.GetViewForHwnd(hwnd, out var view) == 0 ? Wrap(view) : null;

    private sealed class View(IApplicationView view) : ShellView(view, typeof(IApplicationView))
    {
        public override IntPtr GetThumbnailWindow()
        {
            view.GetThumbnailWindow(out var hwnd);
            return hwnd;
        }

        public override string GetAppUserModelId()
        {
            view.GetAppUserModelId(out var id);
            return id;
        }

        public override Guid GetVirtualDesktopId()
        {
            view.GetVirtualDesktopId(out var id);
            return id;
        }

        public override int GetShowInSwitchers()
        {
            view.GetShowInSwitchers(out var flag);
            return flag;
        }
    }
}
