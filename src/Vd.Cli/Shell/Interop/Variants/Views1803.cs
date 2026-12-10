// View family of variant B: Windows 10 1803 (build 17134). It keeps the 1607 view collection (Views1607.cs).
// IIDs from MScholtes/VirtualDesktop VirtualDesktop1803.cs (MIT, Markus Scholtes; removed upstream in v1.12).
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("871F602A-2B58-42B4-8C4B-6C43D642C06F")]
internal interface IApplicationView1803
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

internal sealed class Views1803(IApplicationViewCollection1607 views) : ViewCollection
{
    public override Guid ViewIid => typeof(IApplicationView1803).GUID;

    // 1607 and 1803 share the collection IID; only the view IID tells them apart.
    public override bool NeedsViewProbe => true;

    public override IObjectArray GetViewsByZOrder()
    {
        views.GetViewsByZOrder(out var array);
        return array;
    }

    public override ShellView Wrap(object view) => new View((IApplicationView1803)view);

    public override ShellView? TryGetView(IntPtr hwnd) => views.GetViewForHwnd(hwnd, out var view) == 0 ? Wrap(view) : null;

    private sealed class View(IApplicationView1803 view) : ShellView(view, typeof(IApplicationView1803))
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
