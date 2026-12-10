using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli.Tabs;

public sealed class TabMoveSettings : MutatingSettings
{
    [CommandArgument(0, "<TAB>")]
    [Description("Tab(s) to move: " + TabSelector.Syntax)]
    public string Tab { get; set; } = string.Empty;

    [CommandArgument(1, "<DESKTOP>")]
    [Description("Target desktop: " + DesktopSelector.Syntax)]
    public string Desktop { get; set; } = string.Empty;

    [CommandOption("-a|--all")]
    [Description("Move every matching tab instead of requiring exactly one match")]
    public bool All { get; set; }

    [CommandOption("--new-window")]
    [Description("Always open a new browser window, even if the desktop already has one of that browser")]
    public bool NewWindow { get; set; }

    [CommandOption("-f|--follow")]
    [Description("Switch to the target desktop afterwards")]
    public bool Follow { get; set; }
}

public sealed class TabMoveCommand(IVirtualDesktopShell shell, TabCatalog catalog, IWindowHints hints, CliRuntime runtime) : Command<TabMoveSettings>
{
    private static readonly TimeSpan NewWindowTimeout = TimeSpan.FromSeconds(5);

    public sealed record StepView(string Kind, string App, string? Window, IReadOnlyList<TabView> Tabs);

    public sealed record SkippedView(TabView Tab, string Reason);

    public sealed record FailedView(StepView Move, string Reason);

    public sealed record Result(
        string Action,
        bool DryRun,
        WindowDesktopRef Desktop,
        IReadOnlyList<StepView> Moves,
        IReadOnlyList<TabView> AlreadyThere,
        IReadOnlyList<SkippedView> Skipped,
        bool Followed,
        IReadOnlyList<FailedView> Failed);

    public override int Execute(CommandContext context, TabMoveSettings settings, CancellationToken cancellationToken)
    {
        // Resolve the desktop first: a typo there should fail before anything moves.
        var desktop = DesktopSelector.Resolve(settings.Desktop, shell.GetDesktops());
        var snapshot = catalog.Load();
        var tabs = TabSelector.ResolveTargets(settings.Tab, snapshot, shell.GetForegroundWindow(), settings.All);
        var plan = TabMovePlanner.Plan(tabs, snapshot, desktop, settings.NewWindow);

        foreach (var skip in plan.Skipped)
            runtime.Warn($"Skipped {skip.Tab.Id} '{WindowFormat.Truncate(skip.Tab.Title, 40)}': {skip.Reason}");

        foreach (var hidden in plan.Steps.Where(s => s.Kind == TabMoveKind.WholeWindow).SelectMany(s => s.Tabs).Where(t => t.Partial))
            runtime.Warn($"{hidden.Id} moves with its whole window, including tabs vd cannot see ({TabInfo.PartialReason}).");

        if (plan.Steps.Count == 0 && plan.AlreadyThere.Count == 0)
            throw CliException.Conflict("Nothing to move: none of the matching tabs can be moved.");

        var target = new WindowDesktopRef(desktop.Number, desktop.Id, desktop.Name);
        var where = $"desktop {DesktopFormat.Label(desktop)}";
        var moving = plan.Steps.SelectMany(s => s.Tabs).ToList();

        if (settings.DryRun)
        {
            runtime.Done(ToResult(plan, plan.Steps.Select(s => View(s, s.Window)).ToList(), target, true, false, []),
                $"[grey]dry run:[/] would move {TabFormat.Subject(moving)} to {where}" + Describe(plan, plan.Steps.Select(s => (s, s.Window)).ToList(), desktop));
            return ExitCodes.Success;
        }

        // A failing step (a browser that stopped answering, a window that refuses to move) must not hide
        // what already moved, nor leave the user on another desktop.
        var origin = shell.CurrentDesktopId();
        var done = new List<(TabMoveStep Step, WindowInfo? Window)>();
        var failed = new List<(TabMoveStep Step, CliException Error)>();
        var followed = false;
        try
        {
            foreach (var step in plan.Steps.OrderBy(s => s.Kind))
            {
                try
                {
                    done.Add((step, Execute(step, desktop)));
                }
                catch (CliException ex)
                {
                    failed.Add((step, ex));
                }
            }

            followed = settings.Follow && !desktop.IsCurrent && done.Count > 0;
            if (followed)
                shell.SwitchToDesktop(desktop.Id, animate: true);
        }
        finally
        {
            if (!followed)
                shell.ReturnTo(origin);
        }

        if (failed.Count > 0 && done.Count == 0)
            throw failed[0].Error;

        var moved = done.SelectMany(d => d.Step.Tabs).ToList();
        var result = ToResult(plan, done.Select(d => View(d.Step, d.Window)).ToList(), target, false, followed,
            failed.Select(f => new FailedView(View(f.Step, f.Step.Window), f.Error.Message)).ToList());
        var summary = moved.Count == 0
            ? $"Nothing to move: {TabFormat.Subject(plan.AlreadyThere)} {(plan.AlreadyThere.Count == 1 ? "is" : "are")} already on {where}"
            : $"Moved {TabFormat.Subject(moved)} to {where}" + Describe(plan, done, desktop);

        if (failed.Count == 0)
        {
            runtime.Done(result, summary);
            return ExitCodes.Success;
        }

        foreach (var (step, error) in failed)
            runtime.Warn($"Did not move {TabFormat.Subject(step.Tabs)}: {error.Message}");
        return runtime.DonePartially(result, summary, CliException.Partial(failed.Select(f => f.Error).ToList(),
            $"{failed.Count} of {plan.Steps.Count} moves failed."));
    }

    private WindowInfo? Execute(TabMoveStep step, DesktopInfo desktop)
    {
        switch (step.Kind)
        {
            case TabMoveKind.WholeWindow:
                runtime.Trace($"moving whole window {step.Window!.HandleHex} to desktop {desktop.Number}");
                shell.MoveWindow(step.Window.Handle, desktop.Id);
                return step.Window;

            case TabMoveKind.ExistingWindow:
                runtime.Trace($"moving {step.Tabs.Count} {step.App} tabs into window {step.Window!.HandleHex}");
                step.Session!.Connection.Move(step.Tabs.Select(t => t.TabId!.Value).ToList(), step.BrowserWindowId);
                return step.Window;

            default:
                var processName = TabApps.ProcessName(step.App);
                var before = shell.GetWindows().Select(w => w.Handle).ToHashSet();
                runtime.Trace($"moving {step.Tabs.Count} {step.App} tabs into a new window");
                var created = step.Session!.Connection.Move(step.Tabs.Select(t => t.TabId!.Value).ToList(), null);

                var window = WaitForNewWindow(processName, before, step.Tabs[0].Title)
                    ?? throw CliException.Conflict(
                        $"Moved {step.Tabs.Count} {TabApps.DisplayName(step.App)} tab(s) into a new window, but could not find that window to move it to desktop {desktop.Number}.",
                        "Run 'vd window list' and move the new window with 'vd window move'.");

                // vd knows this pair for certain; later runs can tell the window apart even if its title is not unique.
                hints.Remember(step.App, new Dictionary<int, nint> { [created.WindowId] = window.Handle });
                shell.MoveWindow(window.Handle, desktop.Id);
                return window;
        }
    }

    private WindowInfo? WaitForNewWindow(string? processName, HashSet<nint> before, string firstTitle)
    {
        var deadline = DateTime.UtcNow + NewWindowTimeout;
        while (true)
        {
            var fresh = shell.GetWindows()
                .Where(w => !before.Contains(w.Handle) && w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (fresh.Count == 1)
                return fresh[0];
            // Several new windows (the user opened one meanwhile): only a title match is safe to move.
            if (fresh.Count > 1)
                return fresh.FirstOrDefault(w => BrowserWindowMatcher.TitleMatches(w.Title, firstTitle));
            if (DateTime.UtcNow >= deadline)
                return null;
            Thread.Sleep(150);
        }
    }

    private static string Describe(TabMovePlan plan, IReadOnlyList<(TabMoveStep Step, WindowInfo? Window)> steps, DesktopInfo desktop)
    {
        var lines = new List<string>();
        foreach (var (step, window) in steps)
        {
            var app = TabApps.DisplayName(step.App);
            var handle = window is null ? string.Empty : $" {window.HandleHex}";
            lines.Add(step.Kind switch
            {
                TabMoveKind.WholeWindow => $"{app}: whole window{handle} ({Count(step.Tabs.Count)})",
                TabMoveKind.ExistingWindow => $"{app}: {Count(step.Tabs.Count)} into window{handle}",
                _ => $"{app}: {Count(step.Tabs.Count)} into a new window{handle}",
            });
            lines.AddRange(step.Tabs.Select(t => "  " + TabFormat.Label(t)));
        }

        if (plan.AlreadyThere.Count > 0)
            lines.Add($"[grey]{Count(plan.AlreadyThere.Count)} already on desktop {desktop.Number}[/]");

        return lines.Count == 0 ? string.Empty : ":" + string.Concat(lines.Select(l => "\n  " + l));
    }

    private static string Count(int n) => n == 1 ? "1 tab" : $"{n} tabs";

    private static StepView View(TabMoveStep step, WindowInfo? window) => new(
        step.Kind switch
        {
            TabMoveKind.WholeWindow => "whole-window",
            TabMoveKind.ExistingWindow => "existing-window",
            _ => "new-window",
        },
        step.App,
        window?.HandleHex,
        step.Tabs.Select(TabView.From).ToList());

    private static Result ToResult(
        TabMovePlan plan, IReadOnlyList<StepView> moves, WindowDesktopRef desktop, bool dryRun, bool followed, IReadOnlyList<FailedView> failed) => new(
        "tab.move",
        dryRun,
        desktop,
        moves,
        plan.AlreadyThere.Select(TabView.From).ToList(),
        plan.Skipped.Select(s => new SkippedView(TabView.From(s.Tab), s.Reason)).ToList(),
        followed,
        failed);
}
