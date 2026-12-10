using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;

namespace Vd.Cli.Tabs;

public sealed class TabListSettings : GlobalSettings
{
    [CommandArgument(0, "[TAB]")]
    [Description("Only list tabs matching: " + TabSelector.Syntax)]
    public string? Tab { get; set; }

    [CommandOption("--app <APP>")]
    [Description("Only list this app's tabs: " + TabApps.Syntax)]
    public string? App { get; set; }

    [CommandOption("-d|--desktop <DESKTOP>")]
    [Description("Only list tabs on this desktop: " + DesktopSelector.Syntax)]
    public string? Desktop { get; set; }

    [CommandOption("-g|--group-by <KEY>")]
    [Description("Summarize instead of listing: one row per " + TabFormat.GroupingSyntax)]
    public string? GroupBy { get; set; }
}

public sealed class TabListCommand(IVirtualDesktopShell shell, TabCatalog catalog, CliRuntime runtime) : Command<TabListSettings>
{
    public override int Execute(CommandContext context, TabListSettings settings, CancellationToken cancellationToken)
    {
        // Validate cheap arguments before talking to browsers.
        var app = settings.App is null ? null : TabApps.Parse(settings.App).Key;
        var grouping = settings.GroupBy is null ? (TabGrouping?)null : TabFormat.ParseGrouping(settings.GroupBy);
        var desktop = settings.Desktop is null ? null : DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());

        var snapshot = catalog.Load(app, warnUnconnected: true);
        IEnumerable<TabInfo> tabs = settings.Tab is null
            ? snapshot.Tabs
            : TabSelector.Resolve(settings.Tab, snapshot, shell.GetForegroundWindow());

        if (desktop is not null)
            tabs = tabs.Where(t => t.Window?.DesktopId == desktop.Id);

        if (snapshot.Tabs.Any(t => t.Partial))
            runtime.Warn($"{TabInfo.PartialReason}; for Terminal windows elsewhere only the active tab is listed. Switch to their desktop to see all tabs.");

        var list = tabs
            .OrderBy(t => t.Window?.DesktopNumber ?? int.MaxValue)
            .ThenBy(t => t.App, StringComparer.Ordinal)
            .ThenBy(t => t.Window?.Handle ?? 0)
            .ThenBy(t => t.Index)
            .ToList();

        if (grouping is { } by)
        {
            var groups = TabFormat.GroupBy(list, by);
            runtime.Emit(groups, console =>
            {
                if (groups.Count == 0)
                    console.MarkupLine("[grey]No matching tabs.[/]");
                else
                    console.Write(TabFormat.GroupTable(groups, list, by, console.Profile.Width));
            });
            return ExitCodes.Success;
        }

        runtime.Emit(list.Select(TabView.From).ToList(), console =>
        {
            if (list.Count == 0)
                console.MarkupLine("[grey]No matching tabs.[/]");
            else
                console.Write(TabFormat.Table(list, console.Profile.Width));
        });
        return ExitCodes.Success;
    }
}
