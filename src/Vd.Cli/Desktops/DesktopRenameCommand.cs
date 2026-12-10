using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopRenameSettings : MutatingSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to rename: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandArgument(1, "[NAME]")]
    [Description("New name")]
    public string? Name { get; set; }

    [CommandOption("--clear")]
    [Description("Remove the name so Windows shows 'Desktop N' again")]
    public bool Clear { get; set; }

    public override ValidationResult Validate()
    {
        if (Clear && Name is not null)
            return ValidationResult.Error("Pass either NAME or --clear, not both.");
        if (!Clear && string.IsNullOrWhiteSpace(Name))
            return ValidationResult.Error("Missing NAME. Pass a new name, or --clear to remove the name.");
        return ValidationResult.Success();
    }
}

public sealed class DesktopRenameCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopRenameSettings>
{
    public sealed record Result(string Action, bool DryRun, int Number, Guid Id, string? OldName, string? NewName);

    public override int Execute(CommandContext context, DesktopRenameSettings settings, CancellationToken cancellationToken)
    {
        shell.Capabilities.Require(ShellFeature.DesktopNames);
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var newName = settings.Clear ? null : settings.Name!.Trim();
        var result = new Result("desktop.rename", settings.DryRun, desktop.Number, desktop.Id, desktop.Name, newName);
        if (settings.DryRun)
        {
            runtime.Done(result, newName is null
                ? $"[grey]dry run:[/] would remove the name of desktop {DesktopFormat.Label(desktop)}"
                : $"[grey]dry run:[/] would rename desktop {DesktopFormat.Label(desktop)} to '{Markup.Escape(newName)}'");
            return ExitCodes.Success;
        }

        shell.RenameDesktop(desktop.Id, newName);
        runtime.Done(result, newName is null
            ? $"Removed the name of desktop [bold]{desktop.Number}[/]"
            : $"Renamed desktop [bold]{desktop.Number}[/] to '{Markup.Escape(newName)}'");
        return ExitCodes.Success;
    }
}
