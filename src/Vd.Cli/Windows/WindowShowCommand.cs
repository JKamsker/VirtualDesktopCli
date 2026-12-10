using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

public sealed class WindowShowSettings : GlobalSettings
{
    [CommandArgument(0, "<WINDOW>")]
    [Description("Window to show: " + WindowSelector.Syntax)]
    public string Window { get; set; } = string.Empty;
}

public sealed class WindowShowCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<WindowShowSettings>
{
    public override int Execute(CommandContext context, WindowShowSettings settings, CancellationToken cancellationToken)
    {
        var window = WindowSelector.ResolveTargets(settings.Window, shell, allowMany: false)[0];
        runtime.Emit(WindowView.From(window), console => console.Write(WindowFormat.Details(window)));
        return ExitCodes.Success;
    }
}
