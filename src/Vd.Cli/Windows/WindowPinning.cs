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
    public sealed record Result(
        string Action,
        bool DryRun,
        string Scope,
        IReadOnlyList<WindowView> Windows,
        IReadOnlyList<FailedWindowView> Skipped,
        IReadOnlyList<FailedWindowView> Failed);

    public int Apply(WindowPinSettings settings, bool pin)
    {
        // Checked first, so a dry run on such a build says so too.
        shell.Capabilities.Require(ShellFeature.PinWindows);
        var matched = WindowSelector.ResolveTargets(settings.Window, shell, settings.All);
        var action = pin ? "window.pin" : "window.unpin";
        var scope = settings.App ? "app" : "window";
        var verb = pin ? "pin" : "unpin";
        var suffix = settings.App ? " (whole app)" : string.Empty;

        // Unpinning the pin a window does not have would report success and change nothing: a window shown
        // everywhere because its app is pinned has no window pin, and one pinned on its own has no app pin.
        var skipped = pin ? []
            : settings.App ? matched.Where(w => w.IsPinned && !w.IsAppPinned).ToList()
            : matched.Where(w => w.IsAppPinned && !w.IsPinned).ToList();
        var reason = settings.App
            ? "only the window is pinned to all desktops, not its app, so unpinning the app changes nothing"
            : "its app is pinned to all desktops, so unpinning the window alone changes nothing";
        string Fix(string handle) => settings.App ? $"vd window unpin {handle}" : $"vd window unpin {handle} --app";
        if (skipped.Count == matched.Count)
        {
            throw CliException.Conflict(
                matched.Count == 1 ? $"{matched[0].HandleHex} stays on all desktops: {reason}." : $"All {matched.Count} windows stay on all desktops: {reason}.",
                matched.Count == 1
                    ? $"Run '{Fix(matched[0].HandleHex)}' instead."
                    : settings.App ? "Leave out --app to unpin the windows themselves." : "Add --app to unpin their whole apps.");
        }

        foreach (var w in skipped)
            runtime.Warn($"Skipped {w.HandleHex} '{WindowFormat.Truncate(w.Title, 40)}': {reason}. Run '{Fix(w.HandleHex)}'.");

        var windows = matched.Except(skipped).ToList();
        var skippedViews = skipped.Select(w => new FailedWindowView(WindowView.From(w), reason)).ToList();

        if (settings.DryRun)
        {
            runtime.Done(new Result(action, true, scope, windows.Select(WindowView.From).ToList(), skippedViews, []),
                $"[grey]dry run:[/] would {verb} {WindowFormat.Subject(windows)}{suffix}{WindowFormat.Itemize(windows)}");
            return ExitCodes.Success;
        }

        var done = new List<WindowInfo>();
        var failed = new List<(WindowInfo Window, CliException Error)>();
        foreach (var w in windows)
        {
            try
            {
                if (settings.App)
                    shell.SetAppPinned(w.Handle, pin);
                else
                    shell.SetWindowPinned(w.Handle, pin);
                done.Add(w);
            }
            catch (CliException ex)
            {
                failed.Add((w, ex));
            }
        }

        if (done.Count == 0)
            throw failed[0].Error;

        foreach (var w in done.Where(w => !pin && !settings.App && w.IsAppPinned))
            runtime.Warn($"{w.HandleHex} still shows on all desktops because its app is pinned. Run 'vd window unpin {w.HandleHex} --app'.");

        var what = WindowFormat.Subject(done);
        var items = WindowFormat.Itemize(done);
        var result = new Result(action, false, scope, done.Select(WindowView.From).ToList(), skippedViews,
            failed.Select(f => new FailedWindowView(WindowView.From(f.Window), f.Error.Message)).ToList());
        var summary = pin
            ? $"Pinned {what}{suffix} to all desktops{items}"
            : $"Unpinned {what}{suffix}; {(done.Count == 1 ? "it now stays on its current desktop" : "they now stay on their current desktops")}{items}";

        if (failed.Count == 0)
        {
            runtime.Done(result, summary);
            return ExitCodes.Success;
        }

        // A single failure is the error itself; repeating it as a warning would only say it twice.
        foreach (var (w, error) in failed.Count > 1 ? failed : [])
            runtime.Warn($"Did not {verb} {w.HandleHex} '{WindowFormat.Truncate(w.Title, 40)}': {error.Message}");
        return runtime.DonePartially(result, summary, CliException.Partial(failed.Select(f => f.Error).ToList(),
            $"{failed.Count} of {windows.Count} windows were not {verb}ned."));
    }
}
