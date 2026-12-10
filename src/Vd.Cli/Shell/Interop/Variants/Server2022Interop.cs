// Variant D: Windows Server 2022 (build 20348; pyvda maps 20231 to 21312 here).
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes), VirtualDesktopServer2022.cs; vtable
// checked against the twinui.pcshell.dll symbol dump of FuPeiJiang/Windows-BuildNumber-VirtualDesktop (20348.2227).
// Desktop names are built in; there is no MoveDesktop, no wallpaper per desktop and no animation API.
// Most methods take an HMONITOR (or HWND); vd passes zero.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("62FDF88B-11CA-4AFB-8BD8-2296DFAE49E2")]
internal interface IVirtualDesktopServer2022
{
    bool IsViewVisible(IntPtr view); // IApplicationView*
    Guid GetId();
    IntPtr GetMonitor(); // HMONITOR
    IntPtr GetName(); // HSTRING, caller frees
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("094AFE11-44F2-4BA0-976F-29A97E263EE0")]
internal interface IVirtualDesktopManagerInternalServer2022
{
    int GetCount(IntPtr hWndOrMon);
    void MoveViewToDesktop(IntPtr view, IVirtualDesktopServer2022 desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktopServer2022 GetCurrentDesktop(IntPtr hWndOrMon);
    void GetDesktops(IntPtr hWndOrMon, out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktopServer2022 from, int direction, out IVirtualDesktopServer2022 desktop);

    void SwitchDesktop(IntPtr hWndOrMon, IVirtualDesktopServer2022 desktop);
    IVirtualDesktopServer2022 CreateDesktop(IntPtr hWndOrMon);
    void RemoveDesktop(IVirtualDesktopServer2022 desktop, IVirtualDesktopServer2022 fallback);
    IVirtualDesktopServer2022 FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktopServer2022 desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktopServer2022 desktop, IntPtr name); // HSTRING
}

internal sealed class Server2022Interop(IVirtualDesktopManagerInternalServer2022 manager, ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktopServer2022>(capabilities)
{
    protected override IVirtualDesktopServer2022 GetCurrent() => manager.GetCurrentDesktop(IntPtr.Zero);

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(IntPtr.Zero, out var array);
        return array;
    }

    protected override IVirtualDesktopServer2022 Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktopServer2022 desktop) => desktop.GetId();

    protected override string? GetName(IVirtualDesktopServer2022 desktop) => ReadName(desktop.GetName());

    protected override IVirtualDesktopServer2022 Create() => manager.CreateDesktop(IntPtr.Zero);

    protected override void Remove(IVirtualDesktopServer2022 desktop, IVirtualDesktopServer2022 fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktopServer2022 desktop, IntPtr name) => manager.SetDesktopName(desktop, name);

    protected override void Switch(IVirtualDesktopServer2022 desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => manager.SwitchDesktop(IntPtr.Zero, desktop));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktopServer2022 desktop) => manager.MoveViewToDesktop(view, desktop);
}
