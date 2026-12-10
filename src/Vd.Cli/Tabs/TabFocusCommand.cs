using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public sealed class TabFocusSettings : GlobalSettings
{
    [CommandArgument(0, "<TAB>")]
    [Description("Tab to bring up: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;
}

public sealed class TabFocusCommand(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, CliRuntime runtime)
    : Command<TabFocusSettings>
{
    public sealed record Result(string Action, TabView Tab, bool SwitchedDesktop);

    public override int Execute(CommandContext context, TabFocusSettings settings, CancellationToken cancellationToken)
    {
        var tab = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), allowMany: false)[0];

        var current = shell.GetDesktops().First(d => d.IsCurrent);
        var switched = tab.Window is { DesktopId: { } desktopId, IsOnAllDesktops: false } && desktopId != current.Id;
        if (switched)
            shell.SwitchToDesktop(tab.Window!.DesktopId!.Value, animate: true);

        if (tab.IsTerminal)
            terminal.Select(tab.Window!.Handle, tab.Index);
        else
            tab.Connection!.Focus(tab.TabId!.Value);

        // Browsers may not be allowed to take the foreground themselves.
        if (tab.Window is { } window)
            shell.FocusWindow(window.Handle);

        runtime.Done(new Result("tab.focus", TabView.From(tab), switched),
            $"Focused {TabFormat.Label(tab)}" + (switched ? $" on desktop {WindowFormat.DesktopColumn(tab.Window!)}" : string.Empty));
        return ExitCodes.Success;
    }
}
