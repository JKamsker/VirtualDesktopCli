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

        throw CliException.Conflict(
            $"{TabInfo.PartialReason}, and {tab.Id} is on desktop {window.DesktopNumber}.",
            $"Run 'vd desktop switch {window.DesktopNumber}' (or 'vd tab focus {tab.Id}'), then try again.");
    }
}
