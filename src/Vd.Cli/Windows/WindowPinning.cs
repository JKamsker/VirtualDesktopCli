using System.ComponentModel;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Shell;

namespace Vd.Cli.Windows;

public sealed class WindowPinSettings : MutatingSettings
{
    [CommandArgument(0, "<WINDOW>")]
    [Description("Window(s): " + WindowSelector.Syntax)]
    public string Window { get; set; } = string.Empty;

    [CommandOption("--app")]
    [Description("Apply to every window of the window's app (by app id), now and in the future")]
    public bool App { get; set; }

    [CommandOption("-a|--all")]
    [Description("Apply to every matching window instead of requiring exactly one match")]
    public bool All { get; set; }
}

/// <summary>Shared by <c>window pin</c> and <c>window unpin</c>.</summary>
public sealed class WindowPinning(IVirtualDesktopShell shell, CliRuntime runtime)
{
    public sealed record Result(string Action, bool DryRun, string Scope, IReadOnlyList<WindowView> Windows);

    public int Apply(WindowPinSettings settings, bool pin)
    {
        var windows = WindowSelector.ResolveTargets(settings.Window, shell, settings.All);
        var action = pin ? "window.pin" : "window.unpin";
        var scope = settings.App ? "app" : "window";
        var verb = pin ? "pin" : "unpin";
        var what = WindowFormat.Subject(windows);
        var items = WindowFormat.Itemize(windows);
        var suffix = settings.App ? " (whole app)" : string.Empty;
        var result = new Result(action, settings.DryRun, scope, windows.Select(WindowView.From).ToList());

        if (settings.DryRun)
        {
            runtime.Done(result, $"[grey]dry run:[/] would {verb} {what}{suffix}{items}");
            return ExitCodes.Success;
        }

        foreach (var w in windows)
        {
            if (settings.App)
                shell.SetAppPinned(w.Handle, pin);
            else
                shell.SetWindowPinned(w.Handle, pin);
        }

        runtime.Done(result, pin
            ? $"Pinned {what}{suffix} to all desktops{items}"
            : $"Unpinned {what}{suffix}; {(windows.Count == 1 ? "it now stays on its current desktop" : "they now stay on their current desktops")}{items}");
        return ExitCodes.Success;
    }
}
