using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs.Terminal;

namespace Vd.Cli.Tabs;

public sealed class TabShowSettings : GlobalSettings
{
    [CommandArgument(0, "<TAB>")]
    [Description("Tab to show: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;

    [CommandOption("--content")]
    [Description("Also show the last lines of a Windows Terminal tab (briefly selects the tab if it is in the background)")]
    public bool Content { get; set; }

    [CommandOption("--lines <N>")]
    [Description("How many lines --content shows. Default: 15")]
    [DefaultValue(15)]
    public int Lines { get; set; } = 15;

    public override ValidationResult Validate() =>
        Lines is < 1 or > 500 ? ValidationResult.Error("--lines must be between 1 and 500.") : ValidationResult.Success();
}

public sealed class TabShowCommand(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, CliRuntime runtime)
    : Command<TabShowSettings>
{
    public override int Execute(CommandContext context, TabShowSettings settings, CancellationToken cancellationToken)
    {
        var tab = TabSelector.ResolveTargets(settings.Tab, catalog.Load(), shell.GetForegroundWindow(), allowMany: false)[0];

        string? content = null;
        if (settings.Content)
        {
            if (tab.IsTerminal)
            {
                TerminalReach.Ensure(tab, shell);
                content = LastLines(terminal.ReadText(tab.Window!.Handle, tab.Index), settings.Lines);
            }
            else
                runtime.Warn($"--content only works for Windows Terminal tabs; {TabApps.DisplayName(tab.App)} does not expose page text to vd.");
        }

        runtime.Emit(TabView.From(tab) with { Content = content }, console =>
        {
            console.Write(TabFormat.Details(tab));
            if (content is not null)
            {
                console.WriteLine();
                console.Write(new Panel(new Text(content)).Header("content").Border(BoxBorder.Rounded).Expand());
            }
        });
        return ExitCodes.Success;
    }

    private static string LastLines(string text, int count) => string.Join('\n', text
        .Split('\n')
        .Select(l => l.TrimEnd('\r', ' '))
        .Where(l => l.Length > 0)
        .TakeLast(count));
}
