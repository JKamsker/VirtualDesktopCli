// Undocumented Windows 11 24H2+ virtual desktop COM interfaces.
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes), VirtualDesktop11-24H2.cs.
// Differences from the original:
// - IApplicationView is declared as IUnknown with explicit IInspectable slots (.NET 5+ has no WinRT marshalling).
// - HSTRING parameters are raw IntPtr handled by HString (UnmanagedType.HString is not supported on .NET 5+).
// - Only the vtable slots up to the last method we call are declared; order still matters.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop;

internal static class ShellGuids
{
    public static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    public static readonly Guid VirtualDesktopManagerInternalService = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    public static readonly Guid VirtualDesktopManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
    public static readonly Guid VirtualDesktopPinnedAppsService = new("B5A399E7-1C87-46B8-88E9-FC5747B171BD");

    // Returned by GetWindowDesktopId for windows/apps pinned to all desktops.
    public static readonly Guid AppOnAllDesktops = new("BB64D5B7-4DE3-4AB2-A87C-DB7601AEA7DC");
    public static readonly Guid WindowOnAllDesktops = new("C2DDEA68-66F2-4CF9-8264-1BFD00FBBBAC");
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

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
    int GetViewForHwnd(IntPtr hwnd, out IApplicationView view);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("3F07F4BE-B107-441A-AF0F-39D82529072C")]
internal interface IVirtualDesktop
{
    bool IsViewVisible(IApplicationView view);
    Guid GetId();
    IntPtr GetName(); // HSTRING, caller frees
    IntPtr GetWallpaperPath(); // HSTRING, caller frees
    bool IsRemote();
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("53F5CA0B-158F-4124-900C-057158060B27")]
internal interface IVirtualDesktopManagerInternal
{
    int GetCount();
    void MoveViewToDesktop(IApplicationView view, IVirtualDesktop desktop);
    bool CanViewMoveDesktops(IApplicationView view);
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);

    void SwitchDesktop(IVirtualDesktop desktop);
    void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktop();
    void MoveDesktop(IVirtualDesktop desktop, int index);
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    void SetDesktopWallpaper(IVirtualDesktop desktop, IntPtr path); // HSTRING
    void UpdateWallpaperPathForAllDesktops(IntPtr path); // HSTRING
    void CopyDesktopState(IApplicationView view0, IApplicationView view1);
    void CreateRemoteDesktop(IntPtr path, out IVirtualDesktop desktop);
    void SwitchRemoteDesktop(IVirtualDesktop desktop, IntPtr switchType);
    void SwitchDesktopWithAnimation(IVirtualDesktop desktop);
    void GetLastActiveDesktop(out IVirtualDesktop desktop);
    void WaitForAnimationToComplete();
}

// Public, documented interface (shobjidl_core.h).
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
internal interface IVirtualDesktopManager
{
    bool IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow);
    Guid GetWindowDesktopId(IntPtr topLevelWindow);
    void MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("4CE81583-1E4C-4632-A621-07A53543148F")]
internal interface IVirtualDesktopPinnedApps
{
    bool IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string appId);
    void PinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
    void UnpinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
    bool IsViewPinned(IApplicationView view);
    void PinView(IApplicationView view);
    void UnpinView(IApplicationView view);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
internal interface IObjectArray
{
    void GetCount(out int count);
    void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
internal interface IShellServiceProvider
{
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(ref Guid service, ref Guid riid);
}
