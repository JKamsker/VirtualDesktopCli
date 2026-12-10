using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public sealed class TabCloseSettings : MutatingSettings
{
    /// <summary>Closing goes through the browser extension; no desktop or window moves.</summary>
    public override bool ChangesShell => false;

    [CommandArgument(0, "<TAB>")]
    [Description("Tab(s) to close: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;

    [CommandOption("-a|--all")]
    [Description("Close every matching tab instead of requiring exactly one match")]
    public bool All { get; set; }

    [CommandOption("-y|--yes")]
    [Description("Close without asking for confirmation")]
    public bool Yes { get; set; }
}

public sealed class TabCloseCommand(IVirtualDesktopShell shell, TabCatalog catalog, CliRuntime runtime, ConfirmationGuard guard)
    : Command<TabCloseSettings>
{
    public sealed record Result(string Action, bool DryRun, IReadOnlyList<TabView> Closed, IReadOnlyList<TabView> Skipped);

    public override int Execute(CommandContext context, TabCloseSettings settings, CancellationToken cancellationToken)
    {
        var tabs = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), settings.All);

        // Closing a Terminal tab ends the shell running in it; vd leaves that to the user.
        var skipped = tabs.Where(t => t.IsTerminal).ToList();
        foreach (var tab in skipped)
            runtime.Warn($"Skipped {tab.Id} '{WindowFormat.Truncate(tab.Title, 40)}': vd does not close Windows Terminal tabs.");

        var closing = tabs.Except(skipped).ToList();
        if (closing.Count == 0)
            throw CliException.Conflict("Nothing to close: vd only closes browser tabs.");

        var result = new Result("tab.close", settings.DryRun, closing.Select(TabView.From).ToList(), skipped.Select(TabView.From).ToList());
        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would close {TabFormat.Subject(closing)}{TabFormat.Itemize(closing)}");
            return ExitCodes.Success;
        }

        guard.Authorize(settings.Yes, closing.Count == 1
            ? $"Close tab '{WindowFormat.Truncate(closing[0].Title, 50)}'?"
            : $"Close {closing.Count} tabs?");

        foreach (var browser in closing.GroupBy(t => t.Connection!))
            browser.Key.Close(browser.Select(t => t.TabId!.Value).ToList());

        runtime.Done(result, $"Closed {TabFormat.Subject(closing)}{TabFormat.Itemize(closing)}");
        return ExitCodes.Success;
    }
}
