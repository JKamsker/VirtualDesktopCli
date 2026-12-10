// Virtual desktop COM interfaces that are the same on every supported build (Windows 10 1607 and later).
// The ones that change between releases live in Variants/, one file per layout.
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes).
// Differences from the original:
// - Parameters that take an IApplicationView are raw IntPtr interface pointers (see ShellView.Pass), because the
//   view's IID differs between builds while these interfaces do not.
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
    bool IsViewPinned(IntPtr view); // IApplicationView*
    void PinView(IntPtr view); // IApplicationView*
    void UnpinView(IntPtr view); // IApplicationView*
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

/// <summary><see cref="IVirtualDesktopPinnedApps"/> for the view wrappers of any variant.</summary>
internal sealed class PinnedApps(IVirtualDesktopPinnedApps pinned)
{
    public bool IsAppIdPinned(string appId) => pinned.IsAppIdPinned(appId);

    public void PinAppID(string appId) => pinned.PinAppID(appId);

    public void UnpinAppID(string appId) => pinned.UnpinAppID(appId);

    public bool IsViewPinned(ShellView view) => view.Pass(pinned.IsViewPinned);

    public void PinView(ShellView view) => view.Pass(pinned.PinView);

    public void UnpinView(ShellView view) => view.Pass(pinned.UnpinView);
}
