using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Desktops;

public sealed class DesktopShowSettings : GlobalSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to show: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;
}

public sealed class DesktopShowCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopShowSettings>
{
    public sealed record Result(DesktopInfo Desktop, IReadOnlyList<WindowView> Windows);

    public override int Execute(CommandContext context, DesktopShowSettings settings, CancellationToken cancellationToken)
    {
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var windows = shell.GetWindows().Where(w => w.DesktopId == desktop.Id).ToList();

        runtime.Emit(new Result(desktop, windows.Select(WindowView.From).ToList()), console =>
        {
            console.Write(DesktopFormat.Details(desktop));
            console.WriteLine();
            if (windows.Count == 0)
                console.MarkupLine("[grey]No windows on this desktop.[/]");
            else
                console.Write(WindowFormat.Table(windows, console.Profile.Width));
        });
        return ExitCodes.Success;
    }
}
