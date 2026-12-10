using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopSwitchSettings : MutatingSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to switch to: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandOption("--no-animation")]
    [Description("Switch instantly without the slide animation")]
    public bool NoAnimation { get; set; }
}

public sealed class DesktopSwitchCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopSwitchSettings>
{
    public sealed record Result(string Action, bool DryRun, int From, int To, Guid Id, bool Changed);

    public override int Execute(CommandContext context, DesktopSwitchSettings settings, CancellationToken cancellationToken)
    {
        var desktops = shell.GetDesktops();
        var target = DesktopSelector.Resolve(settings.Desktop, desktops);
        var current = desktops.First(d => d.IsCurrent);
        var changed = target.Id != current.Id;
        var result = new Result("desktop.switch", settings.DryRun, current.Number, target.Number, target.Id, changed);

        if (!changed)
        {
            runtime.Done(result, $"Already on desktop {DesktopFormat.Label(target)}");
            return ExitCodes.Success;
        }

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would switch from desktop {current.Number} to {DesktopFormat.Label(target)}");
            return ExitCodes.Success;
        }

        shell.SwitchToDesktop(target.Id, animate: !settings.NoAnimation);
        runtime.Done(result, $"Switched to desktop {DesktopFormat.Label(target)}");
        return ExitCodes.Success;
    }
}
