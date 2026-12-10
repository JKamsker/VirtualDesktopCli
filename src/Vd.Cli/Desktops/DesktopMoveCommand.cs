using System.ComponentModel;
using System.Globalization;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Desktops;

public sealed class DesktopMoveSettings : MutatingSettings
{
    [CommandArgument(0, "<DESKTOP>")]
    [Description("Desktop to reorder: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandArgument(1, "<POSITION>")]
    [Description("New 1-based position, or first|last")]
    public string Position { get; set; } = string.Empty;
}

public sealed class DesktopMoveCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<DesktopMoveSettings>
{
    public sealed record Result(string Action, bool DryRun, Guid Id, int From, int To);

    public override int Execute(CommandContext context, DesktopMoveSettings settings, CancellationToken cancellationToken)
    {
        shell.Capabilities.Require(ShellFeature.ReorderDesktops);
        var desktops = shell.GetDesktops();
        var desktop = DesktopSelector.Resolve(settings.Desktop, desktops);
        var position = ParsePosition(settings.Position, desktops.Count);
        var result = new Result("desktop.move", settings.DryRun, desktop.Id, desktop.Number, position);

        if (position == desktop.Number)
        {
            runtime.Done(result, $"Desktop {DesktopFormat.Label(desktop)} is already at position {position}");
            return ExitCodes.Success;
        }

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would move desktop {DesktopFormat.Label(desktop)} to position {position}");
            return ExitCodes.Success;
        }

        shell.MoveDesktop(desktop.Id, position - 1);
        runtime.Done(result, $"Moved desktop '{Markup.Escape(desktop.DisplayName)}' from position {desktop.Number} to {position}");
        return ExitCodes.Success;
    }

    private static int ParsePosition(string value, int count)
    {
        var position = value.Trim().ToLowerInvariant() switch
        {
            "first" => 1,
            "last" => count,
            var text when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
            _ => throw CliException.Usage($"Invalid position '{value}'.", "Use a number from 1 to the desktop count, or first|last."),
        };

        return position >= 1 && position <= count
            ? position
            : throw CliException.Usage($"Position {position} is out of range; there are {count} desktops.", $"Use 1..{count}.");
    }
}
