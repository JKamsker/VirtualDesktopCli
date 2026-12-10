using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopListCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<GlobalSettings>
{
    public override int Execute(CommandContext context, GlobalSettings settings, CancellationToken cancellationToken)
    {
        var desktops = shell.GetDesktops();
        var windowCounts = shell.GetWindows()
            .Where(w => w.DesktopId is not null)
            .GroupBy(w => w.DesktopId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var items = desktops
            .Select(d => DesktopListItem.From(d, windowCounts.GetValueOrDefault(d.Id)))
            .ToList();

        runtime.Emit(items, console => console.Write(DesktopFormat.Table(items)));
        return ExitCodes.Success;
    }
}
