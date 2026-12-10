using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopCreateSettings : MutatingSettings
{
    [CommandOption("-n|--name <NAME>")]
    [Description("Name for the new desktop")]
    public string? Name { get; set; }

    [CommandOption("-s|--switch")]
    [Description("Switch to the new desktop after creating it")]
    public bool Switch { get; set; }
}

public sealed class DesktopCreateCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopCreateSettings>
{
    public sealed record Result(string Action, bool DryRun, int Number, Guid? Id, string? Name, bool Switched);

    public override int Execute(CommandContext context, DesktopCreateSettings settings, CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(settings.Name) ? null : settings.Name.Trim();
        if (name is not null)
            shell.Capabilities.Require(ShellFeature.DesktopNames);

        if (settings.DryRun)
        {
            var number = shell.GetDesktops().Count + 1;
            runtime.Done(
                new Result("desktop.create", true, number, null, name, settings.Switch),
                $"[grey]dry run:[/] would create desktop [bold]{number}[/]{NameSuffix(name)}"
                + (settings.Switch ? " and switch to it" : string.Empty));
            return ExitCodes.Success;
        }

        var desktop = shell.CreateDesktop(name);
        if (settings.Switch)
            shell.SwitchToDesktop(desktop.Id, animate: true);

        runtime.Done(
            new Result("desktop.create", false, desktop.Number, desktop.Id, desktop.Name, settings.Switch),
            $"Created desktop {DesktopFormat.Label(desktop)}" + (settings.Switch ? " and switched to it" : string.Empty));
        return ExitCodes.Success;
    }

    private static string NameSuffix(string? name) => name is null ? string.Empty : $" named '{Markup.Escape(name)}'";
}
