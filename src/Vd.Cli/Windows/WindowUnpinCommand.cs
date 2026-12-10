using Spectre.Console.Cli;

namespace Vd.Cli.Windows;

public sealed class WindowUnpinCommand(WindowPinning pinning) : Command<WindowPinSettings>
{
    public override int Execute(CommandContext context, WindowPinSettings settings, CancellationToken cancellationToken) =>
        pinning.Apply(settings, pin: false);
}
