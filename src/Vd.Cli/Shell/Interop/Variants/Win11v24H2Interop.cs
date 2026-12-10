// Variant I: Windows 11 24H2 and later, Windows Server 2025 (build 26100+).
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes), VirtualDesktop11-24H2.cs.
// The manager has the same IID as variant H but one more slot (SwitchDesktopAndMoveForegroundView), so the two are
// told apart by build number only.
using System.Runtime.InteropServices;

namespace Vd.Cli.Shell.Interop.Variants;

/// <summary>IVirtualDesktop of Windows 11 22H2 .2215 and later (variants G, H and I).</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("3F07F4BE-B107-441A-AF0F-39D82529072C")]
internal interface IVirtualDesktop
{
    bool IsViewVisible(IntPtr view); // IApplicationView*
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
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktop GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);

    void SwitchDesktop(IVirtualDesktop desktop);
    void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop); // 24H2 only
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

internal sealed class Win11v24H2Interop(IVirtualDesktopManagerInternal manager, ShellCapabilities capabilities)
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

    protected override void Switch(IVirtualDesktop desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ModernFocusHost(animate), () => DesktopSwitcher.SwitchAnimated(
            animate,
            manager.WaitForAnimationToComplete,
            () => manager.SwitchDesktop(desktop),
            () => manager.SwitchDesktopWithAnimation(desktop)));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop) => manager.MoveViewToDesktop(view, desktop);
}
