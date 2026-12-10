// Variants A, B and C: Windows 10 1607 to 22H2, Windows Server 2016 and 2019 (builds 14393 to 19045).
// Ported from https://github.com/MScholtes/VirtualDesktop (MIT, Markus Scholtes): VirtualDesktop.cs ("Windows 10 1809 to
// 22H2"), VirtualDesktopServer2016.cs and VirtualDesktop1803.cs; vtables checked against the twinui.pcshell.dll symbol
// dumps of FuPeiJiang/Windows-BuildNumber-VirtualDesktop (17763.1, Server 2019 17763.3650).
// The three share IVirtualDesktop and IVirtualDesktopManagerInternal; they differ only in the view family
// (Views1607.cs, Views1803.cs, ViewsModern.cs). No reorder, no wallpapers, no animation. Desktop names exist from
// Windows 10 2004 (build 19041): set through IVirtualDesktopManagerInternal2, read from the registry like upstream.
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vd.Cli.Shell.Interop.Variants;

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("FF72FFDD-BE7E-43FC-9C03-AD81681E88E4")]
internal interface IVirtualDesktopWin10
{
    bool IsViewVisible(IntPtr view); // IApplicationView*
    Guid GetId();
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6")]
internal interface IVirtualDesktopManagerInternalWin10
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktopWin10 desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktopWin10 GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktopWin10 from, int direction, out IVirtualDesktopWin10 desktop);

    void SwitchDesktop(IVirtualDesktopWin10 desktop);
    IVirtualDesktopWin10 CreateDesktop();
    void RemoveDesktop(IVirtualDesktopWin10 desktop, IVirtualDesktopWin10 fallback);
    IVirtualDesktopWin10 FindDesktop(ref Guid desktopId);
}

/// <summary>Windows 10 2004 and later only: the same service, asked for this IID, can name desktops.</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("0F3A72B0-4566-487E-9A33-4ED302F6D6CE")]
internal interface IVirtualDesktopManagerInternal2Win10
{
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktopWin10 desktop); // IApplicationView*
    bool CanViewMoveDesktops(IntPtr view); // IApplicationView*
    IVirtualDesktopWin10 GetCurrentDesktop();
    void GetDesktops(out IObjectArray desktops);

    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktopWin10 from, int direction, out IVirtualDesktopWin10 desktop);

    void SwitchDesktop(IVirtualDesktopWin10 desktop);
    IVirtualDesktopWin10 CreateDesktop();
    void RemoveDesktop(IVirtualDesktopWin10 desktop, IVirtualDesktopWin10 fallback);
    IVirtualDesktopWin10 FindDesktop(ref Guid desktopId);
    void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktopWin10 desktop, out IntPtr unknown1, out IntPtr unknown2);
    void SetName(IVirtualDesktopWin10 desktop, IntPtr name); // HSTRING
}

/// <param name="names">IVirtualDesktopManagerInternal2, or null before Windows 10 2004.</param>
internal sealed class Win10Interop(
    IVirtualDesktopManagerInternalWin10 manager,
    IVirtualDesktopManagerInternal2Win10? names,
    ShellCapabilities capabilities)
    : DesktopInterop<IVirtualDesktopWin10>(capabilities)
{
    private const string DesktopsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops";

    protected override IVirtualDesktopWin10 GetCurrent() => manager.GetCurrentDesktop();

    protected override IObjectArray GetDesktopArray()
    {
        manager.GetDesktops(out var array);
        return array;
    }

    protected override IVirtualDesktopWin10 Find(Guid id) => manager.FindDesktop(ref id);

    protected override Guid GetId(IVirtualDesktopWin10 desktop) => desktop.GetId();

    /// <summary>Explorer keeps the names in the registry; upstream reads them there too.</summary>
    protected override string? GetName(IVirtualDesktopWin10 desktop)
    {
        if (names is null)
            return null;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{DesktopsKey}\{desktop.GetId():B}");
            return key?.GetValue("Name") is string { Length: > 0 } name ? name : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    protected override IVirtualDesktopWin10 Create() => manager.CreateDesktop();

    protected override void Remove(IVirtualDesktopWin10 desktop, IVirtualDesktopWin10 fallback) => manager.RemoveDesktop(desktop, fallback);

    protected override void SetName(IVirtualDesktopWin10 desktop, IntPtr name)
    {
        if (names is null)
            base.SetName(desktop, name);
        else
            names.SetName(desktop, name);
    }

    protected override void Switch(IVirtualDesktopWin10 desktop, bool animate) =>
        DesktopSwitcher.Switch(DesktopSwitcher.ClassicFocusHost(), () => manager.SwitchDesktop(desktop));

    protected override bool CanViewMoveDesktops(IntPtr view) => manager.CanViewMoveDesktops(view);

    protected override void MoveViewToDesktop(IntPtr view, IVirtualDesktopWin10 desktop) => manager.MoveViewToDesktop(view, desktop);
}
