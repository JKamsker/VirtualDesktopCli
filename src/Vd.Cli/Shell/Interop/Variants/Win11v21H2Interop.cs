// Variants E and F: Windows 11 21H2 (build 22000) and Windows 11 22H2 before update .2215 (22449 to 22621.2214).
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes), VirtualDesktop11-21H2.cs (v1.16) and
// VirtualDesktop11.cs (v1.16) / VirtualDesktop11-22H2.cs (v1.17); vtables checked against the twinui.pcshell.dll symbol
// dumps of FuPeiJiang/Windows-BuildNumber-VirtualDesktop (22000.51, 22483.1011, 22621.1778).
// The managers of E and F share their IID, but 22449 inserted GetAllCurrentDesktops at slot 7 without changing it,
// so the two are told apart by build number only. Most methods take an HMONITOR (or HWND); vd passes zero.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

/// <summary>IVirtualDesktop of Windows 11 21H2 and early 22H2 (variants E and F).</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("536D3495-B208-4CC9-AE26-DE8111275BF8")]
internal interface IVirtualDesktop21H2
{
    bool IsViewVisible(IntPtr view); // IApplicationView*
    Guid GetId();
    IntPtr GetMonitor(); // HMONITOR
    IntPtr GetName(); // HSTRING, caller frees
    IntPtr GetWallpaperPath(); // HSTRING, caller frees
}

/// <summary>Variant E: build 22000.</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("B2F925B9-5A0F-4D2E-9F4D-2B1507593C10")]
internal interface IVirtualDesktopManagerInternal21H2
{
    int GetCount(IntPtr hWndOrMon);
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop21H2 desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktop21H2 GetCurrentDesktop(IntPtr hWndOrMon);
    void GetDesktops(IntPtr hWndOrMon, out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop21H2 from, int direction, out IVirtualDesktop21H2 desktop);

    void SwitchDesktop(IntPtr hWndOrMon, IVirtualDesktop21H2 desktop);
    IVirtualDesktop21H2 CreateDesktop(IntPtr hWndOrMon);
    void MoveDesktop(IVirtualDesktop21H2 desktop, IntPtr hWndOrMon, int index);
    void RemoveDesktop(IVirtualDesktop21H2 desktop, IVirtualDesktop21H2 fallback);
    IVirtualDesktop21H2 FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop21H2 desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktop21H2 desktop, IntPtr name); // HSTRING
    void SetDesktopWallpaper(IVirtualDesktop21H2 desktop, IntPtr path); // HSTRING
}

/// <summary>Variant F: builds 22449 to 22621.2214. Same IID as E, plus GetAllCurrentDesktops.</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("B2F925B9-5A0F-4D2E-9F4D-2B1507593C10")]
internal interface IVirtualDesktopManagerInternal22H2
{
    int GetCount(IntPtr hWndOrMon);
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop21H2 desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktop21H2 GetCurrentDesktop(IntPtr hWndOrMon);
    IObjectArray GetAllCurrentDesktops(); // the only difference from 21H2
    void GetDesktops(IntPtr hWndOrMon, out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop21H2 from, int direction, out IVirtualDesktop21H2 desktop);

    void SwitchDesktop(IntPtr hWndOrMon, IVirtualDesktop21H2 desktop);
    IVirtualDesktop21H2 CreateDesktop(IntPtr hWndOrMon);
    void MoveDesktop(IVirtualDesktop21H2 desktop, IntPtr hWndOrMon, int index);
    void RemoveDesktop(IVirtualDesktop21H2 desktop, IVirtualDesktop21H2 fallback);
    IVirtualDesktop21H2 FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop21H2 desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktop21H2 desktop, IntPtr name); // HSTRING
    void SetDesktopWallpaper(IVirtualDesktop21H2 desktop, IntPtr path); // HSTRING
}

/// <summary>Variant E.</summary>
internal sealed class Win11v21H2Interop(IVirtualDesktopManagerInternal21H2 manager, ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktop21H2>(capabilities)
{
    protected override IVirtualDesktop21H2 GetCurrent() => manager.GetCurrentDesktop(IntPtr.Zero);

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(IntPtr.Zero, out var array);
        return array;
    }

    protected override IVirtualDesktop21H2 Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktop21H2 desktop) => desktop.GetId();

    protected override string? GetName(IVirtualDesktop21H2 desktop) => ReadName(desktop.GetName());

    protected override string? GetWallpaperPath(IVirtualDesktop21H2 desktop) => ReadName(desktop.GetWallpaperPath());

    protected override IVirtualDesktop21H2 Create() => manager.CreateDesktop(IntPtr.Zero);

    protected override void Remove(IVirtualDesktop21H2 desktop, IVirtualDesktop21H2 fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktop21H2 desktop, IntPtr name) => manager.SetDesktopName(desktop, name);

    protected override void SetWallpaper(IVirtualDesktop21H2 desktop, IntPtr path) => manager.SetDesktopWallpaper(desktop, path);

    protected override void Move(IVirtualDesktop21H2 desktop, int index) => manager.MoveDesktop(desktop, IntPtr.Zero, index);

    protected override void Switch(IVirtualDesktop21H2 desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => manager.SwitchDesktop(IntPtr.Zero, desktop));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktop21H2 desktop) => manager.MoveViewToDesktop(view, desktop);
}

/// <summary>Variant F.</summary>
internal sealed class Win11v22H2Interop(IVirtualDesktopManagerInternal22H2 manager, ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktop21H2>(capabilities)
{
    protected override IVirtualDesktop21H2 GetCurrent() => manager.GetCurrentDesktop(IntPtr.Zero);

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(IntPtr.Zero, out var array);
        return array;
    }

    protected override IVirtualDesktop21H2 Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktop21H2 desktop) => desktop.GetId();

    protected override string? GetName(IVirtualDesktop21H2 desktop) => ReadName(desktop.GetName());

    protected override string? GetWallpaperPath(IVirtualDesktop21H2 desktop) => ReadName(desktop.GetWallpaperPath());

    protected override IVirtualDesktop21H2 Create() => manager.CreateDesktop(IntPtr.Zero);

    protected override void Remove(IVirtualDesktop21H2 desktop, IVirtualDesktop21H2 fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktop21H2 desktop, IntPtr name) => manager.SetDesktopName(desktop, name);

    protected override void SetWallpaper(IVirtualDesktop21H2 desktop, IntPtr path) => manager.SetDesktopWallpaper(desktop, path);

    protected override void Move(IVirtualDesktop21H2 desktop, int index) => manager.MoveDesktop(desktop, IntPtr.Zero, index);

    protected override void Switch(IVirtualDesktop21H2 desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => manager.SwitchDesktop(IntPtr.Zero, desktop));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktop21H2 desktop) => manager.MoveViewToDesktop(view, desktop);
}
