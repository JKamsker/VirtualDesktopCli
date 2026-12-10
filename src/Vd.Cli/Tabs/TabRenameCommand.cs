using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tabs;

public sealed class TabRenameSettings : MutatingSettings
{
    /// <summary>Renaming goes through Terminal's UI Automation; no desktop or window moves.</summary>
    public override bool ChangesShell => false;

    [CommandArgument(0, "<TAB>")]
    [Description("Windows Terminal tab to rename: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;

    [CommandArgument(1, "[TITLE]")]
    [Description("New title")]
    public string? Title { get; set; }

    [CommandOption("--clear")]
    [Description("Remove the custom title so the shell's own title shows again")]
    public bool Clear { get; set; }

    public override ValidationResult Validate()
    {
        if (Clear && Title is not null)
            return ValidationResult.Error("Pass either TITLE or --clear, not both.");
        if (!Clear && string.IsNullOrWhiteSpace(Title))
            return ValidationResult.Error("Missing TITLE. Pass a new title, or --clear to remove the custom one.");
        return ValidationResult.Success();
    }
}

/// <summary>
/// Renames Windows Terminal tabs through the tab's own "Rename tab" menu. Browsers do not let
/// extensions rename tabs, so browser tabs are refused with a pointer to tab groups.
/// </summary>
public sealed class TabRenameCommand(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, CliRuntime runtime)
    : Command<TabRenameSettings>
{
    public sealed record Result(string Action, bool DryRun, TabView Tab, string? OldTitle, string? NewTitle);

    public override int Execute(CommandContext context, TabRenameSettings settings, CancellationToken cancellationToken)
    {
        var tab = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), allowMany: false)[0];
        if (!tab.IsTerminal)
        {
            throw CliException.Unsupported(
                $"{TabApps.DisplayName(tab.App)} does not let extensions rename tabs.",
                "Group related browser tabs instead (right-click a tab > Add tab to group), then select them with group:NAME.");
        }

        TerminalReach.Ensure(tab, shell);

        // Reading the tab row is harmless, so a dry run fails the same way the rename would.
        if (terminal.GetTabs(tab.Window!.Handle).Count == 0)
            throw TerminalReach.HiddenTabRow();

        var title = settings.Clear ? null : settings.Title!.Trim();
        var result = new Result("tab.rename", settings.DryRun, TabView.From(tab), tab.Title, title);
        var change = title is null ? "remove the custom title of" : $"rename";
        var target = title is null ? string.Empty : $" to '{Markup.Escape(title)}'";

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would {change} {TabFormat.Label(tab)}{target}");
            return ExitCodes.Success;
        }

        // No desktop switch to undo: TerminalReach.Ensure made sure the window is on the current desktop (or on all of
        // them), and this command changes nothing in the shell, so it also runs on a build vd does not know yet.
        terminal.Rename(tab.Window!.Handle, tab.Index, title);

        runtime.Done(result, title is null
            ? $"Removed the custom title of {TabFormat.Label(tab)}"
            : $"Renamed {TabFormat.Label(tab)} to '{Markup.Escape(title)}'");
        return ExitCodes.Success;
    }
}
