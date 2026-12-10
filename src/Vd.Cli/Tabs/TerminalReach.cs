using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Tabs;

/// <summary>Terminal tabs can only be read or renamed while their window is on the current desktop.</summary>
public static class TerminalReach
{
    public static void Ensure(TabInfo tab, IVirtualDesktopShell shell)
    {
        if (tab.Window is not { IsOnAllDesktops: false, DesktopId: { } desktop } window || desktop == shell.CurrentDesktopId())
            return;

        throw OnOtherDesktop(tab.Id, window);
    }

    /// <summary>The tab <paramref name="id"/> is in a Terminal window on another desktop, where vd cannot reach it.</summary>
    public static CliException OnOtherDesktop(string id, WindowInfo window) => CliException.Conflict(
        $"{TabInfo.PartialReason}, and {id} is on desktop {window.DesktopNumber}.",
        $"Run 'vd desktop switch {window.DesktopNumber}' (or 'vd tab focus {id}'), then try again.");

    /// <summary>Renaming goes through the tab's menu, which a window with a hidden tab row does not have.</summary>
    public static CliException HiddenTabRow() => CliException.Unsupported(
        "This Terminal window hides its tab row, so its tab has no menu to rename it with.",
        "Turn on 'Always show tabs' in Terminal's settings (Appearance).");
}
