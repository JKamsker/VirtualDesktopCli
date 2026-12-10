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

/// <summary>A window a multi-window command could not change, and why.</summary>
public sealed record FailedWindowView(WindowView Window, string Reason);

public sealed class WindowMoveCommand(IVirtualDesktopShell shell, CliRuntime runtime) : Command<WindowMoveSettings>
{
    public sealed record Result(
        string Action,
        bool DryRun,
        WindowDesktopRef Desktop,
        IReadOnlyList<WindowView> Moved,
        IReadOnlyList<WindowView> Skipped,
        bool Followed,
        IReadOnlyList<FailedWindowView> Failed);

    public override int Execute(CommandContext context, WindowMoveSettings settings, CancellationToken cancellationToken)
    {
        // Resolve the desktop first: a typo there should fail before anything moves.
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var windows = WindowSelector.ResolveTargets(settings.Window, shell, settings.All);

        var skipped = windows.Where(w => w.IsOnAllDesktops).ToList();
        foreach (var w in skipped)
            runtime.Warn($"Skipped {w.HandleHex} '{WindowFormat.Truncate(w.Title, 40)}': {WindowFormat.UnpinHint(w)}");

        var toMove = windows.Except(skipped).ToList();
        var target = new WindowDesktopRef(desktop.Number, desktop.Id, desktop.Name);
        var where = $"desktop {DesktopFormat.Label(desktop)}";

        if (toMove.Count == 0)
            throw CliException.Conflict("Nothing to move: every matching window is pinned to all desktops.");

        if (settings.DryRun)
        {
            runtime.Done(new Result("window.move", true, target, toMove.Select(WindowView.From).ToList(), skipped.Select(WindowView.From).ToList(), false, []),
                $"[grey]dry run:[/] would move {WindowFormat.Subject(toMove)} to {where}"
                + (settings.Follow ? " and switch to it" : string.Empty) + WindowFormat.Itemize(toMove));
            return ExitCodes.Success;
        }

        // One window refusing (elevated, system) must not hide what already moved, nor strand the user elsewhere.
        var origin = shell.CurrentDesktopId();
        var moved = new List<WindowInfo>();
        var failed = new List<(WindowInfo Window, CliException Error)>();
        var followed = false;
        try
        {
            foreach (var w in toMove)
            {
                runtime.Trace($"moving {w.HandleHex} ({w.ProcessName}) to desktop {desktop.Number}");
                try
                {
                    shell.MoveWindow(w.Handle, desktop.Id);
                    moved.Add(w);
                }
                catch (CliException ex)
                {
                    failed.Add((w, ex));
                }
            }

            followed = settings.Follow && moved.Count > 0;
            if (followed && !desktop.IsCurrent)
                shell.SwitchToDesktop(desktop.Id, animate: true);
        }
        finally
        {
            if (!followed)
                shell.ReturnTo(origin);
        }

        if (moved.Count == 0)
            throw failed[0].Error;

        var result = new Result("window.move", false, target, moved.Select(WindowView.From).ToList(), skipped.Select(WindowView.From).ToList(),
            followed, failed.Select(f => new FailedWindowView(WindowView.From(f.Window), f.Error.Message)).ToList());
        var summary = $"Moved {WindowFormat.Subject(moved)} to {where}" + WindowFormat.Itemize(moved);
        if (failed.Count == 0)
        {
            runtime.Done(result, summary);
            return ExitCodes.Success;
        }

        // A single failure is the error itself; repeating it as a warning would only say it twice.
        foreach (var (w, error) in failed.Count > 1 ? failed : [])
            runtime.Warn($"Did not move {w.HandleHex} '{WindowFormat.Truncate(w.Title, 40)}': {error.Message}");
        return runtime.DonePartially(result, summary, CliException.Partial(failed.Select(f => f.Error).ToList(),
            $"{failed.Count} of {toMove.Count} windows did not move."));
    }
}
