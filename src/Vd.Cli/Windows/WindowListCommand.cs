using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

public sealed class WindowListSettings : GlobalSettings
{
    [CommandArgument(0, "[WINDOW]")]
    [Description("Only list windows matching: " + WindowSelector.Syntax)]
    public string? Window { get; set; }

    [CommandOption("-d|--desktop <DESKTOP>")]
    [Description("Only list windows on this desktop: " + DesktopSelector.Syntax)]
    public string? Desktop { get; set; }

    [CommandOption("--pinned")]
    [Description("Only list windows shown on all desktops")]
    public bool Pinned { get; set; }
}

public sealed class WindowListCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<WindowListSettings>
{
    public override int Execute(CommandContext context, WindowListSettings settings, CancellationToken cancellationToken)
    {
        IEnumerable<WindowInfo> windows = settings.Window is null
            ? shell.GetWindows()
            : WindowSelector.Resolve(settings.Window, shell);

        if (settings.Desktop is not null)
        {
            var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
            windows = windows.Where(w => w.DesktopId == desktop.Id);
        }

        if (settings.Pinned)
            windows = windows.Where(w => w.IsOnAllDesktops);

        var list = windows.OrderBy(w => w.DesktopNumber ?? 0).ToList();
        runtime.Emit(list.Select(WindowView.From).ToList(), console =>
        {
            if (list.Count == 0)
                console.MarkupLine("[grey]No matching windows.[/]");
            else
                console.Write(WindowFormat.Table(list, console.Profile.Width));
        });
        return ExitCodes.Success;
    }
}
