using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopRemoveSettings : MutatingSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to remove: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandOption("--fallback <DESKTOP>")]
    [Description("Desktop that receives the windows. Default: the desktop to the left (or right, for desktop 1)")]
    public string? Fallback { get; set; }

    [CommandOption("-y|--yes")]
    [Description("Remove without asking for confirmation")]
    public bool Yes { get; set; }
}

public sealed class DesktopRemoveCommand(IVirtualDesktopShell shell, CliRuntime runtime, ConfirmationGuard guard)
    : Command<DesktopRemoveSettings>
{
    public sealed record Result(string Action, bool DryRun, DesktopInfo Removed, DesktopInfo Fallback, int WindowsMoved);

    public override int Execute(CommandContext context, DesktopRemoveSettings settings, CancellationToken cancellationToken)
    {
        var desktops = shell.GetDesktops();
        var target = DesktopSelector.Resolve(settings.Desktop, desktops);

        if (desktops.Count < 2)
            throw CliException.Conflict("Cannot remove the only desktop.", "Create another desktop first.");

        var fallback = settings.Fallback is null
            ? desktops[target.Number == 1 ? 1 : target.Number - 2]
            : DesktopSelector.Resolve(settings.Fallback, desktops);

        if (fallback.Id == target.Id)
            throw CliException.Usage("--fallback must be a different desktop than the one being removed.");

        var windowCount = shell.GetWindows().Count(w => w.DesktopId == target.Id);
        var plan = $"remove desktop {DesktopFormat.Label(target)}; {windowCount} window(s) move to desktop {DesktopFormat.Label(fallback)}";

        if (settings.DryRun)
        {
            runtime.Done(new Result("desktop.remove", true, target, fallback, windowCount), $"[grey]dry run:[/] would {plan}");
            return ExitCodes.Success;
        }

        guard.Authorize(settings.Yes, $"Remove desktop {target.Number} '{Markup.Escape(target.DisplayName)}'? "
            + $"{windowCount} window(s) move to desktop {fallback.Number}.");

        shell.RemoveDesktop(target.Id, fallback.Id);
        runtime.Done(
            new Result("desktop.remove", false, target, fallback, windowCount),
            $"Removed desktop '{Markup.Escape(target.DisplayName)}'; {windowCount} window(s) moved to {DesktopFormat.Label(fallback)}");
        return ExitCodes.Success;
    }
}
