// Variants G and H: Windows 11 22H2/23H2 (builds 22621, 22622, 22631) from update .2215 on.
//   G: updates .2215 to .3084, manager IID A3175F2D (MScholtes VirtualDesktop11-23H2.cs, v1.16).
//   H: update .3085 (January 2024) and later, manager IID 53F5CA0B (MScholtes VirtualDesktop11.cs).
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes); vtables checked against the
// twinui.pcshell.dll symbol dumps of FuPeiJiang/Windows-BuildNumber-VirtualDesktop (22621.2215, 22631.2715, 22631.3085).
// Both are the 24H2 layout (variant I) without SwitchDesktopAndMoveForegroundView. H shares its IID with I, so H and I
// are told apart by build number only. IVirtualDesktop is the one of variant I (Win11v24H2Interop.cs).
// These IIDs belong to IVirtualDesktopManagerInternal2; only it has the animation slots.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("A3175F2D-239C-4BD2-8AA0-EEBA8B0B138E")]
internal interface IVirtualDesktopManagerInternal23H2Early
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);

    void SwitchDesktop(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktop();
    void MoveDesktop(IVirtualDesktop desktop, int index);
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    void SetDesktopWallpaper(IVirtualDesktop desktop, IntPtr path); // HSTRING
    void UpdateWallpaperPathForAllDesktops(IntPtr path); // HSTRING
    void CopyDesktopState(IntPtr view0, IntPtr view1); // IApplicationView*
    void CreateRemoteDesktop(IntPtr path, out IVirtualDesktop desktop);
    void SwitchRemoteDesktop(IVirtualDesktop desktop); // one argument before .3085; the slot count is the same
    void SwitchDesktopWithAnimation(IVirtualDesktop desktop);
    void GetLastActiveDesktop(out IVirtualDesktop desktop);
    void WaitForAnimationToComplete();
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("53F5CA0B-158F-4124-900C-057158060B27")]
internal interface IVirtualDesktopManagerInternal23H2
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);

    void SwitchDesktop(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktop();
    void MoveDesktop(IVirtualDesktop desktop, int index);
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray unknown1, out IObjectArray unknown2);
    void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    void SetDesktopWallpaper(IVirtualDesktop desktop, IntPtr path); // HSTRING
    void UpdateWallpaperPathForAllDesktops(IntPtr path); // HSTRING
    void CopyDesktopState(IntPtr view0, IntPtr view1); // IApplicationView*
    void CreateRemoteDesktop(IntPtr path, out IVirtualDesktop desktop);
    void SwitchRemoteDesktop(IVirtualDesktop desktop, IntPtr switchType);
    void SwitchDesktopWithAnimation(IVirtualDesktop desktop);
    void GetLastActiveDesktop(out IVirtualDesktop desktop);
    void WaitForAnimationToComplete();
}

/// <summary>Variant G.</summary>
internal sealed class Win11v23H2EarlyInterop(IVirtualDesktopManagerInternal23H2Early manager, ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktop>(capabilities)
{
    protected override IVirtualDesktop GetCurrent() => manager.GetCurrentDesktop();

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(out var array);
        return array;
    }

    protected override IVirtualDesktop Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktop desktop) => desktop.GetId();

    protected override string? GetName(IVirtualDesktop desktop) => ReadName(desktop.GetName());

    protected override string? GetWallpaperPath(IVirtualDesktop desktop) => ReadName(desktop.GetWallpaperPath());

    protected override IVirtualDesktop Create() => manager.CreateDesktop();

    protected override void Remove(IVirtualDesktop desktop, IVirtualDesktop fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktop desktop, IntPtr name) => manager.SetDesktopName(desktop, name);

    protected override void SetWallpaper(IVirtualDesktop desktop, IntPtr path) => manager.SetDesktopWallpaper(desktop, path);

    protected override void Move(IVirtualDesktop desktop, int index) => manager.MoveDesktop(desktop, index);

    // Upstream's 23H2 files hand the focus to "Program Manager", not to the 24H2 XAML host.
    protected override void Switch(IVirtualDesktop desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => DesktopSwitcher.SwitchAnimated(
            animate,
            manager.WaitForAnimationToComplete,
            () => manager.SwitchDesktop(desktop),
            () => manager.SwitchDesktopWithAnimation(desktop)));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop) => manager.MoveViewToDesktop(view, desktop);
}

/// <summary>Variant H.</summary>
internal sealed class Win11v23H2Interop(IVirtualDesktopManagerInternal23H2 manager, ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktop>(capabilities)
{
    protected override IVirtualDesktop GetCurrent() => manager.GetCurrentDesktop();

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(out var array);
        return array;
    }

    protected override IVirtualDesktop Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktop desktop) => desktop.GetId();

    protected override string? GetName(IVirtualDesktop desktop) => ReadName(desktop.GetName());

    protected override string? GetWallpaperPath(IVirtualDesktop desktop) => ReadName(desktop.GetWallpaperPath());

    protected override IVirtualDesktop Create() => manager.CreateDesktop();

    protected override void Remove(IVirtualDesktop desktop, IVirtualDesktop fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktop desktop, IntPtr name) => manager.SetDesktopName(desktop, name);

    protected override void SetWallpaper(IVirtualDesktop desktop, IntPtr path) => manager.SetDesktopWallpaper(desktop, path);

    protected override void Move(IVirtualDesktop desktop, int index) => manager.MoveDesktop(desktop, index);

    // Upstream's VirtualDesktop11.cs hands the focus to "Program Manager", not to the 24H2 XAML host.
    protected override void Switch(IVirtualDesktop desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => DesktopSwitcher.SwitchAnimated(
            animate,
            manager.WaitForAnimationToComplete,
            () => manager.SwitchDesktop(desktop),
            () => manager.SwitchDesktopWithAnimation(desktop)));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop) => manager.MoveViewToDesktop(view, desktop);
}
