using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Tabs;

public sealed class TabShowSettings : GlobalSettings
{
    [CommandArgument(0, "<TAB>")]
    [Description("Tab to show: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;
}

public sealed class TabShowCommand(IVirtualDesktopShell shell, TabCatalog catalog, CliRuntime runtime) : Command<TabShowSettings>
{
    public override int Execute(CommandContext context, TabShowSettings settings, CancellationToken cancellationToken)
    {
        var tab = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), allowMany: false)[0];
        runtime.Emit(TabView.From(tab), console => console.Write(TabFormat.Details(tab)));
        return ExitCodes.Success;
    }
}
