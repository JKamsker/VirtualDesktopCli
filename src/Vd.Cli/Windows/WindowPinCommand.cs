using Spectre.Console.Cli;

namespace Vd.Cli.Windows;

public sealed class WindowPinCommand(WindowPinning pinning) : Command<WindowPinSettings>
{
    public override int Execute(CommandContext context, WindowPinSettings settings, CancellationToken cancellationToken) =>
        pinning.Apply(settings, pin: true);
}
