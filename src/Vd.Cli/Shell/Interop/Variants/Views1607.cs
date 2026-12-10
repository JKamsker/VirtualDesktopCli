// View family of variant A: Windows 10 1607 to 1709, Windows Server 2016 (builds 14393 to 16299).
// IIDs from MScholtes/VirtualDesktop VirtualDesktopServer2016.cs (MIT, Markus Scholtes).
// UNVERIFIED: MScholtes declares this IApplicationView without the three IInspectable slots, Grabacr07/VirtualDesktop
// (Build10240) with them. vd follows Grabacr07, like vd's newer variants; no CI runner has this build.
// Because a wrong guess would call the wrong method (SetCloak instead of GetVisibility, say), vd calls none of the
// IApplicationView methods below on this variant (ShellVariant.ViewsVerified is false): windows are listed and
// placed through the public IVirtualDesktopManager, and a view is only handed back to explorer's own managers.
// See docs/windows-versions.md.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("9AC0B5C8-1484-4C5B-9533-4134A0F97CEA")]
internal interface IApplicationView1607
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

/// <summary>The view collection of Windows 10 1607 to 1803 (variants A and B).</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("2C08ADF0-A386-4B35-9250-0FE183476FCC")]
internal interface IApplicationViewCollection1607
{
    void GetViews(out IObjectArray array);
    void GetViewsByZOrder(out IObjectArray array);
    void GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IObjectArray array);

    [PreserveSig]
    int GetViewForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] out object view); // IApplicationView*
}

internal sealed class Views1607(IApplicationViewCollection1607 views) : ViewCollection
{
    public override Guid ViewIid => typeof(IApplicationView1607).GUID;

    // 1607 and 1803 share the collection IID; only the view IID tells them apart.
    public override bool NeedsViewProbe => true;

    public override IObjectArray GetViewsByZOrder()
    {
        views.GetViewsByZOrder(out var array);
        return array;
    }

    public override ShellView Wrap(object view) => new View((IApplicationView1607)view);

    public override ShellView? TryGetView(IntPtr hwnd) => views.GetViewForHwnd(hwnd, out var view) == 0 ? Wrap(view) : null;

    private sealed class View(IApplicationView1607 view) : ShellView(view, typeof(IApplicationView1607))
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
