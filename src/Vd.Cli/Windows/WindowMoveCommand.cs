using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

public sealed class WindowMoveSettings : MutatingSettings
{
    [CommandArgument(0, "<WINDOW>")]
    [Description("Window(s) to move: " + WindowSelector.Syntax)]
    public string Window { get; set; } = string.Empty;

    [CommandArgument(1, "<DESKTOP>")]
    [Description("Target desktop: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandOption("-a|--all")]
    [Description("Move every matching window instead of requiring exactly one match")]
    public bool All { get; set; }

    [CommandOption("-f|--follow")]
    [Description("Switch to the target desktop afterwards")]
    public bool Follow { get; set; }
}

public sealed class WindowMoveCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<WindowMoveSettings>
{
    public sealed record Result(string Action, bool DryRun, WindowDesktopRef Desktop, IReadOnlyList<WindowView> Moved, IReadOnlyList<WindowView> Skipped, bool Followed);

    public override int Execute(CommandContext context, WindowMoveSettings settings, CancellationToken cancellationToken)
    {
        // Resolve the desktop first: a typo there should fail before anything moves.
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var windows = WindowSelector.ResolveTargets(settings.Window, shell, settings.All);

        var skipped = windows.Where(w => w.IsOnAllDesktops).ToList();
        foreach (var w in skipped)
            runtime.Warn($"Skipped {w.HandleHex} '{WindowFormat.Truncate(w.Title, 40)}': it is pinned to all desktops. Run 'vd window unpin' first.");

        var toMove = windows.Except(skipped).ToList();
        var target = new WindowDesktopRef(desktop.Number, desktop.Id, desktop.Name);
        var result = new Result("window.move", settings.DryRun, target, toMove.Select(WindowView.From).ToList(),
            skipped.Select(WindowView.From).ToList(), settings.Follow && !settings.DryRun);

        if (toMove.Count == 0)
            throw CliException.Conflict("Nothing to move: every matching window is pinned to all desktops.");

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would move {WindowFormat.Subject(toMove)} to desktop {DesktopFormat.Label(desktop)}"
                + (settings.Follow ? " and switch to it" : string.Empty) + WindowFormat.Itemize(toMove));
            return ExitCodes.Success;
        }

        var origin = shell.CurrentDesktopId();
        foreach (var w in toMove)
        {
            runtime.Trace($"moving {w.HandleHex} ({w.ProcessName}) to desktop {desktop.Number}");
            shell.MoveWindow(w.Handle, desktop.Id);
        }

        if (settings.Follow && !desktop.IsCurrent)
            shell.SwitchToDesktop(desktop.Id, animate: true);
        else if (!settings.Follow)
            shell.ReturnTo(origin);

        runtime.Done(result, $"Moved {WindowFormat.Subject(toMove)} to desktop {DesktopFormat.Label(desktop)}"
            + WindowFormat.Itemize(toMove));
        return ExitCodes.Success;
    }
}
