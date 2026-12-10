using Vd.Cli.Common;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <summary>
/// Applies a <see cref="LayoutPlan"/> in its order. Each change is first recorded in the journal (status pending)
/// with what it takes to undo it, then made, then marked done or failed. A failing change does not stop the rest.
/// The user stays on the desktop they were looking at.
/// </summary>
public sealed class LayoutExecutor(
    IVirtualDesktopShell shell,
    ITerminalTabs terminal,
    TabMover mover,
    TabCatalog catalog,
    IAppLauncher launcher,
    IClock clock,
    ILayoutJournal journal,
    SystemBoot boot,
    CliRuntime runtime)
{
    /// <summary>How often apply looks for a launched program's window or page.</summary>
    public static readonly TimeSpan LaunchPoll = TimeSpan.FromMilliseconds(250);

    public sealed record Outcome(LayoutJournalRecord Journal, IReadOnlyList<ChangeView> Changes, IReadOnlyList<(ChangeView Change, CliException Error)> Failed);

    public Outcome Apply(LayoutPlan plan)
    {
        var now = DateTimeOffset.Now;
        var record = new LayoutJournalRecord
        {
            Id = journal.NewId(now),
            Time = now,
            File = Path.GetFullPath(plan.File.Path),
            Planned = plan.Changes.Count,
            BootTime = boot.Time,
        };

        var created = new Dictionary<PlannedDesktop, Guid>();
        var placed = new Placed();
        var views = LayoutFormat.Views(plan).Select(v => v with { Status = LayoutJournalStep.PendingStatus }).ToArray();
        var failed = new List<(ChangeView, CliException)>();
        var origin = shell.CurrentDesktopId();
        try
        {
            for (var i = 0; i < plan.Changes.Count; i++)
            {
                var step = new LayoutJournalStep { Kind = plan.Changes[i].Kind, Text = views[i].Text };
                record.Steps.Add(step);
                try
                {
                    var change = Prepare(plan.Changes[i], step, created, record, placed);

                    // Recorded before it happens: an interrupted run can still be rolled back.
                    journal.Save(record);
                    runtime.Trace($"layout: {step.Text}");
                    change();
                    step.Status = LayoutJournalStep.DoneStatus;
                }
                catch (CliException ex) when (ex.Kind != "journal_error")
                {
                    step.Status = LayoutJournalStep.FailedStatus;
                    step.Error = ex.Message;
                    failed.Add((views[i] with { Status = step.Status }, ex));
                }

                views[i] = views[i] with { Status = step.Status };
                journal.Save(record);
            }
        }
        finally
        {
            if (shell.GetDesktops().Any(d => d.Id == origin))
                shell.ReturnTo(origin);
        }

        return new Outcome(record, views, failed);
    }

    /// <summary>Fills the journal step from the live state and returns the change itself.</summary>
    private Action Prepare(LayoutChange change, LayoutJournalStep step, Dictionary<PlannedDesktop, Guid> created, LayoutJournalRecord record, Placed placed)
    {
        switch (change)
        {
            case CreateDesktopChange c:
                // Journaled with the name before the desktop exists: if vd stops between creating it and recording
                // its id, rollback can still find it by this name.
                step.NewName = c.Desktop.Name;
                return () =>
                {
                    var desktop = shell.CreateDesktop(c.Desktop.Name);
                    created[c.Desktop] = desktop.Id;
                    step.DesktopId = desktop.Id;
                };

            case RenameDesktopChange r:
            {
                var desktop = Desktop(r.Desktop, created);
                step.DesktopId = desktop.Id;
                step.OldName = desktop.Name;
                step.NewName = r.NewName;
                return () => shell.RenameDesktop(desktop.Id, r.NewName);
            }

            case MoveDesktopChange m:
            {
                var desktop = Desktop(m.Desktop, created);
                var count = shell.GetDesktops().Count;
                var target = Math.Min(m.To, count) - 1;
                step.DesktopId = desktop.Id;
                step.OldPosition = desktop.Number - 1;
                step.NewPosition = target;
                return () => shell.MoveDesktop(desktop.Id, target);
            }

            case RenameTerminalChange t:
            {
                // Tabs are addressed by position, and a tab opened or closed since the plan shifts the others:
                // only rename the tab that still carries the title the plan saw there.
                var window = Live(t.Tab.Window!.Handle);
                var live = terminal.GetTabs(window.Handle);
                if (t.Tab.Index >= live.Count || live[t.Tab.Index].Title != t.Tab.Title)
                {
                    var now = t.Tab.Index < live.Count ? $"is called '{live[t.Tab.Index].Title}' now" : "is gone";
                    throw CliException.Conflict(
                        $"Tab {t.Tab.Index + 1} of Terminal window {window.HandleHex} {now}, not '{t.Tab.Title}' as planned, so it was not renamed.",
                        "Run 'vd layout plan' again to see the tabs as they are now.");
                }

                step.Window = window.Handle;
                step.Process = window.ProcessName;
                step.ProcessId = window.ProcessId;
                step.TabIndex = t.Tab.Index;
                step.OldTitle = live[t.Tab.Index].Title;
                step.NewTitle = t.Title;
                return () => terminal.Rename(window.Handle, t.Tab.Index, t.Title);
            }

            case MoveTabsChange t:
            {
                var desktop = Desktop(t.Desktop, created);
                RecordTabs(step, t.Step, desktop.Id);
                return () =>
                {
                    MoveTabs(step, t.Step, desktop);
                    placed.Add(t.Step);
                };
            }

            case LaunchChange l:
            {
                var desktop = Desktop(l.Desktop, created);
                step.Command = l.Command.Display;
                step.ToDesktopId = desktop.Id;
                return () => Launch(l, desktop, step, record, placed);
            }

            case MoveWindowChange w:
            {
                var desktop = Desktop(w.Desktop, created);
                var window = Live(w.Window.Handle);
                step.Window = window.Handle;
                step.Process = window.ProcessName;
                step.ProcessId = window.ProcessId;
                step.Title = window.Title;
                step.FromDesktopId = window.DesktopId;
                step.ToDesktopId = desktop.Id;
                return () =>
                {
                    shell.MoveWindow(window.Handle, desktop.Id);
                    placed.Windows.Add(window.Handle);
                };
            }

            default:
                throw new InvalidOperationException($"Unknown change {change.Kind}.");
        }
    }

    /// <summary>What it takes to undo a tab move: where every tab was, and the window for a whole-window move.</summary>
    private void RecordTabs(LayoutJournalStep step, TabMoveStep tabStep, Guid desktopId)
    {
        step.App = tabStep.App;
        step.ToDesktopId = desktopId;
        step.Mode = tabStep.Kind.ToString();
        step.Session = tabStep.Tabs.Select(tab => tab.Connection?.Info.HostProcessId).FirstOrDefault(pid => pid is not null);

        var desktopOf = tabStep.Tabs.Select(tab => tab.Window?.Handle).OfType<nint>().Distinct()
            .ToDictionary(h => h, h => shell.DescribeWindow(h)?.DesktopId);
        step.Tabs = tabStep.Tabs.Where(tab => tab.TabId is not null && tab.BrowserWindowId is not null)
            .Select(tab => new LayoutJournalTab(tab.TabId!.Value, tab.BrowserWindowId!.Value, tab.Index,
                tab.Window is { } w ? desktopOf[w.Handle] : null, tab.Title, tab.Url))
            .ToList();

        if (tabStep.Kind == TabMoveKind.WholeWindow)
            RecordWindow(step, Live(tabStep.Window!.Handle));
    }

    private static void RecordWindow(LayoutJournalStep step, WindowInfo window)
    {
        step.Window = window.Handle;
        step.Process = window.ProcessName;
        step.ProcessId = window.ProcessId;
        step.Title = window.Title;
        step.FromDesktopId = window.DesktopId;
    }

    private void MoveTabs(LayoutJournalStep step, TabMoveStep tabStep, DesktopInfo desktop)
    {
        // Recorded even when finding the new window fails afterwards: the tabs did move into it.
        int? target = null;
        try
        {
            mover.Execute(tabStep, desktop, out target);
        }
        finally
        {
            step.ToWindowId = target;
        }
    }

    /// <summary>
    /// Starts the program or page, records that it runs (rollback leaves it running), then waits for what the entry
    /// recognizes it by and moves that the way any other window or tab moves. Running out of time fails the change,
    /// not the apply.
    /// </summary>
    /// <remarks>
    /// A window or tab this apply placed already (by a rule or an earlier launch) is never taken. One that appeared
    /// after the start is preferred; one that was there before (a single-instance program that reused its window)
    /// is only taken when the time is up and nothing new showed up.
    /// </remarks>
    private void Launch(LaunchChange change, DesktopInfo desktop, LayoutJournalStep step, LayoutJournalRecord record, Placed placed)
    {
        var entry = change.Launch;
        var browser = change.Command.Browser;
        var windowsBefore = shell.GetWindows().Select(w => w.Handle).ToHashSet();
        var tabsBefore = entry.IsUrl ? Pages(browser).Tabs.Select(t => t.Id).ToHashSet() : [];

        runtime.Trace($"launch: {change.Command.Display}");
        launcher.Start(change.Command);
        step.Launched = true;
        journal.Save(record);

        var deadline = clock.Now + entry.Timeout;
        while (true)
        {
            var last = clock.Now >= deadline;
            if (entry.IsUrl
                    ? PlacePage(entry, browser, desktop, step, record, windowsBefore, tabsBefore, placed, takeOld: last)
                    : PlaceWindow(entry, desktop, step, record, windowsBefore, placed, takeOld: last))
                return;

            if (last || !clock.Wait(LaunchPoll, CancellationToken.None))
            {
                var what = entry.IsUrl ? "tab" : "window";
                var redirect = entry.IsUrl
                    ? $" A page that redirects (to a sign-in page, another host or path) is not found by its URL: set 'tab:' (line {entry.Line}) to what the tab shows once it has loaded, e.g. domain:HOST or title:TEXT."
                    : string.Empty;
                throw CliException.Conflict(
                    $"Started {change.Command.Display}, but nothing matching '{entry.Match}' showed up within {entry.Timeout.TotalSeconds:0}s, so nothing was moved. It keeps running.",
                    $"If it starts slowly, raise 'timeout:' (line {entry.Line}). Otherwise check what it opens with 'vd {what} list' and fix '{what}:'.{redirect}");
            }
        }
    }

    private bool PlaceWindow(LayoutLaunch entry, DesktopInfo desktop, LayoutJournalStep step, LayoutJournalRecord record, HashSet<nint> before, Placed placed, bool takeOld)
    {
        var query = WindowSelector.Parse(entry.Match);
        var matches = shell.GetWindows()
            .Where(w => !placed.Windows.Contains(w.Handle) && WindowSelector.Matches(query, w))
            .ToList();
        var window = matches.FirstOrDefault(w => !before.Contains(w.Handle)) ?? (takeOld ? matches.FirstOrDefault() : null);
        if (window is null)
            return false;

        MoveLaunched(window, desktop, step, record);
        placed.Windows.Add(window.Handle);
        return true;
    }

    private bool PlacePage(LayoutLaunch entry, string? browser, DesktopInfo desktop, LayoutJournalStep step, LayoutJournalRecord record,
        HashSet<nint> windowsBefore, HashSet<string> tabsBefore, Placed placed, bool takeOld)
    {
        var snapshot = Pages(browser);
        TabInfo? tab = null;
        try
        {
            var matches = TabSelector.Resolve(entry.Match, snapshot, 0)
                .Where(t => !t.IsTerminal && t.Window is not null && !placed.Tabs.Contains(t.Id))
                .ToList();
            tab = matches.FirstOrDefault(t => !tabsBefore.Contains(t.Id)) ?? (takeOld ? matches.FirstOrDefault() : null);
        }
        catch (CliException ex) when (ex.Kind == "not_found")
        {
        }

        if (tab is not null)
        {
            placed.Tabs.Add(tab.Id);
            var steps = TabMovePlanner.Plan([tab], snapshot, desktop, newWindow: false).Steps;
            if (steps.Count == 0)
            {
                // On the desktop already (or pinned): nothing to move, but rollback should know the window.
                RecordWindow(step, tab.Window!);
                return true;
            }

            RecordTabs(step, steps[0], desktop.Id);
            journal.Save(record);
            MoveTabs(step, steps[0], desktop);
            placed.Add(steps[0]);
            return true;
        }

        // A browser vd cannot see into (no extension, or it is still starting): the one new window it opened is the page.
        if (browser is not null && snapshot.Browsers.All(s => s.Connection.Info.Browser != browser))
        {
            var process = TabApps.ProcessName(browser);
            var fresh = shell.GetWindows()
                .Where(w => !windowsBefore.Contains(w.Handle) && !placed.Windows.Contains(w.Handle)
                    && w.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (fresh.Count == 1)
            {
                MoveLaunched(fresh[0], desktop, step, record);
                placed.Windows.Add(fresh[0].Handle);
                return true;
            }
        }

        return false;
    }

    /// <summary>Browser tabs only: Terminal tabs never hold a page.</summary>
    private TabSnapshot Pages(string? browser)
    {
        var snapshot = catalog.Load(browser);
        return browser is null ? snapshot with { Tabs = snapshot.Tabs.Where(t => !t.IsTerminal).ToList() } : snapshot;
    }

    private void MoveLaunched(WindowInfo window, DesktopInfo desktop, LayoutJournalStep step, LayoutJournalRecord record)
    {
        RecordWindow(step, window);
        if (window.IsOnAllDesktops || window.DesktopId == desktop.Id)
            return;

        journal.Save(record);
        shell.MoveWindow(window.Handle, desktop.Id);
    }

    private WindowInfo Live(nint handle) =>
        shell.DescribeWindow(handle) ?? throw CliException.NotFound($"Window 0x{(long)handle:X} was closed.");

    private DesktopInfo Desktop(PlannedDesktop desktop, Dictionary<PlannedDesktop, Guid> created)
    {
        var id = desktop.Existing?.Id
            ?? (created.TryGetValue(desktop, out var made) ? made : throw CliException.Conflict($"Desktop '{desktop.Name}' was not created, so nothing can go there."));
        return shell.GetDesktops().FirstOrDefault(d => d.Id == id)
            ?? throw CliException.NotFound($"Desktop '{desktop.Name}' no longer exists.");
    }

    /// <summary>The windows and tabs this apply has put somewhere; a later launch never takes one of them for its own.</summary>
    private sealed class Placed
    {
        public HashSet<nint> Windows { get; } = [];

        public HashSet<string> Tabs { get; } = [];

        public void Add(TabMoveStep step)
        {
            Tabs.UnionWith(step.Tabs.Select(t => t.Id));
            if (step.Kind == TabMoveKind.WholeWindow && step.Window is { } window)
                Windows.Add(window.Handle);
        }
    }
}
