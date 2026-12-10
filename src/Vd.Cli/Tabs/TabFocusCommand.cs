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
        var snapshot = catalog.Load();
        if (TabSelector.HiddenTerminalTab(settings.Tab, snapshot) is { } hidden)
            return FocusHidden(settings, hidden.Window, hidden.Index);

        var tab = TabSelector.ResolveTargets(settings.Tab, snapshot, shell.GetForegroundWindow(), allowMany: false)[0];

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

    /// <summary>
    /// terminal:0x1A2B:2 of a window on another desktop: Terminal shows its tabs only once the window is on the
    /// current desktop, so switch there first, then select the tab by position.
    /// </summary>
    private int FocusHidden(TabFocusSettings settings, WindowInfo window, int index)
    {
        var id = TabCatalog.TerminalId(window, index);
        var desktop = WindowFormat.DesktopColumn(window);
        // Its title is unknown until Terminal shows the tabs (the window title is the selected tab's).
        var placeholder = new TabInfo(id, TabApps.Terminal, index, string.Empty, null, false, false, null, window);

        if (settings.DryRun)
        {
            runtime.Done(new Result("tab.focus", true, TabView.From(placeholder), true),
                $"[grey]dry run:[/] would switch to desktop {desktop} and select tab {index + 1} of Terminal window {window.HandleHex}");
            return ExitCodes.Success;
        }

        shell.SwitchToDesktop(window.DesktopId!.Value, animate: true);
        var tabs = terminal.GetTabs(window.Handle);
        if (index >= Math.Max(tabs.Count, 1))
        {
            throw CliException.NotFound(
                $"Terminal window {window.HandleHex} has {Math.Max(tabs.Count, 1)} tab(s), so there is no tab {index + 1}. vd switched to desktop {desktop}.",
                $"Run 'vd tab list --app terminal' to see its tabs now.");
        }

        if (tabs.Count > 0)
            terminal.Select(window.Handle, index);
        shell.FocusWindow(window.Handle);

        var tab = tabs.Count > 0
            ? new TabInfo(id, TabApps.Terminal, index, tabs[index].Title, null, true, false, null, window)
            : placeholder with { Title = window.Title, Active = true };
        runtime.Done(new Result("tab.focus", false, TabView.From(tab), true), $"Focused {TabFormat.Label(tab)} on desktop {desktop}");
        return ExitCodes.Success;
    }
}
