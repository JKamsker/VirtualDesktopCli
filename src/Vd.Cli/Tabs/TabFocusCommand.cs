using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public sealed class TabFocusSettings : MutatingSettings
{
    [CommandArgument(0, "<TAB>")]
    [Description("Tab to bring up: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;
}

public sealed class TabFocusCommand(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, CliRuntime runtime)
    : Command<TabFocusSettings>
{
    public sealed record Result(string Action, bool DryRun, TabView Tab, bool SwitchedDesktop);

    public override int Execute(CommandContext context, TabFocusSettings settings, CancellationToken cancellationToken)
    {
        var tab = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), allowMany: false)[0];

        var current = shell.GetDesktops().First(d => d.IsCurrent);
        var switching = tab.Window is { DesktopId: { } desktopId, IsOnAllDesktops: false } && desktopId != current.Id;
        var where = switching ? $" on desktop {WindowFormat.DesktopColumn(tab.Window!)}" : string.Empty;

        if (settings.DryRun)
        {
            runtime.Done(new Result("tab.focus", true, TabView.From(tab), switching),
                $"[grey]dry run:[/] would focus {TabFormat.Label(tab)}" + (switching ? $" and switch to desktop {WindowFormat.DesktopColumn(tab.Window!)}" : string.Empty));
            return ExitCodes.Success;
        }

        if (switching)
            shell.SwitchToDesktop(tab.Window!.DesktopId!.Value, animate: true);

        // A partial Terminal entry (terminal:0x1A2B:active) is whichever tab is selected, at an unknown
        // position: bringing the window up shows it, and selecting by index could pick another tab.
        if (tab.IsTerminal && !tab.Partial)
            terminal.Select(tab.Window!.Handle, tab.Index);
        else if (!tab.IsTerminal)
            tab.Connection!.Focus(tab.TabId!.Value);

        // Browsers may not be allowed to take the foreground themselves.
        if (tab.Window is { } window)
            shell.FocusWindow(window.Handle);

        runtime.Done(new Result("tab.focus", false, TabView.From(tab), switching), $"Focused {TabFormat.Label(tab)}{where}");
        return ExitCodes.Success;
    }
}
